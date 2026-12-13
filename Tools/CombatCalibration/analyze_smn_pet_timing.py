"""Read retained CN clears to audit SMN pet clocks; never fit damage multipliers."""
from collections import Counter, defaultdict
import argparse
import json
from pathlib import Path

from analyze_cn_dsr import DEFAULT_INPUT, hit_class, key, load_report, read, sha
from analyze_composite_hits import distribution, hit_evidence


# Parent action IDs come from the retained, pinned SMN action catalog.
PARENTS = {7428: (7427, 15000), 7449: (7429, 6000), 16519: (25831, 15000),
           16518: (16516, 6000), 25852: (25838, 6000), 25853: (25839, 6000), 25854: (25840, 6000)}
AUTOS = {7428, 16519}


def audit_events(actors, events):
    casts, calculations, damage = defaultdict(list), defaultdict(list), defaultdict(list)
    owner_casts, deaths = defaultdict(list), defaultdict(list)
    for ref, event in events:
        if event['type'] == 'death':
            deaths[event.get('targetID')].append(event['timestamp'])
        if event['type'] == 'cast' and actors.get(event.get('sourceID'), {}).get('subType') == 'Summoner':
            owner_casts[(event['sourceID'], event.get('abilityGameID'))].append((ref, event))
        destination = {'cast': casts, 'calculateddamage': calculations, 'damage': damage}.get(event['type'])
        if destination is not None:
            destination[key(event)].append((ref, event))
    rows = []
    for identity, computed in calculations.items():
        source, instance, packet, action, target, target_life = identity
        owner = actors.get(source, {}).get('petOwner')
        if actors.get(owner, {}).get('subType') != 'Summoner' or action not in PARENTS:
            continue
        for ref, event in computed:
            hits = [entry for entry in damage.get(identity, []) if packet is not None and
                    0 <= entry[1]['timestamp'] - event['timestamp'] <= 10000 and
                    entry[1].get('amount') == event.get('amount') and hit_class(entry[1]) == hit_class(event)]
            pet_casts = [entry for entry in casts.get(identity, []) if packet is not None and
                         0 <= event['timestamp'] - entry[1]['timestamp'] <= 10000]
            parent_action, window = PARENTS[action]
            parents = [entry for entry in owner_casts.get((owner, parent_action), []) if
                       0 <= event['timestamp'] - entry[1]['timestamp'] <= window and
                       (action in AUTOS or entry[1].get('targetID') in (None, -1, target) and
                        (entry[1].get('targetID') in (None, -1) or entry[1].get('targetInstance') == target_life)) and
                       not any(entry[1]['timestamp'] <= time <= event['timestamp'] for time in deaths.get(owner, []))]
            parent = parents[0] if len(parents) == 1 else None
            hit = hits[0] if len(hits) == 1 and len(computed) == 1 else None
            rows.append(dict(source=source, sourceInstance=instance, owner=owner, action=action, packet=packet,
                             target=target, targetInstance=target_life, calculation=hit_evidence(ref, event),
                             calculationMultiplicity=len(computed), applicationMatches=len(hits),
                             application=hit_evidence(*hit) if hit else None,
                             calculationToApplicationMs=hit[1]['timestamp'] - event['timestamp'] if hit else None,
                             petCastMatches=len(pet_casts), petCastRef=pet_casts[0][0] if len(pet_casts)==1 else None,
                             petCastToCalculationMs=event['timestamp']-pet_casts[0][1]['timestamp'] if len(pet_casts)==1 else None,
                             parentAction=parent_action, parentCandidates=len(parents), parentCastRef=parent[0] if parent else None,
                             parentSourceInstance=parent[1].get('sourceInstance') if parent else None,
                             parentToCalculationMs=event['timestamp']-parent[1]['timestamp'] if parent else None,
                             parentToApplicationMs=hit[1]['timestamp']-parent[1]['timestamp'] if parent and hit else None))
    return rows


def auto_sequences(rows):
    groups = defaultdict(list)
    for row in rows:
        if row['action'] in AUTOS and row['parentCastRef'] is not None:
            groups[(row['owner'], row['source'], row['sourceInstance'], row['action'], row['parentCastRef'])].append(row)
    result = []
    for identity, members in groups.items():
        # Distinct targets under one packet are one action, not extra auto attacks.
        by_packet = defaultdict(list)
        for member in members:
            by_packet[member['packet']].append(member)
        packets = sorted(by_packet.values(), key=lambda group: group[0]['calculation']['timestamp'])
        valid = all(group[0]['packet'] is not None and all(m['calculationMultiplicity']==1 for m in group) and
                    len({m['calculation']['timestamp'] for m in group})==1 for group in packets)
        starts = [group[0]['parentToCalculationMs'] for group in packets]
        result.append(dict(identity=list(identity), validPacketClocks=valid, calculatedActions=len(packets),
                           parentToCalculationsMs=starts,
                           calculationIntervalsMs=[b-a for a,b in zip(starts,starts[1:])] if valid else [],
                           refs=[[m['calculation']['ref'] for m in group] for group in packets]))
    return result


def run(input_path, output):
    output.mkdir(parents=True, exist_ok=False)
    rows, sequences, reports, inputs = [], [], [], []
    for folder in sorted(input_path.iterdir()):
        if not (folder/'manifest.json').is_file() or read(folder/'manifest.json')['selection']['partition_id'] != 39:
            continue
        report, manifest, indexed = load_report(folder)
        actors = {actor['id']: actor for actor in report['masterData']['actors']}
        found = audit_events(actors, [item for _, item in indexed])
        rows.extend(dict(row, report=report['code'], fight=report['fights'][0]['id']) for row in found)
        sequences.extend(dict(row, report=report['code']) for row in auto_sequences(found))
        reports.append(dict(report=report['code'], url=manifest['source_url'], petCalculations=len(found),
                            activeOwners=sorted({row['owner'] for row in found})))
        for path in [folder/'manifest.json',folder/'metadata.json',*[folder/p['file'] for p in manifest['pages']]]:
            inputs.append(dict(path=str(path.relative_to(input_path)),sha256=sha(path)))
    actions = {}
    for action in PARENTS:
        members=[row for row in rows if row['action']==action]
        actions[action]=dict(calculations=len(members),applicationsMatched=sum(m['application'] is not None for m in members),
                             inferredParents=sum(m['parentCastRef'] is not None for m in members),
                             calculationToApplicationMs=distribution(m['calculationToApplicationMs'] for m in members),
                             parentToCalculationMs=distribution(m['parentToCalculationMs'] for m in members),
                             parentToApplicationMs=distribution(m['parentToApplicationMs'] for m in members))
    ledger=output/'smn-pet-events.jsonl';ledger.write_text(''.join(json.dumps(row)+'\n' for row in rows),encoding='utf-8')
    sequence_file=output/'smn-auto-sequences.json';sequence_file.write_text(json.dumps(sequences,indent=2),encoding='utf-8')
    summary=dict(scope='Observed CN7.5 DSR pet calculation/application clocks; no numerical fitting, runtime changes or native timing acceptance.',
                 reports=reports,inputs=inputs,actions=actions,activeReports=sum(bool(r['activeOwners']) for r in reports),
                 autoCountDistribution=dict(Counter(s['calculatedActions'] for s in sequences if s['validPacketClocks'])),
                 autoCalculationIntervalsMs=distribution(t for s in sequences if s['validPacketClocks'] for t in s['calculationIntervalsMs']),
                 ledgers=[dict(path=p.name,sha256=sha(p)) for p in (ledger,sequence_file)],
                 scripts=[dict(path=p.name,sha256=sha(p)) for p in (Path(__file__),Path(__file__).with_name('analyze_cn_dsr.py'),Path(__file__).with_name('analyze_composite_hits.py'))],
                 limitations=['Pet owner comes from report metadata; active owners are counted only when events occur in the retained fight.',
                              'Parent command association is inference, not a native parent ID. Autos may retarget; commanded hits require the original target/life or an explicitly absent cast target.',
                              'Owner death invalidates inferred parent windows. Missing/ambiguous parents, packets and mismatching amounts remain unresolved.',
                              'Cadence gaps and partial sequences can include untargetability, target death or recording boundaries; they are not evidence of a missing attack.',
                              'No scalar or buff multiplier is fitted; public formula references disagree and require further adjudication.'])
    (output/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
    print(json.dumps(dict(reports=len(reports),activeReports=summary['activeReports'],calculations=len(rows),
                         matched=sum(r['application'] is not None for r in rows),autoCounts=summary['autoCountDistribution'],
                         intervalMedian=summary['autoCalculationIntervalsMs'].get('median'))))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--input',type=Path,default=DEFAULT_INPUT)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();run(args.input,args.output)
