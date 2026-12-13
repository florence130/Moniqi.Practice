"""Collect complete, individually attributed level-70 stat frames for UWU practice jobs."""
import argparse
import json
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'Tools/CombatCalibration'))
from fetch_public_dsr import PublicClient

JOBS = ('DarkKnight', 'Gunbreaker', 'WhiteMage', 'Scholar', 'Dragoon', 'Monk', 'Dancer', 'RedMage',
        'Paladin', 'Warrior', 'Astrologian', 'Sage', 'Ninja', 'Samurai', 'Reaper', 'Viper',
        'Bard', 'Machinist', 'BlackMage', 'Summoner', 'Pictomancer')
ATTRIBUTES = ('strength', 'dexterity', 'vitality', 'intelligence', 'mind', 'piety', 'directHit',
              'criticalHit', 'determination', 'skillSpeed', 'spellSpeed', 'tenacity',
              'attack', 'attackMagicPotency', 'healMagicPotency')
QUERY = '''query($code:String!,$ids:[Int]){reportData{report(code:$code,allowUnlisted:false){visibility
    fights(fightIDs:$ids){id kill encounterID startTime endTime friendlyPlayers} masterData{actors{id type subType}}
    events(fightIDs:$ids,dataType:CombatantInfo,limit:100){data nextPageTimestamp}}}}'''

RESOURCES = """query($code:String!,$ids:[Int],$start:Float!,$end:Float!){reportData{
    report(code:$code,allowUnlisted:false){events(fightIDs:$ids,startTime:$start,endTime:$end,
    includeResources:true,limit:10000){data nextPageTimestamp}}}}"""


def opening_maximums(client, report, fight):
    start = fight['startTime']
    variables = {'code': report, 'ids': [fight['id']], 'start': start, 'end': min(start + 60000, fight['endTime'])}
    page = client.query(RESOURCES, variables)['data']['reportData']['report']['events']
    if page['nextPageTimestamp'] is not None:
        raise ValueError('Incomplete opening resource window')
    samples = {actor: Counter() for actor in fight['friendlyPlayers']}
    for event in page['data']:
        if event['type'] not in ('damage', 'heal'):
            continue
        for side in ('source', 'target'):
            actor = event.get(side + 'ID')
            hp = event.get(side + 'Resources', {}).get('maxHitPoints')
            if actor in samples and type(hp) is int and hp > 0:
                samples[actor][hp] += 1
    return samples


def read_frames(client, report, fight):
    data = client.query(QUERY, {'code': report, 'ids': [fight]})['data']['reportData']['report']
    if not data or data['visibility'] != 'public':
        return {}
    matches = [f for f in data['fights'] if f['id'] == fight and f['kill'] and f['encounterID'] == 1074]
    if not matches:
        return {}
    members = set(matches[0]['friendlyPlayers'])
    actors = {a['id']: a['subType'] for a in data['masterData']['actors'] if a['type'] == 'Player' and a['id'] in members}
    events = data['events']
    if events['nextPageTimestamp'] is not None:
        raise ValueError('Incomplete combatant-info page')
    frames = {}
    maximums = None
    for e in events['data']:
        job = actors.get(e.get('sourceID'))
        if job in JOBS and e['type'] == 'combatantinfo' and e.get('level') == 70 and all(type(e.get(k)) is int for k in ATTRIBUTES):
            if maximums is None:
                maximums = opening_maximums(client, report, matches[0])
            hp = maximums[e['sourceID']].most_common()
            if not hp or hp[0][1] < 2 or len(hp) > 1 and hp[0][1] == hp[1][1]:
                raise ValueError(f'Missing a repeated, unambiguous opening maximum HP for {job} in {report}/{fight}')
            frames[job] = {'report': report, 'fight': fight, 'level': 70, 'gearEntries': len(e['gear']) if isinstance(e.get('gear'), list) else None,
                           'openingMaximumHp': hp[0][0], 'openingMaximumHpFrames': hp[0][1],
                           'attributes': {k: e[k] for k in ATTRIBUTES}}
    return frames


def collect(client, fixed=None, discover=True):
    result, seen = {}, set()

    def inspect(code, fight):
        if not code or code.startswith('a:') or (code, fight) in seen:
            return
        seen.add((code, fight))
        for job, frame in read_frames(client, code, fight).items():
            if job not in result:
                print(job, code, fight, flush=True)
                result[job] = frame

    if fixed is not None:
        for frame in fixed['jobs'].values():
            inspect(frame['report'], frame['fight'])
    if discover:
        for code, fight in [('4TZ6KPfgNhDkB2dp', 7), ('mTbPWhzNtk4y17Fp', 3)]:
            inspect(code, fight)
        for job in JOBS:
            if job in result:
                continue
            ranks = client.query('{worldData{encounter(id:1074){characterRankings(specName:' + json.dumps(job) + ',page:1)}}}')
            for rank in ranks['data']['worldData']['encounter']['characterRankings']['rankings']:
                if not rank.get('hidden') and rank.get('bracketData') == 7.5:
                    inspect(rank['report']['code'], rank['report']['fightID'])
                if job in result:
                    break
    if set(result) != set(JOBS):
        raise ValueError(f'Missing complete stat frames for {sorted(set(JOBS) - set(result))}')
    return {'encounter': 1074, 'levelSync': 70, 'itemLevelSync': 375, 'jobs': {j: result[j] for j in JOBS}}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--seed', type=Path, help='Keep existing source pairs and discover missing jobs')
    mode.add_argument('--replay', type=Path, help='Refetch the report/fight pairs recorded in a saved manifest')
    args = parser.parse_args()
    source = args.replay or args.seed
    fixed = json.loads(source.read_bytes()) if source else None
    frames = collect(PublicClient(), fixed, discover=args.replay is None)
    args.output.write_text(json.dumps(frames, indent=2) + '\n', encoding='utf8')
