import unittest

from analyze_composite_hits import barrage_groups, bunshin_pairs


def event(kind, time, source, packet, action, target=9, **extra):
    return (f'{kind}-{source}-{time}-{packet}', dict(type=kind, timestamp=time, sourceID=source,
        packetID=packet, abilityGameID=action, targetID=target, **extra))


class CompositeHitTests(unittest.TestCase):
    def test_barrage_preserves_outcomes_and_each_timestamp(self):
        rows = [event('cast', 100, 1, 20, 7409)] + [event('damage', t, 1, 20, 7409, hitType=c, directHit=d, amount=a)
            for t, c, d, a in ((700, 1, False, 100), (833, 2, False, 160), (966, 1, True, 125))]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertEqual(group['hitCount'], 3)
        self.assertEqual(group['offsetsFromFirstDamageMs'], [0, 133, 266])
        self.assertEqual(group['castToFirstDamageMs'], 600)
        self.assertTrue(group['mixedOutcomes'])
        self.assertEqual([hit['amount'] for hit in group['hits']], [100, 160, 125])

    def test_packet_target_and_life_identity_are_not_merged(self):
        rows = [event('damage', 100, 1, p, 7409, target=t, targetInstance=i, hitType=1)
                for p, t, i in ((20, 9, 1), (20, 9, 2), (20, 10, 1), (21, 9, 1))]
        self.assertEqual(len(barrage_groups({1: {'subType': 'Bard'}}, rows)), 4)

    def test_missing_packet_is_not_fabricated(self):
        self.assertEqual(barrage_groups({1: {'subType': 'Bard'}}, [event('damage', 10, 1, None, 7409)]), [])

    def test_ambiguous_cast_is_retained_without_timing_claim(self):
        rows = [event('cast', 1, 1, 20, 7409), event('cast', 2, 1, 20, 7409), event('damage', 100, 1, 20, 7409)]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertEqual(group['castMatchCount'], 2)
        self.assertIsNone(group['castToFirstDamageMs'])

    def test_absent_cast_target_can_match_exact_packet_source_action(self):
        rows = [event('cast', 1, 1, 20, 7409, target=-1), event('damage', 100, 1, 20, 7409)]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertEqual(group['castMatchCount'], 1)
        self.assertEqual(group['castTargetReported'], -1)

    def test_known_wrong_cast_target_cannot_match(self):
        rows = [event('cast', 1, 1, 20, 7409, target=10), event('damage', 100, 1, 20, 7409)]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertEqual(group['castMatchCount'], 0)

    def test_calculation_and_application_counts_preserve_duplicate_amounts(self):
        rows = [event('cast', 1, 1, 20, 7409)]
        rows += [event('calculateddamage', 1, 1, 20, 7409, amount=100, hitType=1) for _ in range(3)]
        rows += [event('damage', time, 1, 20, 7409, amount=100, hitType=1) for time in (500, 633, 766)]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertTrue(group['calculatedAtOneTime'])
        self.assertTrue(group['calculatedOutcomesMatch'])
        rows.pop()
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertFalse(group['calculatedOutcomesMatch'])

    def test_lethal_second_hit_does_not_fabricate_a_third_application(self):
        rows = [event('calculateddamage', 1, 1, 20, 7409, amount=a, hitType=1) for a in (100, 120, 130)]
        rows += [event('damage', 500, 1, 20, 7409, amount=100, hitType=1, targetResources={'hitPoints': 10}),
                 event('damage', 633, 1, 20, 7409, amount=10, hitType=1, overkill=110, targetResources={'hitPoints': 0})]
        group, = barrage_groups({1: {'subType': 'Bard'}}, rows)
        self.assertEqual(group['hitCount'], 2)
        self.assertEqual(group['hits'][-1]['amount'], 10)
        self.assertEqual(group['hits'][-1]['overkill'], 110)
        self.assertEqual(group['hits'][-1]['targetHp'], 0)
        self.assertEqual(len(group['calculatedHits']), 3)

    def nin_data(self):
        return ({1: {'subType': 'Ninja'}, 2: {'petOwner': 1}}, {2240: 'Spinning Edge', 17413: 'Spinning Edge'}, [
            event('cast', 100, 1, 20, 2240), event('damage', 600, 1, 20, 2240, amount=300, hitType=1),
            event('cast', 180, 2, 21, 17413, sourceInstance=1),
            event('damage', 680, 2, 21, 17413, sourceInstance=1, amount=200, hitType=2)])

    def test_bunshin_uses_owner_and_separate_packet(self):
        group, = bunshin_pairs(*self.nin_data())
        self.assertTrue(group['matchedSingleHits'])
        self.assertTrue(group['differentPackets'])
        self.assertTrue(group['differentOutcome'])
        self.assertEqual(group['damageGapMs'], 80)

    def test_bunshin_does_not_pick_an_arbitrary_parent(self):
        actors, names, events = self.nin_data()
        events.append(event('cast', 150, 1, 22, 2240))
        group, = bunshin_pairs(actors, names, events)
        self.assertEqual(group['parentCandidateCount'], 2)
        self.assertFalse(group['matchedSingleHits'])

    def test_bunshin_changed_target_life_is_not_paired(self):
        actors, names, events = self.nin_data()
        events[0][1]['targetInstance'] = 2
        group, = bunshin_pairs(actors, names, events)
        self.assertFalse(group['matchedSingleHits'])

    def test_kamaitachi_is_not_a_bunshin_weapon_echo(self):
        actors, names, events = self.nin_data()
        names[17413] = 'Phantom Kamaitachi'
        self.assertEqual(bunshin_pairs(actors, names, events), [])


if __name__ == '__main__':
    unittest.main()
