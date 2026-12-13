"""All-job skill observations with sourced buff rules and explicit residual states."""
import collections
import csv
import gzip
import json
import math
import re
import statistics
from fractions import Fraction as F
from pathlib import Path
from action_contracts import extract_contract, JOB_IDS
from run_known_rules import ROOT, OLD, OUT, REF, read, sha, csvout, save
from known_formula import Profile, direct_base, factors
from buff_context import Context
from job_rules import (ABBR, HEALERS, FIXED_HEAL_IDS, FIXED_DAMAGE, TARGET_DAMAGE,
                       HEAL_SOURCE, HEAL_TARGET, CARDS, role, normalize)

LINKED=ROOT/'Sources/Combat/cn-all-jobs-linked-actions-v2.json'
INDEX=ROOT/'Sources/Combat/all-jobs-source-index.json'
BENCH=ROOT/'Sources/Combat/all-jobs-npc605-profiles-v4.json'


def reference_exclusion(c):
    desc=c['resolved_description']
    values={x['value'] for x in c['potency_clauses'] if '威力' in x['label']}
    if c['unresolved_conditions']:return 'unresolved_tooltip_macro'
    if c['source_unlock_level'] is None or c['source_unlock_level']>90:return 'not_confirmed_available_at90'
    if len(values)!=1:return 'multiple_potency_branches_need_explicit_state'
    if c.get('conditional_guarantee_text'):return 'conditional_hit_guarantee_needs_explicit_state'
    if any(s in desc for s in ('持续伤害','伤害区域','威力随','威力会','威力根据')):return 'periodic_or_variable_potency'
    if any(s in desc for s in ('命令显现','命其发动','分身对')):return 'pet_or_clone_requires_separate_formula'
    if re.search(r'连续\d+次',desc):return 'multi_hit_requires_packet_contract'
    if c['kind'] not in ('spell','ability','weaponskill'):return 'unresolved_action_kind'
    if c['job']=='BlackMage':return 'elemental_gauge_and_enochian_not_in_aura_export'
    return None


def contract_for(row, job):
    adapted={**row,'Fields':{'ClassJobLevel':row.get('Level')}}
    return extract_contract(adapted,job)


def load_contracts():
    rows={r['Id']:r for r in read(LINKED)['Rows']}
    old=read(OLD/'summary.json'); observed={(r['job'],r['action_id']) for report in old['reports']
              for r in report['ability_inventory'] if r['job'] in ABBR and r['kind'] in ('damage','healing')}
    index=read(INDEX);aliases={v:k for k,v in ABBR.items()};kinds={};unlock={}
    for j in index['jobs']:
        job=aliases.get(j['job'])
        if not job:continue
        for a in j['actions']:
            if (a.get('id') or 0)>0:
                kinds[job,a['id']]=a.get('kind');unlock[job,a['id']]=a.get('sourceUnlockLevel')
                if a.get('sourceUnlockLevel') is not None and a['sourceUnlockLevel']<=90:observed.add((job,a['id']))
    out={}
    for job,aid in sorted(observed):
        source_id=24318 if (job,aid)==('Sage',27524) else aid
        if source_id not in rows:continue
        r=rows[source_id]
        if r.get('IsPvP'):continue
        c=contract_for(r,job);c['event_action_id']=aid;c['source_action_id']=source_id
        c['kind']=kinds.get((job,source_id));c['source_unlock_level']=unlock.get((job,source_id),r.get('Level'))
        if source_id!=aid:c['alias_scope']='Sage Pneuma healing event27524; potency from source action24318. No damage mapping inferred.'
        out[job,aid]=c
    return out,rows


def rule_sources(rows):
    records=[]
    for label,book in [('source_damage',FIXED_DAMAGE),('target_damage',TARGET_DAMAGE)]:
        for sid,(percent,aid,job) in book.items():
            contract=contract_for(rows[aid],job)
            if str(percent)+'%' not in contract['resolved_description']:
                raise ValueError(f'Sourced percentage missing for {sid}: {aid}')
            records.append({'scope':label,'status_id':sid,'percent':percent,'source_action':aid,'contract':contract})
    for label,book in [('source_healing',HEAL_SOURCE),('received_healing',HEAL_TARGET)]:
        for sid,(percent,scope,aid,job) in book.items():
            contract=contract_for(rows[aid],job)
            # Zoe describes 1.5x; Thrill's spell-recovery bonus is a trait, not the base tooltip.
            if str(percent)+'%' not in contract['resolved_description'] and sid not in (1002611,1000087):
                raise ValueError(f'Sourced healing percentage missing for {sid}: {aid}')
            records.append({'scope':label,'status_id':sid,'percent':percent,'applies_to':scope,
                            'source_action':aid,'contract':contract,
                            'extra_source':{'url':'https://na.finalfantasyxiv.com/jobguide/warrior/',
                                            'trait':'Enhanced Thrill of Battle, level78; healing actions, not only spells',
                                            'retained_file':'Sources/Combat/OfficialJobGuides/WAR.html',
                                            'sha256':sha(ROOT/'Sources/Combat/OfficialJobGuides/WAR.html'),
                                            'cn_status_file':'Sources/Combat/cn-vital-statuses-20261027.json'} if sid==1000087 else None})
    for sid,aid in CARDS.items():records.append({'scope':'recipient_role_card','status_id':sid,'contract':contract_for(rows[aid],'Astrologian')})
    save('all-job-known-rule-inputs.json',{'source':str(LINKED.relative_to(ROOT)),'sha256':sha(LINKED),
                                        'rules':records,'rule_module_sha256':sha(Path(__file__).with_name('job_rules.py'))})


def reference_table(contracts):
    profiles={r['JobName']:r for r in read(BENCH)};results=[];gaps=[]
    for (job,aid),c in contracts.items():
        clauses=[x for x in c['potency_clauses'] if '威力' in x['label']]
        if not clauses:continue
        desc=c['resolved_description'];values={x['value'] for x in clauses}
        reason=reference_exclusion(c)
        if reason:gaps.append({'job':job,'action_id':aid,'name':c['name'],'reason':reason});continue
        p=profiles[ABBR[job]]
        profile=Profile(p['MainStat'],p['Determination'],p['CriticalHit'],p['DirectHit'],p['WeaponDamage'],
                        p['MainStatJobModifier'],role(job),p['Tenacity'])
        trait=F(13,10) if role(job) in ('Healer','Caster') else F(12,10) if role(job)=='Ranged' else F(1)
        potency=next(iter(values))
        if potency<=0:continue
        base=direct_base(profile,potency,trait,forced_dh=c['guaranteed_direct_text'])
        crit=F(factors(profile)['crit1000'],1000)
        row={'job':job,'action_id':aid,'name':c['name'],'potency':potency,'profile':'CN90_i605_NPC_benchmark_no_food_no_party_no_materia',
             'main':profile.main,'det':profile.det,'crit':profile.crit,'dh':profile.dh,'wd':profile.wd,
             'trait_factor':float(trait),'base':base,'guaranteed_critical':c['guaranteed_critical_text'],
             'guaranteed_direct':c['guaranteed_direct_text'],
             'scope':'Single explicit tooltip potency, primary target; no active buffs, conditional bonuses or guaranteed-hit rate-buff conversion. Not current BiS or a log player.'}
        for h,m in [('N',F(1)),('ND',F(5,4)),('C',crit),('CD',crit*F(5,4))]:
            allowed=(not c['guaranteed_critical_text'] or h in ('C','CD')) and (not c['guaranteed_direct_text'] or h in ('ND','CD'))
            row[h+'_nominal']=int(base*m) if allowed else ''
        results.append(row)
    csvout('all-job-reference-direct-values.csv',results);csvout('all-job-reference-gaps.csv',gaps)
    return results,gaps


def published_reference_table(reference):
    """Keep each published outfit separate; never assign it to a logged actor."""
    aliases={v:k for k,v in ABBR.items()};out=[]
    for record in read(REF/'index.json')['records']:
        job=aliases.get(record['job'])
        for entry in record.get('sets',[]):
            sheet=read(REF/entry['file']);outfit=sheet['sets'][entry['index']]
            c=outfit['computedStats'];j=c['jobStats'];main=j['mainStat']
            p=Profile(c[main],c['determination'],c['crit'],c['dhit'],
                      c['wdMag'] if j['combatRole'] in ('Caster','Healer') else c['wdPhys'],
                      j['jobStatMultipliers'][main],j['combatRole'],c['tenacity'],sheet['level'],sheet.get('ilvlSync'))
            try:p.check()
            except ValueError:continue
            custom_ids={i['fakeId'] for i in sheet.get('customItems',[])}
            custom=any(i['id'] in custom_ids for i in outfit['items'].values())
            for r in reference:
                if r['job']!=job:continue
                trait=F(13,10) if p.role in ('Caster','Healer') else F(12,10) if p.role=='Ranged' else F(1)
                base=direct_base(p,r['potency'],trait,forced_dh=r['guaranteed_direct'])
                crit=F(factors(p)['crit1000'],1000)
                row={**r,'profile':outfit['name'],'profile_source':record['source'],
                     'profile_file':entry['file'],'profile_index':entry['index'],
                     'profile_sha256':sha(REF/entry['file']),'custom_items':custom,
                     'input_matches_pin':record['computed_input_matches_pin'],
                     'party_percent_already_included':sheet.get('partyBonus'),
                     'food_already_included':outfit.get('food'),'main':p.main,'det':p.det,'crit':p.crit,
                     'dh':p.dh,'wd':p.wd,'base':base,
                     'scope':'Published international outfit, current CN90 potency; CN availability unverified. Not a log player. No active buffs or guaranteed-hit rate-buff conversion.'}
                for h,m in [('N',F(1)),('ND',F(5,4)),('C',crit),('CD',crit*F(5,4))]:
                    row[h+'_nominal']=int(base*m) if r[h+'_nominal']!='' else ''
                out.append(row)
    csvout('all-job-published-reference-values.csv',out)
    return out


def summarize_groups(groups, names):
    out=[]
    for key,players in sorted(groups.items()):
        job,kind,aid,hit,bonus,phase,target,state=key
        included={player:es for player,es in players.items() if len(es)>=5}
        if not included:continue
        means=[statistics.mean(x['value'] for x in es) for es in included.values()]
        ordered=sorted(means);cut=len(means)//10 if len(means)>=10 else 0
        trimmed=ordered[cut:-cut] if cut else ordered
        out.append({'job':job,'kind':kind,'action_id':aid,'action':names.get(str(aid),str(aid)),
                    'hit_class':hit,'bonus_percent':bonus,'phase':phase,'target_category':target,
                    'remaining_state':state,'players':len(means),'events':sum(map(len,included.values())),
                    'equal_player_mean':statistics.mean(means),'trimmed_player_mean':statistics.mean(trimmed),
                    'trim_each_tail':cut,'between_player_sd':statistics.stdev(means) if len(means)>1 else '',
                    'min_player_mean':min(means),'max_player_mean':max(means),
                    'quality':'multi_player' if len(means)>=3 else 'limited_players',
                    'scope':'Known fixed buffs removed; hit class and remaining potency/gauge/rate state retained. Gear/food differ. Not a universal unbuffed value.'})
    return out


def run():
    provenance=read(OLD/'evidence-identities.json')['outputs']
    for name in ('numeric-observations.csv.gz','summary.json'):
        if sha(OLD/name)!=provenance[name]:raise ValueError('Canonical input identity changed: '+name)
    contracts,rawrows=load_contracts();rule_sources(rawrows)
    save('all-job-level90-contracts.json',{'source_sha256':sha(LINKED),'contracts':list(contracts.values())})
    reference,gaps=reference_table(contracts)
    published=published_reference_table(reference)
    context=Context(read(OUT/'buff-strength-context.json'));summary=read(OLD/'summary.json');names=summary['ability_names']
    groups=collections.defaultdict(lambda:collections.defaultdict(list));rejects=collections.Counter();counts=collections.Counter()
    event_fields=['job','kind','action_id','hit_class','bonus_percent','report','player_key','phase','target_category',
                  'remaining_state','original_amount','adjusted_amount','known_buff_factor','source_ref','rules']
    path=OUT/'all-job-known-normalized-events.csv.gz'
    with gzip.open(path,'wt',encoding='utf-8-sig',newline='') as dest,gzip.open(OLD/'numeric-observations.csv.gz','rt',encoding='utf-8-sig',newline='') as source:
        writer=csv.DictWriter(dest,fieldnames=event_fields);writer.writeheader()
        for row in csv.DictReader(source):
            job=row['job'];kind=row['kind']
            if job not in ABBR or row['patch_bracket']!='7.5' or row['source_kind']!='player' or kind not in ('damage','healing'):continue
            aid=int(row['action_id']);c=contracts.get((job,aid))
            reason=row['excluded']
            if not reason and row['hit_class'] not in ('N','ND','C','CD'):reason='unknown_hit_class'
            if not reason and (aid in (7,8) or aid>=1000000):reason='auto_or_status_effect_requires_separate_contract'
            if not reason and (not c or c['unresolved_conditions']):reason='missing_or_unresolved_skill_contract'
            if not reason and (c['source_unlock_level'] is None or c['source_unlock_level']>90):reason='not_confirmed_available_at90'
            if not reason and kind=='healing' and (job not in HEALERS or aid not in FIXED_HEAL_IDS):reason='not_fixed_player_healer_direct_heal'
            if reason:rejects[job,kind,reason]+=1;continue
            value,unknown=normalize(row,names,context,c)
            if unknown:
                for r in unknown:rejects[job,kind,r]+=1
                continue
            # Only a caster's relevant potency/rate state remains. Amount already includes
            # overheal in the canonical input, so add no overheal a second time.
            state=json.dumps(value['potency_state'],separators=(',',':'))
            target=row['target_game_id'] if kind=='damage' else 'fixed_heal_recipient'
            key=(job,kind,aid,row['hit_class'],row['bonus_percent'],row['phase'],target,state)
            record={'value':value['amount'],'ref':row['source_ref']}
            groups[key][row['player_key']].append(record);counts[job,kind]+=1
            writer.writerow({'job':job,'kind':kind,'action_id':aid,'hit_class':row['hit_class'],'bonus_percent':row['bonus_percent'],
                             'report':row['report'],'player_key':row['player_key'],'phase':row['phase'],'target_category':target,
                             'remaining_state':state,'original_amount':row['amount'],'adjusted_amount':value['amount'],
                             'known_buff_factor':value['known_buff_factor'],'source_ref':row['source_ref'],
                             'rules':json.dumps(value['rules'],separators=(',',':'))})
    results=summarize_groups(groups,names)
    csvout('all-job-damage-means.csv',[r for r in results if r['kind']=='damage'])
    csvout('all-job-fixed-healing-means.csv',[r for r in results if r['kind']=='healing'])
    csvout('all-job-exclusions.csv',[{'job':j,'kind':k,'reason':r,'count':n} for (j,k,r),n in sorted(rejects.items())])
    coverage=[]
    for job in ABBR:
        r=[x for x in results if x['job']==job]
        coverage.append({'job':job,'damage_events':counts[job,'damage'],'healing_events':counts[job,'healing'],
                         'damage_action_states':sum(x['kind']=='damage' for x in r),
                         'healing_action_states':sum(x['kind']=='healing' for x in r),
                         'multi_player_states':sum(x['players']>=3 for x in r),
                         'reference_direct_actions':sum(x['job']==job for x in reference)})
    csvout('all-job-coverage.csv',coverage)
    result={'coverage':coverage,'normalized_events':sum(counts.values()),'skill_state_means':len(results),
            'damage_events':sum(n for (j,k),n in counts.items() if k=='damage'),
            'healing_events':sum(n for (j,k),n in counts.items() if k=='healing'),
            'published_reference_rows':len(published),'published_reference_jobs':len({r['job'] for r in published}),
            'formula_reference_rows':len(reference),'reference_gaps':len(gaps),'source_contracts':len(contracts),
            'normalized_damage_jobs':sum(c['damage_events']>0 for c in coverage),
            'healing_basis':'Applied nominal healing, including overheal once; fixed player-cast healer actions only.',
            'not_completed':['BLM elemental/Enochian and DRK Darkside gauge state are not recovered from aura exports.',
                             'Conditional potency and forced-hit rate-buff conversions remain labelled states, not guessed normal-hit values.',
                             'Periodic/pet/shield/variable-healing and incoming mitigation settlement need separate contracts.',
                             'Reference gear is an explicit CN benchmark, not BiS or observed player gear.'],
            'runtime_changed':False,'runtime_accepted':False}
    inputs=[LINKED,INDEX,BENCH,OLD/'numeric-observations.csv.gz',OLD/'summary.json',OLD/'evidence-identities.json',
            OUT/'buff-strength-context.json',ROOT/'Sources/Combat/OfficialJobGuides/WAR.html',
            ROOT/'Sources/Combat/cn-vital-statuses-20261027.json']
    inputs+=list(REF.glob('*.json'))+[Path(__file__).with_name(x) for x in
             ('analyze_known_jobs.py','job_rules.py','buff_context.py','known_formula.py','run_known_rules.py','action_contracts.py')]
    result['input_sha256']={str(p.relative_to(ROOT)):sha(p) for p in inputs}
    save('all-job-summary.json',result)
    print(json.dumps(result,ensure_ascii=True,indent=2),flush=True)


if __name__=='__main__':run()
