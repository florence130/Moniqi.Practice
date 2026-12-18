"""Exercise the shared field gate with synthetic client receipts for both duty descriptors."""
import copy
import gzip
import json
import runpy
import tempfile
import unittest
from pathlib import Path

module = runpy.run_path(str(Path(__file__).with_name('audit-continuous-pull.py')))
audit, digest = module['audit'], module['digest']
duties = module['load'](module['DUTIES'])


class FieldGateTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name) / 'pull'
        self.root.mkdir()

    def write(self, name, data):
        (self.root / name).write_text(json.dumps(data), encoding='utf-8')

    def run_rows(self):
        (self.root / 'run.jsonl').write_text(''.join(json.dumps(r) + '\n' for r in self.rows), encoding='utf-8')

    def fixture(self, duty):
        self.duty, self.spec = duty, duties[duty]
        self.inn = dict(runtimeId='client', loggedIn=True, state='offline', dutyId='', invincible=False,
                        speed=1, playerAiEnabled=False, practiceJob=dict(effectiveJob=23, effectiveLevel=100, restorationPending=False))
        for name in ('entry.json', 'before-runner-exit.json', 'return.json'):
            self.write(name, self.inn)
        self.write('ready.json', dict(self.inn, dutyId=duty, state='ready', practiceJob=dict(effectiveLevel=self.spec['level'], effectiveJob=23)))
        self.write('selection.json', dict(duty=duty, start=self.spec['entry'], runtimeId='client', job=23, level=self.spec['level']))
        self.write('../installed.json', {'sha256': 'a' * 64})
        with gzip.open(self.root / 'session.log.gz', 'wt') as f:
            f.write('# AnoMech build=' + 'a' * 16 + ' started=synthetic\n')
        self.rows = [dict(runtimeId='client', duty=duty, state='running', phase=self.spec['entry'], elapsed=i * 2,
                          invincible=False, speed=1, playerAiEnabled=True, complete=False, meter={'phase':phase},
                          player=dict(role=0, kind='player', alive=True, hp=10, maxHp=10, x=0, z=0),
                          party=[dict(role=r, alive=True, hp=10, maxHp=10, x=0, z=0) for r in range(1, 8)])
                     for i,phase in enumerate(self.spec['phases'])]
        first = [copy.deepcopy(self.rows[0]) for _ in range(2)]
        first[1]['player']['hp'] = 7
        self.rows[:0] = first
        for i, row in enumerate(self.rows):
            row['elapsed'] = 2 * i
        self.rows[-1]['complete'] = True
        self.run_rows()
        evidence = {}
        for kind in ('reference', 'capture'):
            file = self.root / kind
            file.write_text('synthetic ' + kind, encoding='utf-8')
            evidence[kind] = {'path':kind, 'sha256':digest(file)}
        reviewed = dict(reference='reference', capture='capture', outcome='pass', observation='Synthetic fixture, frame 10')
        checks = {phase:dict.fromkeys(module['PHASE_CHECKS'], reviewed) for phase in self.spec['phases']}
        checks['ending'] = dict.fromkeys(module['ENDING_CHECKS'], reviewed)
        self.review = dict(duty=duty, pluginSha256='a' * 64, runSha256=digest(self.root / 'run.jsonl'), evidence=evidence, checks=checks)
        self.write('review.json', self.review)

    def result(self):
        return audit(self.root, self.duty, self.spec, self.root / 'review.json')

    def test_both_normal_entries(self):
        for duty in duties:
            with self.subTest(duty=duty):
                self.fixture(duty)
                self.assertTrue(self.result()['accepted'])
                self.assertFalse(audit(self.root, duty, self.spec)['accepted'])

    def test_combat_and_progression_failures(self):
        for index, changes, check in ((0, {'phase':'direct P2'}, 'ordinary_entry'),
                                     (1, {'invincible':True}, 'unprotected_autoplay'),
                                     (1, {'speed':2}, 'unprotected_autoplay'),
                                     (1, {'duty':'different'}, 'continuous_run'),
                                     (2, {'elapsed':0}, 'continuous_run'),
                                     (1, {'state':'paused'}, 'continuous_run'),
                                     (3, {'meter':{'phase':'later'}}, 'continuous_phases'),
                                     (1, {'party':[]}, 'eight_alive_through_observed_phases'),
                                     (-1, {'complete':False}, 'duty_completed')):
            with self.subTest(check=check, changes=changes):
                self.fixture('fru')
                self.rows[index].update(changes)
                self.run_rows()
                self.assertFalse(self.result()['checks'][check])

    def test_hp_floor_cannot_pass_on_an_eight_alive_roster(self):
        self.fixture('fru')
        for row in self.rows:
            row['player']['hp'] = 10
        self.run_rows()
        self.assertFalse(self.result()['checks']['party_hp_moves'])

    def test_living_seat_at_or_beyond_eden_boundary(self):
        for x, z in ((20, 0), (21.63913, -4.08884), (None, 0)):
            with self.subTest(x=x):
                self.fixture('fru')
                seat = self.rows[2]['party'][5]
                seat.update(x=x, z=z)
                self.run_rows()
                result = self.result()
                self.assertFalse(result['checks']['living_seats_inside_arena'])
                self.assertEqual(result['boundaryIssues'][0]['role'], seat['role'])

    def test_rolling_logs_require_adjacent_matching_segments_and_keep_late_deaths(self):
        self.fixture('dragonsong')
        first = self.root / 'AnoMech-Debug-20261215-045926-AAAAAA.log.gz'
        last = self.root / 'AnoMech-Debug-20261215-050210-AAAAAA.log.gz'
        (self.root / 'session.log.gz').rename(first)
        def write(path, start, size=0, text='', checksum='a'):
            with gzip.open(path, 'wt', encoding='utf-8') as stream:
                stream.write('# AnoMech build=' + checksum * 16 + ' started=2026-12-15 ' + start + '\n')
                stream.write('x' * size + '\n' + text)
        write(first, '04:45:45')
        write(last, '04:59:26')
        self.assertFalse(self.result()['checks']['installed_build_in_log'])
        write(first, '04:45:45', 10 * 1024 * 1024)
        self.assertTrue(self.result()['accepted'])
        write(last, '04:59:28')
        self.assertFalse(self.result()['checks']['installed_build_in_log'])
        write(last, '04:59:26', checksum='b')
        self.assertFalse(self.result()['checks']['installed_build_in_log'])
        write(last, '04:59:26', text='05:02:03.282 [Game] Kill: OffTank died at (4,0)')
        result = self.result()
        self.assertTrue(result['checks']['installed_build_in_log'])
        self.assertFalse(result['accepted'])
        self.assertEqual(len(result['reportedDeaths']), 1)
        self.assertEqual(len(result['logSha256']), 2)

    def test_death_report_between_healthy_samples(self):
        self.fixture('fru')
        self.rows[-1]['issues'] = ['RunIssue { Time = 10, Description = 学者塔塔露因「绝对零度」倒下了。 }']
        self.run_rows()
        self.assertFalse(self.result()['checks']['eight_alive_through_observed_phases'])

    def test_death_and_cleanup(self):
        self.fixture('dragonsong')
        self.rows[2]['party'][1].update(alive=False, hp=0)
        self.run_rows()
        self.write('return.json', dict(self.inn, invincible=True))
        self.write('before-runner-exit.json', dict(self.inn, dutyId='dragonsong', state='paused'))
        result = self.result()['checks']
        for check in ('eight_alive_through_observed_phases', 'natural_return', 'entry_settings_restored'):
            self.assertFalse(result[check])

    def test_purple_comparison_clips_the_wipe_and_requires_original_hp(self):
        from fru_field_comparison import compare_pull
        from datetime import datetime, timedelta
        start = datetime.fromisoformat('2026-12-07T23:59:30+09:00')
        def sample(seconds, total, hp_loss):
            return dict(time=(start + timedelta(seconds=seconds)).isoformat(),
                        meter=dict(phase='Usurper', seconds=seconds, rows=[
                            dict(role=r, job={1: 25, 2: 24, 3: 31, 4: 27}.get(r, 23), player=r == 5, damage=total if r == 2 else 0)
                            for r in range(8)]), boss=[dict(maxHp=25151231, hp=25151231-hp_loss)],
                        player=dict(alive=True), party=[dict(alive=True) for _ in range(7)])
        rows = [sample(0, 0, 0), sample(49, 100, 100), sample(51, 120, 100),
                sample(100, 200, 200), sample(150, 300, 300)]
        log = self.root/'session.log.gz'
        with gzip.open(log, 'wt') as stream:
            stream.write('23:59:30.000 [spawn] BNpcBase 17823 NameId 12809 LayoutId=0xA55BF8 original\n'
                         '23:59:31.000 [EnemyAction] Cast: Glare (25859) by RegenHealer from (0,0)\n'
                         '00:01:07.002 [EdenPlayerInput] action=7402 target=4000FE01 status=572 allowed=True range=0 recast=0.00/0.00 distance=3.0\n'
                         '00:01:07.003 [EdenPlayerInput] action=7402 target=4000FE01 status=572 allowed=True range=0 recast=0.00/0.00 distance=3.0\n'
                         '00:01:08.001 [EnemyAction] Resolve: Banish at (0,0) rot=0 -- 1 target(s): CasterDps\n'
                         '00:01:10.020 [EnemyAction] Resolve: Banish at (0,0) rot=0 -- 2 target(s): MainTank, MeleeDpsA\n'
                         '00:01:10.050 [EnemyAction] Resolve: Banish at (0,0) rot=0 -- 3 target(s): OffTank, MeleeDpsA, MeleeDpsB\n'
                         '00:01:10.100 [EnemyAction] Resolve: Cure at (0,0) rot=0 -- 1 target(s): MeleeDpsA\n'
                         '00:01:11.000 [Game] Kill: MeleeDpsA died at (0,0) -- Banish (had vuln up debuff)\n')
        report = compare_pull(rows, ['Usurper'], log)
        checks = report['playerInputReview']['rejected']
        self.assertEqual([(r['action'], r['status'], r['observations'], r['observedPresses']) for r in checks], [(7402, 572, 2, 0)])
        self.assertIn('Banish', report['firstLoggedDeath'])
        hits = report['sameNamedHitListsWithinTwoSecondsBeforeFirstDeath']
        self.assertEqual([len(hit['recipients']) for hit in hits], [2, 3])
        self.assertTrue(all(hit['includesFirstDeathSeat'] for hit in hits))
        result = report['phases']['Usurper']
        first, second = result['windows']
        self.assertEqual(result['lastLivingOriginalSample']['hp'], 25151231 - 200)
        self.assertEqual(result['lastOriginalSample']['hp'], 25151231 - 300)
        self.assertEqual([first['end'],second['end']], [49,100])
        self.assertEqual(first['seats'][2]['offensiveStarts'], 1)
        self.assertEqual(second['seats'][2]['damage'], 100)
        self.assertEqual(first['seats'][0]['reference'][0]['report'], 'C1Y9VvW428GtJ3XA')
        self.assertEqual(first['seats'][3]['reference'][0]['sources'], [486, 490])
        early = {r['report']: r['damage'] for r in first['seats'][1]['reference']}
        later = {r['report']: r['damage'] for r in second['seats'][1]['reference']}
        self.assertIn('GMxPBKn1RCQrJ3tZ', early)
        self.assertNotIn('GMxPBKn1RCQrJ3tZ', later)  # First reference death at +61.648s.
        self.assertEqual(set(later), {'Xpqb86vnPL79HRAz'})
        self.assertEqual(result['matchedTotal']['seats'][1]['referenceMedian'],
                         early['Xpqb86vnPL79HRAz'] + later['Xpqb86vnPL79HRAz'])
        smn, = first['seats'][4]['reference']
        self.assertEqual((smn['report'], smn['fight'], smn['source']), ('FKVa9BvTmtxWDjzC', 1, 5))
        self.assertEqual(smn['sources'], [5, 12, 13, 17, 18, 24, 28, 33])
        # Independently summed owner and owned pet packets through +49s, then +100s.
        self.assertEqual(smn['damage'], 513613 + 203289)
        self.assertEqual(result['matchedTotal']['seats'][4]['referenceMedian'], 1166881 + 463104)
        self.assertEqual(result['lastOriginalSample']['seconds'], 150)
        self.assertEqual(result['matchedTotal']['seats'][2]['damage'], 200)
        self.assertIn('fractionOfJobMedians', result['matchedTotal'])
        uncovered = copy.deepcopy(rows)
        for row in uncovered:
            row['meter']['rows'][4]['job'] = 21
        partial = compare_pull(uncovered, ['Usurper'], log)['phases']['Usurper']
        self.assertIn('unavailable', partial['windows'][0]['seats'][4])
        self.assertNotIn('fractionOfJobMedians', partial['matchedTotal'])
        # A different actor with the same maximum HP cannot extend the comparison.
        for row in rows:
            row['boss'][0]['id'] = 'actor:4000FE01'
        rows[3]['boss'][0]['id'] = 'actor:4000FE0A'
        with gzip.open(log, 'wt') as stream:
            stream.write('23:59:30.000 [spawn] BNpcBase 17823 LayoutId=0xA55BF8 -> index 1, entity 0x4000FE01, pos (0,0)\n')
        rows[-1]['issues'] = ['RunIssue { Description = 忍者倒下了。 }']
        result = compare_pull(rows, ['Usurper'], log)['phases']['Usurper']
        self.assertEqual(result['matchedTotal']['throughSeconds'], 49)

    def test_field_joint_originals_and_separate_limit_break(self):
        from fru_field_comparison import compare_pull
        from datetime import datetime, timedelta
        start = datetime.fromisoformat('2026-12-08T00:00:00+09:00')
        def sample(phase, seconds, bosses, damage, lb=0):
            meter = [dict(role=i, job=27 if i == 5 else 23, player=i == 5, damage=damage if i == 5 else 0) for i in range(8)]
            if lb:
                meter.append(dict(role=8, job=0, player=False, damage=lb))
            return dict(time=(start + timedelta(seconds=seconds)).isoformat(),
                        meter=dict(phase=phase, seconds=seconds, rows=meter), boss=bosses,
                        player=dict(alive=True), party=[dict(alive=True) for _ in range(7)])
        def boss(actor, maximum, damage):
            return dict(id='actor:' + actor, maxHp=maximum, hp=maximum-damage)
        twins = [boss('44', 11943869, 40), boss('55', 11943869, 60)]
        rows = [sample('Both', 0, twins, 0), sample('Both', 40, twins, 100),
                sample('Both', 50, [twins[0], boss('66', 11943869, 90)], 130),
                sample('Pandora', 60, [boss('77', 48541857, 1250)], 250, 1000),
                sample('Pandora', 61, [boss('77', 48541857, 1250)], 360, 1000)]
        log = self.root/'session.log.gz'
        with gzip.open(log, 'wt') as stream:
            for npc, layout, actor in [(17833, 'A55C01', '44'), (17835, 'A55C02', '55'), (17839, 'A55C06', '77')]:
                stream.write(f'00:00:00.000 [spawn] BNpcBase {npc} NameId 1 LayoutId=0x{layout} -> entity 0x{actor}, pos 0\n')
        result = compare_pull(rows, ['Both', 'Pandora'], log)['phases']
        self.assertEqual(result['Both']['matchedTotal']['throughSeconds'], 40)
        self.assertEqual(result['Both']['lastOriginalSample']['targets'], {'actor:44': 11943829, 'actor:55': 11943809})
        self.assertEqual(result['Pandora']['matchedTotal']['throughSeconds'], 60)
        self.assertEqual(result['Pandora']['matchedTotal']['seats'][5]['damage'], 250)
        self.assertEqual(len(result['Pandora']['matchedTotal']['seats']), 8)
        self.assertEqual(result['Both']['matchedTotal']['seats'][5]['referenceMedian'], 1350891)
        self.assertEqual(result['Pandora']['matchedTotal']['seats'][5]['referenceMedian'], 1687349)
        self.assertIn('unavailable', compare_pull(rows, ['Both'], None)['phases']['Both'])
        self.assertNotIn('firstZeroHpWithEightAlive', result['Pandora'])
        prefix_log = self.root/'checkpoint.log.gz'
        direct = [sample('Pandora', 0, [boss('77', 48541857, 0)], 0), rows[3]]
        with gzip.open(prefix_log, 'wt', encoding='utf-8') as stream:
            stream.write('23:59:58.000 [spawn] BNpcBase 17839 NameId 1 LayoutId=0xA55C06 -> entity 0x77, pos 0\n'
                         '23:59:58.100 Starting Futures Rewritten — Futures Rewritten (Pandora practice) (Local)\n'
                         '23:59:59.000 [Game] Kill: MeleeDpsA died at (0,0) -- stale\n')
        direct_report = compare_pull(direct, ['Pandora'], prefix_log)
        self.assertIsNone(direct_report['firstLoggedDeath'])
        self.assertEqual(direct_report['phases']['Pandora']['lastLivingOriginalSample']['entity'], 'actor:77')
        with gzip.open(prefix_log, 'at', encoding='utf-8') as stream:
            stream.write('23:59:59.100 Starting Futures Rewritten — Futures Rewritten (Both practice) (Local)\n')
        self.assertNotIn('lastLivingOriginalSample', compare_pull(direct, ['Pandora'], prefix_log)['phases']['Pandora'])

        false_zero = sample('Pandora', 259, [boss('77', 48541857, 48541857)], 1)
        zero = sample('Pandora', 260, [boss('77', 48541857, 48541857)], 48540857, 1000)
        tail = sample('Pandora', 265, [], 48540857, 1000)
        rows.extend([false_zero, zero, tail])
        with gzip.open(log, 'at', encoding='utf-8') as stream:
            stamp = lambda seconds: (start + timedelta(seconds=seconds)).strftime('%H:%M:%S.%f')[:12]
            stream.write(f'{stamp(261)} [Chat] 阶段练习完成。\n')
            stream.write(f'{stamp(262)} 阶段练习完成。\n')
        ending = compare_pull(rows, ['Both', 'Pandora'], log)
        self.assertEqual(ending['phases']['Pandora']['firstZeroHpWithEightAlive']['time'], zero['time'])
        self.assertEqual(ending['completionAnnouncements'], [dict(time=(start + timedelta(seconds=262)).isoformat(),
                                                                  message='阶段练习完成。')])

    def test_samurai_fatebreaker_reference_at_field_cutoff(self):
        from fru_field_comparison import compare_pull
        from datetime import datetime, timedelta
        start = datetime.fromisoformat('2026-12-08T23:23:37+09:00')
        def sample(seconds):
            loss = 1862054 if seconds else 0
            return dict(time=(start + timedelta(seconds=seconds)).isoformat(), meter=dict(phase='Fatebreaker',
                        seconds=seconds, rows=[dict(role=r, job=34 if r == 5 else 23, player=r == 5,
                        damage=loss if r == 5 else 0) for r in range(8)]),
                        boss=[dict(id='actor:1', maxHp=22289071, hp=22289071-loss)],
                        player=dict(alive=True), party=[dict(alive=True) for _ in range(7)])
        result = compare_pull([sample(0), sample(94.814186)], ['Fatebreaker'], None)['phases']['Fatebreaker']
        seat = result['windows'][0]['seats'][5]
        self.assertEqual(seat['referenceMedian'], 2057300)
        self.assertEqual([(r['report'], r['fight'], r['source']) for r in seat['reference']], [('fPyXTMpnhGbxZ3AD', 10, 1047)])

    def test_reference_identity_across_a_party_death_cutoff(self):
        from fru_field_comparison import full_window_reference_median
        first = dict(report='A', fight=5, source=10, damage=100)
        other = dict(report='B', fight=5, source=10, damage=50)
        later = dict(other, damage=40)
        self.assertEqual(full_window_reference_median([[first, other], [later]]), 90)
        self.assertIsNone(full_window_reference_median([[first], [later]]))

    def test_fault_in_same_build_log(self):
        self.fixture('fru')
        with gzip.open(self.root / 'session.log.gz', 'at') as f:
            f.write('[FruParty] Both action 7393: Expected exact shield 0 HP\n')
        self.assertFalse(self.result()['checks']['no_recorded_settlement_or_tick_faults'])

    def test_artifact_identity_and_phase_specific_review(self):
        self.fixture('fru')
        del self.review['checks']['Oracle']['music_and_sound']
        self.write('review.json', self.review)
        self.assertEqual(self.result()['missingReview'], {'Oracle':['music_and_sound']})
        for key in ('pluginSha256', 'runSha256', 'duty'):
            self.write('review.json', dict(self.review, **{key:'other'}))
            self.assertIn('ending', self.result()['missingReview'])
        self.write('review.json', self.review)
        (self.root / 'capture').write_text('changed', encoding='utf-8')
        self.assertFalse(self.result()['accepted'])


if __name__ == '__main__':
    unittest.main()
