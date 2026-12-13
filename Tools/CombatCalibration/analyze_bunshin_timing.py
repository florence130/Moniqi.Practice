"""Separate Bunshin log calculation and application clocks; never fit multipliers."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path

from analyze_cn_dsr import DEFAULT_INPUT, hit_class, key, load_report, read, sha
from analyze_composite_hits import bunshin_pairs, distribution


def calculation_matches(hit, candidates, maximum_delay=10000):
    return [(ref, event) for ref, event in candidates
            if key(event) == key(hit)
            and 0 <= hit['timestamp'] - event['timestamp'] <= maximum_delay
            and event.get('amount') == hit.get('amount')
            and hit_class(event) == hit_class(hit)
            and event.get('overkill', 0) == hit.get('overkill', 0)]


def audit(actors, names, events):
    refs = dict(events)
    if len(refs) != len(events):
        raise ValueError('Duplicate raw event pointer')
    calculated = defaultdict(list)
    for ref, event in events:
        if event['type'] == 'calculateddamage' and event.get('packetID') is not None:
            calculated[key(event)].append((ref, event))
    rows = bunshin_pairs(actors, names, events)
    parent_counts = Counter(row['parentCastRef'] for row in rows if row['parentCastRef'])
    transitions = [(ref, e) for ref, e in events if 'buff' in e['type'] or e['type'] == 'death']
    for row in rows:
        row['timingStatus'] = 'unresolved'
        row['timingErrors'] = []
        if not row['matchedSingleHits']:
            row['timingErrors'].append('A unique owner cast and single owner/pet applications are required')
            continue
        if parent_counts[row['parentCastRef']] != 1:
            row['timingErrors'].append('The owner cast is reused by multiple pet groups')
        owner_cast, pet_cast = refs[row['parentCastRef']], refs[row['petCastRef']]
        owner_hit, pet_hit = refs[row['parentHits'][0]['ref']], refs[row['petHits'][0]['ref']]
        owner_calc = calculation_matches(owner_hit, calculated[key(owner_hit)])
        pet_calc = calculation_matches(pet_hit, calculated[key(pet_hit)])
        row['calculationMatchCounts'] = {'owner': len(owner_calc), 'pet': len(pet_calc)}
        if len(owner_calc) != 1 or len(pet_calc) != 1:
            row['timingErrors'].append('A unique amount/outcome/packet/life calculation is required for each application')
            continue
        # Missing life IDs remain missing; a death across the candidate interval is ambiguous.
        deaths = [(ref, e) for ref, e in transitions if e['type'] == 'death'
                  and e.get('targetID') in (row['owner'], row['source'], row['target'])
                  and owner_cast['timestamp'] <= e['timestamp'] <= max(owner_hit['timestamp'], pet_hit['timestamp'])]
        if deaths:
            row['timingErrors'].append('A source/owner/target death crosses the candidate interval')
            row['deathRefs'] = [ref for ref, _ in deaths]
        row['ownerCalculationRef'], owner_calculation = owner_calc[0]
        row['petCalculationRef'], pet_calculation = pet_calc[0]
        times = {'ownerCast': owner_cast['timestamp'], 'ownerCalculation': owner_calculation['timestamp'],
                 'ownerDamage': owner_hit['timestamp'], 'petCast': pet_cast['timestamp'],
                 'petCalculation': pet_calculation['timestamp'], 'petDamage': pet_hit['timestamp']}
        row['timestampsMs'] = times
        row['intervalsMs'] = {
            'ownerCastToCalculation': times['ownerCalculation'] - times['ownerCast'],
            'ownerCalculationToDamage': times['ownerDamage'] - times['ownerCalculation'],
            'ownerCastToPetCalculation': times['petCalculation'] - times['ownerCast'],
            'ownerCalculationToPetCalculation': times['petCalculation'] - times['ownerCalculation'],
            'petCastToCalculation': times['petCalculation'] - times['petCast'],
            'petCalculationToDamage': times['petDamage'] - times['petCalculation'],
            'ownerDamageToPetCalculation': times['petCalculation'] - times['ownerDamage'],
            'ownerDamageToPetDamage': times['petDamage'] - times['ownerDamage'],
        }
        if times['ownerCalculation'] < times['ownerCast'] or times['petCalculation'] < times['petCast']:
            row['timingErrors'].append('Calculation precedes its cast')
        row['boundaryTransitions'] = []
        for ref, event in transitions:
            if event.get('targetID') not in (row['owner'], row['source'], row['target']):
                continue
            ts = event['timestamp']
            windows = []
            if times['ownerCalculation'] <= ts <= times['petCalculation']:
                windows.append('between-calculations-inclusive')
            if times['petCalculation'] <= ts <= times['petDamage']:
                windows.append('pet-calculation-to-application-inclusive')
            if windows:
                row['boundaryTransitions'].append({'ref': ref, 'type': event['type'], 'timestamp': ts,
                    'abilityGameID': event.get('abilityGameID'), 'name': names.get(event.get('abilityGameID')),
                    'source': event.get('sourceID'), 'target': event.get('targetID'),
                    'sourceInstance': event.get('sourceInstance'), 'targetInstance': event.get('targetInstance'),
                    'stack': event.get('stack'), 'windows': windows})
        if not row['timingErrors']:
            row['timingStatus'] = 'observed-log-clocks'
    return rows


def summarize(rows):
    accepted = [r for r in rows if r['timingStatus'] == 'observed-log-clocks']
    actions = defaultdict(list)
    for row in accepted:
        actions[row['action']].append(row)
    def group(entries):
        return {'count': len(entries), 'intervalsMs': {
            name: distribution(row['intervalsMs'][name] for row in entries)
            for name in entries[0]['intervalsMs']} if entries else {},
            'petCalculationBeforeOwnerDamage': sum(r['intervalsMs']['ownerDamageToPetCalculation'] < 0 for r in entries)}
    return {'groups': len(rows), 'accepted': len(accepted), 'unresolved': len(rows)-len(accepted),
        'overall': group(accepted),
        'byPetAction': {str(a): dict(group(rs), name=rs[0]['name'], parentAction=rs[0]['parentAction']) for a, rs in sorted(actions.items())},
        'errors': dict(Counter(e for r in rows for e in r['timingErrors'])),
        'observedBoundaryTransitions': dict(Counter(t['name'] or str(t['abilityGameID']) for r in accepted for t in r['boundaryTransitions']))}


def run(input_path, output_path):
    if output_path.exists():
        raise ValueError('Use a new evidence directory; previous audits are immutable')
    output_path.mkdir(parents=True)
    rows, inputs, reports = [], [], []
    for folder in sorted(input_path.iterdir()):
        manifest_path = folder/'manifest.json'
        if not manifest_path.is_file() or read(manifest_path)['selection']['partition_id'] != 39:
            continue
        report, manifest, indexed = load_report(folder)
        actors = {a['id']: a for a in report['masterData']['actors']}
        names = {a['gameID']: a['name'] for a in report['masterData']['abilities']}
        result = audit(actors, names, [event for _, event in indexed])
        rows.extend(dict(row, report=report['code'], fight=report['fights'][0]['id']) for row in result)
        reports.append({'report': report['code'], 'fight': report['fights'][0]['id'], 'groups': len(result)})
        inputs.extend({'path': str(p.relative_to(input_path)), 'sha256': sha(p)}
                      for p in [manifest_path, folder/'metadata.json', *[folder/p['file'] for p in manifest['pages']]])
    ledger = output_path/'bunshin-clocks.jsonl'
    ledger.write_text(''.join(json.dumps(row,ensure_ascii=False)+'\n' for row in rows),encoding='utf-8')
    result = summarize(rows)
    result.update(reports=reports, inputs=inputs, ledger={'path': ledger.name, 'sha256': sha(ledger)},
        scripts=[{'path': str(p), 'sha256': sha(p)} for p in (Path(__file__), Path(__file__).with_name('analyze_composite_hits.py'), Path(__file__).with_name('analyze_cn_dsr.py'))],
        scope='CN7.5 DSR retained public logs: separate owner/pet cast, calculateddamage and damage timestamps. No formula coefficients fitted.',
        limitations=['Parent association is inferred, not a server parent ID; ambiguous, reused and death-crossing matches are excluded.',
            'Parser calculateddamage timestamps locate observed calculation packets; they do not independently prove exact server buff snapshot time.',
            'A status transition is context evidence only, not proof that its effect applied to the pet. Same-timestamp event ordering is unresolved.',
            'The ranked Friendlies collection is a convenience sample; missing pet actions must not receive guessed delays.',
            'Native animation, owner stat inheritance, buff eligibility and the 5-Ninki grant remain separate validation.'])
    (output_path/'summary.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps({k: result[k] for k in ('groups','accepted','unresolved','errors')}))


if __name__ == '__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--input',type=Path,default=DEFAULT_INPUT)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()
    run(args.input,args.output)
