import unittest
from analyze_dsr import single_capture, application_matches, drg90_baseline, interval


class AuditTests(unittest.TestCase):
    def test_only_repeated_whole_capture_is_removed(self):
        self.assertEqual(single_capture(['a', 'a', 'b', 'a', 'a', 'b']), (['a', 'a', 'b'], True))
        self.assertEqual(single_capture(['a', 'b', 'a', 'c']), (['a', 'b', 'a', 'c'], False))
        self.assertEqual(single_capture(['a', 'a', 'b']), (['a', 'a', 'b'], False))

    def test_application_matching_preserves_actor_instances_and_amount(self):
        calc = dict(sourceID=3, packetID=8, abilityGameID=75, targetID=10, targetInstance=2, timestamp=100, amount=500)
        hit = dict(calc, timestamp=600)
        self.assertEqual(application_matches(calc, [(7, hit)]), [(7, hit)])
        for mutation in (dict(targetInstance=1), dict(sourceID=9), dict(amount=499), dict(timestamp=99), dict(timestamp=10101)):
            self.assertEqual(application_matches(calc, [(7, dict(hit, **mutation))]), [])
        self.assertEqual(application_matches(dict(calc, packetID=None), [(7, hit)]), [])

    def test_ambiguous_duplicate_applications_remain_ambiguous(self):
        calc = dict(sourceID=3, packetID=8, abilityGameID=75, targetID=10, timestamp=100, amount=500)
        hit = dict(calc, timestamp=600)
        self.assertEqual(len(application_matches(calc, [(7, hit), (9, hit)])), 2)

    def test_integer_baseline_vectors(self):
        # Hand-expanded factors: AP1217/100, DET1066/1000, WD164/100.
        self.assertEqual(drg90_baseline(400, 2625, 1291), 8509)
        self.assertEqual(drg90_baseline(400, 2758, 1600), 9172)
        self.assertEqual(drg90_baseline(400, 2626, 2400), 9172)

    def test_roll_interval_can_reject_incompatible_samples(self):
        self.assertEqual(interval([95, 105]), [100, 100])
        low, high = interval([90, 110])
        self.assertGreater(low, high)


if __name__ == '__main__':
    unittest.main()
