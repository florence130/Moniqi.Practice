import copy
from fractions import Fraction
import unittest
from known_formula import Profile, direct_base
from check_console_recording import check_entry
from check_barrage_recording import analyze_rows


class DreamRecordingTests(unittest.TestCase):
    job = dict(JobId=30, PrimaryStat=2, Tank=False, MainModifiers={'2':110})

    def rows(self, level=90):
        base_sub=400 if level == 90 else 420
        p=Profile(2593,1883,2082,1506,120,110,'Melee',base_sub,level,605 if level==90 else None)
        base=direct_base(p,180,Fraction(1));mult=Fraction(14,10)+Fraction(200*(2082-base_sub)//(1900 if level==90 else 2780),1000)
        rows=[];hp=100000
        for index,offset in enumerate([0,.134,.267]):
            amount=base if index==0 else int(base*mult)
            if index==2:amount=int(amount*Fraction(5,4))
            steps=dict(baseAmount=base,effectivePotency=180,mainStat=2593,trait=1,level=level,
                determinationStat=1883,criticalHit=2082,directHit=1506,weaponDamage=120,weaponJobModifier=110,tenacityStat=base_sub,
                critical=int(index>0),direct=int(index==2),criticalMultiplier=float(mult),variance=1,falloff=1,finalAmount=amount,
                dreamWithinADream=1,hitIndex=index,hitCount=3,firstApplicationTime=.713,firstApplicationDelay=.713)
            rows.append(dict(runtimeId='synthetic-dream',generation=1,level=level,entry=dict(executionId=str(index),actionId=3566,
                sourceEntityId=1,targetEntityId=2,sourceTime=0,snapshotTime=0,applicationTime=.713+offset,state='applied',
                formulaRevision='cn-dream-hit-reference-v1',hasNumericEvidence=True,critical=index>0,direct=index==2,
                nominalAmount=amount,appliedDelta=amount,healthBefore=hp,healthAfter=hp-amount,
                calculation=[dict(name=k,value=v) for k,v in steps.items()])))
            hp-=amount
        return rows

    def test_both_levels_independent_bases_and_mixed_outcomes(self):
        for level in (90,100):
            rows=self.rows(level)
            self.assertEqual('checked',analyze_rows(rows,self.job,True,'dream')['status'])
            for row in rows:
                checked=check_entry(row,self.job)
                self.assertEqual('checked',checked['status'],checked)
                self.assertEqual('dream',checked['component'])
                self.assertIsNotNone(checked['independentBase'])

    def test_wrong_potency_job_component_or_timing_is_rejected(self):
        for field,value in [('effectivePotency',540),('firstApplicationDelay',.98),('hitCount',1),('barrage',1),('falloff',.5)]:
            row=self.rows()[0];row['entry']['calculation'].append(dict(name=field,value=value))
            self.assertEqual('mismatch',check_entry(row,self.job)['status'],field)
        row=self.rows()[0];row['entry']['applicationTime']+=.01
        self.assertEqual('mismatch',check_entry(row,self.job)['status'])
        self.assertEqual('mismatch',check_entry(self.rows()[0],{**self.job,'JobId':23})['status'])

    def test_missing_duplicate_reordered_and_cross_run_hits_cannot_complete(self):
        for edit in ('missing','duplicate','reorder','generation','snapshot'):
            rows=self.rows()
            if edit=='missing':rows.pop()
            if edit=='duplicate':rows.append(copy.deepcopy(rows[2]))
            if edit=='reorder':rows[0],rows[1]=rows[1],rows[0]
            if edit=='generation':rows[2]['generation']=2
            if edit=='snapshot':rows[1]['entry']['snapshotTime']=.1
            self.assertNotEqual('checked',analyze_rows(rows,self.job,True,'dream')['status'],edit)

    def test_barrage_cannot_complete_a_dream_and_terminal_hit_cannot_continue(self):
        rows=self.rows();rows[2]['entry']['formulaRevision']='cn-barrage-hit-reference-v1'
        self.assertEqual('incomplete',analyze_rows(rows,self.job,True,'dream')['status'])
        rows=self.rows();rows[1]['entry'].update(healthBefore=17,healthAfter=0,appliedDelta=17)
        self.assertEqual('checked',analyze_rows(rows[:2],self.job,False,'dream')['status'])
        self.assertEqual('mismatch',analyze_rows(rows,self.job,False,'dream')['status'])
