"""Conditional CN90 SMN pet checks using recorded attributes and raw aura events.

This does not recover equipment. WD120 is a labelled synchronized-weapon
hypothesis. Parser multipliers and simulated crit/DH never enter admission or math.
"""
from collections import Counter,defaultdict
from fractions import Fraction
from math import ceil
from pathlib import Path
import argparse,json,statistics

from analyze_cn_dsr import load_report,sha
from analyze_smn_pet_timing import audit_events
from compare_smn_formula_sources import inherited_main,base_damage
from run_known_rules import SOURCE_BUFFS,NEUTRAL_TARGET
from job_rules import NEUTRAL,RATE_NAMES,VARIABLE_IDS,TARGET_DAMAGE,PERSONAL_TARGET

SELECTED=('aYPnFGJX4KAj27yW-35','vwHZR1aLt2yqcnjC-48')
ROLE_GROUPS=({'Paladin','Warrior','DarkKnight','Gunbreaker'},
             {'WhiteMage','Scholar','Astrologian','Sage'},
             {'Monk','Dragoon','Ninja','Samurai','Reaper','Viper'},
             {'Bard','Machinist','Dancer'},{'BlackMage','Summoner','RedMage','Pictomancer'})
BLOCKED={'Medicated','Weakness','Brink of Death','Damage Down','Damage Up','Discomposed'}
EXTRA_NEUTRAL={'Summon Order','Summon Order III'}


def invert_party(observed,percent):
    """All integer party-free values whose percentage floor equals the observation."""
    if type(observed) is not int or observed<=0 or type(percent) is not int or not 0<=percent<=5:
        raise ValueError('Explicit positive recorded main stat and party percent required')
    low=ceil(Fraction(observed*100,100+percent))
    high=ceil(Fraction((observed+1)*100,100+percent))-1
    return list(range(low,high+1))


def base_interval(amounts):
    """Exact integer-base support under the declared post-base continuous variance."""
    if not amounts:return None
    return [max(ceil(Fraction(a*100,105)) for a in amounts),
            min(ceil(Fraction((a+1)*100,95))-1 for a in amounts)]


def collect(report,events,owner):
    actors={a['id']:a for a in report['masterData']['actors']}
    names={a['gameID']:a['name'] for a in report['masterData']['abilities']}
    phases=sorted(report['fights'][0].get('phaseTransitions',[]),key=lambda x:x['startTime'])
    paired={r['calculation']['ref']:r for r in audit_events(actors,events) if r['owner']==owner}
    # Retain original aura recipient and instance; never transfer owner buffs to a pet.
    states=defaultdict(dict);transitions=defaultdict(list);rows=[]
    for ref,e in events:
        if 'buff' in e['type'] and (e.get('abilityGameID') in set(SOURCE_BUFFS)|set(VARIABLE_IDS)|set(TARGET_DAMAGE)
                or names.get(e.get('abilityGameID')) in BLOCKED):
            transitions[e.get('targetID')].append(e['timestamp'])
    def snapshot(actor,instance):
        buckets=[(instance,states[(actor,instance)])]
        if instance is not None:buckets.append((None,states[(actor,None)]))
        return [dict(instance=i,ability=aid,source=source,stack=data[0],ref=data[1],name=names.get(aid,str(aid)))
                for i,state in buckets for (aid,source),data in state.items()]
    for ref,e in events:
        typ=e['type'];src=e.get('sourceID');tgt=e.get('targetID');aid=e.get('abilityGameID');ts=e['timestamp']
        if typ=='combatantinfo':
            for aura in e.get('auras',[]):
                states[(src,None)][(aura['ability'],aura.get('source'))]=(aura.get('stacks',aura.get('stack',1)),ref)
        if typ in ('applybuff','refreshbuff','applydebuff','refreshdebuff','applybuffstack','applydebuffstack','removebuffstack','removedebuffstack'):
            states[(tgt,e.get('targetInstance'))][(aid,src)]=(e.get('stack',1),ref)
        if typ in ('removebuff','removedebuff'):
            state=states[(tgt,e.get('targetInstance'))]
            for key in list(state):
                if key[0]==aid and (src is None or key[1]==src):state.pop(key)
        if ref not in paired or aid not in (7428,16519):continue
        pair=paired[ref];reasons=[]
        owner_state=snapshot(owner,None);pet_state=snapshot(src,e.get('sourceInstance'));target_state=snapshot(tgt,e.get('targetInstance'))
        if pair['application'] is None:reasons.append('no_unique_confirmed_application')
        if e.get('hitType')!=1 or e.get('directHit'):reasons.append('not_ordinary_hit')
        if e.get('amount',0)<=0 or e.get('absorbed',0)>0:reasons.append('nonpositive_or_absorbed')
        phase=next((p['id'] for p in reversed(phases) if p['startTime']<=ts),0)
        if phase not in (2,3,6,8):reasons.append('nonbaseline_phase')
        for side,auras in [('owner',owner_state),('pet',pet_state),('target',target_state)]:
            for aura in auras:
                name=aura['name'];sid=aura['ability']
                if side=='target' and sid in PERSONAL_TARGET and aura['source'] is not None and aura['source']>=0 and aura['source']!=owner:
                    continue
                if name in BLOCKED:reasons.append(side+':'+name)
                elif sid in SOURCE_BUFFS or sid in VARIABLE_IDS or sid in TARGET_DAMAGE:
                    reasons.append(side+':damage_or_variable_buff:'+str(sid))
                elif name not in (NEUTRAL_TARGET if side=='target' else NEUTRAL|RATE_NAMES|EXTRA_NEUTRAL):
                    reasons.append(side+':unclassified:'+str(sid)+':'+name)
        if any(abs(ts-t)<=100 for participant in (owner,src,tgt) for t in transitions[participant]):
            reasons.append('damage_buff_transition_100ms')
        rows.append(dict(ref=ref,applicationRef=pair['application']['ref'] if pair['application'] else None,
            action=aid,amount=e.get('amount'),timestamp=ts,phase=phase,source=src,sourceInstance=e.get('sourceInstance'),
            target=tgt,targetInstance=e.get('targetInstance'),ownerAuras=owner_state,petAuras=pet_state,targetAuras=target_state,
            exclusions=sorted(set(reasons))))
    return rows


def run(input_path,output):
    output.mkdir(parents=True,exist_ok=False);summaries=[];inputs=[]
    for name in SELECTED:
        folder=input_path/name;report,manifest,indexed=load_report(folder)
        if manifest['selection']['partition_id']!=39:raise ValueError('Requires the selected CN7.5 partition')
        events=[item for _,item in indexed];actors={a['id']:a for a in report['masterData']['actors']}
        infos=[(ref,e) for ref,e in events if e['type']=='combatantinfo' and actors.get(e.get('sourceID'),{}).get('subType')=='Summoner'
               and 'intelligence' in e and 'determination' in e]
        if len(infos)!=1:raise ValueError('Requires one unambiguous recorded SMN attribute event')
        ref,ci=infos[0]
        if ci.get('level')!=90:raise ValueError('Not level90')
        owner=ci['sourceID'];rows=collect(report,events,owner)
        admitted=[r for r in rows if not r['exclusions']];amounts=[r['amount'] for r in admitted]
        roster={actors.get(i,{}).get('subType') for i in report['fights'][0]['friendlyPlayers']}
        percent=sum(bool(group&roster) for group in ROLE_GROUPS)
        hypotheses=[]
        for party in sorted({0,percent}):
            for main in invert_party(ci['intelligence'],party):
                for race in range(-3,4):
                    inheritance=inherited_main(90,main,race)
                    for convention in ('ama-pet','physical-floor-main','ffxiv-stats-pet','magical-floor-main'):
                        calc=base_damage(90,inheritance['unscaled'],ci['determination'],120,150,convention)
                        low=calc['base']*95//100;high=calc['base']*105//100
                        hypotheses.append(dict(partyPercentHypothesis=party,partyFreeMain=main,raceHypothesis=race,
                            weaponDamageHypothesis=120,convention=convention,base=calc['base'],support=[low,high],
                            samplesOutsideSupport=sum(not low<=a<=high for a in amounts)))
        summary=dict(report=name,owner=owner,recordedAttributeRef=ref,recordedInt=ci['intelligence'],recordedDet=ci['determination'],
            rosterRoleFamilies=percent,ordinaryUnbuffedPairedSamples=len(admitted),mean=statistics.mean(amounts) if amounts else None,
            observedBaseSupport=base_interval(amounts),admittedActions=dict(Counter(r['action'] for r in admitted)),
            exclusions=dict(Counter(reason for r in rows for reason in r['exclusions'])),hypotheses=hypotheses)
        (output/(name+'.json')).write_text(json.dumps(dict(summary=summary,rows=rows),indent=2),encoding='utf-8');summaries.append(summary)
        for path in [folder/'manifest.json',folder/'metadata.json',*[folder/p['file'] for p in manifest['pages']]]:
            inputs.append(dict(path=str(path),sha256=sha(path)))
    result=dict(scope=__doc__,reports=summaries,inputs=inputs,assumptions=[
        'Recorded INT may include party bonus; both no-party and roster-derived party hypotheses are retained.',
        'WD120 is a hypothesis, not observed equipment. No medicine or primary-stat food is assumed in the candidate attributes.',
        'Race is not recovered. Buff inheritance is not inferred; damage buffs on either owner or pet exclude the sample.',
        'No crit/DH normalization, parser multiplier use, buff coefficient fitting or live acceptance.'])
    (output/'summary.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
    print(json.dumps([dict(report=s['report'],samples=s['ordinaryUnbuffedPairedSamples'],mean=s['mean'],baseSupport=s['observedBaseSupport'],
        zeroOutsideHypotheses=sum(h['samplesOutsideSupport']==0 for h in s['hypotheses']) if s['ordinaryUnbuffedPairedSamples'] else 0,
        exclusions=s['exclusions']) for s in summaries]))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--input',type=Path,required=True);parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args();run(args.input,args.output)
