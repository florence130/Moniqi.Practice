"""Audit separate Barrage/Bunshin events without fitting known damage multipliers."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import statistics

from analyze_cn_dsr import DEFAULT_INPUT, hit_class, key, load_report, read, sha


def indexed_events(events):
    casts, damage = defaultdict(list), defaultdict(list)
    for ref, event in events:
        if event.get('packetID') is None:
            continue
        if event['type'] == 'cast':
            casts[key(event)].append((ref, event))
        elif event['type'] == 'damage':
            damage[key(event)].append((ref, event))
    return casts, damage


def hit_evidence(ref, event):
    return {'ref': ref, 'timestamp': event['timestamp'], 'amount': event.get('amount'),
            'hitClass': hit_class(event), 'sourceInstance': event.get('sourceInstance'),
            'targetInstance': event.get('targetInstance'), 'overkill': event.get('overkill'),
            'targetHp': event.get('targetResources', {}).get('hitPoints')}


def barrage_groups(actors, events):
    casts, damage = indexed_events(events)
    unknown_target_casts, calculations = defaultdict(list), defaultdict(list)
    for ref, event in events:
        if event.get('packetID') is None:
            continue
        if event['type'] == 'cast' and event.get('targetID') in (None, -1):
            unknown_target_casts[key(event)[:4]].append((ref, event))
        elif event['type'] == 'calculateddamage':
            calculations[key(event)].append((ref, event))
    rows = []
    for identity, hits in damage.items():
        source, instance, packet, action, target, target_instance = identity
        if action != 7409 or actors.get(source, {}).get('subType') != 'Bard':
            continue
        hits = sorted(hits, key=lambda item: item[1]['timestamp'])
        matches = casts.get(identity, []) + (unknown_target_casts.get(identity[:4], []) if target not in (None, -1) else [])
        cast = matches[0] if len(matches) == 1 else None
        calculated = calculations.get(identity, [])
        rows.append({
            'source': source, 'sourceInstance': instance, 'packet': packet,
            'target': target, 'targetInstance': target_instance, 'action': action,
            'hitCount': len(hits), 'castMatchCount': len(matches),
            'castRef': cast[0] if cast else None,
            'castTargetReported': cast[1].get('targetID') if cast else None,
            'castMatchPolicy': 'Exact source/life/packet/action; exact target/life or an explicitly absent cast target. Known different targets/lives never match.',
            'castToFirstDamageMs': hits[0][1]['timestamp'] - cast[1]['timestamp'] if cast else None,
            'offsetsFromFirstDamageMs': [event['timestamp'] - hits[0][1]['timestamp'] for _, event in hits],
            'mixedOutcomes': len({hit_class(event) for _, event in hits}) > 1,
            'hits': [hit_evidence(ref, event) for ref, event in hits],
            'calculatedHits': [hit_evidence(ref, event) for ref, event in calculated],
            'calculatedAtOneTime': bool(calculated) and len({event['timestamp'] for _, event in calculated}) == 1,
            'calculatedOutcomesMatch': Counter((event.get('amount'), hit_class(event)) for _, event in calculated)
                == Counter((event.get('amount'), hit_class(event)) for _, event in hits),
        })
    return rows


def bunshin_pairs(actors, names, events, window_ms=1000):
    casts, damage = indexed_events(events)
    parents = defaultdict(list)
    for ref, event in events:
        if event['type'] == 'cast' and actors.get(event.get('sourceID'), {}).get('subType') == 'Ninja':
            name = names.get(event.get('abilityGameID'))
            if name:
                parents[(event['sourceID'], name, event.get('targetID'), event.get('targetInstance'))].append((ref, event))
    rows = []
    for identity, hits in damage.items():
        source, instance, packet, action, target, target_instance = identity
        owner = actors.get(source, {}).get('petOwner')
        if not owner or actors.get(owner, {}).get('subType') != 'Ninja':
            continue
        name = names.get(action)
        # Kamaitachi is a separate pet command, not one of Bunshin's five weapon echoes.
        if name == 'Phantom Kamaitachi':
            continue
        pet_casts = casts.get(identity, [])
        pet_cast = pet_casts[0] if len(pet_casts) == 1 else None
        candidates = [] if pet_cast is None else [item for item in parents.get((owner, name, target, target_instance), [])
            if 0 <= pet_cast[1]['timestamp'] - item[1]['timestamp'] <= window_ms]
        parent = candidates[0] if len(candidates) == 1 else None
        parent_hits = damage.get(key(parent[1]), []) if parent else []
        matched = parent is not None and len(parent_hits) == len(hits) == 1
        rows.append({
            'source': source, 'sourceInstance': instance, 'owner': owner, 'packet': packet,
            'target': target, 'targetInstance': target_instance, 'action': action, 'name': name,
            'petCastMatchCount': len(pet_casts), 'parentCandidateCount': len(candidates),
            'petCastRef': pet_cast[0] if pet_cast else None,
            'parentCastRef': parent[0] if parent else None,
            'parentAction': parent[1]['abilityGameID'] if parent else None,
            'parentPacket': parent[1]['packetID'] if parent else None,
            'matchingPolicy': 'Inferred from petOwner, same action name, same target/life and a unique preceding owner cast within1000ms; not a server parent identifier.',
            'matchedSingleHits': matched,
            'castGapMs': pet_cast[1]['timestamp'] - parent[1]['timestamp'] if parent else None,
            'damageGapMs': hits[0][1]['timestamp'] - parent_hits[0][1]['timestamp'] if matched else None,
            'differentPackets': packet != parent[1]['packetID'] if parent else None,
            'differentOutcome': hit_class(hits[0][1]) != hit_class(parent_hits[0][1]) if matched else None,
            'petHits': [hit_evidence(ref, event) for ref, event in hits],
            'parentHits': [hit_evidence(ref, event) for ref, event in parent_hits],
        })
    return rows


def distribution(values):
    values = sorted(value for value in values if value is not None)
    if not values:
        return {'count': 0}
    return {'count': len(values), 'min': values[0], 'median': statistics.median(values),
            'max': values[-1], 'counts': dict(sorted(Counter(values).items()))}


def run(input_path, output_path):
    output_path.mkdir(parents=True, exist_ok=True)
    barrage, bunshin, reports, inputs = [], [], [], []
    for folder in sorted(input_path.iterdir()):
        manifest_path = folder / 'manifest.json'
        if not manifest_path.is_file():
            continue
        manifest = read(manifest_path)
        if manifest['selection']['partition_id'] != 39:
            continue
        report, manifest, indexed = load_report(folder)
        actors = {actor['id']: actor for actor in report['masterData']['actors']}
        names = {ability['gameID']: ability['name'] for ability in report['masterData']['abilities']}
        events = [item for _, item in indexed]
        brd = barrage_groups(actors, events)
        nin = bunshin_pairs(actors, names, events)
        for rows, result in ((brd, barrage), (nin, bunshin)):
            result.extend(dict(row, report=report['code'], fight=report['fights'][0]['id']) for row in rows)
        reports.append({'report': report['code'], 'fight': report['fights'][0]['id'], 'eventCount': len(events),
                        'barrageGroups': len(brd), 'bunshinGroups': len(nin), 'url': manifest['source_url']})
        for path in [manifest_path, folder / 'metadata.json', *[folder / page['file'] for page in manifest['pages']]]:
            inputs.append({'path': path.relative_to(input_path).as_posix(), 'sha256': sha(path)})
    triples = [row for row in barrage if row['hitCount'] == 3 and row['castMatchCount'] == 1]
    paired = [row for row in bunshin if row['matchedSingleHits']]
    result = {
        'scope': 'CN7.5 public DSR events; separate-hit identity and observed log timestamps only. No fitted buff/crit/DH multipliers or runtime changes.',
        'reports': reports, 'reportCount': len(reports),
        'barrage': {'allRefulgentPacketGroups': len(barrage), 'hitCountDistribution': dict(Counter(row['hitCount'] for row in barrage)),
                    'tripleGroupsWithOneCast': len(triples), 'mixedOutcomeTripleGroups': sum(row['mixedOutcomes'] for row in triples),
                    'tripleCalculatedOutcomesMatch': sum(row['calculatedOutcomesMatch'] for row in triples),
                    'tripleCalculatedAtOneTime': sum(row['calculatedAtOneTime'] for row in triples),
                    'incompleteTripleApplications': [row for row in barrage if len(row['calculatedHits']) == 3 and row['hitCount'] != 3],
                    'firstDamageDelayMs': distribution(row['castToFirstDamageMs'] for row in triples),
                    'secondHitOffsetMs': distribution(row['offsetsFromFirstDamageMs'][1] for row in triples),
                    'thirdHitOffsetMs': distribution(row['offsetsFromFirstDamageMs'][2] for row in triples)},
        'bunshin': {'groups': len(bunshin), 'uniqueSingleHitPairs': len(paired), 'unresolvedGroups': len(bunshin) - len(paired),
                    'distinctPacketPairs': sum(row['differentPackets'] for row in paired),
                    'differentOutcomePairs': sum(row['differentOutcome'] for row in paired),
                    'castGapMs': distribution(row['castGapMs'] for row in paired),
                    'damageGapMs': distribution(row['damageGapMs'] for row in paired),
                    'actionCounts': dict(Counter(str(row['action']) for row in bunshin))},
        'limitations': [
            'Timestamp spacing is an FF Logs/parser observation, not independently verified wire timing or native animation scheduling.',
            'Bunshin parent association is an explicit inference. Ambiguous, missing-cast and multi-target groups remain in the ledger as unresolved.',
            'Different hit outcomes disprove sharing one outcome for the group; these counts do not by themselves prove statistical independence.',
            'No raw amount is divided by the parser multiplier or used to infer pet attributes; CN tooltips and pinned formula sources remain required.',
            'The existing collection is a ranked convenience sample with Friendlies hostility, not full-duty/all-hostility coverage.',
        ],
        'inputs': inputs,
        'scripts': [{'path': path.name, 'sha256': sha(path)} for path in (Path(__file__), Path(__file__).with_name('analyze_cn_dsr.py'))],
    }
    for name, rows in (('barrage.jsonl', barrage), ('bunshin.jsonl', bunshin)):
        path = output_path / name
        path.write_text(''.join(json.dumps(row, ensure_ascii=False) + '\n' for row in rows), encoding='utf-8')
        result.setdefault('ledgers', []).append({'path': name, 'sha256': sha(path), 'rows': len(rows)})
    (output_path / 'summary.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({'reports': len(reports), 'barrageTriples': len(triples), 'bunshinPairs': len(paired), 'unresolvedBunshin': len(bunshin) - len(paired)}))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--input', type=Path, default=DEFAULT_INPUT)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    run(args.input, args.output)
