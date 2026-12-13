"""Offline CN multi-job observations and conditional numerical fits; no runtime writes.

Raw API multipliers are parser outputs, not an independent damage formula. This tool
keeps that descriptive normalization separate from fits against actual hit amounts.
"""
from __future__ import annotations
import argparse
import bisect
import collections
import csv
import gzip
import hashlib
import json
import math
import statistics
from pathlib import Path
import numpy as np
from fetch_public_dsr import JOBS, ROOT
from action_contracts import extract_contract

DEFAULT_INPUT = ROOT / 'Sources/Combat/FFLogs/PublicExports/cn-dsr-20241030-20261030'
DEFAULT_OUTPUT = ROOT / 'Evidence/CombatCalibration20261030/cn-multijob'
DAMAGE_BUFFS = {'Power Surge','Lance Charge','Life of the Dragon','No Mercy','Surging Tempest',
    'Fugetsu','Riddle of Fire','Raging Strikes','Fight or Flight',"Hunter's Instinct",'Embolden',
    'Standard Finish','Technical Finish','Divination','Brotherhood','Arcane Circle','Searing Light',
    'Starry Muse',"Mage's Ballad",'Radiant Finale','The Balance','The Spear','Dokumori','Mug',
    'Trick Attack',"Kunai's Bane","Death's Design"}
HEAL_BUFFS = {'Dissipation','Fey Illumination','Temperance','Neutral Sect','Asylum','Mantra',
    'Krasis','Autophysis','Protraction','The Arrow','Zoe','Physis II','Thrill of Battle',"Nature's Minne"}
MIT_BUFFS = {'Rampart','Sentinel','Vengeance','Nebula','Shadow Wall','Dark Mind','Oblation',
    'Heart of Corundum','Clarity of Corundum','Heart of Stone','Holy Sheltron',"Knight's Resolve",
    'Intervention','Nascent Flash','Bloodwhetting','Stem the Flow','Reprisal','Addle','Feint',
    'Troubadour','Shield Samba','Tactician','Kerachole','Taurochole','Holos','Sacred Soil',
    'Collective Unconscious','Temperance','Expedience','Desperate Measures','Dark Missionary',
    'Heart of Light','Passage of Arms','Fey Illumination','Magick Barrier','Riddle of Earth',
    'Bulwark','Camouflage','Arms Up','Stronghold','Last Bastion','Shield Wall',
    'Physical Vulnerability Up','Magic Vulnerability Up','Damage Up','Damage Down'}
RATE_BUFFS = {'Battle Litany','Chain Stratagem','Devilment',"The Wanderer's Minuet",'Battle Voice',"Army's Paeon"}
POTENCY_WORDS = ('Fury','Form','Perfect Balance','Formless Fist','Requiescat','Divine Might',
    'Kassatsu','Meisui','Barrage','Acceleration','Venom','Honed','Enhanced','Immortal Sacrifice',
    'Reawaken','Inner Release','Life Surge','Reassemble','Manafication','Astral Fire','Umbral Ice')
BLOCK_WORDS = {'Medicated','Weakness','Brink of Death','Damage Down','Damage Up','Discomposed',
               'Hallowed Ground','Superbolide','Holmgang','Walking Dead','Undead Rebirth'}
STABLE_PHASES = {2,3,6,8}


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def write_json(path, data):
    path.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')


def write_csv(path, rows):
    fields = sorted({key for row in rows for key in row})
    opener = gzip.open if path.suffix == '.gz' else open
    with opener(path,'wt',encoding='utf-8-sig',newline='') as file:
        w=csv.DictWriter(file,fieldnames=fields);w.writeheader()
        for row in rows:
            w.writerow({k:json.dumps(v,ensure_ascii=False,separators=(',',':')) if isinstance(v,(dict,list,tuple)) else v for k,v in row.items()})


def key(e):
    return (e.get('sourceID'),e.get('sourceInstance'),e.get('packetID'),e.get('abilityGameID'),e.get('targetID'),e.get('targetInstance'))


def hit_class(e):
    if e.get('hitType') not in (1,2):return 'other'
    return ('C' if e['hitType']==2 else 'N') + ('D' if e.get('directHit') else '')


def total_heal(e):
    # Keep effective and overheal separate in evidence; their sum is an explicit derived field.
    if not isinstance(e.get('amount'),(int,float)) or e.get('amount',0)<0:return None
    if e.get('overheal',0)<0 or e.get('absorbed',0)>0:return None
    return e['amount']+e.get('overheal',0)


def pair(calculation, applications, healing=False):
    if calculation.get('packetID') is None:return []
    return [(ref,event) for ref,event in applications if key(event)==key(calculation)
            and 0<=event['timestamp']-calculation['timestamp']<=10000
            and (total_heal(event) if healing else event.get('amount')) == (total_heal(calculation) if healing else calculation.get('amount'))]


def load_report(folder):
    manifest=read(folder/'manifest.json')
    if sha(folder/'metadata.json')!=manifest['metadata_sha256']:raise ValueError('Metadata hash mismatch')
    report=read(folder/'metadata.json')['response']['data']['reportData']['report']
    if report['region']['slug']!='CN':raise ValueError('Non-CN report excluded')
    fight=report['fights'][0]
    if not fight['kill'] or fight['encounterID'] not in (1065,1076):raise ValueError('Not a verified DSR kill')
    events=[];cursor=fight['startTime']
    for page in manifest['pages']:
        path=folder/page['file']
        if sha(path)!=page['sha256']:raise ValueError('Page hash mismatch')
        with gzip.open(path,'rt',encoding='utf-8') as file:envelope=json.load(file)
        if envelope['variables']['start']!=cursor or envelope['variables']['end']!=fight['endTime']:raise ValueError('Pagination discontinuity')
        obj=envelope['response']['data']['reportData']['report']['events']
        if len(obj['data'])!=page['count'] or obj['nextPageTimestamp']!=page['next_cursor']:raise ValueError('Page manifest mismatch')
        for index,event in enumerate(obj['data']):events.append((f"{folder.name}/{page['file']}#/response/data/reportData/report/events/data/{index}",event))
        cursor=obj['nextPageTimestamp']
    if cursor is not None:raise ValueError('Incomplete pagination')
    return report,manifest,sorted(enumerate(events),key=lambda x:(x[1][1]['timestamp'],x[0]))


def snapshot(states, actor, instance=None):
    return tuple(sorted((aid,source,stack) for (aid,source),stack in states.get((actor,instance),{}).items()))


def relevant_transition(event, names):
    return 'buff' in event['type'] and names.get(event.get('abilityGameID')) in DAMAGE_BUFFS|HEAL_BUFFS|MIT_BUFFS|RATE_BUFFS|BLOCK_WORDS


def feature_list(auras, prefix, names, allowed):
    return [f'{prefix}:{aid}:{stack}' for aid,source,stack in auras if names.get(aid) in allowed]


def audit_report(folder):
    report,manifest,ordered=load_report(folder)
    fight=report['fights'][0];selection=manifest['selection'];patch=selection.get('partition_patch_label',str(selection['ranking_patch_bracket']))
    actors={a['id']:a for a in report['masterData']['actors']}
    names={a['gameID']:a['name'] for a in report['masterData']['abilities']}
    types={a['gameID']:a.get('type') for a in report['masterData']['abilities']}
    players={i for i in fight['friendlyPlayers'] if actors.get(i,{}).get('subType') in JOBS}
    applications=collections.defaultdict(list);packets=collections.defaultdict(set);changes=collections.defaultdict(list);ci={}
    for _,(ref,e) in ordered:
        if e['type'] in ('damage','heal'):applications[(e['type'],key(e))].append((ref,e))
        if e['type']=='calculateddamage':packets[key(e)[:4]].add((e.get('targetID'),e.get('targetInstance')))
        if relevant_transition(e,names):changes[e.get('targetID')].append(e['timestamp'])
        if e['type']=='combatantinfo':ci[e['sourceID']]=e
    consumed=set()
    for _,(_,e) in ordered:
        if e['type'] in ('calculateddamage','calculatedheal'):
            healing=e['type']=='calculatedheal'
            matches=pair(e,applications[('heal' if healing else 'damage',key(e))],healing)
            if len(matches)==1:consumed.add(matches[0][0])
    states=collections.defaultdict(dict);rows=[];used=set();unknown=collections.Counter();ability_counts=collections.Counter()
    phases=sorted(fight.get('phaseTransitions',[]),key=lambda p:(p['startTime'],p['id']))
    for _,(ref,e) in ordered:
        typ=e['type'];src=e.get('sourceID');tgt=e.get('targetID');aid=e.get('abilityGameID');ts=e['timestamp']
        if typ=='combatantinfo':
            for aura in e.get('auras',[]):states[(src,None)][(aura['ability'],aura.get('source',-1))]=aura.get('stacks',aura.get('stack',1))
        if typ in ('applybuff','refreshbuff','applydebuff','refreshdebuff','applybuffstack','applydebuffstack','removebuffstack','removedebuffstack'):
            # Replace same status/source; missing source cannot silently merge known owners.
            states[(tgt,e.get('targetInstance'))][(aid,src if src is not None else -1)]=e.get('stack',1)
        if typ in ('removebuff','removedebuff'):
            state=states[(tgt,e.get('targetInstance'))]
            if src is None:
                for old in list(state):
                    if old[0]==aid:state.pop(old)
            else:state.pop((aid,src),None)
        if typ not in ('calculateddamage','calculatedheal','damage','heal','absorbed'):continue
        source=actors.get(src,{});target=actors.get(tgt,{})
        owner=source.get('petOwner') if source.get('petOwner') in players else src
        job=actors.get(owner,{}).get('subType')
        if owner not in players and tgt not in players:continue
        if typ in ('damage','heal'):
            if ref in consumed:continue
            # Applications can precede their calculations in original event order; match index, not iteration order.
            # Most direct application rows are consumed at the earlier calculation timestamp.
        source_auras=snapshot(states,src,e.get('sourceInstance'));target_auras=snapshot(states,tgt,e.get('targetInstance'))
        paired=[];app={};amount=e.get('amount');kind=''
        if typ.startswith('calculated'):
            healing=typ=='calculatedheal'
            paired=pair(e,applications[('heal' if healing else 'damage',key(e))],healing)
            if len(paired)==1:used.add(paired[0][0]);app=paired[0][1]
            amount=total_heal(e) if healing else e.get('amount')
            kind='healing' if healing else ('damage' if owner in players and tgt not in players else 'incoming')
        elif typ=='absorbed':kind='shield_absorption'
        else:
            kind=('periodic_healing' if typ=='heal' else 'periodic_damage') if e.get('tick') else 'unpaired_application'
            amount=total_heal(e) if typ=='heal' else e.get('amount')
        phase=next((p['id'] for p in reversed(phases) if p['startTime']<=ts),0)
        source_names={names.get(a) for a,s,n in source_auras};target_names={names.get(a) for a,s,n in target_auras}
        potency_state=tuple((a,n) for a,s,n in source_auras if any(word in names.get(a,'') for word in POTENCY_WORDS))
        # Personal target buffs only affect their owner's damage; owner is retained in raw aura snapshots.
        personal={"Death's Design",'Trick Attack',"Kunai's Bane"}
        offensive_target=tuple(a for a in target_auras if names.get(a[0]) not in personal or a[1]==owner)
        features=feature_list(source_auras,'S',names,DAMAGE_BUFFS)+feature_list(offensive_target,'T',names,DAMAGE_BUFFS)
        heal_features=feature_list(source_auras,'S',names,HEAL_BUFFS)+feature_list(target_auras,'T',names,HEAL_BUFFS)
        mit_features=feature_list(source_auras,'S',names,MIT_BUFFS)+feature_list(target_auras,'T',names,MIT_BUFFS)
        near=False
        for participant in (src,tgt):
            times=changes[participant];idx=bisect.bisect_left(times,ts)
            near=near or any(abs(t-ts)<=100 for t in times[max(0,idx-1):idx+1])
        reasons=[]
        if typ.startswith('calculated') and (len(paired)!=1 or e.get('unpaired')):reasons.append('unconfirmed_application')
        if amount is None or amount<=0:reasons.append('nonpositive_or_unknown_amount')
        if kind=='damage' and len(packets[key(e)[:4]])!=1:reasons.append('multi_target_packet')
        if phase not in STABLE_PHASES:reasons.append('nonbaseline_phase')
        if (source_names|target_names)&BLOCK_WORDS:reasons.append('potion_weakness_or_special_modifier')
        if near:reasons.append('aura_transition_100ms')
        if ci.get(owner,{}).get('level')!=90 and owner in players:reasons.append('level_not_90')
        if kind not in ('damage','healing','incoming'):reasons.append('separate_periodic_pet_or_absorption_model')
        actor=actors.get(owner,{})
        # Report-local actor IDs are never globally joined. Server/name identity is a fallible stable proxy.
        identity=(actor.get('name'),actor.get('server'),job)
        player_id=hashlib.sha256(json.dumps(identity,ensure_ascii=False).encode()).hexdigest()[:16] if actor.get('server') else f'{folder.name}:{owner}'
        multiplier=e.get('multiplier')
        model_target=tuple((a,s,n) for a,s,n in target_auras if names.get(a) not in DAMAGE_BUFFS|RATE_BUFFS|HEAL_BUFFS|MIT_BUFFS and names.get(a) not in ('Chaos Thrust','Chaotic Spring','Higanbana','Dia','Biolysis','Combust III','Eukrasian Dosis III','High Thunder','Caustic Bite','Stormbite','Demolish'))
        if kind in ('healing','incoming'):
            # Retain residual relevant recipient states; ordinary HoTs/MP/haste do not
            # create a new recipient healing/defense formula. Unknown effects remain a limit.
            relevant_words=('Recovery Down','Infirmity','Healing','Vulnerability','Resistance','Invulnerable')
            model_target=tuple((a,s,n) for a,s,n in target_auras if names.get(a) not in HEAL_BUFFS|MIT_BUFFS
                               and any(word in names.get(a,'') for word in relevant_words))
        row={'report':folder.name,'patch_bracket':patch,'source_ref':ref,'application_ref':paired[0][0] if len(paired)==1 else '',
            'kind':kind,'job':job or '', 'source_id':src,'source_instance':e.get('sourceInstance'),'owner_id':owner,'player_key':player_id,
            'source_kind':'player' if src==owner else 'pet','source_game_id':source.get('gameID'),
            'target_id':tgt,'target_instance':e.get('targetInstance'),'target_job':target.get('subType'),
            'target_game_id':target.get('gameID'),'timestamp':ts,'phase':phase,'action_id':aid,'action':names.get(aid,str(aid)),
            'action_type':types.get(aid),'hit_class':hit_class(e),'bonus_percent':e.get('bonusPercent'),
            'amount':amount,'raw_amount':e.get('amount'),'reported_multiplier':multiplier,
            'reported_multiplier_adjusted':amount/multiplier if amount is not None and isinstance(multiplier,(int,float)) and multiplier>0 else None,
            'applied_amount':app.get('amount'),'overheal':app.get('overheal',e.get('overheal')),
            'absorbed':app.get('absorbed',e.get('absorbed')),'mitigated':app.get('mitigated',e.get('mitigated')),
            'unmitigated_amount':app.get('unmitigatedAmount',e.get('unmitigatedAmount')),
            'raw_damage':app.get('rawDamage',e.get('rawDamage')),'overkill':app.get('overkill',e.get('overkill')),
            'blocked':app.get('blocked',e.get('blocked')),'tick':e.get('tick'),
            'source_auras':source_auras,'target_auras':target_auras,'potency_state':potency_state,
            'target_state':model_target,'damage_features':sorted(set(features)),'healing_features':sorted(set(heal_features)),
            'mitigation_features':sorted(set(mit_features)),'source_resources':e.get('sourceResources'),
            'target_resources':e.get('targetResources'),'excluded':';'.join(reasons)}
        rows.append(row);ability_counts[(job,kind,aid)]+=1
        for reason in reasons:unknown[reason]+=1
    player_meta=[]
    for player in sorted(players):
        a=actors[player];info=ci.get(player,{})
        player_meta.append({'actor_id':player,'job':a['subType'],'server_available':bool(a.get('server')),
                            'level':info.get('level'),'combatantinfo':info})
    return rows,{'report':folder.name,'patch_bracket':patch,'region':report['region'],'source_url':manifest['source_url'],
        'manifest_sha256':sha(folder/'manifest.json'),'raw_events':len(ordered),'numeric_observations':len(rows),
        'players':player_meta,'excluded_counts':dict(unknown),'ability_inventory':[{'job':j,'kind':k,'action_id':a,'count':n} for (j,k,a),n in ability_counts.items()]},names


def summarize(values):
    return {'n':len(values),'mean':statistics.mean(values),'median':statistics.median(values),
            'sd':statistics.stdev(values) if len(values)>1 else None,'min':min(values),'max':max(values)}


def state_key(row, include_phase=True):
    return (row['patch_bracket'],row['job'],row['kind'],row['action_id'],row['source_kind'],row['source_game_id'] if row['source_kind']=='pet' else None,
            row['bonus_percent'],row['potency_state'],row['target_game_id'] if row['kind']=='damage' else row['target_job'],
            row['phase'] if include_phase else None)


def player_balanced(groups):
    """Equal players, not equal hits or equal reports; retain spread and lack of independence."""
    per_player=collections.defaultdict(list)
    for player,values in groups:per_player[player].extend(values)
    means=[statistics.mean(v) for v in per_player.values() if len(v)>=5]
    if not means:return None
    ordered=sorted(means);trim=len(ordered)//10 if len(ordered)>=10 else 0
    selected=ordered[trim:len(ordered)-trim] if trim else ordered
    return {'players':len(means),'hits':sum(len(v) for v in per_player.values() if len(v)>=5),
        'equal_player_mean':statistics.mean(means),'player_median':statistics.median(means),
        'trimmed_player_mean':statistics.mean(selected),'trim_each_tail':trim,
        'between_player_sd':statistics.stdev(means) if len(means)>1 else None,
        'min_player_mean':min(means),'max_player_mean':max(means),
        'status':'multi_player_descriptive' if len(means)>=3 else 'insufficient_independent_players'}


def distributions(rows):
    groups=collections.defaultdict(list)
    for r in rows:
        if r['excluded'] or r['kind'] not in ('damage','healing'):continue
        value=r['reported_multiplier_adjusted']
        if value is None:continue
        groups[(state_key(r),r['hit_class'],r['player_key'])].append(value)
    by_state=collections.defaultdict(list);player_rows=[]
    for (s,h,p),values in groups.items():
        by_state[(s,h)].append((p,values))
        player_rows.append({'state':s,'hit_class':h,'player_key':p,**summarize(values)})
    results=[]
    for (s,h),values in by_state.items():
        balanced=player_balanced(values)
        if balanced:results.append({'state':s,'patch_bracket':s[0],'job':s[1],'kind':s[2],'action_id':s[3],'hit_class':h,**balanced})
    return player_rows,results


def hit_ratios(rows, names=None):
    names=names or {}
    groups=collections.defaultdict(lambda:collections.defaultdict(list))
    for r in rows:
        if r['excluded'] or r['kind'] not in ('damage','healing') or r['source_kind']!='player':continue
        # Match offensive/healing/crit-rate auras and parser multiplier; unrelated shields/HoTs
        # would fragment every cast. Unknown unmodeled aura semantics remain a stated limitation.
        relevant=DAMAGE_BUFFS|HEAL_BUFFS|RATE_BUFFS
        sa=tuple(a for a in r['source_auras'] if names.get(a[0]) in relevant)
        ta=tuple(a for a in r['target_auras'] if names.get(a[0]) in relevant)
        s=(r['report'],r['player_key'],state_key(r),r['reported_multiplier'],sa,ta)
        groups[s][r['hit_class']].append(r['amount'])
    result=[]
    for (report,player,state,multiplier,sa,ta),g in groups.items():
        if len(g['N'])<3:continue
        for kind in ('ND','C','CD'):
            if len(g[kind])<3:continue
            result.append({'report':report,'player_key':player,'patch_bracket':state[0],'job':state[1],
                'kind':state[2],'action_id':state[3],'hit_class':kind,'normal_n':len(g['N']),'classified_n':len(g[kind]),
                'ratio':statistics.mean(g[kind])/statistics.mean(g['N']),
                'state':state,'reported_multiplier':multiplier,'source_auras':sa,'target_auras':ta})
    return result


def positional_ratios(rows):
    groups=collections.defaultdict(lambda:collections.defaultdict(list))
    for r in rows:
        if r['excluded'] or r['kind']!='damage' or r['hit_class']!='N' or r['action_id'] not in (3554,3556):continue
        # bonusPercent is retained as a raw category; not assumed to be a potency percentage.
        groups[(r['report'],r['player_key'],r['patch_bracket'],r['action_id'],r['phase'])][r['bonus_percent']].append(r['reported_multiplier_adjusted'])
    result=[]
    for (report,player,patch,aid,phase),g in groups.items():
        populated=[(bonus,v) for bonus,v in g.items() if len(v)>=2]
        for i,(a,va) in enumerate(populated):
            for b,vb in populated[i+1:]:
                lo,hi=sorted([(a,va),(b,vb)],key=lambda item:statistics.mean(item[1]))
                ratio=statistics.mean(hi[1])/statistics.mean(lo[1])
                result.append({'report':report,'player_key':player,'patch_bracket':patch,'action_id':aid,'phase':phase,
                    'low_bonus_category':lo[0],'high_bonus_category':hi[0],'low_n':len(lo[1]),'high_n':len(hi[1]),
                    'ratio':ratio,'current_local_level90_candidate_ratio':300/260,
                    'candidate_relative_error':ratio/(300/260)-1,
                    'classification':'candidate_only; historical potency and positional semantics not assumed'})
    return result


def conditional_fit(rows, kind, feature_field):
    candidates=[]
    for r in rows:
        if r['kind']!=kind or r['excluded'] or r['hit_class']!='N' or r['patch_bracket']!='7.5':continue
        if kind!='incoming' and r['source_kind']!='player':continue
        # BLM gauge state is not yet independently reconstructed.
        if kind=='damage' and r['job']=='BlackMage':continue
        if kind=='incoming':
            if r['absorbed'] not in (None,0) or r['blocked'] not in (None,0) or r['overkill'] not in (None,0):continue
        candidates.append(r)
    feature_names=sorted({f for r in candidates for f in r[feature_field]})
    if not feature_names:return {'kind':kind,'status':'no_features'}
    index={f:i for i,f in enumerate(feature_names)};groups=collections.defaultdict(list)
    for r in candidates:
        # Each baseline absorbs character gear, action potency and fixed phase/target conditions.
        base=(r['report'],r['source_id'],r['target_id'] if kind!='damage' else None,state_key(r),r['target_state'])
        groups[base].append(r)
    matrices=[];ys=[];validation=[];report_labels=[];n=0
    for group in groups.values():
        if len(group)<6:continue
        X=np.zeros((len(group),len(feature_names)))
        y=np.log([r['amount'] for r in group])
        for i,r in enumerate(group):
            for f in r[feature_field]:X[i,index[f]]=1
        train=np.array([i%5!=4 for i in range(len(group))]);test=~train
        xm=X[train].mean(axis=0);ym=y[train].mean()
        matrices.append(X[train]-xm);ys.append(y[train]-ym);report_labels.append(group[0]['report']);n+=sum(train)
        validation.append((X[test]-xm,y[test]-ym))
    if not matrices:return {'kind':kind,'status':'insufficient_repeated_states'}
    X=np.vstack(matrices);y=np.concatenate(ys)
    active=np.where(np.sum(X*X,axis=0)>1e-9)[0]
    if not len(active):return {'kind':kind,'status':'no_within_state_feature_variation'}
    X=X[:,active];coef,res,rank,singular=np.linalg.lstsq(X,y,rcond=1e-9)
    _,_,vt=np.linalg.svd(X,full_matrices=False);null=vt[rank:]
    identifiable=np.sum(null*null,axis=0)<1e-8 if len(null) else np.ones(len(active),dtype=bool)
    errors=np.concatenate([np.exp(yt-xt[:,active]@coef)-1 for xt,yt in validation])
    effects=[]
    for j,idx in enumerate(active):
        effects.append({'feature':feature_names[idx],'individually_identifiable':bool(identifiable[j]),
                        'conditional_multiplier':float(math.exp(coef[j])) if identifiable[j] else None,
                        'within_state_variation':float(np.sum(X[:,j]*X[:,j]))})
    cross_report={'status':'insufficient_reports'}
    distinct=sorted(set(report_labels));held_reports=set(distinct[4::5])
    if len(distinct)>=5 and held_reports:
        train_x=np.vstack([x[:,active] for x,label in zip(matrices,report_labels) if label not in held_reports])
        train_y=np.concatenate([y for y,label in zip(ys,report_labels) if label not in held_reports])
        test_x=np.vstack([x[:,active] for x,label in zip(matrices,report_labels) if label in held_reports])
        test_y=np.concatenate([y for y,label in zip(ys,report_labels) if label in held_reports])
        beta,_,train_rank,_=np.linalg.lstsq(train_x,train_y,rcond=1e-9)
        relative=np.exp(test_y-test_x@beta)-1
        cross_report={'status':'relative_effect_validation_only','held_out_reports':sorted(held_reports),
            'training_rank':int(train_rank),'feature_columns':len(active),'held_out_n':len(relative),
            'median_absolute_relative_error':float(np.median(np.abs(relative))),
            'outside_5pct':int(sum(np.abs(relative)>.05)),
            'limits':'Held-out action/profile intercepts are centered using their own means; this validates relative effects only, not absolute unseen-player damage. Report split can still share players.'}
    return {'kind':kind,'status':'exploratory_fixed_effect_fit','training_n':int(n),'rank':int(rank),'feature_columns':len(active),
        'heldout_n':len(errors),'heldout_median_absolute_relative_error':float(np.median(np.abs(errors))),
        'heldout_outside_5pct':int(sum(np.abs(errors)>.05)),'effects':effects,'cross_report_relative_validation':cross_report,
        'limits':'Within-player/action-state observational fit, not causal or an independent gear formula. Same-report every-fifth holdout; no unseen-player acceptance. Singular feature combinations are not individually reported. Unmodeled states and patch microchanges remain possible.'}


def mitigation_identity(rows):
    eligible=[]
    for r in rows:
        if r['kind']!='incoming' or r['applied_amount'] is None or r['unmitigated_amount'] is None:continue
        if r['unmitigated_amount']<=0 or r['applied_amount']<0 or (r['absorbed'] is not None and r['absorbed']<0):continue
        before_shield=r['applied_amount']+(r['absorbed'] or 0)
        eligible.append({'report':r['report'],'source_ref':r['source_ref'],'application_ref':r['application_ref'],
            'action_id':r['action_id'],'target_job':r['target_job'],'patch_bracket':r['patch_bracket'],
            'amount':r['applied_amount'],'absorbed':r['absorbed'],'mitigated':r['mitigated'],
            'unmitigated_amount':r['unmitigated_amount'],'derived_before_shield':before_shield,
            'derived_ratio':before_shield/r['unmitigated_amount'],
            'identity_residual':before_shield+r['mitigated']-r['unmitigated_amount'] if r['mitigated'] is not None else None,
            'reported_multiplier':r['reported_multiplier'],'source_auras':r['source_auras'],'target_auras':r['target_auras']})
    return eligible


def ratio_profiles(ratios, reports):
    groups=collections.defaultdict(list)
    for row in ratios:groups[(row['report'],row['player_key'],row['job'],row['patch_bracket'],row['kind'],row['hit_class'])].append(row)
    output=[]
    for (report,player,job,patch,kind,hit),group in groups.items():
        meta=next(r for r in reports if r['report']==report)
        candidates=[p for p in meta['players'] if p['job']==job]
        critical=candidates[0]['combatantinfo'].get('criticalHit') if len(candidates)==1 else None
        predicted=(1400+200*(critical-400)//1900)/1000 if critical is not None else None
        expected=1.25 if hit=='ND' else predicted*(1.25 if hit=='CD' else 1) if predicted else None
        observed=statistics.median(r['ratio'] for r in group)
        output.append({'report':report,'player_key':player,'job':job,'patch_bracket':patch,'kind':kind,'hit_class':hit,
            'matched_strata':len(group),'median_observed_ratio':observed,'actual_critical_stat':critical,
            'candidate_expected_ratio':expected,'relative_error':observed/expected-1 if expected else None,
            'scope':'Median of matched action-state means; random variation remains; simulatedCrit is never substituted for measured stats.'})
    return output


def main():
    parser=argparse.ArgumentParser();parser.add_argument('--input',type=Path,default=DEFAULT_INPUT);parser.add_argument('--output',type=Path,default=DEFAULT_OUTPUT)
    args=parser.parse_args();args.output.mkdir(parents=True,exist_ok=True)
    all_rows=[];reports=[];names={}
    for manifest in sorted(args.input.glob('*/manifest.json')):
        rows,meta,ability_names=audit_report(manifest.parent)
        all_rows.extend(rows);reports.append(meta);names.update(ability_names)
        print(meta['report'],meta['patch_bracket'],meta['raw_events'],'events',len(rows),'numeric',flush=True)
    write_csv(args.output/'numeric-observations.csv.gz',all_rows)
    player_rows,balanced=distributions(all_rows);write_csv(args.output/'player-state-means.csv',player_rows);write_csv(args.output/'job-state-means.csv',balanced)
    ratios=hit_ratios(all_rows,names);write_csv(args.output/'matched-hit-ratios.csv',ratios)
    ratio_profile=ratio_profiles(ratios,reports);write_csv(args.output/'player-hit-factor-estimates.csv',ratio_profile)
    positionals=positional_ratios(all_rows);write_csv(args.output/'positional-candidates.csv',positionals)
    mitigation=mitigation_identity(all_rows);write_csv(args.output/'mitigation-observations.csv.gz',mitigation)
    fits=[conditional_fit(all_rows,'damage','damage_features'),conditional_fit(all_rows,'healing','healing_features'),conditional_fit(all_rows,'incoming','mitigation_features')]
    for fit in fits:
        for effect in fit.get('effects',[]):effect['status_name']=names.get(int(effect['feature'].split(':')[1]),'?')
    write_json(args.output/'conditional-formula-fits.json',fits)
    catalog_path=ROOT/'Sources/Combat/cn-player-actions.raw.json';catalog=read(catalog_path)
    action_lookup={a['Id']:a for a in catalog['Rows']}
    observed=sorted({(r['job'],r['action_id']) for r in all_rows if r['job'] in JOBS and r['source_kind']=='player'})
    contracts=[extract_contract(action_lookup[aid],job) for job,aid in observed if aid in action_lookup]
    write_json(args.output/'current-level90-action-contracts.json',{'source':str(catalog_path.relative_to(ROOT)),
        'source_sha256':sha(catalog_path),'source_game_version':catalog['GameVersion'],'contracts':contracts,
        'unmapped_actions':[{'job':job,'action_id':aid} for job,aid in observed if aid not in action_lookup]})
    coverage=[]
    for job in JOBS:
        jr=[r for r in all_rows if r['job']==job and r['source_kind']=='player']
        valid=[r for r in jr if not r['excluded'] and r['kind'] in ('damage','healing')]
        coverage.append({'job':job,'player_keys':len({r['player_key'] for r in jr}),'report_player_pairs':len({(r['report'],r['source_id']) for r in jr}),
            'damage_actions_observed':len({r['action_id'] for r in jr if r['kind'] in ('damage','periodic_damage')}),
            'healing_actions_observed':len({r['action_id'] for r in jr if r['kind'] in ('healing','periodic_healing')}),
            'eligible_direct_observations':len(valid),'damage_hit_classes':dict(collections.Counter(r['hit_class'] for r in valid if r['kind']=='damage')),
            'descriptive_states_with_3plus_players':sum(r['players']>=3 for r in balanced if r['job']==job)})
    ratio_summary=[]
    for kind in ('damage','healing'):
        for hit in ('ND','C','CD'):
            items=[r for r in ratios if r['kind']==kind and r['hit_class']==hit]
            if items:
                by_player=collections.defaultdict(list)
                for row in ratio_profile:
                    if row['kind']==kind and row['hit_class']==hit:by_player[(row['player_key'],row['patch_bracket'])].append(row['median_observed_ratio'])
                ratio_summary.append({'kind':kind,'hit_class':hit,'matched_strata':len(items),'players':len({r['player_key'] for r in items}),
                    'equal_player_patch_median_ratio':statistics.median(statistics.mean(v) for v in by_player.values()),**summarize([r['ratio'] for r in items])})
    summary={'runtime_modified':False,'tool_sha256':sha(Path(__file__)),'raw_manifest_count':len(reports),
        'raw_event_count':sum(r['raw_events'] for r in reports),'numeric_observations':len(all_rows),'cohort_counts':dict(collections.Counter(r['patch_bracket'] for r in reports)),
        'coverage':coverage,'matched_ratio_summary':ratio_summary,'positional_comparisons':len(positionals),
        'mitigation_identity_rows':len(mitigation),'ability_names':names,'reports':reports,
        'limitations':['Current scope is CN public ranked kills, not a random player sample. Name/server identity is a proxy, not account identity.',
        'Patch brackets are never pooled. Exact micro-patch and complete character gear are not guaranteed.',
        'Event multiplier division is descriptive and potentially circular; independent fits use actual amounts.',
        'All hit classes are separate. Forced critical/direct actions without ordinary outcomes have no measured normal baseline.',
        'BonusPercent categories are not assumed to encode positional success. DRG current local level90 candidate is300/260, not340/300.',
        'Periodic damage/healing, pet snapshots, lifesteal, shields and invulnerability remain separate observations, not accepted common formula cases.',
        'Absorbed values measure consumed shield, not total shield capacity. unmitigatedAmount may already be parser-derived.',
        'No level100 or other-duty formula acceptance follows from DSR level90 observations.']}
    write_json(args.output/'summary.json',summary)
    lines=['# CN DSR multi-job numerical observations','',
        f"Analyzed {len(reports)} public CN kills; {summary['raw_event_count']:,} raw events; {len(all_rows):,} canonical numeric observations. No runtime changes.",'',
        '## Coverage','', '| Job | Player identity proxies | Report/player pairs | Damage actions | Healing actions | Eligible direct observations | States with >=3 players |',
        '|---|---:|---:|---:|---:|---:|---:|']
    for c in coverage:lines.append(f"| {c['job']} | {c['player_keys']} | {c['report_player_pairs']} | {c['damage_actions_observed']} | {c['healing_actions_observed']} | {c['eligible_direct_observations']} | {c['descriptive_states_with_3plus_players']} |")
    lines+=['','## Numerical outputs','',
        '- `job-state-means.csv`: separate patch/action/bonus/potency-state/phase/hit-class means, equal player weighting; >=5 observations per included player. Trimmed means require >=10 players and retain the untrimmed estimate.',
        '- `matched-hit-ratios.csv`: normal versus direct/critical/critical-direct, matched within report/player/action-state, relevant aura snapshots and reported multiplier. Unknown aura semantics remain a limit. No assumed1.25 or crit factor is divided out before these comparisons.',
        '- `positional-candidates.csv`: observed DRG bonus-category ratios; current local level90 candidate300/260. Historical branches and per-hit positional labels remain unverified.',
        '- `conditional-formula-fits.json`: raw-amount fixed-effect fits for damage buffs, healing buffs and mitigation; held-out errors and non-identifiable columns are retained.',
        '- `mitigation-observations.csv.gz`: original amount/absorption/mitigated/unmitigated fields and explicit arithmetic checks; not an independently measured defense formula.',
        '- `numeric-observations.csv.gz`: source/page/JSON-pointer references, all numeric fields, source/target auras, actor instances and exclusions. Raw downloaded pages remain immutable.','',
        '## Matched hit ratios','']
    for r in ratio_summary:lines.append(f"- {r['kind']} {r['hit_class']}: {r['matched_strata']} matched strata, {r['players']} player proxies; median ratio {r['median']:.6f}, mean {r['mean']:.6f} (critical factors differ between characters).")
    lines+=['','## Limits','']+['- '+s for s in summary['limitations']]
    (args.output/'REPORT.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    print('Complete:',len(reports),'reports;',len(balanced),'state summaries;',len(ratios),'matched hit ratios',flush=True)


if __name__=='__main__':main()
