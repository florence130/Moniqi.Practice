"""Export an anonymized, level-synced UWU kill for encounter authoring and damage comparisons."""
import argparse
import csv
import gzip
import json
import sys
from collections import Counter, defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'Tools/CombatCalibration'))
from fetch_public_dsr import PublicClient


def fetch(report, fight_id):
    client = PublicClient()
    args = {'code': report, 'ids': [fight_id]}
    meta = client.query('''query($code:String!,$ids:[Int]) { reportData { report(code:$code,allowUnlisted:false) {
        visibility fights(fightIDs:$ids){id encounterID kill startTime endTime phaseTransitions{id startTime}}
        masterData{actors{id type subType gameID petOwner}} } } }''', args)['data']['reportData']['report']
    fight, = meta['fights']
    if meta['visibility'] != 'public' or not fight['kill'] or fight['encounterID'] != 1074:
        raise ValueError('Expected a public level-70 Weapon\'s Refrain kill.')
    events = []
    time = fight['startTime']
    while time is not None:
        page = client.query('''query($code:String!,$ids:[Int],$t:Float!,$end:Float!) { reportData {
            report(code:$code,allowUnlisted:false) { events(fightIDs:$ids,startTime:$t,endTime:$end,
            limit:10000,includeResources:true,useAbilityIDs:true){data nextPageTimestamp} } } }''',
            dict(**args, t=time, end=fight['endTime']))['data']['reportData']['report']['events']
        events.extend(page['data'])
        next_time = page['nextPageTimestamp']
        if next_time is not None and next_time <= time:
            raise ValueError('Incomplete event pagination')
        time = next_time
    return meta, events


def reduce(report, meta, events, sheet_dir):
    fight, = meta['fights']
    actors = {a['id']: a for a in meta['masterData']['actors']}
    party = {e['sourceID']: e for e in events if e['type'] == 'combatantinfo'}
    if len(party) != 8 or any(p['level'] != 70 for p in party.values()):
        raise ValueError('Expected eight synchronized level-70 combatants')
    jobs = {key: actors[key]['subType'] for key in party}
    with (sheet_dir / 'Action.csv').open(encoding='utf-8-sig', newline='') as f:
        actions = {int(r['#']): int(r['ClassJobLevel']) for r in csv.DictReader(f)}
    with (sheet_dir / 'ContentFinderCondition.csv').open(encoding='utf-8-sig', newline='') as f:
        duty, = [r for r in csv.DictReader(f) if r['TerritoryType'] == '777']
    if (duty['ClassJobLevelSync'], duty['ItemLevelSync']) != ('70', '375'):
        raise ValueError('Unexpected duty sync data')
    phase_starts = sorted((p['startTime'], p['id']) for p in fight['phaseTransitions'])
    if [p for _, p in phase_starts] != [1, 2, 3, 4, 5]:
        raise ValueError('Missing full-duty phase transitions')
    start = fight['startTime']
    hp = defaultdict(Counter)
    skills = defaultdict(set)
    rows = []
    boss_hp = {}
    def actor(key):
        if key in jobs:
            return jobs[key]
        entry = actors.get(key, {})
        if entry.get('petOwner') in jobs:
            return jobs[entry['petOwner']] + '/pet/' + str(entry['gameID'])
        return entry.get('gameID', 0)
    for event in events:
        kind = event['type']
        src, dst = event.get('sourceID'), event.get('targetID')
        for key, resource in ((src, 'sourceResources'), (dst, 'targetResources')):
            maximum = event.get(resource, {}).get('maxHitPoints', 0)
            if key in party and maximum > 0:
                hp[key][maximum] += 1
        action = event.get('abilityGameID', 0)
        if kind == 'cast' and src in party and action in actions:
            if actions[action] > 70:
                raise ValueError(f'Over-level cast {action} by {jobs[src]}')
            skills[src].add(action)
        if kind == 'combatantinfo' or kind.startswith('calculated'):
            continue
        row = {'ms': event['timestamp'] - start, 'type': kind}
        for field in ('value','bars','duration','amount','absorbed','overkill','unmitigatedAmount','tick','stack','stacks',
                      'markerID','tetherID','targetable','kill','sourceInstance','targetInstance'):
            if field in event:
                row[field] = event[field]
        if action:
            row['action'] = action
        for key, side in ((src, 'source'), (dst, 'target')):
            if key is not None:
                row[side] = actor(key)
            r = event.get(side + 'Resources', {})
            for field in ('x','y','facing','hitPoints','maxHitPoints'):
                if field in r:
                    row.setdefault(side+'State', {})[field] = r[field]
        if kind == 'damage' and row.get('target') in (8722,8730,8727,8734) and (maximum := row.get('targetState',{}).get('maxHitPoints')):
            if boss_hp.setdefault(row['target'], maximum) != maximum:
                raise ValueError('Inconsistent original HP')
        rows.append(row)
    if not any(r['type']=='encounterend' and r.get('kill') for r in rows) or not any(
        r['type']=='damage' and r.get('target')==8734 and r.get('targetState',{}).get('hitPoints')==0 for r in rows):
        raise ValueError('Missing original Ultima Weapon defeat')
    attributes = ('strength','dexterity','vitality','intelligence','mind','piety','directHit','criticalHit',
                  'determination','skillSpeed','spellSpeed','tenacity')
    profile = {jobs[key]: {'level': p['level'], 'maximumHp': hp[key].most_common(1)[0][0],
               'attributes': {a: p[a] for a in attributes if a in p}, 'observedActions': sorted(skills[key])} for key,p in party.items()}
    summary = {'report':report,'fight':fight['id'],'encounter':fight['encounterID'],'territory':777,
               'contentFinderCondition':int(duty['#']),'levelSync':70,'itemLevelSync':375,
               'durationMs':fight['endTime']-start,'phases':[{'id':n,'ms':t-start} for t,n in phase_starts],
               'bossHp':boss_hp,'party':profile}
    return summary, rows


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('report')
    parser.add_argument('fight', type=int)
    parser.add_argument('output', type=Path)
    parser.add_argument('--sheets', type=Path, default=ROOT/'Tools/AnoMechReuse/integration/test-build/datamining')
    args = parser.parse_args()
    meta, events = fetch(args.report, args.fight)
    summary, rows = reduce(args.report, meta, events, args.sheets)
    args.output.mkdir(parents=True, exist_ok=True)
    (args.output/'party-70-v1.json').write_text(json.dumps(summary, indent=2, sort_keys=True)+'\n', encoding='utf8')
    (args.output/'pull-70-v1.json.gz').write_bytes(gzip.compress(json.dumps(rows,separators=(',',':')).encode(),mtime=0))
