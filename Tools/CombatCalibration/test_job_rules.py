import json
import unittest
from action_contracts import extract_contract
from buff_context import Context, cast_strengths
from job_rules import normalize, card_percent
from analyze_known_jobs import reference_exclusion


def event(aid, ts, src=1, kind='cast', **extra):
    return (str(ts), dict(type=kind, timestamp=ts, sourceID=src, abilityGameID=aid, **extra))


class BuffContextTests(unittest.TestCase):
    def test_initial_coda_unknown_then_reset_makes_single_song_known(self):
        casts=cast_strengths([event(114,0),event(25785,100),event(116,200),event(25785,300)])
        self.assertIsNone(casts[1,'radiant'][0][1])
        self.assertEqual(casts[1,'radiant'][1][1],2)

    def test_three_distinct_songs_not_three_repeated_casts(self):
        full=cast_strengths([event(114,0),event(116,1),event(3559,2),event(25785,3)])
        repeat=cast_strengths([event(114,0),event(114,1),event(114,2),event(25785,3)])
        self.assertEqual(full[1,'radiant'][0][1],6)
        self.assertIsNone(repeat[1,'radiant'][0][1])

    def test_death_does_not_preserve_coda_history(self):
        casts=cast_strengths([event(25785,0),event(114,1),event(0,2,kind='death',targetID=1),event(25785,3)])
        self.assertIsNone(casts[1,'radiant'][1][1])

    def test_dance_variants_are_sourced_not_assumed_maximum(self):
        casts=cast_strengths([event(16191,0),event(16192,1),event(16193,2),event(16196,3)])
        self.assertEqual([x[1] for x in casts[1,'standard']],[2,5])
        self.assertEqual([x[1] for x in casts[1,'technical']],[1,5])

    def test_context_does_not_use_future_removed_or_expired_buff(self):
        c=Context({'records':{'r|1|None|1001822|2':[[100,5,'grant','cast'],[300,None,'remove','cast']]}})
        row={'report':'r','source_id':'1','timestamp':'99'}
        self.assertIsNone(c.resolve(row,'source',1001822,2))
        row['timestamp']='100';self.assertEqual(c.resolve(row,'source',1001822,2)[1],5)
        row['timestamp']='301';self.assertIsNone(c.resolve(row,'source',1001822,2)[1])
        row['timestamp']='20301';self.assertIsNone(c.resolve(row,'source',1001822,2))


class JobRuleTests(unittest.TestCase):
    def row(self,job='Dragoon',aid=87,kind='damage',source=(),target=(),amount=13200):
        return dict(job=job,action_id=str(aid),kind=kind,source_id='1',source_auras=json.dumps(source),
                    target_auras=json.dumps(target),amount=str(amount),report='r',timestamp='100')

    def normalized(self,row,names=None,contract=None,context=None):
        value,unknown=normalize(row,names or {},context or Context({'records':{}}),contract or {})
        self.assertEqual(unknown,[])
        return value

    def test_role_cards(self):
        self.assertEqual(card_percent(1003887,'Paladin'),6)
        self.assertEqual(card_percent(1003887,'WhiteMage'),3)
        self.assertEqual(card_percent(1003889,'BlackMage'),6)

    def test_self_embolden_magic_and_party_buff_have_different_scopes(self):
        row=self.row('RedMage',source=[(1001239,1,1)],amount=11000)
        self.assertEqual(self.normalized(row,contract={'resolved_description':'魔法攻击'})['amount'],10000)
        self.assertEqual(self.normalized(row,contract={'resolved_description':'物理攻击'})['amount'],11000)
        row['source_auras']='[[1001297,2,1]]';row['amount']='10500'
        self.assertEqual(self.normalized(row)['amount'],10000)

    def test_personal_target_debuff_is_not_party_debuff(self):
        row=self.row('Reaper',target=[(1002586,2,1)],amount=11000)
        self.assertEqual(self.normalized(row)['amount'],11000)
        row['target_auras']='[[1002586,1,1]]'
        self.assertEqual(self.normalized(row)['amount'],10000)
        row['target_auras']='[[1002586,null,1]]'
        self.assertIn('personal_debuff_source_unknown',normalize(row,{},None,{})[1])

    def test_radiant_source_marker_is_not_counted_twice(self):
        row=self.row('Bard',source=[(1002722,1,1),(1002964,1,1)],amount=10600)
        context=Context({'records':{'r|1|None|1002964|1':[[90,6,'grant','cast']]}})
        value=self.normalized(row,context=context)
        self.assertEqual(value['amount'],10000);self.assertEqual(len(value['rules']),1)

    def test_healing_spell_buff_does_not_modify_ability(self):
        row=self.row('WhiteMage',120,'healing',[(1001872,1,1)],amount=12000)
        self.assertEqual(self.normalized(row)['amount'],10000)
        row['action_id']='3571' # Assize is an ability.
        self.assertEqual(self.normalized(row)['amount'],12000)

    def test_healing_received_buff_belongs_on_target_and_overheal_is_not_added_again(self):
        row=self.row('WhiteMage',120,'healing',target=[(1002622,2,1)],amount=12000)
        row['overheal']='9000'
        self.assertEqual(self.normalized(row)['amount'],10000)
        row['source_auras']=row['target_auras'];row['target_auras']='[]'
        self.assertEqual(self.normalized(row)['amount'],12000)

    def test_thrill_trait_enhances_received_healing_abilities_too(self):
        row=self.row('WhiteMage',3571,'healing',target=[(1000087,2,1)],amount=12000)
        self.assertEqual(self.normalized(row)['amount'],10000)

    def test_guaranteed_hit_rate_state_not_divided_as_damage_buff(self):
        row=self.row('Machinist',2873,source=[(1000851,1,1),(1000786,2,1)],amount=10000)
        value=self.normalized(row,{'1000851':'Reassembled','1000786':'Battle Litany'})
        self.assertIn('rate:1000786:1',value['potency_state']);self.assertEqual(value['amount'],10000)

    def test_unknown_and_duplicate_buffs_are_rejected(self):
        row=self.row(source=[(999999,1,1)])
        self.assertTrue(normalize(row,{},None,{})[1])
        row['source_auras']='[[1000076,1,1],[1000076,2,1]]'
        self.assertIn('ambiguous_stacking:1000076',normalize(row,{},None,{})[1])

    def test_parser_multiplier_never_becomes_a_normalization_input(self):
        row=self.row(source=[(1000076,1,1)],amount=12500);row['multiplier']='99.99'
        self.assertEqual(self.normalized(row)['amount'],10000)

    def test_joint_critical_direct_phrase_and_conditional_guarantee(self):
        row={'Id':34678,'Name':'hammer','Fields':{},'DescriptionMacro':'威力：540<br>该技能必定暴击并且直击'}
        c=extract_contract(row,'Pictomancer')
        self.assertTrue(c['guaranteed_critical_text']);self.assertTrue(c['guaranteed_direct_text'])
        self.assertFalse(c['conditional_guarantee_text'])
        row['DescriptionMacro']='威力：120<br>“魔猿身形”中追加效果：攻击必定暴击'
        self.assertTrue(extract_contract(row,'Monk')['conditional_guarantee_text'])

    def test_pet_ground_dot_and_multi_hit_are_not_single_direct_formula_rows(self):
        c={'job':'Ninja','source_unlock_level':90,'kind':'ability','potency_clauses':[{'label':'威力','value':180}],
           'unresolved_conditions':[]}
        for text,reason in [('产生伤害区域','periodic_or_variable_potency'),
                            ('自身的分身对目标发动攻击','pet_or_clone_requires_separate_formula'),
                            ('对目标发动连续3次物理攻击','multi_hit_requires_packet_contract')]:
            self.assertEqual(reference_exclusion(dict(c,resolved_description=text)),reason)


if __name__=='__main__':unittest.main()
