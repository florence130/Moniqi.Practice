"""Narrow VPR state grouping: unrelated next-action procs must not split every hit."""
import csv
import gzip
import json
import collections
from analyze_cn_dsr import DEFAULT_OUTPUT, ROOT, read, write_csv, write_json, player_balanced, sha

# Status relevance only; no external implementation copied. Bonus category is retained
# independently because the event snapshot may be after a consumed proc.
RELEVANT={34606:{'Honed Steel'},34607:{'Honed Reavers'},34608:set(),34609:set(),
    34610:{'Flankstung Venom'},34611:{'Flanksbane Venom'},34612:{'Hindstung Venom'},34613:{'Hindsbane Venom'},
    34620:set(),34621:set(),34622:set(),34626:set(),34627:set(),34628:set(),34629:set(),34630:set(),
    34632:set(),34633:set(),34634:set()}


def run():
    summary=read(DEFAULT_OUTPUT/'summary.json');names=summary['ability_names'];groups=collections.defaultdict(lambda:collections.defaultdict(list))
    with gzip.open(DEFAULT_OUTPUT/'numeric-observations.csv.gz','rt',encoding='utf-8-sig',newline='') as file:
        for r in csv.DictReader(file):
            if r['job']!='Viper' or r['kind']!='damage' or r['excluded'] or r['patch_bracket']!='7.5' or r['source_kind']!='player':continue
            aid=int(r['action_id'])
            if aid not in RELEVANT or not r['reported_multiplier_adjusted']:continue
            auras=tuple(sorted((a,n) for a,s,n in json.loads(r['source_auras']) if names.get(str(a)) in RELEVANT[aid]))
            key=(aid,r['bonus_percent'],r['hit_class'],r['phase'],r['target_game_id'],auras)
            groups[key][r['player_key']].append(float(r['reported_multiplier_adjusted']))
    result=[]
    for (aid,bonus,hit,phase,target,auras),players in groups.items():
        stats=player_balanced(list(players.items()))
        if stats:result.append({'action_id':aid,'action':names[str(aid)],'bonus_category':bonus,'hit_class':hit,
            'phase':phase,'target_game_id':target,'relevant_potency_auras':auras,**stats,
            'scope':'Current-cohort descriptive adjustment; snapshot/proc and positional semantics not independently accepted.'})
    write_csv(DEFAULT_OUTPUT/'viper-action-relevant-state-means.csv',result)
    reference=ROOT/'Sources/Combat/External/xivintheshell/src/Game/Jobs/VPR.ts'
    write_json(DEFAULT_OUTPUT/'viper-state-audit.json',{'reference':str(reference.relative_to(ROOT)),
        'reference_sha256':sha(reference),'tool_sha256':sha(__import__('pathlib').Path(__file__)),
        'rows':len(result),'states_with_3plus_players':sum(r['players']>=3 for r in result),
        'rule':'Keep only action-relevant potency statuses and the raw bonus category; omit unrelated next-action procs. Unknown actions retain no new estimate.',
        'runtime_usable':False})
    print('VPR action-specific states:',len(result),'with >=3 players:',sum(r['players']>=3 for r in result))


if __name__=='__main__':run()
