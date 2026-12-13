import unittest
from analyze_cn_dsr import pair, total_heal, hit_class, player_balanced, conditional_fit, relevant_transition
from action_contracts import resolve_macro, extract_contract
from extend_cn_statistics import rate_candidate, estimate_base_probability


class CnAuditTests(unittest.TestCase):
    def test_proc_consumption_does_not_exclude_every_attack(self):
        names={1:'Draconian Fire',2:'Power Surge',3:'Opo-Opo Form'}
        self.assertFalse(relevant_transition({'type':'removebuff','abilityGameID':1},names))
        self.assertFalse(relevant_transition({'type':'applybuff','abilityGameID':3},names))
        self.assertTrue(relevant_transition({'type':'refreshbuff','abilityGameID':2},names))

    def test_native_healing_label_is_retained(self):
        row={'Id':124,'Name':'医治','Fields':{'ClassJobLevel':10},'DescriptionMacro':'恢复力：400'}
        self.assertEqual(extract_contract(row,'WhiteMage')['potency_clauses'][0]['value'],400)

    def test_base_rate_constants_and_level_guard(self):
        self.assertAlmostEqual(rate_candidate(400),.05)
        self.assertAlmostEqual(rate_candidate(400,False),0)
        self.assertAlmostEqual(rate_candidate(2300),.25)
        self.assertIsNone(rate_candidate(2300,level=100))

    def test_variable_rate_bonuses_not_damage_divisors(self):
        sample=[(1,0)]*20+[(0,0)]*80+[(1,.1)]*30+[(0,.1)]*70
        fit=estimate_base_probability(sample)
        self.assertAlmostEqual(fit['estimated_base_probability'],.2,places=5)

    def test_tooltip_level_branch_is_not_level100(self):
        macro='威力：<if([gnum68==22],<if([gnum72>=94],340,300)>,300)>'
        self.assertEqual(resolve_macro(macro,22,90),('威力：300',[]))
        self.assertEqual(resolve_macro(macro,22,100),('威力：340',[]))

    def test_unknown_tooltip_condition_not_guessed(self):
        text,missing=resolve_macro('威力：<if([gnum99>0],300,260)>',22,90)
        self.assertEqual(text,'威力：[UNRESOLVED]')
        self.assertTrue(missing)

    def sample(self, **overrides):
        e={'sourceID':1,'sourceInstance':2,'packetID':10,'abilityGameID':5,'targetID':3,'targetInstance':1,'timestamp':1000,'amount':100,'hitType':1}
        e.update(overrides);return e

    def test_four_hit_categories(self):
        self.assertEqual([hit_class(self.sample(hitType=h,directHit=d)) for h,d in [(1,False),(1,True),(2,False),(2,True)]],['N','ND','C','CD'])

    def test_healing_keeps_overheal(self):
        self.assertEqual(total_heal({'amount':0,'overheal':800}),800)
        self.assertIsNone(total_heal({'amount':800,'absorbed':1}))
        self.assertIsNone(total_heal({'amount':-1}))

    def test_pair_healing_calculation_against_full_application(self):
        calc=self.sample(amount=1000)
        app=self.sample(amount=250,overheal=750,timestamp=1600)
        self.assertEqual(len(pair(calc,[('application',app)],True)),1)
        self.assertEqual(len(pair(calc,[('application',app)],False)),0)

    def test_pair_preserves_source_instance(self):
        self.assertEqual(pair(self.sample(),[('wrong',self.sample(sourceInstance=3))]),[])
        self.assertEqual(pair(self.sample(),[('late',self.sample(timestamp=11001))]),[])
        self.assertEqual(len(pair(self.sample(),[('one',self.sample()),('two',self.sample())])),2)

    def test_players_not_hits_weight_mean(self):
        result=player_balanced([('a',[100]*100),('b',[200]*5)])
        self.assertEqual(result['equal_player_mean'],150)
        self.assertEqual(result['players'],2)

    def test_repeat_player_reports_do_not_count_twice(self):
        result=player_balanced([('a',[100]*5),('a',[100]*5),('b',[200]*5)])
        self.assertEqual(result['players'],2)
        self.assertEqual(result['equal_player_mean'],150)

    def regression_rows(self, collinear=False):
        result=[]
        for i in range(40):
            on=i%2==0
            features=['S:1:1']+(['S:2:1'] if collinear else []) if on else []
            result.append({'kind':'damage','excluded':'','hit_class':'N','patch_bracket':'7.5','source_kind':'player','job':'Dragoon',
                'report':'test','source_id':1,'target_id':2,'player_key':'a','action_id':75,'source_game_id':1,'bonus_percent':None,
                'potency_state':(),'target_game_id':100,'target_job':'Boss','phase':2,'target_state':(),
                'damage_features':features,'amount':1100 if on else 1000})
        return result

    def test_fit_recovers_multiplier_without_using_reported_multiplier(self):
        fit=conditional_fit(self.regression_rows(),'damage','damage_features')
        self.assertAlmostEqual(fit['effects'][0]['conditional_multiplier'],1.1,places=8)
        self.assertEqual(fit['heldout_outside_5pct'],0)

    def test_collinear_buffs_not_claimed_identifiable(self):
        fit=conditional_fit(self.regression_rows(True),'damage','damage_features')
        self.assertEqual(fit['rank'],1)
        self.assertTrue(all(x['conditional_multiplier'] is None for x in fit['effects']))


if __name__=='__main__':unittest.main()
