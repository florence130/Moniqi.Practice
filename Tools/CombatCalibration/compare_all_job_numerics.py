"""Compare native exports against independent rational arithmetic and retained XivGear."""
import argparse
from fractions import Fraction as F
import hashlib
import json
from pathlib import Path
from known_formula import Profile, direct_base, periodic_base, auto_base, factors


def compare(directory, xivgear, rules):
    checks = []
    jobs = {job['JobId']: job for job in rules['Jobs']}
    upstream = {(row['file'], row['index']): row for row in xivgear['results']}
    identities = []
    for path in sorted(directory.glob('job-*-*.json')):
        data = json.loads(path.read_text(encoding='utf-8'))
        identities.append(dict(path=path.name, sha256=hashlib.sha256(path.read_bytes()).hexdigest()))
        job = jobs[data['job']]
        role = 'Tank' if job['Tank'] else 'Caster' if job['PrimaryStat'] == 4 else 'Healer' if job['PrimaryStat'] == 5 else 'Melee'
        for index, v in enumerate(data['vectors']):
            s = {key: F(str(value)) for key, value in v['steps'].items()}
            p = Profile(int(s['mainStat']), int(s['determinationStat']), int(s['criticalHit']), int(s['directHit']),
                        int(s['weaponDamage']), int(s['weaponJobModifier']), role, int(s['tenacityStat']),
                        data['level'], 605 if data['level'] == 90 else None)
            kind = v['component']
            if kind == 'auto':
                base = auto_base(p, s['effectivePotency'], s['skillSpeed'], s['weaponDelayMilliseconds'], v['forcedDirect'])
            elif kind == 'periodic':
                speed = {0: p.constants[1], 1: s['skillSpeed'], 2: s['spellSpeed']}[s['speedStat']]
                base = periodic_base(p, s['effectivePotency'], speed, s['trait'], v['forcedDirect'])
            else:
                base = direct_base(p, s['effectivePotency'], s['trait'], v['forcedDirect'])
            critical = 'C' in v['outcome']
            direct = 'D' in v['outcome']
            crit_multi = F(1400 + 200 * (p.crit - p.constants[1]) // p.constants[2], 1000)
            crit_conversion = F(int(1000 * (1 + (crit_multi - 1) * F(str(v['critBonus'])))), 1000) if v['forcedCritical'] else F(1)
            dh_conversion = F(int(1000 * (1 + F(1, 4) * F(str(v['dhBonus'])))), 1000) if v['forcedDirect'] else F(1)
            amount = base
            if kind == 'periodic': amount = int(amount * s['variance'])
            if critical: amount = int(amount * crit_multi)
            if direct: amount = int(amount * F(5, 4))
            if kind != 'periodic': amount = int(amount * s['variance'])
            amount = int(int(amount * crit_conversion) * dh_conversion)
            for key in sorted((key for key in s if key.startswith('factor:')), key=lambda x: int(x.split(':')[1])):
                amount = int(amount * s[key])
            amount = int(amount * s['falloff'])
            if kind == 'auto': amount = max(1, amount)
            x = upstream[(path.name, index)]
            errors = []
            if base != s['baseAmount'] or base != x['base']: errors.append('independent bases disagree')
            if amount != v['amount']: errors.append('independent outcome amount disagrees')
            for key, expected in [('critMultiplier', crit_multi), ('critConversion', crit_conversion), ('dhConversion', dh_conversion)]:
                if abs(float(expected) - x[key]) > 1e-9: errors.append('upstream ' + key + ' differs')
            checks.append(dict(job=data['job'], level=data['level'], component=kind, index=index, base=base, amount=amount, errors=errors))
    assert len(checks) == len(upstream), 'Upstream or native vectors omitted'
    assert len({(c['job'], c['level']) for c in checks}) == 42, 'All21 jobs at90/100 are required'
    return dict(scope='Synthetic calculator differential, including outcomes/floors; not all-action or live-game acceptance.',
                inputs=identities, counts=dict(jobs=21, profiles=42, vectors=len(checks), mismatches=sum(bool(c['errors']) for c in checks)), checks=checks)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--directory', type=Path, required=True)
    p.add_argument('--xivgear', type=Path, required=True)
    p.add_argument('--rules', type=Path, required=True)
    p.add_argument('--output', type=Path, required=True)
    args = p.parse_args()
    result = compare(args.directory, json.loads(args.xivgear.read_text()), json.loads(args.rules.read_text(encoding='utf-8-sig')))
    args.output.write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(json.dumps(result['counts']))
    raise SystemExit(bool(result['counts']['mismatches']))
