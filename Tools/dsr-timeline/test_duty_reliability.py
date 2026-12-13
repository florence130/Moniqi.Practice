from contextlib import redirect_stdout
import importlib.util
import io
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch


spec = importlib.util.spec_from_file_location('checkpoints', Path(__file__).with_name('check-duty-checkpoints.py'))
checkpoints = importlib.util.module_from_spec(spec)
spec.loader.exec_module(checkpoints)

summon_spec = importlib.util.spec_from_file_location('summon_field', Path(__file__).with_name('check-summoner-field.py'))
summon_field = importlib.util.module_from_spec(summon_spec)
summon_spec.loader.exec_module(summon_field)


def observation(name, entry, cleared, margin=None):
    phases = list(checkpoints.PHASE_CHECKS) if entry == checkpoints.CONTINUOUS else ['P7']
    checks = {gate: True for phase in phases for gate in checkpoints.PHASE_CHECKS[phase]}
    checks.update({'P3 survived Final Chorus with all three shields': True, 'P7 duty complete': cleared,
                   'continuous clear': cleared and entry == checkpoints.CONTINUOUS})
    return dict(run=name, entry=entry, phases=phases, firstFailure=None, firstIssue=None, modelFaults=[],
                checks=checks, p3KillMarginLowerBoundSeconds=margin)


class DutyReliabilityTests(unittest.TestCase):
    def test_summoner_demi_requires_owned_pet_damage_to_the_original_p3_boss(self):
        party = {1: 27, 2: 22}
        hit = dict(SourceEntityId=1, NativeEmitterEntityId=3, ActionId=7428, State='applied',
                   TargetEntityId=7, HealthBefore=1000, HealthAfter=880)
        self.assertEqual(checkpoints.demi_damage_on_nidhogg(hit, party, {7}), 120)
        for override in (dict(SourceEntityId=2), dict(NativeEmitterEntityId=1), dict(NativeEmitterEntityId=0),
                         dict(ActionId=3579), dict(TargetEntityId=8), dict(HealthAfter=1000), dict(State='pending')):
            with self.subTest(override=override):
                self.assertEqual(checkpoints.demi_damage_on_nidhogg(hit | override, party, {7}), 0)

    def test_player_fountain_requires_its_own_emitter_input_target_and_positive_damage(self):
        hit = dict(ActionId=16514, SourceEntityId=1, NativeEmitterEntityId=1, TargetEntityId=7, State='applied',
                   HealthBefore=100, HealthAfter=70, AppliedDelta=30)
        self.assertEqual(summon_field.personal_hit_damage(hit, 1, {7}, {(16514, 7)}), 30)
        for override in (dict(ActionId=3579), dict(NativeEmitterEntityId=2), dict(SourceEntityId=3),
                         dict(TargetEntityId=8), dict(AppliedDelta=40), dict(State='pending')):
            with self.subTest(override=override):
                self.assertEqual(summon_field.personal_hit_damage(hit | override, 1, {7}, {(16514, 7)}), 0)
        self.assertEqual(summon_field.personal_hit_damage(hit, 1, {7}, {(16514, 8)}), 0)

    def test_field_demi_requires_numeric_receipt_and_matching_health_delta(self):
        hit = dict(HealthBefore=1000, HealthAfter=880, AppliedDelta=120, State='applied',
                   FormulaRevision='cn-smn-pet-caster-reference-v1', CalculationSteps={'smnCasterReference': 1})
        self.assertEqual(summon_field.numeric_demi_damage(hit), 120)
        for change in (dict(FormulaRevision='source-normalized-reference-unvalidated'), dict(CalculationSteps=None),
                       dict(AppliedDelta=121), dict(HealthAfter=1000, AppliedDelta=0), dict(State='rejected')):
            with self.subTest(change=change):
                self.assertEqual(summon_field.numeric_demi_damage(hit | change), 0)

    def test_field_primals_require_the_matching_player_input_target_helper_and_hp_loss(self):
        for action, helper in summon_field.PRIMAL_HELPERS.items():
            inputs = {(action, 7)}
            hit = dict(SourceEntityId=1, NativeEmitterEntityId=9, TargetEntityId=7, ActionId=helper,
                       HealthBefore=1000, HealthAfter=880, AppliedDelta=120, State='applied',
                       FormulaRevision='cn-smn-pet-caster-reference-v1', CalculationSteps={'smnCasterReference': 1})
            with self.subTest(action=action):
                self.assertEqual(summon_field.primal_hit_damage(action, inputs, hit, 1, {(9, action, helper)}), 120)
                self.assertEqual(summon_field.primal_hit_damage(action, set(), hit, 1, {(9, action, helper)}), 0)
                for changed in (dict(SourceEntityId=2), dict(NativeEmitterEntityId=3), dict(TargetEntityId=8),
                                dict(ActionId=7428), dict(HealthAfter=1000), dict(AppliedDelta=121)):
                    self.assertEqual(summon_field.primal_hit_damage(action, inputs, hit | changed, 1, {(9, action, helper)}), 0)

    def test_field_demi_requires_owner_lookup_and_the_originating_player_input(self):
        for row, model_id, action, helpers in [(10, 1930, 7427, {7428, 7449}), (14, 2620, 25831, {16519, 16518})]:
            pawn = {'EntityId': 3}
            summon = dict(PetRow=row, ModelCharaId=model_id, Resource='ACTIVE_DEMI', Pawn=pawn, State='ready', Sequence='native-8')
            model = dict(playerModelJob=27, Inputs=[dict(Sequence='native-8', Action=action)], Summons=[summon])
            lookup = dict(OwnerEntityId=1, EntityId=3, ModelCharaId=model_id, SubKind=2)
            context = dict(OwnerEntityId=1, LocalPlayer=True, LookupPet=lookup)
            sample = dict(Player={'EntityId': 1}, PetCommandContext=context, CombatSettlement={'JobModels': {'Player': model}})
            self.assertEqual(summon_field.registered_helpers(sample, 1), {(3, action, key) for key in helpers})
            for obj, key, invalid in [(summon, 'Sequence', 'native-9'), (model, 'Inputs', []), (lookup, 'OwnerEntityId', 2),
                                      (lookup, 'EntityId', 4), (summon, 'State', 'pending'), (summon, 'PetRow', 23),
                                      (summon, 'ModelCharaId', 411), (context, 'LocalPlayer', False)]:
                with self.subTest(row=row, key=key), patch.dict(obj, {key: invalid}):
                    self.assertFalse(summon_field.registered_helpers(sample, 1))

    def test_registered_carbuncle_and_practice_primal_each_require_their_own_native_identity(self):
        rule = dict(PetRow=30, ModelCharaId=3122, Resource='SUMMON_IFRIT_II', Pawn={'EntityId': 9}, State='ready', Sequence='native-3')
        model = dict(playerModelJob=27, Inputs=[dict(Sequence='native-3', Action=25838)], Summons=[rule])
        lookup = dict(OwnerEntityId=1, EntityId=2, ModelCharaId=411, SubKind=2)
        practice = dict(OwnerEntityId=1, EntityId=9, ModelCharaId=3122, SubKind=2)
        context = dict(LocalPlayer=True, OwnerEntityId=1, BuddyPetRow=23, BuddyEntityId=2, LookupPet=lookup)
        actor = dict(EntityId=9, ModelReady=True, NativePetIdentity=practice)
        sample = dict(Player={'EntityId': 1}, CombatSettlement={'JobModels': {'Player': model}}, PetCommandContext=context,
                      OwnedActors={'Actors': [actor]})
        self.assertEqual(summon_field.registered_helpers(sample, 1), {(9, 25838, 25852)})
        for obj, key, value in [(context, 'BuddyEntityId', 9), (actor, 'ModelReady', False), (practice, 'OwnerEntityId', 2),
                                (practice, 'ModelCharaId', 411), (rule, 'Pawn', {'EntityId': 2})]:
            with patch.dict(obj, {key: value}):
                self.assertFalse(summon_field.registered_helpers(sample, 1))

    def setUp(self):
        self.runs = [observation('first', checkpoints.CONTINUOUS, True, 2.727),
                     observation('repeat', checkpoints.CONTINUOUS, True, 4.242),
                     observation('final', 'DragonsongP7Scenario', True),
                     observation('same-seed', checkpoints.CONTINUOUS, True, 3.25)]
        self.schedule = [dict(name=run['run'], entry=run['entry'], seed=seed)
                         for run, seed in zip(self.runs, (2026, 1, 2026, 2026))]

    def test_only_uninterrupted_starts_count_and_headroom_is_reported(self):
        result = checkpoints.assess_reliability(self.runs, self.schedule)
        self.assertEqual((result['continuousStarts'], result['continuousClears']), (3, 3))
        self.assertEqual(result['p3MarginsSeconds'], {'first': 2.727, 'repeat': 4.242, 'same-seed': 3.25})
        self.assertEqual(result['failures'], [])

    def test_p3_margin_is_diagnostic_only_after_a_confirmed_kill(self):
        for margin in (None, -0.1, 0.0, 0.1, 1.465, 2.499, 2.5, 3.786):
            with self.subTest(seconds=margin):
                self.runs[0]['p3KillMarginLowerBoundSeconds'] = margin
                result = checkpoints.assess_reliability(self.runs, self.schedule)
                self.assertEqual(result['continuousClears'], 3)
                self.assertEqual(result['failures'], [])
                self.assertEqual(result['p3MarginsSeconds']['first'], margin)
        self.runs[0]['checks']['P3 defeated Nidhogg'] = False
        result = checkpoints.assess_reliability(self.runs, self.schedule)
        self.assertIn('first: P3 defeated Nidhogg', result['failures'])

    def test_both_dive_lanes_must_follow_four_stacks_and_reach_touchdown(self):
        progress = checkpoints.LatePhaseSurvival()
        def cast(action_id):
            progress.observe('P6', f'[EnemyAction] Cast: mechanic ({action_id}) by boss')
        seats = ', '.join(sorted(checkpoints.ROLES))
        cast(27969)
        for _ in range(3):
            progress.observe('P6', '[EnemyAction] Resolve: 死亡轮回 -- 8 target(s): ' + seats)
        progress.observe('P6', '[EnemyAction] Resolve: 死亡轮回 -- 8 target(s): ' + seats.replace('OffTank', 'MainTank'))
        cast(27966)
        self.assertFalse(progress.past_fourth_pool)
        progress.observe('P6', '[EnemyAction] Resolve: 死亡轮回 -- 8 target(s): ' + seats)
        cast(27969)
        cast(27967)
        cast(27968)
        self.assertTrue(progress.past_fourth_pool)
        self.assertFalse(progress.past_final_dives)
        cast(27966)
        self.assertFalse(progress.past_final_dives)
        cast(27968)
        self.assertTrue(progress.past_final_dives)

    def test_third_towers_follow_six_eight_person_gigaflares_and_trinity(self):
        progress = checkpoints.LatePhaseSurvival()
        seats = ', '.join(sorted(checkpoints.ROLES))
        for group in (1, 2):
            for _ in range(3):
                progress.observe('P7', '[EnemyAction] Resolve: 十亿核爆剑 -- 8 target(s): ' + seats)
            progress.observe('P7', '[EnemyAction] Cast: mechanic (28051) by boss')
            self.assertFalse(progress.reached_third_towers)
            progress.observe('P7', '[EnemyAction] Cast: mechanic (28062) by boss')
            self.assertTrue(progress.past_first_gigaflares)
            self.assertEqual(progress.past_second_gigaflares, group == 2)
        progress.observe('P7', '[EnemyAction] Cast: mechanic (28051) by boss')
        self.assertTrue(progress.reached_third_towers)

    def test_final_sword_deaths_require_three_distinct_occupants_and_matching_original_seats(self):
        party = {i + 16: 22 for i in range(8)}
        members = [dict(kind='bot', role=i, id=f'actor:{i + 16:X}', alive=True, hp=1) for i in range(8)]
        swords = checkpoints.SwordSacrifices()
        def death(role):
            return f"[Game] Kill: {role} died at (0,0) -- Morn Afah's Edge (soaked Morn Afah's Edge)"
        self.assertFalse(swords.observe('P7', death('MainTank')))
        swords.observe('P7', '[MornAfah] wave=1 occupants=1/1/1')
        for role in ('MainTank', 'ShieldHealer', 'RegenHealer'):
            self.assertTrue(swords.observe('P7', death(role)))
            members[checkpoints.SEAT_NUMBERS[role]].update(alive=False, hp=0)
        self.assertFalse(swords.observe('P7', death('MainTank')))
        self.assertTrue(swords.matches(members, party))
        members[7].update(alive=False, hp=0)
        self.assertFalse(swords.matches(members, party))
        swords.observe('P7', '[MornAfah] wave=2 occupants=0/1/1')
        self.assertFalse(swords.observe('P7', death('OffTank')))

    def test_terminal_roster_must_contain_all_eight_original_living_seats(self):
        party = {index + 16: 22 for index in range(8)}
        members = [dict(kind='bot' if i else 'player', role=i, id=f'actor:{i + 16:X}', alive=True, hp=1) for i in range(8)]
        self.assertTrue(checkpoints.all_original_seats_alive(members, party))
        for replacement in [dict(hp=0), dict(alive=False), dict(id='actor:FF'), dict(role=0)]:
            with self.subTest(replacement=replacement):
                self.assertFalse(checkpoints.all_original_seats_alive([*members[:-1], {**members[-1], **replacement}], party))
        self.assertFalse(checkpoints.all_original_seats_alive(members[:-1], party))

    def test_lb2_meteor_receipts_use_the_actual_ranged_job_and_execution(self):
        line = '[RangedLimitBreak] exec=pull seq=16565 source=10028F33 target=4000FE0F hp=104697->0 applied=104697.'
        released, planned = {'10028F33'}, {'4000FE0F'}
        for job in (23, 31, 38, 22, 35):
            with self.subTest(job=job):
                party = {0x10028F33: job}
                receipt = checkpoints.meteor_kill_receipt(line, party, released, planned)
                self.assertEqual(receipt, (('pull', '16565', '10028F33'), '4000FE0F') if job in (23, 31, 38) else None)
        for mismatch in ('hp=104698', 'target=4000FE2A', 'source=10028F34'):
            original = next(word for word in line.split() if word.startswith(mismatch.split('=')[0] + '='))
            self.assertIsNone(checkpoints.meteor_kill_receipt(line.replace(original, mismatch), {0x10028F33: 31}, released, planned))

    def test_clear_with_missing_rescue_or_meteor_lb_fails_acceptance(self):
        del self.runs[0]['checks']['P4.5 saved Haurchefant under tank LB3']
        self.runs[0]['checks']['P5 one physical ranged LB2 killed three meteors'] = False
        failures = checkpoints.assess_reliability(self.runs, self.schedule)['failures']
        self.assertEqual(failures, ['first: P4.5 saved Haurchefant under tank LB3', 'first: P5 one physical ranged LB2 killed three meteors'])

    def test_p7_specialist_cannot_supply_the_end_of_a_failed_continuous_pull(self):
        pull = self.runs[0]
        pull['checks'].update({'continuous clear': False, 'P7 duty complete': False})
        pull['firstFailure'] = 'Fourth Akh Morn killed ShieldHealer'
        result = checkpoints.assess_reliability(self.runs, self.schedule)
        self.assertEqual(result['continuousClears'], 2)
        self.assertIn('first: Fourth Akh Morn killed ShieldHealer', result['failures'])

    def test_each_continuous_pull_must_retain_earlier_and_later_checkpoint_evidence(self):
        for gate in ('P1 confirmed precast pull', 'P2 eight medicines', 'P3 survived Final Chorus with all three shields',
                     'P6 survived second Akh Afah in two groups of four', 'P7 survived the first six Gigaflares'):
            with self.subTest(gate=gate):
                self.runs[0]['checks'].pop(gate)
                result = checkpoints.assess_reliability(self.runs, self.schedule)
                self.assertEqual(result['failures'], ['first: ' + gate])
                self.runs[0]['checks'][gate] = True

    def test_second_afah_requires_its_own_disjoint_groups_and_a_later_boss_cast(self):
        roles = sorted(checkpoints.ROLES)
        for duplicate in (True, False):
            progress = checkpoints.LatePhaseSurvival()
            def observe(message):
                progress.observe('P6', '[EnemyAction] ' + message)
            def groups(second):
                for group in (roles[:4], second):
                    observe('Resolve: 无尽轮回 -- 4 target(s): ' + ', '.join(group))
            observe('Cast: 无尽轮回 (27969) by boss')
            groups(roles[4:])
            for _ in range(4):
                observe('Resolve: 死亡轮回 -- 8 target(s): ' + ', '.join(roles))
            self.assertFalse(progress.past_fourth_pool)
            observe('Cast: 无尽轮回 (27969) by boss')
            self.assertTrue(progress.past_fourth_pool)
            groups(roles[:4] if duplicate else roles[4:])
            self.assertFalse(progress.past_second_afah)
            observe('Cast: wings (27943) by boss')
            self.assertEqual(progress.past_second_afah, not duplicate)

    def test_one_wipe_and_one_truncated_phase_block_the_batch(self):
        self.runs[0]['checks']['continuous clear'] = False
        self.runs[0]['firstFailure'] = 'Eye auto killed MainTank'
        self.runs[2]['checks']['P7 duty complete'] = False
        result = checkpoints.assess_reliability(self.runs, self.schedule)
        self.assertEqual((result['continuousStarts'], result['continuousClears']), (3, 2))
        self.assertEqual(len(result['failures']), 2)

    def test_distinct_seeds_without_a_continuous_repeat_do_not_qualify(self):
        result = checkpoints.assess_reliability(self.runs[:3], self.schedule[:3])
        self.assertEqual(result['continuousClears'], 2)
        self.assertTrue(any('same seed' in message for message in result['failures']))

    def test_intermittent_phase_clear_is_protected_and_unreached_is_counted(self):
        full = [r for r in self.runs if r['entry'] == checkpoints.CONTINUOUS]
        gate = 'P6 reached P7'
        full[0]['checks'][gate] = False
        full[0]['phases'].remove('P7')
        self.assertIn((checkpoints.CONTINUOUS, gate), checkpoints.protected_checkpoints(full))
        self.assertEqual(checkpoints.phase_counts(full)['P7']['unreached'], 1)
        self.assertEqual(checkpoints.phase_counts(full)['P6']['passed'], 2)
        for r in full:
            r['checks'][gate] = False
        self.assertNotIn((checkpoints.CONTINUOUS, gate), checkpoints.protected_checkpoints(full))

    def test_repeating_one_seed_preserves_the_actual_coverage(self):
        self.schedule[1]['seed'] = self.schedule[0]['seed']
        result = checkpoints.assess_reliability(self.runs, self.schedule)
        self.assertEqual(result['seeds'], [2026])
        self.assertTrue(result['failures'])

    def test_report_only_accepts_a_preregistered_complete_batch_with_all_requirements(self):
        # Exercise main's final verdict with verified files and scenario observations isolated from the game.
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            results = root / 'installed-regression/results'
            results.mkdir(parents=True)
            trx = '<TestRun><UnitTest id="1"><TestMethod className="T"/></UnitTest><UnitTestResult testId="1" testName="case" outcome="Passed"/></TestRun>'
            records = {}
            for name in ('source-start.json', 'binary-start.json', 'changes-command.json', 'test-command.json',
                         'installed-regression/assembly-start.json', 'installed-regression/assembly-end.json',
                         'installed-regression/results/changes.trx', 'installed-regression/results/test.trx'):
                receipt = root / name
                receipt.write_text(trx if name.endswith('.trx') else '{}', encoding='utf8')
                records[name] = checkpoints.digest(receipt)
            delivery = root / 'delivery'
            delivery.mkdir()
            files = {}
            for name in ('Moniqi.Practice.dll', 'AnoMech.Relay.dll'):
                (delivery / name).write_bytes(name.encode())
                files[name] = checkpoints.digest(delivery / name)
            counts = dict(passed=1, total=1, failed=0)
            plugin = files['Moniqi.Practice.dll']
            build = dict(records=records, files=files, changes=counts, tests=counts, plugin=plugin, relay=files['AnoMech.Relay.dll'])
            (root / 'delivery-verification.json').write_text(json.dumps(build))
            schedule = root / 'schedule.json'
            schedule.write_text(json.dumps(dict(plugin=plugin, runs=self.schedule)))
            os.utime(schedule, (100, 100))
            folders = []
            for run in self.runs:
                folder = root / run['run']
                folder.mkdir()
                (folder / '0001-request.json').write_text(json.dumps(dict(args=['status'])))
                run['logSha256'] = run['run']
                folders.append(str(folder))
            report = root / 'report.json'
            def verify(extra):
                args = ['checkpoints', str(root), *folders, '--output', str(report), *extra]
                with patch.object(sys, 'argv', args), patch.object(checkpoints, 'inspect_run', side_effect=self.runs), redirect_stdout(io.StringIO()):
                    code = checkpoints.main()
                return code, checkpoints.read(report)['releaseAccepted']
            batch = ['--reliability-batch', str(schedule)]
            self.assertEqual(verify([]), (0, False))
            self.assertEqual(verify(batch), (0, True))
            self.assertEqual(verify([*batch, '--require-runs', checkpoints.CONTINUOUS + '/4']), (1, False))
            self.runs[0]['checks']['P1 confirmed precast pull'] = False
            self.assertEqual(verify(batch), (1, False))
            self.runs[0]['checks']['P1 confirmed precast pull'] = True
            os.utime(root / self.runs[0]['run'] / '0001-request.json', (99, 99))
            self.assertEqual(verify(batch), (1, False))

    def test_field_schedule_uses_its_original_file_and_rejects_conflicting_entries(self):
        with tempfile.TemporaryDirectory() as directory:
            batch = Path(directory) / 'field-schedule.json'
            rows = [dict(name=r['name'], seed=r['seed'], phase=r['entry']) for r in self.schedule]
            folders = [Path(r['name']) for r in rows]
            batch.write_text(json.dumps(dict(plugin='frozen', runs=rows)), encoding='utf8')
            original = (batch.read_bytes(), batch.stat().st_mtime_ns)
            loaded = checkpoints.reliability_schedule(batch, {'plugin': 'frozen'}, folders)
            self.assertEqual([r['entry'] for r in loaded], [r['phase'] for r in rows])
            self.assertEqual((batch.read_bytes(), batch.stat().st_mtime_ns), original)
            rows[0]['entry'] = 'DragonsongP7Scenario'
            batch.write_text(json.dumps(dict(plugin='frozen', runs=rows)), encoding='utf8')
            with self.assertRaises(ValueError):
                checkpoints.reliability_schedule(batch, {'plugin': 'frozen'}, folders)

    def test_changed_build_omitted_pull_and_reordered_pull_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            batch = Path(directory) / 'schedule.json'
            batch.write_text(json.dumps(dict(plugin='frozen', runs=self.schedule)), encoding='utf8')
            folders = [Path(row['name']) for row in self.schedule]
            for plugin, supplied in [('other', folders), ('frozen', folders[1:]), ('frozen', list(reversed(folders)))]:
                with self.subTest(plugin=plugin, supplied=supplied), self.assertRaises(ValueError):
                    checkpoints.reliability_schedule(batch, {'plugin': plugin}, supplied)


if __name__ == '__main__':
    unittest.main()
