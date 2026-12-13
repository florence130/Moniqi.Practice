"""Formula-first DSR research: published attributes -> known equations -> log comparison.

No fitted buff constants, simulated critical stats, or FF Logs multiplier field
enter the calculations. Outputs deliberately separate a reference outfit from logs.
"""
import collections
import csv
import gzip
import hashlib
import json
import math
import statistics
from dataclasses import asdict
from fractions import Fraction as F
from pathlib import Path
from action_contracts import extract_contract
from known_formula import Profile, factors, direct_base, conditional_amounts, strip_known_damage_buffs, FORMULA_SOURCE

ROOT = Path(__file__).resolve().parents[2]
REF = ROOT / 'Sources/Combat/FFLogs/ReferenceProfiles'
OLD = ROOT / 'Evidence/CombatCalibration20261030/cn-multijob'
OUT = ROOT / 'Evidence/CombatCalibration20261030/known-rules'
RAW = ROOT / 'Sources/Combat/cn-player-actions.raw.json'
SHELL = ROOT / 'Sources/Combat/External/xivintheshell/src/Game/Potency.ts'


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def save(name, value):
    (OUT / name).write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding='utf-8')


def csvout(name, rows):
    fields = list(dict.fromkeys(k for r in rows for k in r))
    with (OUT / name).open('w', encoding='utf-8-sig', newline='') as file:
        writer = csv.DictWriter(file, fields); writer.writeheader(); writer.writerows(rows)


# Status IDs are FF Logs IDs (1,000,000 + native status). All rules apply to a DRG recipient.
# Tuple: percent, granting action, granting job. These are sourced inputs, not estimates.
SOURCE_BUFFS = {1002720:(10,87,'Dragoon'),1001864:(10,85,'Dragoon'),1003177:(15,3555,'Dragoon'),
                1001878:(6,16552,'Astrologian'),1001185:(5,7396,'Monk'),1002703:(5,25801,'Summoner'),
                1002599:(3,24405,'Reaper'),1002217:(1,114,'Bard'),1001297:(5,7520,'RedMage'),
                1003685:(5,None,'Pictomancer')}
TARGET_BUFFS = {1003849:(5,36957,'Ninja')}
VARIABLE = {1002964,1001822,1001821,1003887,1003889}  # Song/dance/card strength needs its actual contract.
NEUTRAL_SOURCE = set('''Well Fed|Dive Ready|Draconian Fire|True North|Nastrond Ready|High Jump Target|Spineshatter Dive Target|Enhanced Piercing Talon|Battle Litany|Chain Stratagem|Devilment|Battle Voice|The Wanderer's Minuet|Army's Paeon|Life Surge|Physical Vulnerability Up|Light Resistance Down|Dark Resistance Down|Fire Resistance Down II|Kerachole|Kerakeia|Eukrasian Prognosis|Aspected Helios|Horoscope Helios|Physis II|Sacred Soil|Galvanize|Holos|Wheel of Fortune|Everlasting Flight|Autophysis|Medica II|Asylum|Panhaima|Heart of Light|Tactician|Collective Unconscious|Opposition|Temperance|Sprint|Shake It Off (Over Time)|Desperate Measures|Whispering Dawn|Seraphic Veil|Dark Missionary|Kardion|Neutral Sect|Confession|Shake It Off|Fey Illumination|Macrocosmos|Bloodbath|Crest of Time Returned|Expedience|Horoscope|Second in Line|Divine Veil|Panhaimatinon|Third in Line|Holosakos|Magick Barrier|First in Line|Nature's Minne|Catharsis of Corundum|Troubadour|Angel's Whisper|Esprit|Shield Samba|Heart of Corundum|Seraphic Illumination|Eukrasian Diagnosis|Aurora|Tempera Grassa|Stronghold|Arms Up|Protraction|Land Waker|Exaltation|Clarity of Corundum|Catalyze|Peloton|Differential Diagnosis|Aquaveil|Brutal Shell'''.split('|'))
NEUTRAL_TARGET = set('''Chaotic Spring|Eukrasian Dosis III|Combust III|Biolysis|Thunder III|Dia|Reprisal|Sonic Break|Bow Shock|Feint|Circle of Scorn|Addle|Death's Design|Trick Attack|Stormbite|Caustic Bite|Dismantled|Chain Stratagem|Higanbana|Wildfire|Heart of Man|Light of Ascalon'''.split('|'))


def known_factors(row, names):
    result = []; used = []; seen = set()
    for side, rulebook, neutral in [('source_auras',SOURCE_BUFFS,NEUTRAL_SOURCE),('target_auras',TARGET_BUFFS,NEUTRAL_TARGET)]:
        for sid, source, stack in json.loads(row[side]):
            name = names.get(str(sid), str(sid))
            if sid in VARIABLE:
                return None, f'variable_strength:{sid}'
            if sid in rulebook:
                # Duplicate same-named buffs may not stack. Do not silently square them.
                if sid in seen or stack != 1:
                    return None, f'unresolved_stacking:{sid}'
                seen.add(sid); result.append(F(100+rulebook[sid][0],100)); used.append(sid)
            elif name not in neutral:
                return None, f'unclassified_{side}:{sid}:{name}'
    return (result, used), None


def export_reference_checks():
    index = read(REF/'index.json'); rows=[]; mismatches=[]
    for r in index['records']:
        if 'sets' not in r: continue
        sheet=read(REF/r['sets'][0]['file']) if r['sets'] else {}
        for entry in r['sets']:
            s=sheet['sets'][entry['index']]; c=s['computedStats']; j=c['jobStats']; main=j['mainStat']
            custom_ids={x['fakeId'] for x in sheet.get('customItems',[])}
            row={'job':r['job'],'outfit':s['name'],'source':r['source'],'level':sheet['level'],
                 'ilvl_sync':sheet.get('ilvlSync'),'party_bonus_percent':sheet.get('partyBonus'),
                 'main':c[main],'det':c['determination'],'crit':c['crit'],'dh':c['dhit'],
                 'wd':c['wdMag'] if j['combatRole'] in ('Caster','Healer') else c['wdPhys'],
                 'food':s.get('food'),'source_name':sheet['name'],'input_matches_pin':r['computed_input_matches_pin'],
                 'custom_item_slots':';'.join(slot for slot,item in s['items'].items() if item['id'] in custom_ids),
                 'cn_availability':'Not yet checked; international published gear/food is not silently assumed available on CN.'}
            try:
                p=Profile(row['main'],row['det'],row['crit'],row['dh'],row['wd'],j['jobStatMultipliers'][main],
                          j['combatRole'],c['tenacity'],sheet['level'],sheet.get('ilvlSync'))
                f=factors(p)
                comparisons={'mainStatMulti':f['ap100']/100,'detMulti':f['det1000']/1000,'wdMulti':f['wd100']/100,
                             'critMulti':f['crit1000']/1000,'critChance':f['crit_rate1000']/1000,
                             'dhitChance':f['dh_rate1000']/1000,'tncMulti':f['ten1000']/1000}
                bad={k:[v,c.get(k)] for k,v in comparisons.items() if not math.isclose(v,c.get(k,-999),abs_tol=1e-9)}
                row['factor_check']='pass' if not bad else 'mismatch'
                if bad:mismatches.append({'job':r['job'],'set':s['name'],'mismatches':bad})
            except ValueError as e:
                row['factor_check']='rejected:'+str(e)
            rows.append(row)
    csvout('published-profile-checks.csv',rows)
    return rows,mismatches


def run():
    OUT.mkdir(parents=True,exist_ok=True)
    for receipt in REF.glob('*.receipt.json'):
        original=receipt.with_name(receipt.name.replace('.receipt.json','.json'))
        if sha(original)!=read(receipt)['sha256']:raise ValueError(f'Reference receipt mismatch: {original.name}')
    raw=read(RAW); rawrows={r['Id']:r for r in raw['Rows']}
    etro=read(REF/'drg-etro-6.45.json'); params={r['name']:r['value'] for r in etro['totalParams']}
    if etro['partyBonus']!=1 or etro['medicine'] is not None: raise ValueError('Unexpected public profile modifiers')
    p=Profile(params['STR'],params['DET'],params['CRT'],params['DH'],params['Weapon Damage'],115,
              level=etro['level'],ilvl_sync=etro['itemLevelSync'])
    starry=SHELL.read_text(encoding='utf-8').split('Starry: {',1)[1].split('}',1)[0]
    if 'potencyFactor: 1.05' not in starry:raise ValueError('Starry source changed')
    raiden=(ROOT/'Sources/Combat/External/xivintheshell/src/Game/Jobs/DRG.ts').read_text(encoding='utf-8').split('makeWeaponskill_DRG("RAIDEN_THRUST", 76, {',1)[1].split('applicationDelay',1)[0]
    if '["NEVER", 280]' not in raiden:raise ValueError('Raiden source changed')
    profile_checks,mismatches=export_reference_checks()
    buffs=[]
    for side,book in [('source',SOURCE_BUFFS),('target',TARGET_BUFFS)]:
        for sid,(percent,aid,job) in book.items():
            c=extract_contract(rawrows[aid],job) if aid else None
            if c and f'{percent}%' not in c['resolved_description']: raise ValueError(f'Buff source mismatch {sid}')
            buffs.append({'status_id':sid,'side':side,'percent':percent,'granting_action':aid,'granting_job':job,
                          'evidence':c or {'path':str(SHELL.relative_to(ROOT)),'sha256':sha(SHELL),'symbol':'Modifiers.Starry'},
                          'scope':'Current CN7.5, DRG recipient, ordinary direct damage; not fitted.'})
    save('known-buff-inputs.json',{'source_sha256':sha(RAW),'rules':buffs})
    # Explicit DRG90 direct actions; periodic potency clauses are not direct hits.
    ids=[75,78,87,90,96,3554,3555,3556,7397,7399,7400,16477,16478,16480,25771,25772,25773,36952]
    contracts=[extract_contract(rawrows[i],'Dragoon') for i in ids]
    # Raiden Thrust is absent from the older raw player-action filter. Keep separate provenance.
    contracts.append({'job':'Dragoon','action_id':16479,'name':'龙眼雷电','level':90,'unresolved_conditions':[],
                      'potency_clauses':[{'label':'potency','value':280}],
                      'source':'Sources/Combat/External/xivintheshell/src/Game/Jobs/DRG.ts: RAIDEN_THRUST level76 branch',
                      'source_sha256':sha(ROOT/'Sources/Combat/External/xivintheshell/src/Game/Jobs/DRG.ts')})
    save('drg-action-inputs.json',{'source_game_version':raw['GameVersion'],'source_sha256':sha(RAW),'contracts':contracts})
    damage=[]
    scenarios={'no_damage_buff':[], 'power_surge':[F(11,10)],
               'power_lance_life':[F(11,10),F(11,10),F(115,100)]}
    for party in (0,5):
        pp=p.with_party_and_medicine(party)
        for c in contracts:
            if c['unresolved_conditions']:raise ValueError('Unresolved tooltip')
            for clause in c['potency_clauses']:
                if c['action_id']==25772 and clause['value']==45:continue
                for scenario,mods in scenarios.items():
                    values=conditional_amounts(pp,clause['value'],mods)
                    row={'action_id':c['action_id'],'action':c['name'],'state':clause['label'],'potency':clause['value'],
                         'party_percent':party,'main':pp.main,'scenario':scenario,'base':direct_base(pp,clause['value']),
                         'component':'Primary-target direct hit; no AoE falloff or periodic component'}
                    for kind,amounts in values.items():
                        for k,v in amounts.items():row[f'{kind}_{k}']=v
                    damage.append(row)
    csvout('drg-reference-skill-values.csv',damage)
    # Empirical values need no guessed player STR/DET/WD and no critical-stat inversion.
    names=read(OLD/'summary.json')['ability_names']; events=[];excluded=collections.Counter()
    for_file=OLD/'numeric-observations.csv.gz'
    with gzip.open(for_file,'rt',encoding='utf-8-sig',newline='') as file:
        for r in csv.DictReader(file):
            if r['job']!='Dragoon' or r['patch_bracket']!='7.5' or r['kind']!='damage' or r['source_kind']!='player':continue
            reason=r['excluded']
            if not reason and int(r['action_id']) not in ids+[16479]:reason='separate_auto_or_other_action'
            if not reason and r['hit_class'] not in ('N','ND'):reason='critical_profile_not_observed'
            if reason:excluded[reason]+=1;continue
            normalized,reason=known_factors(r,names)
            if reason:excluded[reason]+=1;continue
            mods,used=normalized
            value=strip_known_damage_buffs(int(r['amount']),r['hit_class'],mods)
            events.append({'report':r['report'],'player_key':r['player_key'],'action_id':int(r['action_id']),
                           'action':r['action'],'bonus_percent':r['bonus_percent'],'phase':r['phase'],
                           'target_game_id':r['target_game_id'],'hit_class':r['hit_class'],'raw_amount':r['amount'],
                           'known_buff_status_ids':';'.join(map(str,used)),
                           'known_damage_buff_factor':float(math.prod(mods,start=F(1))),
                           'normalized_normal_damage':value,'source_ref':r['source_ref']})
    csvout('drg-normalized-events.csv',events)
    groups=collections.defaultdict(lambda:collections.defaultdict(list))
    for e in events:
        groups[(e['action_id'],e['action'],e['bonus_percent'])][e['player_key']].append(e)
    means=[]
    for (aid,name,bonus),players in sorted(groups.items()):
        eligible={k:v for k,v in players.items() if len(v)>=5}
        if not eligible:continue
        values=[statistics.mean(e['normalized_normal_damage'] for e in v) for v in eligible.values()]
        means.append({'action_id':aid,'action':name,'bonus_percent':bonus,'players':len(values),
                      'events':sum(map(len,eligible.values())),'equal_player_mean':statistics.mean(values),
                      'min_player_mean':min(values),'max_player_mean':max(values),
                      'between_player_sd':statistics.stdev(values) if len(values)>1 else '',
                      'scope':'Known buffs and natural DH removed; different equipment/food remain. Bonus category is retained, not inferred from damage.'})
    csvout('drg-log-skill-means.csv',means)
    # Skill-independent player scale is the ONLY fitted quantity. Use fixed-potency
    # actions to calibrate, then test different actions; no buff/crit coefficients fit.
    fixed={75:230,16479:280,36952:400,16478:400,7399:380,16480:720,7400:720,96:500,25773:420}
    training={75,16479,36952};byplayer=collections.defaultdict(list)
    for e in events:
        if e['action_id'] in fixed:byplayer[e['player_key']].append(e)
    validation=[]
    for player,es in byplayer.items():
        tr=[e for e in es if e['action_id'] in training]
        te=[e for e in es if e['action_id'] not in training]
        if len(tr)<10:continue
        scale=statistics.mean(e['normalized_normal_damage']/fixed[e['action_id']] for e in tr)
        for e in te:
            prediction=scale*fixed[e['action_id']];ratio=e['normalized_normal_damage']/prediction
            validation.append({'player_key':player,'source_ref':e['source_ref'],'action_id':e['action_id'],
                               'training_events':len(tr),'player_damage_per_potency':scale,
                               'predicted_normal_damage':prediction,'normalized_observation':e['normalized_normal_damage'],
                               'relative_error':ratio-1,'outside_5percent':abs(ratio-1)>.05,
                               'scope':'Held-out actions; empirical player scale, not recovered gear or independent profile validation.'})
    csvout('drg-held-out-actions.csv',validation)
    summary={'formula_source':FORMULA_SOURCE,'reference_outfit':{'name':etro['name'],'last_update':etro['lastUpdate'],
              'url':'https://etro.gg/gearset/'+etro['id'],'attributes_with_food_no_party_no_medicine':asdict(p),
              'food_values_already_included':params['Food Values'],'not_current_bis':True,'not_a_log_player':True},
             'published_sets':len(profile_checks),'factor_passes':sum(r['factor_check']=='pass' for r in profile_checks),
             'published_sets_with_custom_items':sum(bool(r['custom_item_slots']) for r in profile_checks),
             'published_sets_input_matches_pin':sum(r['input_matches_pin'] for r in profile_checks),
             'factor_rejections':[r for r in profile_checks if r['factor_check']!='pass'],'factor_mismatches':mismatches,
             'drg_direct_actions':len(contracts),'reference_rows':len(damage),'normalized_events':len(events),
             'log_action_state_means':len(means),'log_players':len({e['player_key'] for e in events}),
             'exclusions':dict(excluded),'heldout_events':len(validation),
             'heldout_outside_5percent':sum(r['outside_5percent'] for r in validation),
             'heldout_median_abs_relative_error':statistics.median(abs(r['relative_error']) for r in validation) if validation else None,
             'runtime_changed':False,'runtime_accepted':False,
             'limits':['Reference amounts use a published historical outfit and current CN90 potencies.',
                       'Nominal hit-class amounts use continuous variance envelopes; final per-modifier packet floor ordering is not certified.',
                       'No critical-profile guesses; critical log rows remain excluded from inverse normalization.',
                       'Variable song/dance/card bonuses excluded until actual strengths are established.',
                       'All-job skill rules, healing, DoT snapshots, auto-attacks and mitigation are not completed by this DRG pass.']}
    save('summary.json',summary)
    lines=['# Known-rule calculation and log comparison','','Known formula/buff values are inputs. The previous multiplier regressions are historical diagnostics, not this pipeline.','',
           '## Concrete reference profile','',f"Published **{etro['name']}**, updated {etro['lastUpdate']}. This is an existing usable historical outfit, not a claim of current BiS or any logged player's gear.",
           f"Level90/i605; food included; STR {p.main}, DET {p.det}, CRT {p.crit}, DH {p.dh}, WD {p.wd}. Party0 baseline and party5 (STR {p.with_party_and_medicine(5).main}) are separate; no medicine.",
           '',f"{len(contracts)} direct actions and {len(damage)} branch/scenario rows: `drg-reference-skill-values.csv`. Ordinary/direct/critical/critical-direct nominal values and +/-5% envelopes are separate. Current CN tooltip clauses determine potency. Pure no-buff columns are arithmetic counterfactuals for actions requiring Life of the Dragon; actual legal casts must include their prerequisite state.",
           '', '## Empirical skill values','',f"{len(events)} CN7.5 ordinary/natural-direct events from {summary['log_players']} players, normalized with independently specified fixed buffs. {len(means)} action/bonus categories meet the five-hits-per-player rule. `drg-log-skill-means.csv` averages players equally. Food/gear differences remain part of the empirical population; values are not falsely assigned to the Etro outfit.",
           '',f"Held-out-action check: {len(validation)} events; {summary['heldout_outside_5percent']} outside +/-5% around a player scale trained on other actions. This is an empirical potency check with sampling/rounding error, not absolute gear/formula acceptance.",
           '', '## Source checks and actionable discrepancies','',
           f"Collected {len(profile_checks)} published outfit variants. {summary['factor_passes']} match independently calculated AP/DET/WD/crit/DH/TEN factors. This comparison is against a calculator, not retail logs. Review `published-profile-checks.csv`; i635 DNC sets are rejected despite their DSR title. Live/pinned numeric input comparisons ignore only materia UI optimizer locks, not materia IDs or relic stats.",
           f"{summary['published_sets_with_custom_items']} outfits use author-defined custom items; their slots are identified in the CSV. These are reference configurations, not proof of actual obtainable CN gear. {summary['published_sets_input_matches_pin']} outfit inputs match the pinned registry under the strict comparison; other transformed custom-item records remain flagged.",
           '', '- Current CN tooltip25772 resolves base100/rear140/combo260/rear-combo300 at90. The inspected native DragoonKit instead contains140/180/300/340; this requires Claude review, not an automatic edit.',
           '- The Balance DRG page date is newer than its linked6.45 outfit. Keep the outfit date and name.',
           '- Four jobs have no verified DSR profile from the inspected current Balance pages. Do not substitute their current savage or FRU sets.',
           '', '## Remaining work','',*['- '+s for s in summary['limits']],
           '', '## Reproduction','', '`python Tools/CombatCalibration/collect_reference_profiles.py`', '`python Tools/CombatCalibration/run_known_rules.py`',
           '`python -m unittest discover -s Tools/CombatCalibration -p test_known_formula.py -v`','',
           'Read `known-buff-inputs.json`, `drg-action-inputs.json`, source receipts and `identities.json` for provenance. `tests.log` retains the exact executed offline test selection/results. No game operation, native source edit or deployment occurred.']
    (OUT/'REPORT.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    inputs=[RAW,OLD/'numeric-observations.csv.gz',OLD/'summary.json',SHELL,ROOT/'Sources/Combat/External/xivintheshell/src/Game/Jobs/DRG.ts']
    inputs+=list(REF.glob('*.json'))+list(Path(__file__).parent.glob('*.py'))
    save('identities.json',{'inputs':{str(x.relative_to(ROOT)):sha(x) for x in inputs},
                           'outputs':{x.name:sha(x) for x in OUT.iterdir() if x.is_file() and x.name!='identities.json'}})
    print(json.dumps({k:summary[k] for k in ('published_sets','factor_passes','drg_direct_actions','normalized_events','log_players','log_action_state_means','heldout_events','heldout_outside_5percent')},indent=2))


if __name__=='__main__':run()
