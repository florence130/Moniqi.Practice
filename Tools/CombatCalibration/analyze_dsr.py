"""Offline, provenance-preserving DRG damage audit. Never modifies runtime tuning."""
from __future__ import annotations

import argparse
import bisect
import collections
import csv
import hashlib
import json
import math
import statistics
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
POTENCIES = {75: 230, 16479: 280, 36952: 400, 3555: 280, 7400: 720,
             16478: 400, 7399: 380, 16480: 720, 96: 500, 25773: 420}
# Candidate level90 rules, independently checked against the local DRG kit.
BUFFS = {1002720: 1.10, 1001864: 1.10, 1003177: 1.15,
         1001185: 1.05, 1001822: 1.05, 1001878: 1.06, 1002217: 1.01}
BLOCKED = {1000049, 1000043, 1000044, 1002964}
PHASE_NAMES = {2: 'P2', 3: 'P3', 6: 'P5', 8: 'P7'}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def read_json(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def single_capture(lines):
    """Remove only a proven repeated whole capture, retaining first-copy line numbers."""
    half = len(lines) // 2
    repeated = len(lines) % 2 == 0 and lines[:half] == lines[half:]
    return (lines[:half] if repeated else lines), repeated


def packet_key(e):
    return e.get('sourceID'), e.get('packetID'), e.get('abilityGameID')


def target_key(e):
    return e.get('targetID'), e.get('targetInstance')


def hit_key(e):
    return packet_key(e) + target_key(e)


def application_matches(calculation, applications):
    if calculation.get('packetID') is None:
        return []
    return [(line, hit) for line, hit in applications
            if hit_key(calculation) == hit_key(hit)
            and 0 <= hit['timestamp'] - calculation['timestamp'] <= 10000
            and hit.get('amount') == calculation.get('amount')]


def drg90_baseline(potency, strength, determination, weapon_damage=120):
    ap = 195 * (strength - 390) // 390 + 100
    det = 1000 + 140 * (determination - 390) // 1900
    wd = 390 * 115 // 1000 + weapon_damage
    return ((potency * ap // 100) * det // 1000) * wd // 100


def interval(values):
    # Diagnostic overlap only: continuous +-5% variation, no integer-floor corrections.
    return [max(values) / 1.05, min(values) / .95] if values else None


def audit(directory, output):
    report = read_json(directory / 'fight.json')['data']['reportData']['report']
    fight = report['fights'][0]
    master = read_json(directory / 'masterdata.json')['data']['reportData']['report']['masterData']
    actors = {a['id']: a for a in master['actors']}
    names = {a['gameID']: a['name'] for a in master['abilities']}
    raw = (directory / 'events.jsonl').read_text(encoding='utf-8-sig').splitlines()
    capture, repeated = single_capture(raw)
    numbered = [(i + 1, json.loads(line)) for i, line in enumerate(capture)]
    # Preserve original ordering for same-timestamp snapshot/application events.
    ordered = sorted(numbered, key=lambda item: (item[1]['timestamp'], item[0]))
    transitions = sorted(fight['phaseTransitions'], key=lambda p: (p['startTime'], p['id']))
    damage = collections.defaultdict(list)
    group_sizes = collections.Counter()
    for line, e in numbered:
        if e['type'] == 'damage':
            damage[hit_key(e)].append((line, e))
        if e['type'] == 'calculateddamage':
            group_sizes[packet_key(e)] += 1
    drgs = [i for i in fight['friendlyPlayers'] if actors.get(i, {}).get('subType') == 'Dragoon']
    result = {
        'directory': str(directory.relative_to(ROOT)),
        'report_url': 'https://www.fflogs.com/reports/' + directory.name.rsplit('-', 1)[0] + '#fight=' + str(fight['id']),
        'fight_id': fight['id'], 'fight_name': fight['name'], 'kill': fight['kill'],
        'fight_utc': datetime.fromtimestamp((report['startTime'] + fight['startTime']) / 1000, timezone.utc).isoformat(),
        'patch_region': 'unverified: absent from retained metadata; date is not patch proof',
        'full_pagination_verified': False,
        'input_sha256': {f: sha(directory / f) for f in ('fight.json', 'masterdata.json', 'events.jsonl')},
        'raw_lines': len(raw), 'analysis_lines': len(capture), 'identical_second_half_removed': repeated,
        'event_counts': dict(collections.Counter(e['type'] for _, e in numbered)),
        'players': [], 'dragoon_results': [],
    }
    for actor in fight['friendlyPlayers']:
        job = actors.get(actor, {}).get('subType')
        if job == 'LimitBreak':
            continue
        ci = next((e for _, e in numbered if e['type'] == 'combatantinfo' and e.get('sourceID') == actor), {})
        cds = [e for _, e in numbered if e['type'] == 'calculateddamage' and e.get('sourceID') == actor]
        result['players'].append({'actor_id': actor, 'job': job, 'level': ci.get('level'),
                                  'calculated_hits': len(cds), 'unique_actions': len({e['abilityGameID'] for e in cds}),
                                  'gear_count': len(ci.get('gear', [])),
                                  'actual_primary_stat_present': any(k in ci for k in ('strength', 'dexterity', 'intelligence', 'mind'))})
    for actor in drgs:
        states = collections.defaultdict(dict)
        changes = collections.defaultdict(list)
        for _, e in ordered:
            if e['type'] in ('applybuff', 'removebuff', 'refreshbuff', 'applydebuff', 'removedebuff', 'refreshdebuff'):
                if e.get('abilityGameID') in set(BUFFS) | BLOCKED:
                    changes[e.get('targetID')].append(e['timestamp'])
        candidates = []
        all_calculated = 0
        ci = next((e for _, e in numbered if e['type'] == 'combatantinfo' and e.get('sourceID') == actor), {})
        for line, e in ordered:
            typ, src, tgt, aid, ts = e['type'], e.get('sourceID'), e.get('targetID'), e.get('abilityGameID'), e['timestamp']
            if typ == 'combatantinfo':
                states[src] = {a['ability']: dict(a) for a in e.get('auras', [])}
            if typ in ('applybuff', 'refreshbuff', 'applydebuff', 'refreshdebuff'):
                states[tgt][aid] = e
            if typ in ('removebuff', 'removedebuff'):
                states[tgt].pop(aid, None)
            if typ != 'calculateddamage' or src != actor:
                continue
            all_calculated += 1
            if aid not in POTENCIES:
                continue
            phase = next((p['id'] for p in reversed(transitions) if p['startTime'] <= ts), 0)
            matches = application_matches(e, damage[hit_key(e)])
            exact_mult = math.prod(value for status, value in BUFFS.items() if status in states[actor])
            reasons = []
            if phase not in PHASE_NAMES:
                reasons.append('phase_outside_P2_P3_P5_P7')
            if e.get('hitType') != 1 or e.get('directHit', False):
                reasons.append('critical_or_direct_hit')
            if e.get('unpaired') or len(matches) != 1:
                reasons.append('not_one_confirmed_matching_application')
            if group_sizes[packet_key(e)] != 1:
                reasons.append('multiple_targets_in_packet')
            if BLOCKED.intersection(states[actor]):
                reasons.append('potion_weakness_or_unresolved_radiant_finale')
            if e.get('amount', 0) <= 0:
                reasons.append('nonpositive_amount')
            if abs(e.get('multiplier', -100) - exact_mult) > .011:
                reasons.append('event_multiplier_disagrees_with_aura_product')
            times = changes[actor]
            idx = bisect.bisect_left(times, ts)
            if any(abs(t - ts) <= 100 for t in times[max(0, idx - 1):idx + 1]):
                reasons.append('within_100ms_of_relevant_buff_transition')
            candidates.append({
                'source_line': line, 'application_line': matches[0][0] if len(matches) == 1 else '',
                'timestamp': ts, 'phase': PHASE_NAMES.get(phase, 'excluded'), 'actor_id': actor,
                'action_id': aid, 'action': names.get(aid, str(aid)), 'candidate_potency': POTENCIES[aid],
                'target_id': tgt, 'target_instance': e.get('targetInstance', ''), 'amount': e['amount'],
                'hit_type': e.get('hitType'), 'direct_hit': e.get('directHit', False),
                'event_multiplier': e.get('multiplier'), 'reconstructed_multiplier': exact_mult,
                'damage_buffs': ';'.join(str(a) for a in sorted(BUFFS) if a in states[actor]),
                'source_auras': ';'.join(str(a) for a in sorted(states[actor])),
                'target_auras': ';'.join(str(a) for a in sorted(states[tgt])),
                'normalized_damage': e['amount'] / exact_mult,
                'coefficient': e['amount'] / exact_mult / POTENCIES[aid],
                'excluded': ';'.join(reasons),
            })
        accepted = [r for r in candidates if not r['excluded']]
        training = [r for i, r in enumerate(accepted) if i % 3 != 2]
        heldout = [r for i, r in enumerate(accepted) if i % 3 == 2]
        k = statistics.mean(r['coefficient'] for r in training) if training else None
        groups = []
        for aid in POTENCIES:
            rows = [r for r in accepted if r['action_id'] == aid]
            if not rows:
                continue
            vals = [r['normalized_damage'] for r in rows]
            groups.append({'action_id': aid, 'action': names.get(aid), 'candidate_potency': POTENCIES[aid],
                           'n': len(rows), 'baseline_mean': statistics.mean(vals),
                           'normalized_min': min(vals), 'normalized_max': max(vals),
                           'random_roll_baseline_overlap': interval(vals),
                           'coefficient_mean': statistics.mean(r['coefficient'] for r in rows)})
        failures = []
        for row in heldout:
            expected = k * row['candidate_potency'] * row['reconstructed_multiplier']
            row['heldout_prediction'] = expected
            row['heldout_relative_error'] = row['amount'] / expected - 1
            if abs(row['heldout_relative_error']) > .05:
                failures.append({'line': row['source_line'], 'action': row['action_id'], 'relative_error': row['heldout_relative_error']})
        drg = {'actor_id': actor, 'combatantinfo': ci, 'all_calculated_hits': all_calculated,
               'selected_action_candidates': len(candidates), 'accepted_normal_single_hits': len(accepted),
               'exclusion_counts': dict(collections.Counter(reason for r in candidates for reason in r['excluded'].split(';') if reason)),
               'candidate_potencies': POTENCIES, 'training_n': len(training), 'heldout_n': len(heldout),
               'training_coefficient_mean': k, 'heldout_outside_five_percent': failures,
               'all_sample_coefficient_overlap': interval([r['coefficient'] for r in accepted]),
               'actions': groups,
               'target_aura_inventory': {str(a): names.get(a) for r in accepted for a in map(int, filter(None, r['target_auras'].split(';')))},
               'validated_universal_formula': False,
               'limitations': ['Candidate potency and buff rules require patch/region verification.',
                               'Reported simulatedCrit/simulatedDirectHit are not measured character stats.',
                               'Gear and primary stat are absent for these DRGs; main/WD/DET factors are not individually identifiable.',
                               'Aura reconstruction and event multiplier consistency are filters, not independent proof of target/buff semantics.',
                               'Baseline intervals omit integer-floor effects. No confidence or universal acceptance claim.',
                               'Same-player held-out events do not substitute for known-profile retail validation.']}
        result['dragoon_results'].append(drg)
        path = output / f'{directory.name}-actor{actor}-samples.csv'
        fields = sorted(set(k for row in candidates for k in row))
        with path.open('w', encoding='utf-8-sig', newline='') as f:
            writer = csv.DictWriter(f, fieldnames=fields)
            writer.writeheader()
            writer.writerows(candidates)
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--input', type=Path, default=ROOT / 'Sources/DSR/FFLogs')
    parser.add_argument('--output', type=Path, default=ROOT / 'Evidence/CombatCalibration20261030')
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    results = [audit(p.parent, args.output) for p in sorted(args.input.glob('*/events.jsonl'))]
    drgs = [drg for result in results for drg in result['dragoon_results']]
    overlaps = [d['all_sample_coefficient_overlap'] for d in drgs if d['all_sample_coefficient_overlap']]
    common = [max(x[0] for x in overlaps), min(x[1] for x in overlaps)] if overlaps else None
    rows = [r for file in args.output.glob('*-samples.csv')
            for r in csv.DictReader(file.open(encoding='utf-8-sig')) if not r['excluded']]
    benchmark_path = ROOT / 'Sources/Combat/all-jobs-npc605-profiles-v4.json'
    benchmark = next(x for x in read_json(benchmark_path) if x['Job'] == 22)
    comparison = {
        'shared_coefficient_overlap_after_using_all_samples': common,
        'scope': 'Exploratory conditional overlap, not independent held-out validation or a universal gear profile.',
        'benchmark_source': str(benchmark_path.relative_to(ROOT)), 'benchmark_sha256': sha(benchmark_path),
        'benchmark_profile': {k: benchmark[k] for k in ('MainStat', 'Determination', 'WeaponDamage', 'Level', 'TargetItemLevel')},
        'benchmark_400_potency_damage': drg90_baseline(400, benchmark['MainStat'], benchmark['Determination'], benchmark['WeaponDamage']),
        'nonidentifiability_examples_not_observed_players': [
            {'strength': strength, 'determination': det, 'assumed_weapon_damage': 120,
             'baseline_400': drg90_baseline(400, strength, det)}
            for strength, det in ((2830, 1200), (2758, 1600), (2692, 2000), (2626, 2400))],
        'rule_input_sha256': {f: sha(ROOT / f) for f in (
            'Native/Runtime/AnoMech/Core/Combat/Player/Kits/DragoonKit.cs',
            'Native/Runtime/AnoMech/Core/Combat/Player/PlayerDamage.cs',
            'Sources/Combat/External/xivintheshell/src/Game/Potency.ts',
            'Sources/Combat/cn-gear-sync-sources.json')},
    }
    doc = {'tool_sha256': sha(Path(__file__)), 'generated_utc': datetime.now(timezone.utc).isoformat(),
           'runtime_modified': False, 'comparison': comparison, 'reports': results}
    (args.output / 'drg-dsr-audit.json').write_text(json.dumps(doc, indent=2, ensure_ascii=False), encoding='utf-8')
    text = ['# DSR player damage audit', '',
            'Offline exploratory analysis of retained exports. No runtime changes or real-duty entry.', '',
            '## Data quality', '',
            '| Report / fight | Raw lines | First complete copy | DRG actor |',
            '|---|---:|---:|---|']
    for result in results:
        text.append(f"| [{Path(result['directory']).name}]({result['report_url']}) | {result['raw_lines']} | {result['analysis_lines']} | {', '.join(str(d['actor_id']) for d in result['dragoon_results']) or 'none'} |")
    text += ['', 'Each retained file consists of two byte-for-byte identical event-line sequences. Only the second whole copy is excluded; no global event deduplication is used. Each accepted calculateddamage must have exactly one matching application by packet, source, action, target/instance, amount and bounded delay.', '',
             'Both DRG combatantinfo records say level90 but contain empty gear and no primary/DET/WD profile. Their simulated crit/DH values are estimates. Region/patch and original query/pagination are absent from the retained metadata. These observations do not certify current CN formulas.', '',
             '## Accepted samples', '',
             'Normal, nondirect, positive, single-target hits in P2/P3/P5/P7 only. Potions, weakness, unresolved Radiant Finale, relevant buff transitions within100ms, application mismatches and disagreement between aura-derived multipliers and the event multiplier are excluded. Known personal/party damage multipliers are removed. Target auras and all exclusions remain in CSV; multiplier agreement does not independently prove every target-state semantic.', '',
             '| Action | Candidate level90 potency | July n / normalized mean | October n / normalized mean |',
             '|---|---:|---:|---:|']
    for aid, potency in POTENCIES.items():
        vals = [next((a for a in d['actions'] if a['action_id'] == aid), None) for d in drgs]
        name = next((a['action'] for a in vals if a), str(aid))
        text.append(f"| {name} ({aid}) | {potency} | " + ' | '.join(f"{a['n']} / {a['baseline_mean']:.1f}" if a else 'no accepted samples' for a in vals) + ' |')
    text += ['', '## Fit and limits', '']
    for result in results:
        for d in result['dragoon_results']:
            text.append(f"- {Path(result['directory']).name}, actor{d['actor_id']}: {d['accepted_normal_single_hits']} accepted samples; training{d['training_n']}, held-out{d['heldout_n']}; training mean coefficient{d['training_coefficient_mean']:.6f}. {len(d['heldout_outside_five_percent'])} held-out hits fall outside a strict +/-5% band. These failures are retained, not silently widened away.")
    if common:
        text += ['', f'Using all{len(rows)} accepted samples, the conditional continuous-roll coefficient intervals overlap at {common[0]:.6f}..{common[1]:.6f} damage per potency. This interval is fitted after viewing the data; it is not a held-out success claim, a statistical confidence interval or a universal character constant. It omits integer-floor effects and assumes the candidate potency/buff interpretation.']
    text += ['', f"The existing benchmark DRG preset is STR{benchmark['MainStat']}, DET{benchmark['Determination']}, WD{benchmark['WeaponDamage']}; the candidate formula gives{comparison['benchmark_400_potency_damage']} for400 potency. Different unknown gear/food/party conditions can explain a difference from these logged players; do not force the benchmark to the logs with a global multiplier.", '',
             'Four hypothetical STR/DET pairs with WD120 also give400-potency baselines near9170: ' + ', '.join(f"{v['strength']}/{v['determination']} -> {v['baseline_400']}" for v in comparison['nonidentifiability_examples_not_observed_players']) + '. This demonstrates why the observed damage cannot uniquely identify the missing attributes.', '',
             'Next: establish patch/region and equipment context where available; extend combo/positional and periodic-state reconstruction before adding other jobs. Real-duty access by the user is not a prerequisite for this offline research. Live synchronization remains unverified.']
    (args.output / 'drg-dsr-audit.md').write_text('\n'.join(text) + '\n', encoding='utf-8')
    for result in results:
        print(result['directory'], result['raw_lines'], '->', result['analysis_lines'])
        for drg in result['dragoon_results']:
            print('actor', drg['actor_id'], 'accepted', drg['accepted_normal_single_hits'], 'coefficient', drg['training_coefficient_mean'],
                  'heldout', drg['heldout_n'], 'outside5%', len(drg['heldout_outside_five_percent']))
            print(json.dumps(drg['actions'], ensure_ascii=False))


if __name__ == '__main__':
    main()
