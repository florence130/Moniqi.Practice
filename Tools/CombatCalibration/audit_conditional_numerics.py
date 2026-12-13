"""Check reviewed legal states against specific CN clauses, not any matching number."""
import argparse
import ast
from collections import Counter
from decimal import Decimal
from fractions import Fraction as F
import hashlib
import json
from pathlib import Path
from action_contracts import JOB_IDS, extract_contract
from audit_numerical_catalog import NAMES
from known_formula import Profile, direct_base, periodic_base, healing_base

# Ordered recipes are pinned below by action and preparation in the review manifest.
CLAUSES = {
    'PLD':[1,1,1,0,1,2,0,1,2,1,1,1,1,0], 'WAR':[1,1,1,1], 'DRK':[1,1,1,0,0],
    'GNB':[1,1,1,0,0], 'MNK':[0,1,0,1,2,3,1,'chakra','chakra'],
    'DRG':[0,1,1,1,3,3,1,1,3,1,1], 'NIN':[1,'nin-rear',3,1,3,1,'kazematoi-combo'],
    'SAM':[1,1,1,3,3,3,3,1,1,0,1], 'RPR':[1,1,1,2,2,0,3,3],
    'VPR':[0,0,1,1,'generation'], 'BRD':[0,0,1], 'MCH':[1,1,0], 'DNC':[1,1],
    'BLM':[0,0], 'SMN':[0], 'RDM':[0,1,1,1,1,1], 'PCT':[0,0],
    'WHM':[0,0,0], 'SCH':['zero-marker',0], 'AST':[0,0,0], 'SGE':[0,0,0,0],
}


def resource(case,key):
    return next(r['value'] for r in case['resourcesBefore'] if r['key']==key)


def expected(case,event,contract):
    clauses=contract['potency_clauses'];kind=event['kind'];key=event['skill']
    index=CLAUSES[case['job']][int(case['name'].rsplit('-',1)[1])]
    if key=='GRAND_IMPACT':
        assert case['level']==100 and case['requested']=='IMPACT' and 'ACCELERATION' in case['preparation']
        index=0
    note=None
    if kind in ('dot','hot'):
        index=4 if key=='CHAOTIC_SPRING' else 0 if key=='BIOLYSIS' else 1
    elif kind=='healing':
        index=(2 if key=='PNEUMA' and event['description']=='KARDIA' else 1) if case['job'] in ('DRK','SGE') or key=='ASSIZE' else 0
    elif index=='zero-marker':
        assert key=='BIOLYSIS' and '持续伤害' in contract['resolved_description']
        return 0,'source zero-damage marker; periodic clause checked separately',None
    elif index=='chakra':
        assert '每档提升威力' in clauses[1]['label']
        return clauses[0]['value']+clauses[1]['value']*resource(case,'CHAKRA'),'base + per-Chakra CN clause',None
    elif index=='generation':
        assert '威力提高到680' in contract['resolved_description']
        return 680,'CN first-generation ordered-stage clause',None
    elif index=='kazematoi-combo':
        assert resource(case,'KAZEMATOI')>0 and '风缠状态下威力提升100' in contract['resolved_description']
        return clauses[3]['value']+100,'CN rear combo + Kazematoi100',None
    elif index=='nin-rear':
        index=1
        if case['level']==90:
            assert clauses[index]['value']==280
            note='CN standalone rear280 conflicts with retained source/Ama200. Preserve200; this clause is not CN-verified.'
            return 200,'retained conflicting standalone rear',note
    if key in ('GIBBET','GALLOWS') and kind=='damage':
        assert bool(resource(case,'ENHANCED_'+key))==(index==3), 'Enhancement clause must match the pre-input resource'
    label=clauses[index]['label'];value=clauses[index]['value']
    assert ('威力' in label)==(kind in ('damage','dot')), 'Damage/healing clause domains must not be mixed'
    return value,label,note


def audit(traces,linked,plan):
    assert not traces['failures'],traces['failures']
    raw={r['Id']:r for r in linked['Rows']};rows=[];gaps=[];excluded=[];seen=set()
    plans={(r['job'],r['name']):r for r in plan['recipes']}
    for case in traces['cases']:
        identity=(case['job'],case['level'],case['name']);assert identity not in seen;seen.add(identity)
        recipe=plans[case['job'],case['name']]
        assert case['preparation']==recipe['preparation'] and case['requested']==recipe['requested']
        events={}
        for e in case['events']:
            n=e['numericTargets'][0]
            group=(e['kind'],e['skill'],'' if e['kind'] in ('dot','hot') else e['description'],e['overTime'])
            events.setdefault(group,[]).append(e)
            assert len(e['numericTargets'])==1, 'This reviewed table uses one target'
            assert n['timing']['applicationTime']>=n['timing']['snapshotTime']>=n['timing']['sourceTime']
        for group,emissions in events.items():
            e=emissions[0];rawrow=raw[e['actionId']]
            contract=extract_contract({**rawrow,'Fields':{'ClassJobLevel':rawrow['Level']}},NAMES[case['job']],case['level'])
            assert not contract['unresolved_conditions']
            value,label,note=expected(case,e,contract)
            for emission in emissions:
                n=emission['numericTargets'][0]
                actual=n.get('periodic',{}).get('basePotency',n['effectivePotency'])
                assert actual==value,(identity,group,actual,value,label)
            rows.append(dict(job=case['job'],level=case['level'],state=case['name'],action=e['skill'],actionId=e['actionId'],
                kind=e['kind'],component=e['description'],potency=value,cnClause=label,dispute=note,
                emissions=len(emissions),preparation=case['preparation'],input=e['numericTargets'][0],
                cnDescriptionSha256=hashlib.sha256(rawrow['DescriptionMacro'].encode()).hexdigest()))
        if case['requested']=='CELESTIAL_OPPOSITION':
            assert not any(e['kind']=='hot' for e in case['events'])
            gaps.append(dict(job='AST',level=case['level'],action='CELESTIAL_OPPOSITION',
                issue='Source constructs100-potency HoT snapshots but only gains OPPOSITION status, never applies the HoT. Direct200 is checked; periodic lifecycle is not accepted.'))
        if case['job']=='PLD' and case['requested'] in ('HOLY_SPIRIT','HOLY_CIRCLE','CONFITEOR','BLADE_OF_FAITH','BLADE_OF_TRUTH','BLADE_OF_VALOR') or \
            (case['job'],case['requested']) in [('WAR','STORMS_PATH'),('DRK','SOULEATER'),('GNB','BRUTAL_SHELL')]:
            excluded.append(dict(job=case['job'],level=case['level'],action=case['requested'],
                issue='Self-healing uses the separate native combo-recovery contract; this source-only trace does not enable or certify that payload.'))
    assert len(seen)==sum(len(v) for v in CLAUSES.values())*2
    assert {r['job'] for r in rows}==set(CLAUSES)
    return dict(scope='One-target legal source states with successful source positionals. Specific CN clauses and raw periodic potencies are checked; native geometry, complete actions and retail values are not inferred.',
        counts=dict(jobs=21,states=len(seen),components=len(rows),emissions=sum(r['emissions'] for r in rows),
            disputedComponents=sum(bool(r['dispute']) for r in rows),missingPeriodicStates=len(gaps),excludedNativeRecoveryStates=len(excluded)),
        rows=rows,coverageGaps=gaps,excludedComponents=excluded)


def verify_corrections(linked,rules,ama):
    raw={r['Id']:r for r in linked['Rows']};verified=[]
    def field(node,key):
        return next(v for k,v in zip(node.keys,node.values) if ast.literal_eval(k)==key)
    for rule in rules['Rules']:
        row=raw[rule['ActionId']]
        assert hashlib.sha256(row['DescriptionMacro'].encode()).hexdigest()==rule['CnDescriptionSha256']
        contract=extract_contract({**row,'Fields':{'ClassJobLevel':row['Level']}},NAMES[rule['Job']],rule['Level'])
        index={'damage':0,'combo':2,'positional':1,'positional-combo':3}[rule['Kind']]
        if rule['Job']=='RPR':index=2 if rule['Kind']=='positional' else 0
        assert contract['potency_clauses'][index]['value']==rule['CnPotency']
        path=ama/(rule['Job'].lower()+'_data.py');tree=ast.parse(path.read_text(encoding='utf-8'))
        data=next(n.value for n in tree.body if isinstance(n,ast.Assign) and any(isinstance(t,ast.Name) and t.id=='ALL_DATA' for t in n.targets))
        name={'CHAOTIC_SPRING':'Chaotic Spring','AEOLIAN_EDGE':'Aeolian Edge','ARMOR_CRUSH':'Armor Crush','GIBBET':'Gibbet','GALLOWS':'Gallows'}[rule['Key']]
        attribute={'damage':'potency_no_pos_no_combo','combo':'potency_no_pos','positional':'potency_no_combo','positional-combo':'potency'}[rule['Kind']]
        if rule['Job']=='RPR':attribute='potency' if rule['Kind']=='positional' else 'potency_no_pos'
        versions=ast.literal_eval(field(field(field(data,name),rule['Level']),attribute))
        patch=max((p for p in versions if Decimal(p)<=Decimal('7.5')),key=Decimal)
        assert versions[patch]==rule['CnPotency'],(rule,versions)
        verified.append(dict(job=rule['Job'],key=rule['Key'],kind=rule['Kind'],level=rule['Level'],potency=rule['CnPotency'],
            amaFile=str(path),amaAttribute=attribute,amaEffectiveSince=patch,amaSha256=hashlib.sha256(path.read_bytes()).hexdigest()))
    return verified


def benchmark(result,vectors,rules):
    attrs={j['JobId']:j for j in rules['Jobs']};profiles={}
    for path in vectors.glob('job-*-*.json'):
        v=json.loads(path.read_text(encoding='utf-8'));s=v['vectors'][0]['steps'];j=attrs[v['job']]
        role='Tank' if j['Tank'] else 'Caster' if j['PrimaryStat']==4 else 'Healer' if j['PrimaryStat']==5 else 'Melee'
        profiles[v['job'],v['level']]=(Profile(s['mainStat'],s['determinationStat'],s['criticalHit'],s['directHit'],s['weaponDamage'],s['weaponJobModifier'],role,s['tenacityStat'],v['level'],605 if v['level']==90 else None),F(str(s['trait'])),s)
    for r in result['rows']:
        if r['potency']==0:continue
        profile,trait,stats=profiles[JOB_IDS[NAMES[r['job']]],r['level']];n=r['input'];periodic=n.get('periodic')
        speed=stats['skillSpeed' if periodic and periodic['speedStat']=='sks' else 'spellSpeed'] if periodic else None
        if r['kind'] in ('healing','hot'):
            base=healing_base(profile,r['potency'],trait,speed)
        elif periodic:base=periodic_base(profile,r['potency'],speed,trait,n['forceDirect'])
        else:base=direct_base(profile,r['potency'],trait,n['forceDirect'])
        amount=base
        for f in n['factors']:amount=int(amount*F(str(f['factor'])))
        amount=int(amount*F(str(n['falloff'])))
        r['benchmark']=dict(base=base,beforeCriticalAndVariance=amount,
            scope='Retained90/i605 or100 benchmark gear; factors in source order. This is a reference base before critical/variance, not a native HP result. Physical-job healing and periodic variance policy remain uncalibrated.')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ('traces','linked','plan','output'):p.add_argument('--'+name,type=Path,required=True)
    p.add_argument('--vectors',type=Path);p.add_argument('--rules',type=Path)
    p.add_argument('--corrections',type=Path);p.add_argument('--ama',type=Path)
    a=p.parse_args();read=lambda path:json.loads(path.read_text(encoding='utf-8-sig'))
    result=audit(read(a.traces),read(a.linked),read(a.plan))
    if a.corrections:
        result['verifiedCorrections']=verify_corrections(read(a.linked),read(a.corrections),a.ama)
        result['counts']['correctionBranches']=len(result['verifiedCorrections'])
    if a.vectors:benchmark(result,a.vectors,read(a.rules))
    result['inputs']=[dict(path=str(path),sha256=hashlib.sha256(path.read_bytes()).hexdigest()) for path in [a.traces,a.linked,a.plan]]
    a.output.write_text(json.dumps(result,indent=2),encoding='utf-8');print(json.dumps(result['counts']))


if __name__=='__main__':main()
