import copy
import unittest
from analyze_smn_stat_context import base_interval,collect,invert_party


class SmnStatContextTests(unittest.TestCase):
    def fixture(self):
        report=dict(masterData=dict(actors=[dict(id=1,subType='Summoner'),dict(id=2,subType='Pet',petOwner=1)],
            abilities=[dict(gameID=1002703,name='Searing Light'),dict(gameID=1002586,name="Death's Design"),
                       dict(gameID=1000049,name='Medicated')]),fights=[dict(phaseTransitions=[dict(id=3,startTime=0)])])
        shared=dict(sourceID=2,sourceInstance=1,targetID=9,targetInstance=1,packetID=11,abilityGameID=7428,
                    amount=3500,hitType=1)
        events=[('ci',dict(type='combatantinfo',timestamp=0,sourceID=1,auras=[])),
                ('calc',dict(shared,type='calculateddamage',timestamp=1000)),
                ('hit',dict(shared,type='damage',timestamp=2025))]
        return report,events

    def row(self,report,events):
        return collect(report,sorted(events,key=lambda x:x[1]['timestamp']),1)[0]

    def test_party_inverse_preserves_floor_and_impossible_totals(self):
        self.assertEqual([2602],invert_party(2732,5))
        self.assertEqual([2590],invert_party(2719,5))
        self.assertEqual([],invert_party(104,5))
        self.assertEqual([2732],invert_party(2732,0))
        with self.assertRaises(ValueError):invert_party(2732,6)

    def test_integer_base_interval_includes_floor_boundaries(self):
        # floor(101*.95)=95, so amount95 does not rule out base101.
        self.assertEqual([100,101],base_interval([95,105]))
        self.assertEqual([100,102],base_interval([96,105]))
        self.assertIsNone(base_interval([]))

    def test_parser_multiplier_never_controls_admission_or_amount(self):
        report,events=self.fixture();first=self.row(report,events)
        events[1][1]['multiplier']=99
        events[0][1]['simulatedCrit']=.99
        self.assertEqual(first,self.row(report,events))
        self.assertEqual([],first['exclusions'])
        self.assertEqual('hit',first['applicationRef'])

    def test_owner_potion_blocks_without_fabricating_pet_buff(self):
        report,events=self.fixture()
        events.append(('buff',dict(type='applybuff',sourceID=1,targetID=1,abilityGameID=1000049,timestamp=10)))
        row=self.row(report,events)
        self.assertIn('owner:Medicated',row['exclusions'])
        self.assertEqual([],row['petAuras'])

    def test_pet_instances_do_not_share_live_buffs(self):
        report,events=self.fixture()
        events.append(('buff',dict(type='applybuff',sourceID=1,targetID=2,targetInstance=2,abilityGameID=1002703,timestamp=10)))
        self.assertEqual([],self.row(report,events)['exclusions'])
        events[-1][1]['targetInstance']=1
        self.assertIn('pet:damage_or_variable_buff:1002703',self.row(report,events)['exclusions'])

    def test_other_players_personal_target_debuff_is_not_pet_damage_buff(self):
        report,events=self.fixture()
        events.append(('buff',dict(type='applydebuff',sourceID=3,targetID=9,targetInstance=1,abilityGameID=1002586,timestamp=10)))
        self.assertEqual([],self.row(report,events)['exclusions'])
        events[-1][1].pop('sourceID')
        self.assertIn('target:damage_or_variable_buff:1002586',self.row(report,events)['exclusions'])

    def test_duplicate_or_changed_application_is_not_accepted(self):
        for variant in ('duplicate','target_life','direct'):
            report,events=self.fixture()
            if variant=='duplicate':events.append(('copy',copy.deepcopy(events[-1][1])))
            elif variant=='target_life':events[-1][1]['targetInstance']=2
            else:events[-1][1]['directHit']=True
            self.assertIn('no_unique_confirmed_application',self.row(report,events)['exclusions'])

    def test_transition_boundary_excluded_even_when_buff_removed(self):
        report,events=self.fixture()
        events.extend([('buff',dict(type='applybuff',sourceID=1,targetID=2,targetInstance=1,abilityGameID=1002703,timestamp=10)),
                       ('remove',dict(type='removebuff',sourceID=1,targetID=2,targetInstance=1,abilityGameID=1002703,timestamp=950))])
        row=self.row(report,events)
        self.assertEqual([],row['petAuras'])
        self.assertIn('damage_buff_transition_100ms',row['exclusions'])

    def test_phase_crit_and_unknown_status_remain_excluded(self):
        report,events=self.fixture();report['fights'][0]['phaseTransitions'][0]['id']=1
        events[1][1]['hitType']=2;events[2][1]['hitType']=2
        events.append(('unknown',dict(type='applybuff',sourceID=1,targetID=2,targetInstance=1,abilityGameID=1999999,timestamp=10)))
        exclusions=self.row(report,events)['exclusions']
        self.assertIn('not_ordinary_hit',exclusions);self.assertIn('nonbaseline_phase',exclusions)
        self.assertIn('pet:unclassified:1999999:1999999',exclusions)


if __name__=='__main__':unittest.main()
