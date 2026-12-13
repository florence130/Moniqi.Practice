import copy
import unittest

from analyze_bunshin_timing import audit, summarize


def fixture():
    actors={1:{'subType':'Ninja'},2:{'petOwner':1}}
    names={2240:'Spinning Edge',17413:'Spinning Edge',1001954:'Bunshin'}
    events=[]
    for source,packet,action,cast,damage,amount in ((1,20,2240,100,650,300),(2,21,17413,188,738,170)):
        for kind,time in (('cast',cast),('calculateddamage',cast),('damage',damage)):
            event=dict(type=kind,timestamp=time,sourceID=source,targetID=9,packetID=packet,abilityGameID=action)
            if source==2:event['sourceInstance']=1
            if kind!='cast':event.update(amount=amount,hitType=1)
            events.append((f'{source}:{kind}',event))
    return actors,names,events


class BunshinTimingTests(unittest.TestCase):
    def test_calculation_is_not_delayed_until_parent_damage(self):
        row,=audit(*fixture())
        self.assertEqual(row['timingStatus'],'observed-log-clocks')
        self.assertEqual(row['intervalsMs']['ownerCastToPetCalculation'],88)
        self.assertEqual(row['intervalsMs']['petCalculationToDamage'],550)
        self.assertEqual(row['intervalsMs']['ownerDamageToPetCalculation'],-462)
        self.assertEqual(summarize([row])['overall']['petCalculationBeforeOwnerDamage'],1)

    def test_missing_or_ambiguous_calculation_is_not_filled_from_cast(self):
        for duplicate in (False,True):
            actors,names,events=fixture()
            calc=next(e for ref,e in events if ref=='2:calculateddamage')
            if duplicate:events.append(('duplicate',copy.deepcopy(calc)))
            else:events=[(ref,e) for ref,e in events if ref!='2:calculateddamage']
            row,=audit(actors,names,events)
            self.assertEqual(row['timingStatus'],'unresolved')
            self.assertNotIn('intervalsMs',row)

    def test_wrong_packet_target_life_outcome_or_amount_cannot_match(self):
        for field,value in [('packetID',99),('targetID',10),('sourceInstance',2),('targetInstance',2),('hitType',2),('directHit',True),('amount',171),('timestamp',739)]:
            actors,names,events=fixture()
            next(e for ref,e in events if ref=='2:calculateddamage')[field]=value
            row,=audit(actors,names,events)
            self.assertEqual(row['timingStatus'],'unresolved',field)

    def test_owner_target_or_pet_death_disqualifies_timing(self):
        for actor in (1,2,9):
            actors,names,events=fixture()
            events.append(('death',dict(type='death',timestamp=200,targetID=actor)))
            row,=audit(actors,names,events)
            self.assertEqual(row['timingStatus'],'unresolved')
            self.assertEqual(row['deathRefs'],['death'])

    def test_reused_owner_cast_is_not_two_accepted_shadows(self):
        actors,names,events=fixture()
        for ref,event in list(events):
            if event['sourceID']==2:
                events.append(('extra:'+ref,dict(event,packetID=22,timestamp=event['timestamp']+10)))
        rows=audit(actors,names,events)
        self.assertEqual(len(rows),2)
        self.assertEqual(summarize(rows)['accepted'],0)

    def test_status_boundaries_preserve_identity_without_claiming_buff_eligibility(self):
        actors,names,events=fixture()
        events.append(('stack',dict(type='removebuffstack',timestamp=100,targetID=1,sourceID=1,abilityGameID=1001954,stack=4)))
        events.append(('unrelated',dict(type='applybuff',timestamp=200,targetID=99,abilityGameID=1001954)))
        row,=audit(actors,names,events)
        transition,=row['boundaryTransitions']
        self.assertEqual(transition['ref'],'stack')
        self.assertEqual(transition['stack'],4)
        self.assertEqual(transition['windows'],['between-calculations-inclusive'])

    def test_duplicate_pointers_fail_instead_of_overwriting_evidence(self):
        actors,names,events=fixture();events.append(events[0])
        with self.assertRaises(ValueError):audit(actors,names,events)


if __name__=='__main__':unittest.main()
