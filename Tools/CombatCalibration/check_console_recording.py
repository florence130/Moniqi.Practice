"""Check exported dummy recordings; never fit known multipliers or rewrite samples.

The native receipt replay checks transport/arithmetic consistency. The separate
level90/100 direct/periodic calculation uses known_formula.py and explicit snapshotted
attributes, with legacy recording fields as fallback. Neither establishes missing
skill potency/state or retail acceptance.
"""
import argparse
from collections import defaultdict
from decimal import Decimal, ROUND_FLOOR
from fractions import Fraction
import hashlib
import json
from pathlib import Path

from known_formula import Profile, direct_base, periodic_base, auto_base, pet_base, healing_base
from compare_smn_formula_sources import base_damage as smn_reference_base


def floor(value):
    return value.to_integral_value(rounding=ROUND_FLOOR)


def check_entry(row, job=None):
    event = row['entry']
    if not event.get('hasNumericEvidence'):
        return {'status': 'reference-only', 'actionId': event['actionId']}
    steps = {x['name']: Decimal(str(x['value'])) for x in event['calculation']}
    required = {'baseAmount', 'critical', 'direct', 'criticalMultiplier', 'variance', 'falloff', 'finalAmount'}
    if steps.get('pet'):
        required.update({'petKind','ownerMainStat','ownerBaseMainStat','petBaseMainStat','gearMainStat',
                         'partyMainStatExcluded','medicineMainStatBonus','mainStat','weaponJobModifier'})
        if steps.get('petKind') == 4:
            required.update({'level', 'effectivePotency', 'trait', 'determinationStat', 'weaponDamage',
                             'petMainStatBeforeScalar', 'petMainStatScalar', 'smnCasterReference',
                             'primaryAttributePercent', 'tenacity', 'guaranteedDirectDetermination',
                             'criticalRateConversion', 'directRateConversion'})
    if steps.get('barrage') or steps.get('dreamWithinADream'):
        required.update({'hitIndex', 'hitCount', 'firstApplicationTime', 'level', 'effectivePotency'})
    if steps.get('dreamWithinADream'):
        required.add('firstApplicationDelay')
    missing = sorted(required - steps.keys())
    if missing:
        return {'status': 'incomplete', 'missing': missing, 'actionId': event['actionId']}
    errors = []
    healing = 'healing' in steps
    amount = steps['baseAmount']
    periodic = bool(steps.get('periodic', 0))
    auto = bool(steps.get('autoAttack', 0))
    pet = bool(steps.get('pet', 0))
    smn = pet and steps['petKind'] == 4
    barrage = bool(steps.get('barrage', 0))
    dream = bool(steps.get('dreamWithinADream', 0))
    if dream:
        if (event['actionId'] != 3566 or steps['hitCount'] != 3 or steps['hitIndex'] not in (0, 1, 2)
                or steps['level'] not in (90, 100) or steps['effectivePotency'] != 180
                or healing or pet or auto or periodic or barrage or steps['falloff'] != 1
                or steps['firstApplicationDelay'] != Decimal('.713')
                or any(key.endswith(':barrage') for key in steps)):
            errors.append('invalid Dream Within a Dream hit identity or mixed component')
        elif (abs(Decimal(str(event['applicationTime'])) - steps['firstApplicationTime']
                  - (Decimal(0), Decimal('.134'), Decimal('.267'))[int(steps['hitIndex'])]) > Decimal('.000001')
                or abs(steps['firstApplicationTime'] - Decimal(str(event['snapshotTime'])) - Decimal('.713')) > Decimal('.000001')):
            errors.append('Dream hit differs from its versioned application timing')
        if job is not None and job.get('JobId') != 30:
            errors.append('Dream Within a Dream requires the recorded Ninja owner')
    if barrage:
        if (event['actionId'] != 7409 or steps['hitCount'] != 3 or steps['hitIndex'] not in (0, 1, 2)
                or steps['level'] not in (90, 100) or steps['effectivePotency'] != (260 if steps['level'] == 90 else 280)
                or healing or pet or auto or periodic or any(key.endswith(':barrage') for key in steps)):
            errors.append('invalid Barrage arrow identity or mixed component')
        elif abs(Decimal(str(event['applicationTime'])) - steps['firstApplicationTime']
                 - (Decimal(0), Decimal('.134'), Decimal('.267'))[int(steps['hitIndex'])]) > Decimal('.000001'):
            errors.append('Barrage arrow differs from its versioned application offset')
        if job is not None and job.get('JobId') != 23:
            errors.append('Barrage requires the recorded Bard owner')
    if pet:
        inherited = steps['petBaseMainStat'] + steps['gearMainStat'] + steps['medicineMainStatBonus']
        expected_main = floor(inherited * Decimal('.88')) if smn else inherited
        if steps['mainStat'] != expected_main:
            errors.append('pet main attribute differs from inheritance layers')
        if steps['ownerMainStat'] != steps['ownerBaseMainStat'] + steps['gearMainStat'] + steps['partyMainStatExcluded']:
            errors.append('pet owner attribute differs from inheritance layers')
        if steps['petKind'] not in (1,2,3,4) or steps['weaponJobModifier'] != 100 or periodic or auto or healing:
            errors.append('invalid pet identity or mixed component')
        if smn:
            level = steps['level']
            pet_actions = {7428: (90, 150), 16519: (90, 150), 36993: (100, 160),
                           7449: (90, 1300), 16518: (90, 1300), 36999: (100, 1500),
                           25852: (90, 750 if level == 90 else 800),
                           25853: (90, 750 if level == 90 else 800),
                           25854: (90, 750 if level == 90 else 800)}
            action = pet_actions.get(event['actionId'])
            demi_auto = event['actionId'] in (7428, 16519, 36993)
            base_main = {90: 390, 100: 440}.get(level)
            if (base_main is None or action is None or level < action[0]
                    or steps['effectivePotency'] != action[1]
                    or steps['falloff'] not in ((1,) if demi_auto else (1, Decimal('.5')))):
                errors.append('invalid SMN pet action, level or CN target potency')
            if (steps['petMainStatBeforeScalar'] != inherited or steps['petMainStatScalar'] != Decimal('.88')
                    or steps['petBaseMainStat'] != base_main or steps['medicineMainStatBonus'] != 0
                    or steps['primaryAttributePercent'] != 100 or steps['trait'] != Decimal('1.3')
                    or steps['smnCasterReference'] != 1 or steps['tenacity'] != 1
                    or steps['guaranteedDirectDetermination'] != 0
                    or steps['criticalRateConversion'] != 1 or steps['directRateConversion'] != 1
                    or any(key.startswith('factor:') and key.split(':', 2)[-1] == 'PET' for key in steps)):
                errors.append('invalid SMN pet reference inheritance or unsupported modifier')
            for key in ('petMainStatBeforeScalar', 'gearMainStat', 'mainStat', 'determinationStat', 'weaponDamage'):
                if steps[key] != floor(steps[key]) or steps[key] < 0:
                    errors.append('nonintegral or negative SMN pet attribute: ' + key)
            if 'smnAutoApplicationDelay' in steps:
                if (level != 90 or not demi_auto or steps['smnAutoApplicationDelay'] != Decimal('1.025')
                        or abs(Decimal(str(event['applicationTime'])) - Decimal(str(event['snapshotTime']))
                               - steps['smnAutoApplicationDelay']) > Decimal('.000001')):
                    errors.append('SMN demi-auto differs from its versioned application offset')
            if job is not None and job.get('JobId') != 27:
                errors.append('SMN pet requires the recorded Summoner owner')
        if steps['petKind'] == 3:
            offsets = {17413: '.401', 17414: '.401', 17415: '.535', 17417: '.625',
                       17418: '.627', 25878: '.6255', 25879: '.758'}
            level = steps.get('level', row['level'])
            if (event['actionId'] not in offsets or level not in (90,100) or steps['effectivePotency'] != 160
                    or steps['falloff'] != 1 or healing
                    or steps['ownerBaseMainStat'] - steps['petBaseMainStat'] != (39 if level == 90 else 44)):
                errors.append('invalid Bunshin action or racial inheritance')
            elif (abs(Decimal(str(event['snapshotTime'])) - Decimal(str(event['sourceTime'])) - Decimal('.089')) > Decimal('.000001')
                  or abs(Decimal(str(event['applicationTime'])) - Decimal(str(event['snapshotTime'])) - Decimal(offsets[event['actionId']])) > Decimal('.000001')):
                errors.append('Bunshin differs from its versioned calculation/application offset')
            if job is not None and job.get('JobId') != 30:
                errors.append('Bunshin requires the recorded Ninja owner')
    if periodic:
        amount = floor(amount * steps['variance'])
    if steps['critical']:
        amount = floor(amount * steps['criticalMultiplier'])
    if steps['direct']:
        amount = floor(amount * Decimal('1.25'))
    if not periodic:
        amount = floor(amount * steps['variance'])
    for name in ('criticalRateConversion', 'directRateConversion'):
        amount = floor(amount * steps.get(name, Decimal(1)))
    factors = sorted((key for key in steps if key.startswith('factor:')), key=lambda key: int(key.split(':')[1]))
    for key in factors:
        amount = floor(amount * steps[key])
    amount = floor(amount * steps['falloff'])
    if auto:
        amount = max(Decimal(1), amount)
    if amount != steps['finalAmount'] or int(amount) != event['nominalAmount']:
        errors.append('calculation replay differs from nominal amount')
    if event['critical'] != bool(steps['critical']) or event['direct'] != bool(steps['direct']):
        errors.append('outcome flag differs from calculation')
    if event['applicationTime'] + 1e-6 < max(event['sourceTime'], event['snapshotTime']):
        errors.append('application predates source/snapshot')
    if event['state'] == 'applied':
        delta = event['healthAfter'] - event['healthBefore'] if healing else event['healthBefore'] - event['healthAfter']
        if delta != event['appliedDelta'] or not 0 <= delta <= event['nominalAmount']:
            errors.append('HP readback differs from bounded application')
        if not healing and delta != min(event['nominalAmount'], event['healthBefore']):
            errors.append('dummy damage differs from expected HP decrease')
    independent_base = None
    if job is not None and smn and not healing:
        try:
            independent_base = smn_reference_base(int(steps['level']), int(steps['petMainStatBeforeScalar']),
                int(steps['determinationStat']), int(steps['weaponDamage']), int(steps['effectivePotency']),
                'magical-floor-main')['base']
        except ValueError as error:
            errors.append('invalid independent SMN reference inputs: ' + str(error))
        if independent_base != steps['baseAmount']:
            errors.append('independent SMN caster reference base differs')
    elif job is not None and steps.get('level', row['level']) in (90, 100):
        level = int(steps.get('level', row['level']))
        primary = job['PrimaryStat']
        role = 'Tank' if job['Tank'] else 'Caster' if primary == 4 else 'Healer' if primary == 5 else 'Melee'
        attr = lambda key, fallback=None: int(steps[key] if key in steps else row[fallback or key])
        profile = Profile(int(steps['mainStat']), attr('determinationStat','determination'), attr('criticalHit'), attr('directHit'),
                          attr('weaponDamage'), int(steps.get('weaponJobModifier',job['MainModifiers'][str(primary)])), role, attr('tenacityStat','tenacity'),
                          level=level, ilvl_sync=605 if level == 90 else None)
        args = (Fraction(steps['trait']), bool(steps.get('guaranteedDirectDetermination', 0)))
        if healing:
            speed_stat = {0: profile.constants[1], 1: attr('skillSpeed'), 2: attr('spellSpeed')}[int(steps['speedStat'])] if periodic else None
            independent_base = healing_base(profile, Fraction(steps['effectivePotency']), Fraction(steps['trait']), speed_stat)
            if pet or auto or steps['direct'] or event['direct']:
                errors.append('invalid non-pet healing component or direct-hit flag')
        elif pet:
            try:
                independent_base = pet_base(profile, Fraction(steps['effectivePotency']), int(steps['petKind']))
            except ValueError as error:
                errors.append('invalid independent pet inputs: ' + str(error))
            if job.get('JobId') != {1:31, 2:32, 3:30}.get(int(steps['petKind'])):
                errors.append('pet kind differs from recorded owner job')
        elif auto:
            independent_base = auto_base(profile, Fraction(steps['effectivePotency']), attr('skillSpeed'),
                                         int(steps['weaponDelayMilliseconds']), bool(steps.get('guaranteedDirectDetermination', 0)))
        elif periodic:
            speed_stat = {0: profile.constants[1], 1: attr('skillSpeed'), 2: attr('spellSpeed')}[int(steps['speedStat'])]
            independent_base = periodic_base(profile, Fraction(steps['effectivePotency']), speed_stat, *args)
        else:
            independent_base = direct_base(profile, Fraction(steps['effectivePotency']), *args)
        if independent_base != steps['baseAmount']:
            errors.append(f'independent level{level} {"healing" if healing else "damage"} base differs')
    return {'status': 'mismatch' if errors else 'checked', 'actionId': event['actionId'],
            'executionId': event['executionId'], 'kind': 'heal' if healing else 'damage',
            'component': 'barrage' if barrage else 'dream' if dream else 'pet' if pet else 'auto' if auto else 'periodic' if periodic else 'direct',
            'outcome': 'CD' if event['critical'] and event['direct'] else 'C' if event['critical'] else 'ND' if event['direct'] else 'N',
            'effectivePotency': float(steps['effectivePotency']), 'replayed': int(amount),
            'independentBase': independent_base, 'nominal': event['nominalAmount'],
            'applied': event['appliedDelta'], 'errors': errors}


def analyze(path, job=None):
    entries = [json.loads(line) for line in path.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
    checks = [check_entry(row, job) for row in entries]
    groups = defaultdict(list)
    for row in checks:
        if row['status'] == 'checked':
            groups[(row['actionId'], row['kind'], row['outcome'], row['effectivePotency'], row['component'])].append(row)
    return {'input': str(path.resolve()), 'sha256': hashlib.sha256(path.read_bytes()).hexdigest(),
            'scope': 'Recorded formula/HP consistency, independent level90/i605 and unsynced100 damage/non-pet healing bases, and separately versioned SMN pet caster reference bases; not retail skill/state or variance-policy certification.',
            'counts': {state: sum(row['status'] == state for row in checks) for state in ('checked', 'mismatch', 'incomplete', 'reference-only')},
            'independentDamageBases': sum(row.get('independentBase') is not None and row.get('kind') == 'damage' for row in checks),
            'independentHealingBases': sum(row.get('independentBase') is not None and row.get('kind') == 'heal' for row in checks),
            'groups': [{'actionId': key[0], 'kind': key[1], 'outcome': key[2], 'potency': key[3], 'count': len(rows),
                        'component': key[4], 'meanNominal': sum(row['nominal'] for row in rows) / len(rows)} for key, rows in groups.items()],
            'checks': checks}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('recording', type=Path)
    parser.add_argument('--job', type=int, help='Actual recorded job ID; required for independent level90 or level100 damage comparison.')
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    job = None
    if args.job is not None:
        rules = json.loads((Path(__file__).resolve().parents[2] / 'Sources/Combat/Rules/cn-2026.10.06/attributes.json').read_text(encoding='utf-8-sig'))
        job = next(row for row in rules['Jobs'] if row['JobId'] == args.job)
    result = analyze(args.recording, job)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({key: result[key] for key in ('counts', 'independentDamageBases', 'independentHealingBases')}, ensure_ascii=False))
    raise SystemExit(1 if result['counts']['mismatch'] or result['counts']['incomplete'] else 0)
