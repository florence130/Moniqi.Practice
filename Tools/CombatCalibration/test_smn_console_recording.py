import copy
from decimal import Decimal, ROUND_FLOOR
import unittest

from check_console_recording import check_entry


JOB = dict(JobId=27, PrimaryStat=4, Tank=False, MainModifiers={'4': 115})
VECTORS = {
    90: {7428: (150, 3428), 16519: (150, 3428), 7449: (1300, 29772),
         16518: (1300, 29772), 25852: (750, 17169), 25853: (750, 17169), 25854: (750, 17169)},
    100: {7428: (150, 3699), 16519: (150, 3699), 36993: (160, 3940),
          7449: (1300, 32067), 16518: (1300, 32067), 36999: (1500, 37000),
          25852: (800, 19732), 25853: (800, 19732), 25854: (800, 19732)},
}


def sample(level=90, action=7428, critical=False, direct=False):
    potency, base = VECTORS[level][action]
    auto = action in (7428, 16519, 36993)
    steps = dict(baseAmount=base, effectivePotency=potency, pet=1, petKind=4,
                 level=level, mainStat=2257 if level == 90 else 2301,
                 petMainStatBeforeScalar=2565 if level == 90 else 2615,
                 petMainStatScalar=.88, smnCasterReference=1, trait=1.3,
                 ownerMainStat=2626 if level == 90 else 2684,
                 ownerBaseMainStat=451 if level == 90 else 509,
                 petBaseMainStat=390 if level == 90 else 440, gearMainStat=2175,
                 partyMainStatExcluded=0, medicineMainStatBonus=0, primaryAttributePercent=100,
                 determinationStat=1390 if level == 90 else 1440, weaponDamage=120,
                 criticalHit=1566 if level == 90 else 1586, directHit=1058 if level == 90 else 1078,
                 tenacityStat=400 if level == 90 else 420,
                 weaponJobModifier=100, tenacity=1, guaranteedDirectDetermination=0,
                 criticalRateConversion=1, directRateConversion=1,
                 critical=int(critical), direct=int(direct), criticalMultiplier=1.522 if level == 90 else 1.483,
                 variance=.973, falloff=1 if auto else .5)
    amount = Decimal(base)
    truncate = lambda x: x.to_integral_value(rounding=ROUND_FLOOR)
    if critical:
        amount = truncate(amount * Decimal(str(steps['criticalMultiplier'])))
    if direct:
        amount = truncate(amount * Decimal('1.25'))
    amount = truncate(amount * Decimal('.973'))
    amount = truncate(amount * Decimal(str(steps['falloff'])))
    steps['finalAmount'] = int(amount)
    if auto and level == 90:
        steps['smnAutoApplicationDelay'] = 1.025
    return dict(level=level, entry=dict(executionId='synthetic-smn', actionId=action,
        hasNumericEvidence=True, critical=critical, direct=direct, sourceTime=3.163,
        snapshotTime=3.163, applicationTime=4.188, state='applied', nominalAmount=int(amount),
        appliedDelta=int(amount), healthBefore=100000, healthAfter=100000-int(amount),
        calculation=[dict(name=k, value=v) for k, v in steps.items()]))


def change(row, key, value):
    result = copy.deepcopy(row)
    next(x for x in result['entry']['calculation'] if x['name'] == key)['value'] = value
    return result


class SmnRecordingChecks(unittest.TestCase):
    def test_all_nine_actions_at_their_independent_levels_and_four_outcomes(self):
        for level, actions in VECTORS.items():
            for action, (_, base) in actions.items():
                for critical, direct in ((False, False), (True, False), (False, True), (True, True)):
                    with self.subTest(level=level, action=action, critical=critical, direct=direct):
                        result = check_entry(sample(level, action, critical, direct), JOB)
                        self.assertEqual('checked', result['status'], result)
                        self.assertEqual(base, result['independentBase'])
                        self.assertEqual('pet', result['component'])

    def test_incorrect_scalar_layers_and_retained_party_bonus_are_rejected(self):
        row = sample()
        for key, value in (('petMainStatScalar', .8), ('mainStat', 2565),
                           ('petMainStatBeforeScalar', 2566), ('petBaseMainStat', 451),
                           ('ownerMainStat', 2757), ('gearMainStat', 2175.5)):
            with self.subTest(key=key):
                self.assertEqual('mismatch', check_entry(change(row, key, value), JOB)['status'])
        party = change(change(row, 'ownerMainStat', 2757), 'partyMainStatExcluded', 131)
        self.assertEqual('checked', check_entry(party, JOB)['status'])

    def test_coherently_changed_amount_still_fails_independent_base(self):
        row = change(change(sample(), 'baseAmount', 9999), 'finalAmount', 9999)
        row = change(row, 'variance', 1)
        row['entry'].update(nominalAmount=9999, appliedDelta=9999, healthAfter=90001)
        result = check_entry(row, JOB)
        self.assertEqual('mismatch', result['status'])
        self.assertIn('independent SMN caster reference base differs', result['errors'])

    def test_owner_action_potency_and_secondary_target_contract_are_checked(self):
        row = sample(90, 25852)
        for key, value in (('effectivePotency', 800), ('falloff', .4), ('petKind', 2), ('level', 80)):
            self.assertEqual('mismatch', check_entry(change(row, key, value), JOB)['status'])
        row['entry']['actionId'] = 36999
        self.assertEqual('mismatch', check_entry(row, JOB)['status'])
        self.assertEqual('mismatch', check_entry(sample(), {**JOB, 'JobId': 32})['status'])

    def test_unresolved_modifiers_cannot_be_accepted(self):
        row = sample()
        for key, value in (('medicineMainStatBonus', 100), ('primaryAttributePercent', 75),
                           ('trait', 1), ('guaranteedDirectDetermination', .1),
                           ('criticalRateConversion', 1.1), ('directRateConversion', 1.1)):
            self.assertEqual('mismatch', check_entry(change(row, key, value), JOB)['status'])
        row['entry']['calculation'].append(dict(name='factor:0:PET', value=1))
        self.assertEqual('mismatch', check_entry(row, JOB)['status'])

    def test_missing_reference_fields_are_incomplete(self):
        for field in ('petMainStatScalar', 'petMainStatBeforeScalar', 'smnCasterReference', 'level'):
            row = sample()
            row['entry']['calculation'] = [x for x in row['entry']['calculation'] if x['name'] != field]
            self.assertEqual('incomplete', check_entry(row, JOB)['status'])

    def test_retained_auto_delay_and_hp_are_checked(self):
        row = sample()
        row['entry']['applicationTime'] += .02
        self.assertEqual('mismatch', check_entry(row, JOB)['status'])
        self.assertEqual('mismatch', check_entry(change(sample(), 'smnAutoApplicationDelay', 0), JOB)['status'])
        row = sample()
        row['entry']['healthAfter'] += 1
        self.assertEqual('mismatch', check_entry(row, JOB)['status'])

    def test_reference_only_is_never_promoted_to_numeric_acceptance(self):
        row = sample()
        row['entry']['hasNumericEvidence'] = False
        self.assertEqual('reference-only', check_entry(row, JOB)['status'])
        self.assertIsNone(check_entry(sample(), None)['independentBase'])


if __name__ == '__main__':
    unittest.main()
