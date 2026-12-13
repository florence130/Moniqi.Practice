import copy
import unittest
from check_barrage_recording import analyze_rows


class BarrageRecordingTests(unittest.TestCase):
    def rows(self):
        rows = []
        for index, offset in enumerate([0, .134, .267]):
            steps = dict(baseAmount=5682, effectivePotency=260, mainStat=2593, trait=1, level=90,
                         critical=0, direct=0, criticalMultiplier=1.577, variance=1, falloff=1,
                         finalAmount=5682, barrage=1, hitIndex=index, hitCount=3, firstApplicationTime=2.47)
            rows.append(dict(runtimeId='test', generation=1, level=90, entry=dict(executionId=str(index), actionId=7409,
                sourceEntityId=1, targetEntityId=2, sourceTime=0, snapshotTime=1, applicationTime=2.47+offset,
                state='applied', formulaRevision='cn-barrage-hit-reference-v1', hasNumericEvidence=True,
                critical=False, direct=False, nominalAmount=5682, appliedDelta=5682,
                healthBefore=100000-index*5682, healthAfter=100000-(index+1)*5682,
                calculation=[dict(name=k, value=v) for k,v in steps.items()])))
        return rows

    def test_complete_triple_and_isolated_hp_chain(self):
        self.assertEqual('checked', analyze_rows(self.rows(), isolated_dummy=True)['status'])

    def test_truncated_capture_is_incomplete_not_a_pass(self):
        self.assertEqual('incomplete', analyze_rows(self.rows()[:2])['status'])
        self.assertEqual('incomplete', analyze_rows([])['status'])

    def test_missing_duplicate_reordered_or_changed_snapshot_is_rejected(self):
        for edit in ('missing', 'duplicate', 'reorder', 'snapshot', 'execution'):
            rows = self.rows()
            if edit == 'missing': del rows[1]
            if edit == 'duplicate': rows.append(copy.deepcopy(rows[2]))
            if edit == 'reorder': rows[0], rows[1] = rows[1], rows[0]
            if edit == 'snapshot': rows[1]['entry']['snapshotTime'] = 1.1
            if edit == 'execution': rows[1]['entry']['executionId'] = rows[0]['entry']['executionId']
            self.assertEqual('mismatch', analyze_rows(rows)['status'], edit)

    def test_lethal_second_arrow_can_end_sequence_but_never_continue_it(self):
        rows = self.rows()
        rows[1]['entry'].update(healthBefore=17, healthAfter=0, appliedDelta=17)
        self.assertEqual('checked', analyze_rows(rows[:2])['status'])
        self.assertEqual('mismatch', analyze_rows(rows)['status'])

    def test_intervening_damage_requires_explicit_isolated_dummy_mode(self):
        rows = self.rows()
        rows[1]['entry']['healthBefore'] -= 10
        rows[1]['entry']['healthAfter'] -= 10
        self.assertEqual('checked', analyze_rows(rows)['status'])
        self.assertEqual('mismatch', analyze_rows(rows, isolated_dummy=True)['status'])

    def test_distinct_run_never_completes_an_old_partial_capture(self):
        rows = self.rows()
        rows[2]['generation'] = 2
        result = analyze_rows(rows)
        self.assertEqual(2, len(result['groups']))
        self.assertNotEqual('checked', result['status'])
