import copy
import unittest

from check_console_recording import check_entry


class RecordingChecks(unittest.TestCase):
    def sample(self):
        steps = dict(baseAmount=8744, effectivePotency=400, mainStat=2593, trait=1,
                     critical=0, direct=0, criticalMultiplier=1.577, variance=1,
                     falloff=.5, finalAmount=5560)
        steps.update({'factor:0:self': 1.2, 'factor:1:party': 1.06})
        return dict(level=90, determination=1883, criticalHit=2082, directHit=1506, weaponDamage=120, tenacity=400,
                    entry=dict(executionId='fixture', actionId=1, hasNumericEvidence=True, critical=False, direct=False,
                               sourceTime=0, snapshotTime=1, applicationTime=1.6, state='applied', nominalAmount=5560,
                               appliedDelta=5560, healthBefore=100000, healthAfter=94440,
                               calculation=[dict(name=k, value=v) for k, v in steps.items()]))

    def test_known_damage_vector_and_independent_formula(self):
        job = dict(PrimaryStat=1, Tank=False, MainModifiers={'1': 115})
        result = check_entry(self.sample(), job)
        self.assertEqual('checked', result['status'])
        self.assertEqual(8744, result['independentBase'])

    def test_wrong_hp_or_buff_is_not_a_pass(self):
        row = self.sample()
        row['entry']['healthAfter'] += 1
        self.assertEqual('mismatch', check_entry(row)['status'])
        row = self.sample()
        row['entry']['calculation'][-1]['value'] = 1.05
        self.assertEqual('mismatch', check_entry(row)['status'])

    def test_reference_and_missing_steps_are_distinct_from_verified(self):
        row = self.sample()
        row['entry']['hasNumericEvidence'] = False
        self.assertEqual('reference-only', check_entry(row)['status'])
        row['entry']['hasNumericEvidence'] = True
        row['entry']['calculation'] = []
        self.assertEqual('incomplete', check_entry(row)['status'])

    def test_capped_heal_retains_nominal_and_actual(self):
        row = self.sample()
        event = row['entry']
        event.update(nominalAmount=10597, appliedDelta=10, healthBefore=99990, healthAfter=100000, critical=True)
        steps = dict(baseAmount=6720, effectivePotency=400, healing=9.23, critical=1, direct=0,
                     criticalMultiplier=1.577, variance=1, falloff=1, finalAmount=10597)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        self.assertEqual('checked', check_entry(row)['status'])

    def test_periodic_order_and_independent_speed_base(self):
        row = self.sample()
        row.update(skillSpeed=1325, spellSpeed=400)
        event = row['entry']
        event.update(nominalAmount=2176, appliedDelta=2176, healthAfter=97824, critical=True, direct=True)
        steps = dict(baseAmount=1161, effectivePotency=50, mainStat=2593, trait=1,
                     critical=1, direct=1, criticalMultiplier=1.577, variance=.951,
                     falloff=1, finalAmount=2176, periodic=1, speedStat=1, speed=1.063)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        job = dict(PrimaryStat=1, Tank=False, MainModifiers={'1': 115})
        checked = check_entry(row, job)
        self.assertEqual('checked', checked['status'])
        self.assertEqual(1161, checked['independentBase'])
        steps.update(level=90, determinationStat=1883, criticalHit=2082, directHit=1506,
                     weaponDamage=120, weaponJobModifier=115, tenacityStat=400, skillSpeed=1325, spellSpeed=400)
        row.update(determination=1400, criticalHit=1700, directHit=1200, skillSpeed=400)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        self.assertEqual('checked', check_entry(row, job)['status'])
        steps['periodic'] = 0
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        self.assertEqual('mismatch', check_entry(row, job)['status'])

    def test_auto_uses_physical_strength_delay_and_separate_component(self):
        row = self.sample()
        event = row['entry']
        # Low-strength caster auto uses STR177, not the caster main INT.
        steps = dict(baseAmount=1, effectivePotency=90, mainStat=177, trait=1, autoAttack=1,
                     level=90, determinationStat=1883, criticalHit=2082, directHit=1506,
                     weaponDamage=120, weaponJobModifier=45, tenacityStat=400, skillSpeed=400,
                     weaponDelayMilliseconds=3280, critical=0, direct=0, criticalMultiplier=1.577,
                     variance=.95, falloff=1, finalAmount=1)
        event.update(actionId=7, nominalAmount=1, appliedDelta=1, healthAfter=99999)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        job = dict(PrimaryStat=4, Tank=False, MainModifiers={'4': 115, '1': 45})
        result = check_entry(row, job)
        self.assertEqual('checked', result['status'])
        self.assertEqual('auto', result['component'])
        self.assertEqual(1, result['independentBase'])
        steps['mainStat'] = 2593
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        self.assertEqual('mismatch', check_entry(row, job)['status'])

    def test_shadow_uses_non_tank_ap_and_excludes_party_attributes(self):
        row = self.sample()
        steps = dict(baseAmount=8803, effectivePotency=420, mainStat=2567, trait=1, pet=1, petKind=2,
                     level=90, determinationStat=1883, criticalHit=2082, directHit=1506,
                     weaponDamage=120, weaponJobModifier=100, tenacityStat=400,
                     ownerMainStat=2715, ownerBaseMainStat=411, petBaseMainStat=392,
                     gearMainStat=2175, partyMainStatExcluded=129, medicineMainStatBonus=0,
                     critical=0, direct=0, criticalMultiplier=1.577, variance=1, falloff=1, finalAmount=8803)
        event = row['entry']
        event.update(nominalAmount=8803, appliedDelta=8803, healthAfter=91197)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        job = dict(JobId=32, PrimaryStat=1, Tank=True, MainModifiers={'1': 105})
        result = check_entry(row, job)
        self.assertEqual('checked', result['status'], result)
        self.assertEqual('pet', result['component'])
        self.assertEqual(8803, result['independentBase'])
        steps['partyMainStatExcluded'] = 0
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        self.assertEqual('mismatch', check_entry(row, job)['status'])

    def test_bunshin_separate_damage_race_and_timing(self):
        row = self.sample()
        steps = dict(baseAmount=3257, effectivePotency=160, mainStat=2564, trait=1, pet=1, petKind=3,
                     level=90, determinationStat=1465, criticalHit=1530, directHit=1087,
                     weaponDamage=120, weaponJobModifier=100, tenacityStat=400,
                     ownerMainStat=2603, ownerBaseMainStat=428, petBaseMainStat=389,
                     gearMainStat=2175, partyMainStatExcluded=0, medicineMainStatBonus=0,
                     critical=0, direct=0, criticalMultiplier=1.518, variance=1, falloff=1, finalAmount=3257)
        event = row['entry']
        event.update(actionId=17413, nominalAmount=3257, appliedDelta=3257, healthAfter=96743,
                     sourceTime=31, snapshotTime=31.089, applicationTime=31.49)
        event['calculation'] = [dict(name=k, value=v) for k,v in steps.items()]
        job = dict(JobId=30, PrimaryStat=2, Tank=False, MainModifiers={'2':110})
        result = check_entry(row,job)
        self.assertEqual('checked', result['status'], result)
        self.assertEqual(3257, result['independentBase'])
        for key,value in [('ownerBaseMainStat',429), ('petKind',2), ('effectivePotency',300)]:
            changed = {**steps,key:value}
            event['calculation'] = [dict(name=k,value=v) for k,v in changed.items()]
            self.assertEqual('mismatch',check_entry(row,job)['status'],key)
        event['calculation'] = [dict(name=k,value=v) for k,v in steps.items()]
        event['applicationTime'] = 31.9
        self.assertEqual('mismatch',check_entry(row,job)['status'])

    def test_barrage_arrow_is_checked_separately_without_tripling_damage(self):
        row = self.sample()
        event = row['entry']
        event.update(actionId=7409, nominalAmount=5682, appliedDelta=5682, healthAfter=94318, applicationTime=2.604)
        steps = dict(baseAmount=5682, effectivePotency=260, mainStat=2593, trait=1, level=90,
                     critical=0, direct=0, criticalMultiplier=1.577, variance=1, falloff=1, finalAmount=5682,
                     barrage=1, hitIndex=1, hitCount=3, firstApplicationTime=2.47)
        event['calculation'] = [dict(name=k, value=v) for k, v in steps.items()]
        job = dict(JobId=23, PrimaryStat=2, Tank=False, MainModifiers={'2': 115})
        checked = check_entry(row, job)
        self.assertEqual('checked', checked['status'], checked)
        self.assertEqual('barrage', checked['component'])
        self.assertEqual(5682, checked['independentBase'])
        for key, value in [('hitIndex', 3), ('hitCount', 1), ('firstApplicationTime', 2.5), ('factor:0:barrage', 3)]:
            changed = {**steps, key: value}
            event['calculation'] = [dict(name=k, value=v) for k, v in changed.items()]
            self.assertEqual('mismatch', check_entry(row, job)['status'], key)


if __name__ == '__main__':
    unittest.main()
