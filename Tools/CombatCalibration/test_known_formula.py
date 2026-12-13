import unittest
from dataclasses import replace
from fractions import Fraction as F
from known_formula import Profile, factors, direct_base, strip_known_damage_buffs
from run_known_rules import known_factors
from collect_reference_profiles import DsrLinks, calculation_signature


class KnownFormulaTests(unittest.TestCase):
    def setUp(self):
        # Public Etro DSR6.45 outfit totals, with food, no party/medicine.
        self.p = Profile(2593,1883,2082,1506,120,115)

    def test_published_etro_factor_values(self):
        f = factors(self.p)
        self.assertEqual((f['ap100'],f['det1000'],f['wd100'],f['crit1000'],f['crit_rate1000'],f['dh_rate1000']),
                         (1201,1110,164,1577,227,320))

    def test_hand_derived_old_benchmark(self):
        self.assertEqual(direct_base(Profile(2625,1291,400,400,120,115),400),8509)

    def test_attribute_bonus_is_not_a_damage_percent(self):
        party = self.p.with_party_and_medicine(5)
        self.assertEqual(party.main,2722)
        self.assertEqual(party.det,self.p.det)  # Food already included; no second addition.
        self.assertNotEqual(direct_base(party,400),int(direct_base(self.p,400)*F(105,100)))
        self.assertEqual(self.p.with_party_and_medicine(5,10,250).main,2972)

    def test_known_buffs_and_direct_hit_are_removed_without_fitting(self):
        self.assertAlmostEqual(strip_known_damage_buffs(15125,'ND',[F(11,10),F(11,10)]),10000)
        with self.assertRaises(ValueError): strip_known_damage_buffs(15000,'C',[])

    def test_wrong_duty_sync_rejected(self):
        with self.assertRaises(ValueError): factors(replace(self.p,ilvl_sync=635))
        with self.assertRaises(ValueError): factors(replace(self.p,level=100))

    def test_guaranteed_dh_changes_base_determination_term(self):
        self.assertGreater(direct_base(self.p,400,forced_dh=True),direct_base(self.p,400))

    def test_variable_buff_and_unknown_status_are_not_silently_normalized(self):
        row={'source_auras':'[[1002964,1,1]]','target_auras':'[]'}
        self.assertIn('variable_strength',known_factors(row,{})[1])
        row['source_auras']='[[9999999,1,1]]'
        self.assertIn('unclassified',known_factors(row,{})[1])

    def test_duplicate_buffs_are_not_squared(self):
        row={'source_auras':'[[1002720,1,1],[1002720,2,1]]','target_auras':'[]'}
        self.assertIn('unresolved_stacking',known_factors(row,{})[1])

    def test_dsr_link_is_scoped_to_heading(self):
        parser=DsrLinks()
        parser.feed('<h2>FRU</h2><a href="https://xivgear.app/fru">DSR mentioned later</a><h2>DSR BiS</h2><a href="https://etro.gg/right">Set</a><h2>TEA</h2><a href="https://etro.gg/wrong">Set</a>')
        self.assertEqual(parser.links,['https://etro.gg/right'])

    def test_profile_identity_ignores_ui_lock_but_not_materia_id(self):
        a={'sets':[{'items':{'Head':{'id':1,'materia':[{'id':2}]}}}]}
        b={'sets':[{'items':{'Head':{'id':1,'materia':[{'id':2,'locked':False}]}}}]}
        self.assertEqual(calculation_signature(a),calculation_signature(b))
        b['sets'][0]['items']['Head']['materia'][0]['id']=3
        self.assertNotEqual(calculation_signature(a),calculation_signature(b))


if __name__ == '__main__': unittest.main()
