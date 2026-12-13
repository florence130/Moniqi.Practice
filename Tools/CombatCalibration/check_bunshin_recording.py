"""Audit Bunshin recording associations without claiming native parent/pawn evidence."""
import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path

from check_console_recording import check_entry


PARENTS = {17413: 2240, 17414: 2242, 17415: 2255, 17417: 3563,
           17418: 2247, 25878: 25777, 25879: 25778}
REVISION = 'cn-bunshin-damage-reference-v1'


def analyze_rows(rows, job=None):
    by_input = defaultdict(list)
    executions = defaultdict(int)
    for row in rows:
        event = row['entry']
        key = (row.get('runtimeId'), row.get('generation'), event.get('sourceEntityId'), event.get('sourceTime'))
        by_input[key].append(row)
        executions[(row.get('runtimeId'), row.get('generation'), event.get('executionId'))] += 1
    results = []
    for row in rows:
        event = row['entry']
        steps = {step['name']: step['value'] for step in event.get('calculation', [])}
        if event.get('formulaRevision') != REVISION and steps.get('petKind') != 3:
            continue
        errors, missing = [], []
        key = (row.get('runtimeId'), row.get('generation'), event.get('sourceEntityId'), event.get('sourceTime'))
        for field, value in [('runtimeId', key[0]), ('generation', key[1]), ('sourceEntityId', key[2]),
                             ('targetEntityId', event.get('targetEntityId')), ('executionId', event.get('executionId'))]:
            if value is None or value == '' or (field.endswith('EntityId') and value == 0):
                missing.append(field)
        if event.get('formulaRevision') != REVISION or steps.get('petKind') != 3:
            errors.append('Bunshin formula revision and pet identity disagree')
        if event.get('state') != 'applied':
            errors.append('shadow HP application is not confirmed')
        if executions[(key[0], key[1], event.get('executionId'))] != 1:
            errors.append('duplicate execution identity in the same run')
        shadows = [r for r in by_input[key] if r['entry'].get('formulaRevision') == REVISION or
                   any(s['name'] == 'petKind' and s['value'] == 3 for s in r['entry'].get('calculation', []))]
        if len(shadows) != 1:
            errors.append('multiple single-target shadows for the same inferred weapon input')
        parent_id = PARENTS.get(event.get('actionId'))
        parents = [r for r in by_input[key] if parent_id is not None and r['entry'].get('actionId') == parent_id]
        if not parents:
            missing.append('recorded parent weapon hit at the same source clock')
        elif len(parents) != 1:
            errors.append('ambiguous parent weapon hit')
        else:
            parent = parents[0]['entry']
            if parent.get('targetEntityId') != event.get('targetEntityId'):
                errors.append('shadow target differs from its inferred parent')
            if parent.get('executionId') == event.get('executionId'):
                errors.append('shadow reuses its parent execution identity')
        checked = check_entry(row, job)
        if checked['status'] == 'mismatch':
            errors.extend(checked['errors'])
        elif checked['status'] != 'checked':
            missing.append('complete numerical evidence')
        results.append(dict(executionId=event.get('executionId'), actionId=event.get('actionId'),
                            inferredInput=list(key), status='mismatch' if errors else 'incomplete' if missing else 'checked',
                            errors=errors, missing=missing))
    return dict(scope='Seven single-target reference echoes. Parent association is inferred from runtime/generation/owner/source clock. '
                      'This schema does not establish native parent IDs, target lifetimes, rendered pawn timing or Ninki grants. '
                      'Missing parent rows may be recording boundaries; no assumption that every weapon hit requires a shadow.',
                status='mismatch' if any(r['status'] == 'mismatch' for r in results) else
                       'incomplete' if not results or any(r['status'] == 'incomplete' for r in results) else 'checked',
                shadows=results)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('recording', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    rules = json.loads((Path(__file__).resolve().parents[2] / 'Sources/Combat/Rules/cn-2026.10.06/attributes.json').read_text(encoding='utf-8-sig'))
    job = next(j for j in rules['Jobs'] if j['JobId'] == 30)
    raw = args.recording.read_bytes()
    rows = [json.loads(line) for line in raw.decode('utf-8-sig').splitlines() if line.strip()]
    result = analyze_rows(rows, job)
    result.update(input=str(args.recording.resolve()), sha256=hashlib.sha256(raw).hexdigest())
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(json.dumps({'status': result['status'], 'shadows': len(result['shadows'])}))
    raise SystemExit(0 if result['status'] == 'checked' else 1)
