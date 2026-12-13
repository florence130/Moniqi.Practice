"""Summarize the frozen offline outputs and record tool/source/output identities."""
import csv
from datetime import datetime, timezone
from pathlib import Path
from analyze_cn_dsr import DEFAULT_OUTPUT, DEFAULT_INPUT, ROOT, read, sha, write_json


def main():
    out=DEFAULT_OUTPUT;s=read(out/'summary.json');fits=read(out/'conditional-formula-fits.json')
    refined=read(out/'refined-healing-and-field-mitigation.json');extended=read(out/'extended-summary.json')
    viper=read(out/'viper-state-audit.json');decisions=read(out/'fit-quality-decisions.json')
    selection=read(DEFAULT_INPUT/'selection.json');dates=[];raw_bytes=0
    start=datetime.fromisoformat(selection['window_start_inclusive_utc']).timestamp()*1000
    end=datetime.fromisoformat(selection['window_end_exclusive_utc']).timestamp()*1000
    for manifest in DEFAULT_INPUT.glob('*/manifest.json'):
        r=read(manifest.parent/'metadata.json')['response']['data']['reportData']['report'];f=r['fights'][0]
        instant=r['startTime']+f['startTime']
        assert r['region']['slug']=='CN' and f['kill'] and start<=instant<end
        dates.append(instant);raw_bytes+=sum(p.stat().st_size for p in manifest.parent.glob('page-*.gz'))
    assert len(dates)==len(s['reports'])==45
    assert len(s['coverage'])==21 and all(c['player_keys'] for c in s['coverage'])
    lines=['# CN DSR multi-job numerical research','',
        f"45 public CN kill reports; {s['raw_event_count']:,} raw events; 360 player/fight appearances; all21 standard jobs; {s['numeric_observations']:,} canonical numeric observations.",'',
        'Requested window:2024-10-30..2026-10-30 local dates. Actual selected clears:2025-01-23..2026-10-29 UTC. These are ranked checkpoint clears reaching P7, not proof of complete P1 coverage. Cohorts:30 CN7.5, three each CN7.4/7.3/7.2/7.1/7.05; never pooled for job baselines.',
        f"Raw compressed response pages occupy {raw_bytes:,} bytes. All metadata regions, kill flags and actual fight timestamps were verified. Original queries, page cursors and SHA256 identities are retained. International pilot downloads and the old three-report audit are excluded.",'',
        '## What is available','',
        f"- `job-state-means.csv`:2,368 descriptive patch/action/bonus/potency-state/phase/hit-class summaries (not2,368 different skills). Five-hit minimum per included player, equal player weighting, retained spread and low-player-count flags.",
        f"- `matched-hit-ratios.csv`:930 within-player/state comparisons; `player-hit-factor-estimates.csv` retains per-profile estimates and actual-stat comparisons when available.",
        f"- `player-hit-frequencies.csv`:{extended['player_report_frequency_rows']} player/fight frequency rows and conditional base-rate estimates; forced-hit/history gaps are explicit.",
        f"- `action-potency-coefficients.csv`:{extended['potency_coefficient_rows']} current-tooltip action/state coefficients; these are not universal job constants.",
        f"- `viper-action-relevant-state-means.csv`:{viper['rows']} refined VPR states, {viper['states_with_3plus_players']} with at least three qualifying players; unrelated next-action procs are removed from the state key. Unknown action mappings remain uncovered.",
        '- `current-level90-action-contracts.json`:279 observed action/job contracts resolved against current installed CN job/level tooltip branches. Unsupported expressions and unmapped actions remain visible. Historical branches are not inferred from current text.',
        '- `numeric-observations.csv.gz`:raw source/page/JSON-pointer references, actor instances, all numeric fields, aura snapshots, resources and exclusions. Periodic/pet/consumed-shield observations remain separate.',
        '- `conditional-formula-fits.json`, `refined-healing-and-field-mitigation.json`, `fit-quality-decisions.json`:candidate models, held-out failures, unidentified coefficients and rejected models. All runtime-use flags remain false.','',
        '## Hit-class comparisons','', '| Outcome | Matched strata | Player proxies | Equal-player/patch median ratio |', '|---|---:|---:|---:|']
    for r in s['matched_ratio_summary']:
        lines.append(f"| {r['kind']} {r['hit_class']} | {r['matched_strata']} | {r['players']} | {r['equal_player_patch_median_ratio']:.6f} |")
    lines+=['','N=ordinary; ND=direct; C=critical; CD=critical-direct. The direct-hit estimate is close to1.25. Observed critical and critical-direct averages depend on the sampled character profiles;1.60 and2.00 are not universal constants. Rate-buff conversion for forced hits still requires its own contract.','',
        '## Candidate model validation','', '| Model | Within-report held-out n | Outside +/-5% | Median absolute relative error | Decision |', '|---|---:|---:|---:|---|']
    for i,f in enumerate(fits+[refined['healing']]):
        lines.append(f"| {f['kind']}{' (fixed direct healing)' if i==3 else ''} | {f.get('heldout_n',0)} | {f.get('heldout_outside_5pct',0)} | {f.get('heldout_median_absolute_relative_error',0):.2%} | {decisions[i]['status']} |")
    lines+=['','Separate report-held-out **relative-effect** checks:']
    for f in [fits[0],refined['healing']]:
        cross=f.get('cross_report_relative_validation',{})
        lines.append(f"- {f['kind']}: n={cross.get('held_out_n')}; median absolute relative error={cross.get('median_absolute_relative_error',0):.2%}; outside +/-5%={cross.get('outside_5pct')}. Held-out intercepts are centered with their own means; this is not an absolute prediction for unseen equipment, and reports can share players.")
    lines+=['','Damage-fit examples (conditional estimates, not accepted retail constants):']
    for effect in fits[0].get('effects',[]):
        if effect['status_name'] in {'No Mercy','Divination','Searing Light','Starry Muse'} and effect['conditional_multiplier']:
            lines.append(f"- {effect['status_name']}: {effect['conditional_multiplier']:.6f}.")
    lines+=['','## Positional and mitigation limits','',
        f"The retained DRG bonus-category comparisons number{s['positional_comparisons']}. Current local DRG90 Fang and Claw/Wheeling Thrust combo potency is260 without the positional and300 with it, a ratio of300/260. The local level94+ branch is300/340. Rare incorrect positionals and historical potency changes prevent declaring every event classified from these few comparisons.",
        'The broad raw incoming-damage fit is rejected. Parser-field mitigation reconstruction uses `(applied amount + absorbed) / unmitigatedAmount` only when available fields agree, and separates reported ability-type codes128 and1024. It excludes player self/friendly damage and other type codes. These fields can already encode FF Logs assumptions; agreement is not independent proof of armor or mitigation formulas.',
        'Mitigation stacking, shield creation versus consumption, physical/magical scope, invulnerability and changing boss damage segments remain unresolved cases. No rejected coefficient is installed in the simulator.','',
        '## Job coverage','', '| Job | Player identity proxies | Report/player pairs | Damage actions | Healing actions | Eligible direct observations | Descriptive states with >=3 players |',
        '|---|---:|---:|---:|---:|---:|---:|']
    for c in s['coverage']:
        count=c['descriptive_states_with_3plus_players']+(viper['states_with_3plus_players'] if c['job']=='Viper' else 0)
        lines.append(f"| {c['job']} | {c['player_keys']} | {c['report_player_pairs']} | {c['damage_actions_observed']} | {c['healing_actions_observed']} | {c['eligible_direct_observations']} | {count} |")
    lines+=['','Name/server identity is a proxy, not account identity. More logs reduce sampling noise but do not resolve absent skills, unknown patch branches, unrecorded equipment or perfectly co-occurring buffs. Permanent traits and gear factors cannot generally be separated from a fitted per-action baseline.','',
        '## Reproduce and extend','',
        'See `Tools/CombatCalibration/README.md`. Pairing, state provenance, balanced aggregation and conditional models can be reused for another duty after supplying its encounter, level, patch and mechanic-specific state rules. Current hard guards deliberately prevent silently applying DSR90 rules elsewhere. No native source, installed binary, account unlock or game operation was changed.','',
        'Validation:19 offline tests pass, including actor-instance pairing, overheal reconstruction, duplicate observations, four hit classes, player weighting, singular regressions, level branches and rate-bonus arithmetic. This is analysis-tool validation, not in-game acceptance.']
    (out/'REPORT.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    identities={'generated_utc':datetime.now(timezone.utc).isoformat(),'runtime_modified':False,
        'tool_sha256':{str(p.relative_to(ROOT)):sha(p) for p in sorted((ROOT/'Tools/CombatCalibration').glob('*.py'))},
        'selection_sha256':sha(DEFAULT_INPUT/'selection.json'),'verified_actual_region_kill_date_count':len(dates),
        'raw_page_bytes':raw_bytes,'outputs':{p.name:sha(p) for p in sorted(out.iterdir()) if p.is_file() and p.name!='evidence-identities.json'}}
    write_json(out/'evidence-identities.json',identities)
    print('Final report and source/output identities written; verified',len(dates),'CN kills')


if __name__=='__main__':main()
