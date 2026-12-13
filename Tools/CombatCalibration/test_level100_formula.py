import unittest
from dataclasses import replace
from fractions import Fraction as F
from known_formula import Profile, direct_base, periodic_base, auto_base, healing_base
from check_console_recording import check_entry


class ExplicitLevel100Tests(unittest.TestCase):
    def setUp(self):
        self.p = Profile(6513, 2713, 3401, 1014, 158, 115, 'Healer', 420, 100, None)

    def test_published_scholar_noncritical_healing_experiment(self):
        self.assertEqual(healing_base(self.p, 450, F(13, 10)), 34889)
        self.assertEqual(healing_base(self.p, 100, F(13, 10), 1237), 8044)

    def test_damage_scalar_is_not_a_healing_scalar(self):
        self.assertNotEqual(direct_base(self.p, 450, F(13, 10)), healing_base(self.p, 450, F(13, 10)))

    def test_level_and_sync_are_an_explicit_pair(self):
        for p in (replace(self.p, ilvl_sync=605), replace(self.p, level=90), replace(self.p, level=99)):
            with self.assertRaises(ValueError): direct_base(p, 100)

    def test_base_substat_changes_with_level(self):
        for calculate in (lambda: periodic_base(self.p, 50, 400), lambda: healing_base(self.p, 100, speed_stat=400)):
            with self.assertRaises(ValueError): calculate()

    def test_caster_auto_strength_below_level_base_is_legal(self):
        p = replace(self.p, main=239, job_mod=45, wd=79)
        self.assertEqual(auto_base(p, 90, 420, 3280), 1)
        with self.assertRaises(ValueError): direct_base(p, 90)

    def test_old_healing_vector_is_preserved(self):
        p = Profile(2593, 1883, 2082, 1506, 120, 115)
        self.assertEqual(healing_base(p, 400), 6720)

    def test_recording_independent_healing_catches_consistently_wrong_base(self):
        steps = dict(baseAmount=34889, effectivePotency=450, mainStat=6513, trait=1.3, healing=25.74,
                     level=100, weaponDamage=158, weaponJobModifier=115, tenacityStat=420,
                     determinationStat=2713, criticalHit=3401, directHit=1014,
                     critical=0, direct=0, criticalMultiplier=1.614, variance=1, falloff=1, finalAmount=34889)
        row = dict(level=100, entry=dict(actionId=190, executionId='synthetic', state='calculated',
            hasNumericEvidence=True, critical=False, direct=False, sourceTime=0, snapshotTime=1,
            applicationTime=2, nominalAmount=34889, appliedDelta=0,
            calculation=[dict(name=k, value=v) for k, v in steps.items()]))
        job = dict(JobId=28, PrimaryStat=5, Tank=False, MainModifiers={'5':115})
        self.assertEqual(check_entry(row, job)['status'], 'checked')
        steps.update(baseAmount=40000, finalAmount=40000)
        row['entry'].update(nominalAmount=40000, calculation=[dict(name=k, value=v) for k, v in steps.items()])
        self.assertIn('independent level100 healing base differs', check_entry(row, job)['errors'])


if __name__ == '__main__': unittest.main()
