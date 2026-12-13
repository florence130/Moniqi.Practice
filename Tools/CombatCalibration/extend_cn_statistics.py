"""Streaming follow-up: player hit frequencies and fixed-tooltip-potency observations."""
import csv
import gzip
import json
import math
import statistics
import collections
from pathlib import Path
from analyze_cn_dsr import DEFAULT_OUTPUT, read, write_csv, write_json

CRIT_RATE={'Battle Litany':.10,'Chain Stratagem':.10,'Devilment':.20,"The Wanderer's Minuet":.02}
DIRECT_RATE={'Battle Voice':.20,"Army's Paeon":.03,'Devilment':.20}
FORCED={'Inner Release','Life Surge','Reassemble','Recitation'}


def rate_candidate(stat, critical=True, level=90):
    if stat is None or level!=90:return None
    return ((200 if critical else 550)*(stat-400)//1900)/1000+(.05 if critical else 0)


def estimate_base_probability(observations):
    """Bernoulli MLE with known additive per-event rate bonuses. Conditional, not proof."""
    if len(observations)<20:return None
    def score(p):
        return sum(y*math.log(max(1e-9,min(1-1e-9,p+b)))+(1-y)*math.log(max(1e-9,1-min(1-1e-9,p+b))) for y,b in observations)
    lo,hi=0.,1.
    for _ in range(55):
        a=lo+(hi-lo)/3;b=hi-(hi-lo)/3
        if score(a)<score(b):lo=a
        else:hi=b
    p=(lo+hi)/2
    return {'estimated_base_probability':p,'n':len(observations),'mean_bonus':statistics.mean(b for y,b in observations),
            'observed_frequency':statistics.mean(y for y,b in observations)}


def run(output=DEFAULT_OUTPUT):
    summary=read(output/'summary.json');contracts=read(output/'current-level90-action-contracts.json')
    names=summary['ability_names'];lookup={(r['job'],r['action_id']):r for r in contracts['contracts']}
    profiles={(r['report'],p['actor_id']):p for r in summary['reports'] for p in r['players']}
    frequencies=collections.defaultdict(lambda:{'classes':collections.Counter(),'crit':[],'direct':[],'actions':set()})
    potency=collections.defaultdict(list)
    with gzip.open(output/'numeric-observations.csv.gz','rt',encoding='utf-8-sig',newline='') as file:
        for r in csv.DictReader(file):
            if r['excluded'] or r['kind']!='damage' or r['source_kind']!='player':continue
            aid=int(r['action_id']);contract=lookup.get((r['job'],aid))
            identity=(r['report'],int(r['source_id']),r['player_key'],r['job'],r['patch_bracket'])
            f=frequencies[identity];f['classes'][r['hit_class']]+=1;f['actions'].add(aid)
            auras=json.loads(r['source_auras'])+json.loads(r['target_auras'])
            active={names.get(str(a)) for a,s,n in auras}
            if contract and not contract['guaranteed_critical_text'] and not contract['guaranteed_direct_text'] and not active&FORCED:
                f['crit'].append((int(r['hit_class'] in ('C','CD')),sum(v for k,v in CRIT_RATE.items() if k in active)))
                f['direct'].append((int(r['hit_class'] in ('ND','CD')),sum(v for k,v in DIRECT_RATE.items() if k in active)))
            # Current tooltip numerical clauses can only anchor the current cohort provisionally.
            if not contract or r['patch_bracket']!='7.5' or r['hit_class']!='N' or not r['reported_multiplier_adjusted']:continue
            clauses=[c for c in contract['potency_clauses'] if '威力' in c['label']]
            unique={c['value'] for c in clauses}
            if len(unique)!=1 or next(iter(unique))<=0 or any(t in contract['resolved_description'] for t in ('持续伤害','持续恢复')):continue
            p=next(iter(unique))
            # Keep action/state separate: elemental/trait/pet factors are not universally canceled.
            key=(r['job'],aid,r['bonus_percent'],r['potency_state'],r['phase'],r['target_game_id'],r['player_key'],p)
            potency[key].append(float(r['reported_multiplier_adjusted'])/p)
    rate_rows=[]
    for (report,actor,player,job,patch),group in frequencies.items():
        info=profiles[(report,actor)]['combatantinfo'];counts=group['classes'];total=sum(counts.values())
        crit=estimate_base_probability(group['crit']);direct=estimate_base_probability(group['direct'])
        rate_rows.append({'report':report,'actor_id':actor,'player_key':player,'job':job,'patch_bracket':patch,
            'eligible_hits':total,'normal':counts['N'],'direct':counts['ND'],'critical':counts['C'],'critical_direct':counts['CD'],
            'all_observed_crit_rate':(counts['C']+counts['CD'])/total,'all_observed_direct_rate':(counts['ND']+counts['CD'])/total,
            'actual_critical_stat':info.get('criticalHit'),'actual_direct_stat':info.get('directHit'),
            'candidate_base_crit_probability':rate_candidate(info.get('criticalHit')),
            'candidate_base_direct_probability':rate_candidate(info.get('directHit'),False),
            'conditional_crit_mle':crit,'conditional_direct_mle':direct,
            'limits':'Ranked-kill sampling; current-tooltip forced-action exclusion is incomplete for historical/conditional procs. Rate estimates are candidates, not accepted stat inversion.'})
    write_csv(output/'player-hit-frequencies.csv',rate_rows)
    potency_rows=[]
    for (job,aid,bonus,state,phase,target,player,p),values in potency.items():
        if len(values)<5:continue
        potency_rows.append({'job':job,'action_id':aid,'action':lookup[(job,aid)]['name'],'bonus_category':bonus,
            'potency_state':state,'phase':phase,'target_game_id':target,'player_key':player,'candidate_potency':p,
            'n':len(values),'mean_damage_per_potency':statistics.mean(values),'median_damage_per_potency':statistics.median(values),
            'scope':'Action/state-specific parser-multiplier-adjusted candidate; not a universal job constant.'})
    write_csv(output/'action-potency-coefficients.csv',potency_rows)
    write_json(output/'extended-summary.json',{'player_report_frequency_rows':len(rate_rows),'potency_coefficient_rows':len(potency_rows),
        'candidate_level90_equations':{'critical_probability':'0.05 + floor(200*(CRT-400)/1900)/1000',
            'critical_damage_multiplier':'1.4 + floor(200*(CRT-400)/1900)/1000',
            'direct_probability':'floor(550*(DH-400)/1900)/1000','direct_damage_multiplier':'1.25',
            'critical_direct_multiplier':'critical_damage_multiplier * direct_damage_multiplier; forced-hit buff conversions require separate rules'},
        'equation_status':'Independent research candidates compared with observations, not uniquely derived universal formulas.',
        'scope':'Current per-action coefficients; historical frequency candidates remain separated by patch. No native writes.'})
    print('Extended analysis:',len(rate_rows),'player-report frequencies;',len(potency_rows),'action/state potency coefficients')


if __name__=='__main__':run()
