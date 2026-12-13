"""Freeze offline evidence, run selected tests, and publish the current report."""
import collections
import csv
import gzip
import json
import math
import re
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path
from run_known_rules import ROOT, OLD, OUT, REF, read, sha, save


def rows(name):
    with (OUT/name).open(encoding='utf-8-sig',newline='') as f:return list(csv.DictReader(f))


def audit_events():
    counts=collections.Counter();sample=[];total=0
    with gzip.open(OUT/'all-job-known-normalized-events.csv.gz','rt',encoding='utf-8-sig',newline='') as f:
        for r in csv.DictReader(f):
            total+=1
            product=math.prod(1+x['percent']/100 for x in json.loads(r['rules']))
            if not math.isclose(product,float(r['known_buff_factor']),abs_tol=1e-12):raise ValueError('Rule ledger mismatch')
            if not math.isclose(float(r['adjusted_amount'])*product,int(r['original_amount']),abs_tol=1e-7):raise ValueError('Amount ledger mismatch')
            key=(r['job'],r['kind'])
            if counts[key]<8:sample.append(r);counts[key]+=1
    grouped=collections.defaultdict(list)
    for r in sample:
        file,pointer=r['source_ref'].split('#',1);grouped[file].append((pointer,r))
    rawroot=ROOT/'Sources/Combat/FFLogs/PublicExports/cn-dsr-20241030-20261030'
    for name,entries in grouped.items():
        path=rawroot/name;manifest=read(path.parent/'manifest.json')
        expected=next(p['sha256'] for p in manifest['pages'] if p['file']==path.name)
        if sha(path)!=expected:raise ValueError('Raw sample hash mismatch')
        with gzip.open(path,'rt',encoding='utf-8') as f:data=json.load(f)
        for pointer,r in entries:
            event=data
            for field in pointer.strip('/').split('/'):event=event[int(field)] if isinstance(event,list) else event[field]
            amount=event['amount']+(event.get('overheal',0) or 0) if r['kind']=='healing' else event['amount']
            if int(r['original_amount'])!=amount or int(r['action_id'])!=event['abilityGameID']:raise ValueError('Raw source pointer mismatch')
    return {'ledger_rows_checked':total,'raw_pointer_samples_checked':len(sample),
            'sample_selection':'First eight retained rows per job/kind; deterministic provenance check, not random statistical validation.',
            'sample_source_refs':[r['source_ref'] for r in sample]}


def run():
    current=read(OUT/'all-job-summary.json');drg=read(OUT/'summary.json')
    for path,digest in current['input_sha256'].items():
        if sha(ROOT/path)!=digest:raise ValueError('All-job input changed since analysis: '+path)
    cmd=[sys.executable,'-m','unittest','discover','-s','Tools/CombatCalibration','-p','test_*.py','-v']
    completed=subprocess.run(cmd,cwd=ROOT,capture_output=True,text=True,encoding='utf-8')
    log='Command: '+subprocess.list2cmdline(cmd)+'\nUTC: '+datetime.now(timezone.utc).isoformat()+'\n'+completed.stdout+completed.stderr
    (OUT/'tests.log').write_text(log,encoding='utf-8')
    if completed.returncode:raise RuntimeError('Offline tests failed; see tests.log')
    test_count=int(re.search(r'Ran (\d+) tests',log)[1])
    audit=audit_events()
    if audit['ledger_rows_checked']!=current['normalized_events']:raise ValueError('Event count mismatch')
    damage=rows('all-job-damage-means.csv');healing=rows('all-job-fixed-healing-means.csv')
    if len(damage)+len(healing)!=current['skill_state_means']:raise ValueError('Mean count mismatch')
    reference=rows('all-job-reference-direct-values.csv')
    for r in reference:
        if r['guaranteed_direct']=='True' and (r['N_nominal'] or r['C_nominal']):raise ValueError('Forced-DH reference permits ordinary outcome')
        if r['guaranteed_critical']=='True' and (r['N_nominal'] or r['ND_nominal']):raise ValueError('Forced-critical reference permits ordinary outcome')
    audit.update(offline_tests=test_count,formula_reference_rows_checked=len(reference),runtime_changed=False,runtime_accepted=False)
    save('all-job-validation.json',audit)
    lines=['# Known-rule calculation and log comparison','',
      '## Current scope','',
      'Established formulas and versioned buff percentages are inputs. No buff, critical or direct-hit constant is fitted. The earlier regression outputs remain historical diagnostics.',
      '',f"The retained cohort contains45 distinct CN clears; this calculation uses its30 CN7.5 reports only. It retains {current['damage_events']:,} direct-damage events across21 jobs and {current['healing_events']:,} fixed direct-healing events across the four healer jobs. {len(damage)} damage and {len(healing)} healing action/state groups pass the five-events-per-player threshold. A group is not a complete skill contract.",
      '', '## Deliverables','',
      '- `all-job-damage-means.csv`: known damage buffs removed, with N/ND/C/CD, phase, target, bonus category and residual job state kept separate. Natural DH is not divided out in this table; its ND rows remain direct-hit observations.',
      '- `all-job-fixed-healing-means.csv`: nominal healing includes overheal once. Spell-only bonuses and received-healing bonuses are scoped independently. Critical heals stay separate; no guessed critical stat or damage formula is used for healing.',
      f"- `all-job-reference-direct-values.csv`: {current['formula_reference_rows']} primary-target direct-action arithmetic examples from explicit CN90/i605 NPC benchmark gear; no food, party or medicine. This is not BiS or observed player gear.",
      f"- `all-job-published-reference-values.csv`: {current['published_reference_rows']} action/outfit rows across {current['published_reference_jobs']} jobs using retained published outfits. Food/party values are already included. Source, custom-item and pinned-input identity flags remain visible; current CN availability is not established.",
      '- `all-job-known-normalized-events.csv.gz`: each retained amount, known multiplier product, applied rule ledger and raw-event pointer. `all-job-exclusions.csv` counts each exclusion reason (multiple reasons can count one event more than once).',
      '- `all-job-level90-contracts.json`, `all-job-known-rule-inputs.json`, `buff-strength-context.json`: local level90 tooltip resolution and rule/cast provenance. Dance strength comes from finish variants; Radiant Finale strength requires observed song codas or an observed reset. Unknown pre-pull strength is excluded.',
      '', '## Interpretation','',
      'Means weight players equally after aggregation within each player/state. Ten or more players additionally permit10% trimming at each tail; three or more qualify for the `multi_player` label. These thresholds do not guarantee accuracy. Gear, food, floor effects and unresolved states remain; these are empirical reference values, not universal job constants. Player identity uses a name/server proxy, and multiple targets of one heal are not independent casts.',
      '', 'N means ordinary, ND natural/observed direct, C critical, and CD critical-direct. Guaranteed-hit contexts retain rate buffs as states because their conversion cannot be treated as an ordinary damage buff. Conditional potency, combo/positional bonuses and gauges are not inferred solely from damage or `bonusPercent`.',
      '', 'The formula table excludes pet/clone execution, ground periodic damage, unresolved multiple potency branches, conditional hit guarantees and multi-hit packet contracts. Formula amounts are nominal centers, not packet-exact certification. An action with prerequisites may have an arithmetic no-buff counterfactual; this is not a legal rotation state. Unlock level does not establish that a lower-level action remains available after upgrades.',
      '', '## Coverage','',
      '| Job | Damage events | Healing events | Damage groups | Healing groups | Groups with >=3 players | Formula actions |',
      '|---|---:|---:|---:|---:|---:|---:|']
    for c in current['coverage']:
        lines.append('| '+ ' | '.join(str(c[k]) for k in ('job','damage_events','healing_events','damage_action_states','healing_action_states','multi_player_states','reference_direct_actions'))+' |')
    lines+=['', '## Verified rule boundaries','',
      '- RDM own Embolden affects magic damage at10%; party Embolden is5%. Current CN Manafication is not silently treated as its historical5% damage buff.',
      '- Balance/Spear use recipient-role6%/3%. Personal target debuffs require the matching caster. Radiant source-coda and party-effect markers are not multiplied twice.',
      '- A joint guaranteed critical/direct phrase now sets both flags. Conditional Monk form guarantees do not become unconditional reference outcomes.',
      '- [Official WAR trait](https://na.finalfantasyxiv.com/jobguide/warrior/) places Enhanced Thrill of Battle at78 and increases healing actions received by20%; it is not restricted to spells. The retained CN status description also says received healing. The official level100 action potencies are not imported into level90 contracts.',
      '', '## Preserved DRG reference and comparison','',
      f"The separate historical [Etro DSR6.45 outfit]({drg['reference_outfit']['url']}) has STR2593, DET1883, CRT2082, DH1506 and WD120 with food, before party/medicine. It is not current BiS. `drg-reference-skill-values.csv` has {drg['reference_rows']} branch/scenario rows for {drg['drg_direct_actions']} direct actions.",
      f"`drg-log-skill-means.csv` combines ordinary/natural-DH observations after removing known buffs and natural DH: {drg['normalized_events']} events, {drg['log_players']} players and {drg['log_action_state_means']} categories. The all-job table deliberately retains hit classes and phase/target states separately, so its counts differ.",
      f"Held-out-action empirical scale check: {drg['heldout_events']} events, {drg['heldout_outside_5percent']} outside a +/-5% band. This predicts other actions from a player scale, not unseen gear or an independently accepted retail formula.",
      f"Published equipment: {drg['factor_passes']}/{drg['published_sets']} outfit factor calculations agree with the retained calculator response; i635 DNC sheets are rejected despite the DSR title. {drg['published_sets_with_custom_items']} outfits use custom items, and {drg['published_sets_input_matches_pin']} match pinned numeric inputs. Neither agreement nor a guide date proves current CN BiS.",
      '', '## Open requirements','',
      '- Black Mage elemental/Enochian and Dark Knight Darkside states remain unresolved from the aura export. Their log groups are labelled; no Black Mage formula reference is published.',
      '- Finish action-specific combo/positional, gauge, AoE, multi-hit, guaranteed-hit rate conversion and cast/application snapshot contracts before runtime use. The100ms aura-transition exclusion is a conservative filter, not proof of correct snapshot timing.',
      '- Periodic effects, pets, auto-attacks, shield creation, variable/missing-HP healing and incoming mitigation need their own rule paths. Current shield-consumption/parser-unmitigated fields do not independently prove shield capacity or retail defense formulas.',
      '- A current all-job healing formula is not certified. Fixed-heal log means are the empirical fallback; the older HMP candidate is not promoted to a known formula.',
      '- Observed/logged gear remains unavailable for absolute prediction. Native level90/i605 synchronization is still a separate implementation/validation gap; no game entry is required of the user to continue this offline work.',
      '- Claude review item remains: inspected DRG Chaotic Spring code86+140/180/300/340 differs from current installed CN90 tooltip100/140/260/300. No Claude-owned native code was edited.',
      '', '## Verification and reproduction','',
      f"{test_count} offline tests passed. All {audit['ledger_rows_checked']:,} exported rule/amount ledger rows agree arithmetically; {audit['raw_pointer_samples_checked']} deterministic raw-event samples resolve with matching action/amount and page hashes. These checks verify scripts and provenance, not retail or native acceptance.",
      '', 'Run from the workspace root with the bundled Python runtime:', '', '```powershell',
      'python Tools/CombatCalibration/run_known_rules.py',
      'python Tools/CombatCalibration/buff_context.py',
      'python Tools/CombatCalibration/analyze_known_jobs.py',
      'python Tools/CombatCalibration/finalize_known_report.py','```','',
      'The public reference collector is optional when intentionally refreshing sources; it is not needed to reproduce retained inputs. `tests.log` records the exact interpreter/selection. `identities.json` binds current tools, inputs and outputs. Original raw exports and historical diagnostics are preserved. No native source edit, game operation or deployment occurred.']
    (OUT/'REPORT.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')
    inputs=dict(current['input_sha256'])
    inputs.update(read(OUT/'buff-strength-context.json')['raw_manifests'])
    # Preserve DRG-specific source identities while binding current tool versions.
    for p in (ROOT/'Sources/Combat/cn-player-actions.raw.json',ROOT/'Sources/Combat/External/xivintheshell/src/Game/Potency.ts',ROOT/'Sources/Combat/External/xivintheshell/src/Game/Jobs/DRG.ts'):
        inputs[str(p.relative_to(ROOT))]=sha(p)
    for p in Path(__file__).parent.glob('*.py'):inputs[str(p.relative_to(ROOT))]=sha(p)
    save('identities.json',{'generated_utc':datetime.now(timezone.utc).isoformat(),'runtime_changed':False,
                          'inputs':inputs,'outputs':{p.name:sha(p) for p in OUT.iterdir() if p.is_file() and p.name!='identities.json'}})
    print(json.dumps({'tests':test_count,'ledger_rows':audit['ledger_rows_checked'],
                      'raw_samples':audit['raw_pointer_samples_checked'],'damage_groups':len(damage),
                      'healing_groups':len(healing),'inputs':len(inputs)},indent=2))


if __name__=='__main__':run()
