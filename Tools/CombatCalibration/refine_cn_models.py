"""Explicit refinement of healing contexts and parser-derived mitigation identities.

Keeps the failed broad raw-damage fits for audit; never promotes field identities to
independent proof of the game's defense formula.
"""
import csv
import gzip
import json
import math
from pathlib import Path
import numpy as np
from analyze_cn_dsr import DEFAULT_OUTPUT, ROOT, JOBS, conditional_fit, read, write_json, write_csv, sha
from action_contracts import extract_contract

# Fixed direct healing clauses; variable missing-HP/percentage/lifesteal/HoT/pet cases excluded.
FIXED_HEALS={120,124,131,133,135,3570,3571,16531,16534,185,186,189,190,3583,
             3594,3595,3600,3601,3610,16553,16556,24284,24286,24291,24292,24296,24299,24303,24310}
TUPLES={'source_auras','target_auras','potency_state','target_state'}
JSON_FIELDS=TUPLES|{'damage_features','healing_features','mitigation_features'}
NUM_FIELDS={'source_id','target_id','source_game_id','target_game_id','phase','action_id','bonus_percent','amount',
            'reported_multiplier','absorbed','blocked','overkill','unmitigated_amount','applied_amount','mitigated'}


def decode_row(row):
    for key in NUM_FIELDS:
        row[key]=float(row[key]) if row.get(key) else None
    for key in JSON_FIELDS:
        value=json.loads(row[key])
        row[key]=tuple(tuple(x) for x in value) if key in TUPLES else value
    return row


def field_mitigation_fit(rows,names):
    usable=[]
    for r in rows:
        total=r['unmitigated_amount'];amount=r['applied_amount'];absorbed=r['absorbed'] or 0
        if total is None or total<=0 or amount is None or amount+absorbed<=0 or r['blocked'] not in (None,0) or r['overkill'] not in (None,0):continue
        ratio=(amount+absorbed)/total
        if not 0<ratio<=1.01:continue
        # Require the separately retained fields to close arithmetically when mitigated exists.
        if r['mitigated'] is not None and abs(amount+absorbed+r['mitigated']-total)>1:continue
        usable.append((r,ratio))
    features=sorted({f for r,v in usable for f in r['mitigation_features']});idx={f:i for i,f in enumerate(features)}
    if len(usable)<50 or not features:return {'scope':'Parser-field reconstruction only','runtime_usable':False,'status':'insufficient_samples','n':len(usable)}
    X=np.zeros((len(usable),len(features)));y=np.log([v for r,v in usable])
    for i,(r,v) in enumerate(usable):
        for f in r['mitigation_features']:X[i,idx[f]]=1
    reports=sorted({r['report'] for r,v in usable});held=set(reports[4::5])
    train=np.array([r['report'] not in held for r,v in usable]);test=~train
    coef,_,rank,_=np.linalg.lstsq(X[train],y[train],rcond=1e-9)
    _,_,vt=np.linalg.svd(X[train],full_matrices=False);null=vt[rank:]
    identifiable=np.sum(null*null,axis=0)<1e-8 if len(null) else np.ones(len(features),dtype=bool)
    error=np.exp(y[test]-X[test]@coef)-1
    return {'scope':'Parser-field reconstruction only: ratio=(applied amount+absorbed)/unmitigatedAmount. These fields can be parser-derived; this is NOT independent armor/mitigation formula validation.',
        'runtime_usable':False,'n':len(usable),'training_rank':int(rank),'feature_columns':len(features),'heldout_reports':sorted(held),'heldout_n':int(sum(test)),
        'heldout_median_absolute_relative_error':float(np.median(abs(error))),'heldout_outside_5pct':int(sum(abs(error)>.05)),
        'effects':[{'feature':f,'status_name':names.get(f.split(':')[1]),'identifiable':bool(identifiable[i]),
                    'conditional_multiplier':float(math.exp(coef[i])) if identifiable[i] else None} for i,f in enumerate(features)]}


def run():
    output=DEFAULT_OUTPUT;summary=read(output/'summary.json');heals=[];incoming=[]
    with gzip.open(output/'numeric-observations.csv.gz','rt',encoding='utf-8-sig',newline='') as file:
        for row in csv.DictReader(file):
            if row['patch_bracket']!='7.5' or row['excluded'] or row['hit_class']!='N':continue
            if row['kind']=='incoming' and row['job'] not in JOBS and row['action_type'] in ('128','1024'):
                incoming.append(decode_row(row))
            if row['kind']=='healing' and row['source_kind']=='player' and row['job'] in {'WhiteMage','Scholar','Astrologian','Sage'} and int(row['action_id']) in FIXED_HEALS:
                r=decode_row(row)
                # Flat heals do not scale with recipient armor/job; received-healing buffs remain features.
                r['target_id']=0;r['target_job']='fixed_heal_recipient'
                heals.append(r)
    healing=conditional_fit(heals,'healing','healing_features')
    for effect in healing.get('effects',[]):effect['status_name']=summary['ability_names'].get(effect['feature'].split(':')[1])
    healing['refinement']='Fixed direct healing actions only; recipients pooled, received-healing statuses retained; no missing-HP/percentage/lifesteal/pet/HoT cases.'
    healing['runtime_usable']=False
    mitigation=field_mitigation_fit(incoming,summary['ability_names'])
    by_type={t:field_mitigation_fit([r for r in incoming if r['action_type']==t],summary['ability_names']) for t in ('128','1024')}
    write_json(output/'refined-healing-and-field-mitigation.json',{'healing':healing,'parser_field_mitigation':mitigation,
        'parser_field_mitigation_by_reported_ability_type':by_type})
    # Refresh explicit contracts after adding the native Chinese healing label 恢复力.
    path=ROOT/'Sources/Combat/cn-player-actions.raw.json';raw=read(path);lookup={r['Id']:r for r in raw['Rows']}
    old=read(output/'current-level90-action-contracts.json')
    old['contracts']=[extract_contract(lookup[c['action_id']],c['job']) for c in old['contracts']]
    write_json(output/'current-level90-action-contracts.json',old)
    fits=read(output/'conditional-formula-fits.json')
    decisions=[]
    for f in fits+[healing]:
        n=f.get('heldout_n',0);failed=f.get('heldout_outside_5pct',0)
        decisions.append({'kind':f['kind'],'refinement':f.get('refinement','broad raw-amount fit'),
            'status':'rejected_for_use' if not n or failed/n>.2 else 'candidate_only',
            'heldout_n':n,'outside_5pct':failed,'runtime_usable':False})
    write_json(output/'fit-quality-decisions.json',decisions)
    print('Refined healing:',healing.get('training_n'),healing.get('heldout_n'),healing.get('heldout_outside_5pct'))
    print('Parser-field mitigation:',mitigation['n'],mitigation['heldout_n'],mitigation['heldout_median_absolute_relative_error'])


if __name__=='__main__':run()
