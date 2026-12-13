"""Build a reproducible base-potency table; stateful skill acceptance is separate."""
import argparse
from fractions import Fraction as F
import hashlib
import json
from pathlib import Path
from action_contracts import extract_contract, JOB_IDS
from audit_numerical_catalog import ABBR, NAMES
from known_formula import Profile, direct_base, healing_base


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ('audit','vectors','blm','rules','linked','potencies','output'):
        p.add_argument('--'+name,type=Path,required=True)
    a=p.parse_args()
    read=lambda path:json.loads(path.read_text(encoding='utf-8-sig'))
    raw={r['Id']:r for r in read(a.linked)['Rows']}
    verified=[]
    for rule in read(a.potencies)['Rules']:
        row=raw[rule['ActionId']]
        assert hashlib.sha256(row['DescriptionMacro'].encode()).hexdigest()==rule['CnDescriptionSha256']
        for job in rule['Jobs']:
            for level,branch in rule['Levels'].items():
                c=extract_contract({**row,'Fields':{'ClassJobLevel':row['Level']}},NAMES[job],int(level))
                assert not c['unresolved_conditions']
                assert branch['CnPotency'] in [clause['value'] for clause in c['potency_clauses']]
                if 'ComboPotency' in rule: assert f"威力提高到{rule['ComboPotency']}" in c['resolved_description']
                verified.append(dict(job=job,level=int(level),key=rule['Key'],potency=branch['CnPotency']))
    attrs={j['JobId']:j for j in read(a.rules)['Jobs']}
    profiles={}
    for file in a.vectors.glob('job-*-*.json'):
        v=read(file);s=v['vectors'][0]['steps'];j=attrs[v['job']]
        role='Tank' if j['Tank'] else 'Caster' if j['PrimaryStat']==4 else 'Healer' if j['PrimaryStat']==5 else 'Melee'
        profiles[v['job'],v['level']]=(Profile(s['mainStat'],s['determinationStat'],s['criticalHit'],s['directHit'],s['weaponDamage'],s['weaponJobModifier'],role,s['tenacityStat'],v['level'],605 if v['level']==90 else None),F(str(s['trait'])))
    rows=[]
    for r in read(a.audit)['rows']:
        if not r['status'].startswith('matched-'):continue
        jobId=JOB_IDS[NAMES[r['job']]];profile,trait=profiles[jobId,r['level']]
        healing=r['status']=='matched-healing-base'
        base=(healing_base if healing else direct_base)(profile,r['cnBasePotency'],trait)
        rows.append(dict(job=r['job'],level=r['level'],actionId=r['actionId'],key=r['key'],kind='healing' if healing else 'damage',
            potency=r['cnBasePotency'],unbuffedNoncriticalBase=base,
            limitation='Base-clause arithmetic only; no action-state, guarantee, AoE, native clock, HP, or physical-job healing calibration is inferred.'))
    blm=[]
    for case in read(a.blm)['cases']:
        profile,trait=profiles[25,case['level']];n=case['input'];base=direct_base(profile,F(str(n['effectivePotency'])),trait)
        c=extract_contract({**raw[case['actionId']],'Fields':{'ClassJobLevel':raw[case['actionId']]['Level']}},'BlackMage',case['level'])
        assert n['basePotency'] in [p['value'] for p in c['potency_clauses']]
        amount=base
        for f in n['factors']:amount=int(amount*F(str(f['factor'])))
        blm.append(dict(level=case['level'],state=case['name'],action=case['action'],potency=n['effectivePotency'],
            base=base,ordinaryAmountAtVarianceOne=amount,factors=n['factors'],preparation=case['preparation']))
    result=dict(scope='CN base-clause arithmetic using the retained benchmark gear recomposed independently at90/i605 and unsynced100; not BiS, live damage, or complete job acceptance.',
        counts=dict(jobs=len({r['job'] for r in rows}),rows=len(rows),cnCorrectionBranches=len(verified),blmLegalStates=len(blm)),
        verifiedCorrectionBranches=verified,rows=rows,blmLegalStates=blm,
        inputs=[dict(path=str(path),sha256=hashlib.sha256(path.read_bytes()).hexdigest()) for path in (a.audit,a.blm,a.rules,a.linked,a.potencies)])
    assert result['counts']['jobs']==21
    a.output.write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(json.dumps(result['counts']))


if __name__=='__main__': main()
