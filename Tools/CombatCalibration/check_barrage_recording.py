"""Audit recorded Barrage/Dream triples; grouping is inferred, not a native parent ID."""
import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path

from check_console_recording import check_entry


def analyze_rows(rows, job=None, isolated_dummy=False, component='barrage'):
    revision = {'barrage': 'cn-barrage-hit-reference-v1', 'dream': 'cn-dream-hit-reference-v1'}[component]
    groups = defaultdict(list)
    for row in rows:
        event = row['entry']
        if event.get('formulaRevision') != revision or not event.get('hasNumericEvidence'):
            continue
        key = (row.get('runtimeId'), row.get('generation'), event.get('sourceEntityId'),
               event.get('targetEntityId'), event.get('sourceTime'))
        groups[key].append(row)
    results = []
    seen = set()
    outcome_fields = {'critical', 'direct', 'variance', 'finalAmount', 'applicationTime', 'hitIndex'}
    for key, members in groups.items():
        errors, indices, snapshots, executions = [], [], [], []
        for row in members:
            event = row['entry']
            check = check_entry(row, job)
            if check['status'] != 'checked':
                errors.append('arrow arithmetic/HP check: ' + check['status'])
            steps = {x['name']: x['value'] for x in event.get('calculation', [])}
            indices.append(steps.get('hitIndex'))
            snapshots.append((event.get('snapshotTime'), {k: v for k, v in steps.items() if k not in outcome_fields}))
            execution = event.get('executionId')
            if not execution or execution in seen:
                errors.append('duplicate or missing execution identity')
            seen.add(execution)
            executions.append(execution)
        if indices != list(range(len(indices))) or len(indices) > 3:
            errors.append('missing, duplicated or reordered arrow index')
        if any(s != snapshots[0] for s in snapshots[1:]):
            errors.append('arrows changed their shared cast snapshot')
        if any(m['entry'].get('state') != 'applied' for m in members):
            errors.append('unconfirmed numerical arrow')
        if isolated_dummy:
            for before, after in zip(members, members[1:]):
                if before['entry']['healthAfter'] != after['entry']['healthBefore']:
                    errors.append('isolated dummy HP chain is discontinuous')
        for member in members[:-1]:
            if member['entry']['healthAfter'] == 0:
                errors.append('arrow applied after a terminal target HP record')
        terminal = members[-1]['entry'].get('healthAfter') == 0
        complete = len(members) == 3 or terminal
        results.append({'identity': list(key), 'status': 'mismatch' if errors else 'checked' if complete else 'incomplete',
                        'arrows': len(members), 'terminal': terminal, 'executionIds': executions, 'errors': errors})
    return {'scope': 'Inferred same-cast grouping by runtime/generation/source/target/source clock; no native parent ID or rendered timing certification.',
            'isolatedDummy': isolated_dummy, 'groups': results,
            'status': 'mismatch' if any(g['status'] == 'mismatch' for g in results) else
                      'incomplete' if not results or any(g['status'] == 'incomplete' for g in results) else 'checked'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('recording', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--isolated-dummy', action='store_true')
    parser.add_argument('--component', choices=('barrage','dream'), default='barrage')
    args = parser.parse_args()
    rules = json.loads((Path(__file__).resolve().parents[2] / 'Sources/Combat/Rules/cn-2026.10.06/attributes.json').read_text(encoding='utf-8-sig'))
    job = next(j for j in rules['Jobs'] if j['JobId'] == (23 if args.component == 'barrage' else 30))
    raw = args.recording.read_bytes()
    rows = [json.loads(line) for line in raw.decode('utf-8-sig').splitlines() if line.strip()]
    result = analyze_rows(rows, job, args.isolated_dummy, args.component)
    result.update(input=str(args.recording.resolve()), sha256=hashlib.sha256(raw).hexdigest())
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(json.dumps({'status': result['status'], 'groups': len(result['groups'])}))
    raise SystemExit(0 if result['status'] == 'checked' else 1)
