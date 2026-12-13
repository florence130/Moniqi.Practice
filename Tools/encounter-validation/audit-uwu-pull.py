"""Audit the standard three-crystal, four-LB intermission and report original-boss damage pace."""
import argparse
import csv
import gzip
import json
from collections import defaultdict
from statistics import median
from pathlib import Path


BOSSES = ((1, 8722), (2, 8730), (3, 8727), (5, 8734))
TANK_LB_STATUS = {199: 1000196, 4240: 1000863, 4241: 1000864, 17105: 1001931}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def incoming_reference(rows, profile, class_jobs):
    phases = sorted((p['ms'], p['id']) for p in profile['phases'])
    grouped = defaultdict(list)
    for hit in rows:
        source, target, action = hit.get('source'), hit.get('target'), hit.get('action')
        if (hit['type'] != 'damage' or type(source) is not int or source <= 0 or not action
                or target not in profile['party'] or hit['ms'] < phases[0][0]):
            continue
        phase = next(n for start, n in reversed(phases) if start <= hit['ms'])
        role = 'tank' if class_jobs[target][1] == 1 else 'nonTank'
        grouped[phase, source, action, role, bool(hit.get('tick'))].append(hit)
    def distribution(hits, field):
        values = [r[field] for r in hits if field in r]
        return {'records': len(values), 'min': min(values), 'median': median(values), 'max': max(values)} if values else {'records': 0}
    return [{'phase': phase, 'source': source, 'action': action, 'targetGroup': role, 'tick': tick,
             'hits': len(hits), 'amount': distribution(hits, 'amount'),
             'unmitigatedAmount': distribution(hits, 'unmitigatedAmount'), 'absorbed': distribution(hits, 'absorbed')}
            for (phase, source, action, role, tick), hits in sorted(grouped.items())]


def garuda_charges(rows, party, defeat_ms):
    opening = [r for r in rows if r['ms'] <= defeat_ms]
    def matching(kind, action, **fields):
        return [r for r in opening if r['type'] == kind and r.get('action') == action
                and all(r.get(k) == v for k, v in fields.items())]

    lethal = next((r for r in opening if r['type'] == 'damage' and r.get('target') == 8726
                   and r.get('amount', 0) > 0 and r.get('targetState', {}).get('hitPoints') == 0), None)
    burst = matching('begincast', 11078, source=8726)
    field = matching('cast', 11078, source=8726)
    require(lethal and len(burst) == len(field) == 1 and abs(lethal['ms'] - burst[0]['ms']) <= 200
            and burst[0]['ms'] < field[0]['ms'], 'Missing Gigastorm from the lethal Spiny Plume hit')
    stacks, cleanses = {}, []
    for r in opening:
        target = r.get('target')
        if r.get('action') != 1001525 or target not in party:
            continue
        if r['type'] == 'applydebuff':
            stacks[target] = 1
        elif r['type'] == 'applydebuffstack':
            require(r.get('stack') == stacks.get(target, 0) + 1, 'Missing Thermal Low stack transition')
            stacks[target] = r['stack']
        elif r['type'] == 'removedebuff' and stacks.pop(target, 0) == 2:
            time = r['ms']
            field_events = [e for e in opening if e['ms'] <= time and e.get('target') == target
                            and e.get('action') == 1000380 and e['type'] in ('applybuff', 'removebuff')]
            bubble = field[0]['ms'] < time and field_events and field_events[-1]['type'] == 'applybuff'
            tether = any(abs(e['ms'] - time) <= 100 for e in matching('damage', 11081, source=8723, target=target))
            require(bool(bubble) != tether, 'Double cleanse lacks a unique field or Mesohigh hit')
            cleanses.append({'job': target, 'cause': 'Gigastorm field' if bubble else 'Mesohigh', 'cleanseMs': time})

    charges = [r for r in opening if r.get('target') == 8722 and
               (r.get('action') == 1001528 and r['type'] in ('applybuff', 'applybuffstack') or
                r.get('action') == 1001529 and r['type'] == 'applybuff')]
    require([(r['action'], r.get('stack', 1)) for r in charges] ==
            [(1001528, 1), (1001528, 2), (1001528, 3), (1001529, 1)], 'Incorrect Garuda charge order')
    cyclones = matching('cast', 11189)
    require(len(cleanses) == len(cyclones) == len(charges) == 4, 'Missing a distinct double cleanse and Super Cyclone')
    for cleanse, cyclone, charge in zip(cleanses, cyclones, charges):
        require(cleanse['cleanseMs'] <= cyclone['ms'] <= charge['ms'] <= cleanse['cleanseMs'] + 1200,
                'Garuda charge does not follow its own double cleanse and Super Cyclone')
        cleanse.update(cycloneMs=cyclone['ms'], chargeMs=charge['ms'])
    return {'spinyLethalMs': lethal['ms'], 'gigastormMs': field[0]['ms'], 'charges': cleanses}


def audit(profile, rows, class_jobs):
    party = set(profile['party'])
    phases = {p['id']: p['ms'] for p in profile['phases']}
    require(profile['levelSync'] == 70 and profile['itemLevelSync'] == 375 and len(party) == 8,
            'Expected a synchronized eight-person party')
    def at(kind, action=None, source=None, target=None):
        return [r for r in rows if r['type'] == kind and (action is None or r.get('action') == action)
                and (source is None or r.get('source') == source) and (target is None or r.get('target') == target)]

    bosses = {}
    pickups = at('applybuff', 1001530)
    require(len(pickups) == 3 and len({r['target'] for r in pickups}) == 3, 'Expected three different crystal carriers')
    for phase, boss in BOSSES:
        hits = [r for r in at('damage', target=boss) if 'hitPoints' in r.get('targetState', {})]
        maximum = profile['bossHp'][str(boss)]
        require(hits and all(h['targetState'].get('maxHitPoints') == maximum for h in hits), f'{boss} original HP differs')
        lethal = next((r for r in hits if r['targetState']['hitPoints'] == 0 and r.get('amount', 0) > 0), None)
        require(lethal is not None, f'{boss} has no attributed lethal hit')
        end = lethal['ms']
        require(phases[phase] <= hits[0]['ms'] < end <= phases.get(phase+1, profile['durationMs']), f'{boss} phase boundary')
        bosses[boss] = {'maximumHp': maximum, 'firstHitMs': hits[0]['ms'], 'defeatMs': end,
                        'netHpPerSecondFromFirstHit': round(maximum * 1000 / (end-hits[0]['ms']), 1)}
        if phase <= 3:
            require(any(phases[phase] <= r['ms'] < end for r in at('applybuff', 1001529, target=boss)), f'{boss} defeated before Woken')
            require(end <= pickups[phase-1]['ms'] <= phases[4] and pickups[phase-1]['target'] in party,
                    f'{boss} missing crystal pickup after defeat')

    lb = [r for r in at('cast') if phases[4] <= r['ms'] < phases[5] and r.get('source') in party
          and r.get('action') == class_jobs[r['source']][0]]
    roles = [class_jobs[r['source']][1] for r in lb]
    require(roles == [3, 4, 2, 1] and lb[-1]['action'] in TANK_LB_STATUS, 'Expected caster, healer, melee and tank LB3')
    previous = -1
    for index, cast in enumerate(lb):
        time = cast['ms']
        if index < 3:
            carrier = cast['source']
            require(any(p['target'] == carrier and p['ms'] <= time for p in pickups), 'LB3 user missing earned crystal')
            require(any(r['ms'] == time for r in at('removebuff',1001530,target=carrier)), 'Crystal was not consumed on LB3')
        gauges = [r for r in at('limitbreakupdate') if previous < r['ms'] < time]
        require(gauges and gauges[-1]['bars'] == 3 and gauges[-1]['value'] == 30000, 'LB3 used before the gauge refilled')
        require(any(r['value'] == 0 and r['ms'] == time for r in at('limitbreakupdate')), 'Missing LB3 expenditure')
        previous = time
    caster, healer, melee, tank = lb
    bits = {r.get('targetInstance',1) for r in at('damage', caster['action'], target=8733) if caster['ms'] <= r['ms'] < healer['ms'] and r.get('targetState',{}).get('hitPoints')==0}
    require(len(bits) == 6, 'Caster LB3 did not defeat six distinct bits')
    require(any(caster['ms'] < r['ms'] < healer['ms'] for r in at('cast',11123,source=8732)), 'Healer LB3 did not follow Blight')
    healed = {r.get('target') for r in at('heal',healer['action']) if healer['ms'] <= r['ms'] < melee['ms']}
    require(healed == party, 'Healer LB3 did not heal all eight')
    require(any(melee['ms'] <= r['ms'] < tank['ms'] and r.get('targetState',{}).get('hitPoints')==0 for r in at('damage',melee['action'],target=8732)), 'Melee LB3 missed Lahabrea')
    ultima = next((r for r in at('cast',11147,source=8734) if tank['ms'] <= r['ms'] < phases[5]), None)
    require(ultima is not None, 'Missing intermission Ultima')
    status = TANK_LB_STATUS[tank['action']]
    protected = set()
    for r in rows:
        if tank['ms'] <= r['ms'] <= ultima['ms'] and r.get('action') == status and r.get('target') in party:
            if r['type'] in ('applybuff','refreshbuff'):
                protected.add(r['target'])
            elif r['type'] == 'removebuff':
                protected.discard(r['target'])
    require(protected == party, 'Tank LB3 did not protect all eight by Ultima resolution')
    finish = [r['action'] for r in at('cast',source=8734) if r.get('action') in (11126,11596,11597,11144) and r['ms'] >= phases[5]]
    require(finish == [11126,11596,11597,11144], 'Missing or reordered Ultima mechanics')
    require(any(r.get('kill') and r['ms'] >= bosses[8734]['defeatMs'] for r in at('encounterend')), 'Missing clear settlement')
    return {'report':profile['report'],'fight':profile['fight'],'durationMs':profile['durationMs'], 'bosses':bosses,
            'garudaAwakening': garuda_charges(rows, party, bosses[8722]['defeatMs']),
            'firstShriek': [{k:r[k] for k in ('target','ms','amount','unmitigatedAmount','absorbed') if k in r}
                            for r in at('damage', 11092, source=8722) if r['ms'] < 48000 and r.get('target') in party],
            'intermissionLb3': [{'job':r['source'],'action':r['action'],'ms':r['ms']} for r in lb],
            'playerDeaths': [{'job':r['target'],'ms':r['ms']} for r in at('death') if r.get('target') in party]}


if __name__ == '__main__':
    root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path, nargs='?', default=root/'Sources/Encounters/Uwu')
    parser.add_argument('--sheets', type=Path, default=root/'Tools/AnoMechReuse/integration/test-build/datamining')
    parser.add_argument('--incoming', type=Path, help='Write per-phase NPC damage summaries with field coverage')
    args = parser.parse_args()
    with (args.sheets/'ClassJob.csv').open(encoding='utf-8-sig', newline='') as f:
        jobs = {r['Name'].title().replace(' ',''): (int(r['LimitBreak3']),int(r['Role'])) for r in csv.DictReader(f)}
    profile = json.loads((args.directory/'party-70-v1.json').read_bytes())
    with gzip.open(args.directory/'pull-70-v1.json.gz') as f:
        events = json.load(f)
    result = audit(profile, events, jobs)
    if args.incoming:
        args.incoming.write_text(json.dumps({'report': profile['report'], 'fight': profile['fight'],
            'groups': incoming_reference(events, profile, jobs)}, indent=2) + '\n', encoding='utf8')
    print(json.dumps(result, indent=2))
