import copy
import unittest

from analyze_smn_pet_timing import audit_events, auto_sequences


class SummonerTimingTests(unittest.TestCase):
    def fixture(self, action=7428, parent=7427):
        actors={1:dict(subType='Summoner'),2:dict(subType='Pet',petOwner=1)}
        common=dict(sourceID=2,sourceInstance=3,targetID=10,targetInstance=1,packetID=51,
                    abilityGameID=action,amount=2345,hitType=1,directHit=False)
        events=[('owner',dict(common,type='cast',sourceID=1,sourceInstance=1,packetID=50,abilityGameID=parent,timestamp=1000)),
                ('pet',dict(common,type='cast',timestamp=4000)),
                ('calc',dict(common,type='calculateddamage',timestamp=4000)),
                ('damage',dict(common,type='damage',timestamp=4650))]
        return actors,events

    def test_exact_pair_preserves_calculation_and_application_clocks(self):
        rows=audit_events(*self.fixture());row=rows[0]
        self.assertEqual((650,3000,3650),(row['calculationToApplicationMs'],row['parentToCalculationMs'],row['parentToApplicationMs']))
        self.assertEqual('calc',row['calculation']['ref']);self.assertEqual('damage',row['application']['ref'])

    def test_other_pet_owner_never_enters_summoner_sample(self):
        actors,events=self.fixture();actors[1]['subType']='Ninja'
        self.assertEqual([],audit_events(actors,events))

    def test_missing_packet_or_wrong_target_life_never_pairs(self):
        for field,value in [('packetID',None),('targetInstance',2),('sourceInstance',4),('targetID',11),('amount',2344),('hitType',2)]:
            actors,events=self.fixture();events[-1][1][field]=value
            self.assertIsNone(audit_events(actors,events)[0]['application'],field)

    def test_duplicate_calculations_or_applications_remain_unresolved(self):
        for index in (2,3):
            actors,events=self.fixture();events.append(copy.deepcopy(events[index]))
            self.assertTrue(all(r['application'] is None for r in audit_events(actors,events)))

    def test_ambiguous_parent_is_not_chosen_by_nearest_time(self):
        actors,events=self.fixture();extra=copy.deepcopy(events[0][1]);extra['timestamp']=1200
        events.append(('other-owner-command',extra));row=audit_events(actors,events)[0]
        self.assertEqual(2,row['parentCandidates']);self.assertIsNone(row['parentCastRef'])

    def test_owner_death_retires_inferred_summon_window(self):
        actors,events=self.fixture();events.append(('dead',dict(type='death',targetID=1,timestamp=2000)))
        self.assertIsNone(audit_events(actors,events)[0]['parentCastRef'])

    def test_commanded_attack_requires_original_target_but_auto_can_retarget(self):
        for action,parent,expected in [(7428,7427,True),(7449,7429,False)]:
            actors,events=self.fixture(action,parent);events[0][1]['targetID']=12
            self.assertEqual(expected,audit_events(actors,events)[0]['parentCastRef'] is not None)

    def test_explicitly_missing_command_target_is_distinct_from_a_wrong_target(self):
        actors,events=self.fixture(7449,7429);events[0][1]['targetID']=-1
        self.assertEqual('owner',audit_events(actors,events)[0]['parentCastRef'])

    def test_negative_or_out_of_window_application_never_pairs(self):
        for time in (3999,14001):
            actors,events=self.fixture();events[-1][1]['timestamp']=time
            self.assertIsNone(audit_events(actors,events)[0]['application'])

    def test_auto_sequence_uses_calculation_not_damage_spacing(self):
        actors,events=self.fixture()
        for index in range(1,4):
            for ref,event in copy.deepcopy(events[1:4]):
                event['packetID']+=index;event['timestamp']+=index*3160
                if event['type']=='damage':event['timestamp']+=index*10
                events.append((ref+str(index),event))
        rows=audit_events(actors,events);sequences=auto_sequences(rows)
        self.assertEqual(1,len(sequences));self.assertEqual(4,sequences[0]['calculatedActions'])
        self.assertEqual([3160]*3,sequences[0]['calculationIntervalsMs'])

    def test_same_packet_second_target_is_not_an_extra_auto(self):
        actors,events=self.fixture()
        for ref,event in copy.deepcopy(events[1:]):
            event['targetID']=11;events.append((ref+'-other-target',event))
        self.assertEqual(1,auto_sequences(audit_events(actors,events))[0]['calculatedActions'])


if __name__=='__main__':unittest.main()
