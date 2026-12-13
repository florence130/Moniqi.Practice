import copy
import unittest

from check_bunshin_recording import PARENTS, REVISION, analyze_rows


class BunshinRecordingChecks(unittest.TestCase):
    def rows(self):
        steps = dict(baseAmount=3257, effectivePotency=160, mainStat=2564, trait=1, pet=1, petKind=3,
                     level=90, determinationStat=1465, criticalHit=1530, directHit=1087,
                     weaponDamage=120, weaponJobModifier=100, tenacityStat=400,
                     ownerMainStat=2603, ownerBaseMainStat=428, petBaseMainStat=389,
                     gearMainStat=2175, partyMainStatExcluded=0, medicineMainStatBonus=0,
                     critical=0, direct=0, criticalMultiplier=1.518, variance=1, falloff=1, finalAmount=3257)
        shadow = dict(runtimeId='offline-fixture', generation=1, level=90,
                      entry=dict(executionId='shadow', sourceEntityId=1, targetEntityId=2,
                                 actionId=17413, formulaRevision=REVISION, hasNumericEvidence=True,
                                 critical=False, direct=False, sourceTime=31, snapshotTime=31.089,
                                 applicationTime=31.49, state='applied', nominalAmount=3257,
                                 appliedDelta=3257, healthBefore=100000, healthAfter=96743,
                                 calculation=[dict(name=k, value=v) for k, v in steps.items()]))
        parent = copy.deepcopy(shadow)
        parent['entry'].update(executionId='parent', actionId=2240, formulaRevision='direct-fixture',
                               calculation=[], hasNumericEvidence=False, applicationTime=31.65)
        return [shadow, parent]

    def status(self, rows):
        job = dict(JobId=30, PrimaryStat=2, Tank=False, MainModifiers={'2': 110})
        return analyze_rows(rows, job)['status']

    def test_shadow_may_land_before_parent(self):
        self.assertEqual('checked', self.status(self.rows()))

    def test_all_seven_reference_actions(self):
        offsets = {17413: .401, 17414: .401, 17415: .535, 17417: .625,
                   17418: .627, 25878: .6255, 25879: .758}
        for pet, parent in PARENTS.items():
            with self.subTest(pet=pet):
                rows = self.rows()
                rows[0]['entry'].update(actionId=pet, applicationTime=31.089 + offsets[pet])
                rows[1]['entry']['actionId'] = parent
                self.assertEqual('checked', self.status(rows))

    def test_duplicate_receipt_and_second_execution_for_same_input_fail(self):
        rows = self.rows()
        rows.append(copy.deepcopy(rows[0]))
        self.assertEqual('mismatch', self.status(rows))
        rows[-1]['entry']['executionId'] = 'different-receipt'
        self.assertEqual('mismatch', self.status(rows))

    def test_cross_target_and_reused_parent_receipt_fail(self):
        rows = self.rows()
        rows[1]['entry']['targetEntityId'] = 3
        self.assertEqual('mismatch', self.status(rows))
        rows = self.rows()
        rows[1]['entry']['executionId'] = 'shadow'
        self.assertEqual('mismatch', self.status(rows))

    def test_recording_boundary_is_incomplete_not_missing_shadow_claim(self):
        rows = self.rows()
        self.assertEqual('incomplete', self.status(rows[:1]))
        self.assertEqual('incomplete', self.status(rows[1:]))
        self.assertEqual('incomplete', self.status([]))

    def test_other_runs_or_owners_do_not_supply_parent(self):
        for field, value in [('runtimeId', 'different'), ('generation', 2)]:
            rows = self.rows()
            rows[1][field] = value
            self.assertEqual('incomplete', self.status(rows))
        rows = self.rows()
        rows[1]['entry']['sourceEntityId'] = 3
        self.assertEqual('incomplete', self.status(rows))

    def test_independent_runs_may_reuse_fixture_execution_ids(self):
        first = self.rows()
        second = self.rows()
        for row in second:
            row['generation'] = 2
        self.assertEqual('checked', self.status(first + second))

    def test_wrong_time_hp_or_revision_fail(self):
        for field, value in [('applicationTime', 31.9), ('healthAfter', 99999),
                             ('formulaRevision', 'unknown'), ('state', 'partial')]:
            with self.subTest(field=field):
                rows = self.rows()
                rows[0]['entry'][field] = value
                self.assertEqual('mismatch', self.status(rows))

    def test_ambiguous_parent_is_not_arbitrarily_selected(self):
        rows = self.rows()
        rows.append(copy.deepcopy(rows[1]))
        rows[-1]['entry']['executionId'] = 'another-parent'
        self.assertEqual('mismatch', self.status(rows))

    def test_missing_identity_is_incomplete(self):
        rows = self.rows()
        del rows[0]['runtimeId']
        self.assertEqual('incomplete', self.status(rows))


if __name__ == '__main__':
    unittest.main()
