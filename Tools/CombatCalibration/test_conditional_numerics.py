import copy
import json
from pathlib import Path
import unittest
from action_contracts import extract_contract
from audit_conditional_numerics import expected, verify_corrections

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))


class ConditionalNumericsTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.linked=read(ROOT/'Sources/Combat/cn-all-jobs-linked-actions-v2.json')
        cls.raw={r['Id']:r for r in cls.linked['Rows']}

    def contract(self,aid,job,level=90):
        r=self.raw[aid]
        return extract_contract({**r,'Fields':{'ClassJobLevel':r['Level']}},job,level)

    def test_reaper_unenhanced_uses_positional_clause_not_other_matching_value(self):
        c=dict(job='RPR',level=90,name='GIBBET-3',resourcesBefore=[dict(key='ENHANCED_GIBBET',value=0)])
        value,_,_=expected(c,dict(kind='damage',skill='GIBBET'),self.contract(24382,'Reaper'))
        self.assertEqual(value,460)
        self.assertNotEqual(value,520)

    def test_reaper_enhanced_recipe_rejects_missing_resource(self):
        c=dict(job='RPR',level=90,name='GIBBET-6',resourcesBefore=[dict(key='ENHANCED_GIBBET',value=0)])
        with self.assertRaises(AssertionError):expected(c,dict(kind='damage',skill='GIBBET'),self.contract(24382,'Reaper'))

    def test_ninja_conflicting_clause_is_not_certified(self):
        v,_,dispute=expected(dict(job='NIN',level=90,name='AEOLIAN_EDGE-1'),dict(kind='damage',skill='AEOLIAN_EDGE'),self.contract(2255,'Ninja'))
        self.assertEqual(v,200);self.assertTrue(dispute)

    def test_chakra_is_applied_to_cn_base_instead_of_closest_clause(self):
        c=dict(job='MNK',level=90,name='SIX_SIDED_STAR-7',resourcesBefore=[dict(key='CHAKRA',value=5)])
        v,_,_=expected(c,dict(kind='damage',skill='SIX_SIDED_STAR'),self.contract(16476,'Monk'))
        self.assertEqual(v,1110)

    def test_damage_cannot_match_a_healing_clause(self):
        c=dict(job='SGE',level=90,name='DOSIS_III-0')
        contract=self.contract(24312,'Sage');contract['potency_clauses'][0]['label']='replaced healing clause'
        with self.assertRaises(AssertionError):expected(c,dict(kind='damage',skill='DOSIS_III'),contract)

    def test_all_twelve_corrections_have_matching_cn_and_independent_ama_branches(self):
        rules=read(ROOT/'Sources/Combat/Rules/cn-2026.10.06/conditional-potencies.json')
        ama=ROOT/'Sources/Combat/Research/numerical-20261031/conditional-references'
        self.assertEqual(len(verify_corrections(self.linked,rules,ama)),12)
        changed=copy.deepcopy(rules);changed['Rules'][0]['CnPotency']+=1
        with self.assertRaises(AssertionError):verify_corrections(self.linked,changed,ama)


if __name__=='__main__':unittest.main()
