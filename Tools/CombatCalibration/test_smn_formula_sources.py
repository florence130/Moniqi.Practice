import tempfile
import unittest
from pathlib import Path

from compare_smn_formula_sources import base_damage,compatible_candidates,inherited_main,read_samples


class SummonerFormulaSourceTests(unittest.TestCase):
    def test_own_base_replaces_owner_job_and_racial_base(self):
        # Same gear on two races must produce the same pet inheritance.
        a=inherited_main(90,2623,0)
        b=inherited_main(90,2626,3)
        self.assertEqual(448,a['ownerBase'])
        self.assertEqual(2175,a['gear'])
        self.assertEqual(2565,a['unscaled'])
        self.assertEqual(a['unscaled'],b['unscaled'])
        self.assertEqual(2827,inherited_main(90,2623,0,262)['unscaled'])

    def test_level100_base_difference_is_not_level90_offset(self):
        self.assertEqual(4069,inherited_main(100,4135,0)['unscaled'])
        self.assertEqual(4071,inherited_main(100,4135,-2)['unscaled'])
        self.assertEqual(2551,inherited_main(90,2612,3)['unscaled'])

    def test_hand_computed_pet_vector(self):
        # 500*0.88=440; AP125, DET1000, WD159.
        # floor(150*125/100)=187; floor(187*159/100)=297;
        # floor(297*1.3)=386.
        for convention in ('ama-pet','physical-floor-main','ffxiv-stats-pet','magical-floor-main'):
            result=base_damage(90,500,390,120,150,convention)
            self.assertEqual((125,1000,159,386),tuple(result[k] for k in ('attack100','determination1000','weapon100','base')))

    def test_unknown_or_implicit_attributes_are_rejected(self):
        for args in ((80,2623,0),(90,2623,4),(90,2623,0,-1),(90,1,0),(90,2623.0,0)):
            with self.assertRaises(ValueError):inherited_main(*args)
        with self.assertRaises(ValueError):base_damage(90,500,390,120,150,'guessed')

    def test_joint_compatibility_intersects_race_and_formula(self):
        def row(race,convention,outside=0):
            return dict(raceHypothesis=race,convention=convention,samplesOutsideSupport=outside)
        result=compatible_candidates([dict(candidates=[row(1,'a'),row(2,'a'),row(1,'b',1)]),
                                      dict(candidates=[row(2,'a'),row(1,'b')])])
        self.assertEqual([dict(raceHypothesis=2,convention='a')],result)
        self.assertEqual([],compatible_candidates([]))

    def test_modified_public_samples_are_not_silently_accepted(self):
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);(root/'observed').mkdir()
            (root/'observed/smn_pet_150p.csv').write_text('7000\n'*40)
            with self.assertRaisesRegex(ValueError,'identity'):read_samples(root,150)


if __name__=='__main__':unittest.main()
