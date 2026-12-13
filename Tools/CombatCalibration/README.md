# Offline combat-log calibration

This directory contains independent research tools. They do not modify native combat, job unlocks, equipment, encounter HP or deployment artifacts.

The current all-job tools compare actual native synthetic vectors against independent rational Python and a retained XivGear damage module (`compare_all_job_numerics.py` / `.cjs`), audit CN base clauses (`audit_numerical_catalog.py`), and generate the labelled reference table (`build_cn_reference_table.py`). Inputs retain the explicit90/i605 or independently recomposed unsynced100 profile. The research pack in `Sources/Combat/Research/numerical-20261031` contains fixed GitHub archives, dated guides/BiS pages and primary references. These tools do not establish whole-job native acceptance.

The console checker supports independent90/100 damage and non-pet healing bases. It replays the recorded variance rather than certifying the variance policy; ordinary versus ground HoT remains unresolved. XivGear healing is not an oracle because of its tracked healing-scalar issue. Physical-job and pet-healing calibration remain separate.

For explicitly selected Dream Within a Dream records, run `python Tools/CombatCalibration/check_barrage_recording.py path/to/combat.jsonl --component dream --isolated-dummy --output path/to/dream-comparison.json`. This reuses the triple-sequence audit, checks three180-potency outcomes and the versioned713/847/980ms application reference, and rejects incomplete/mixed/reordered sequences. The offsets come from level90 CN7.5 logs; level100 timing is an explicit extrapolated reference, not a rendered or level100 log observation. Without `--component dream`, the checker retains its Barrage mode. Native parent/life identities are tested separately because the console export does not carry them.

## Console dummy recordings

In the console, enter Training Ground, enable actual-equipment90/i605 in the ready stage, then start the run. Open Combat Data and start recording before using skills. The guarded native-input validation button can issue one normally legal attack per run; it does not supply a rotation or bypass range/cooldown/unlock gates. Stop and export the recording before closing the console. JSONL files are written under `Application.persistentDataPath/CombatRecordings` (on this machine, `C:/Users/17408/AppData/LocalLow/Moniqi/Moniqi 副本练习控制台/CombatRecordings`). Leaving restores the original player state.

```powershell
python Tools/CombatCalibration/check_console_recording.py path/to/combat.jsonl --job 22 --output path/to/comparison.json
python -m unittest discover -s Tools/CombatCalibration -p 'test_console_recording.py' -v
```

The undeployed za console adds `模拟队伍90／605` (CLI: `--actual-dsr-party-attributes`) for the configured local roster; solo training uses0% party bonus. `原队伍90／605` retains the original captured-party mode. After changing the configured roster, restore and select again. This new path has offline tests but no live activation/restoration acceptance yet.

Supply the actual recorded job ID. The checker replays known crit/DH outcomes, variance, ordered factors and falloff, compares nominal amount with bounded HP readback, and separately computes supported level90 direct/periodic damage bases using `known_formula.py`. It uses each event's snapshotted attributes when available and separates direct/periodic groups; periodic variance precedes crit/DH. Reference-only and incomplete entries are labelled separately; there is no fitting of established multipliers. Inputs use explicit UTF-8 decoding on Windows. Five tests cover a known vector, corrupted HP/buff rejection, incomplete/reference distinction, capped healing and periodic outcome/snapshot ordering. Batch h's real exported DRG90 Piercing Talon sample passes base4365 and nominal/applied4157; `Evidence/CombatConsole20261030/live-acceptance-h.json` records exact evidence, exit restoration and limits. Batch i's periodic checks are offline evidence, with no live periodic sample. No live healing/crit/DH/buff or all-job acceptance follows from the one h sample.

## Current workflow: known rules first

For the explicitly selected Bunshin reference path, run `python Tools/CombatCalibration/check_bunshin_recording.py path/to/combat.jsonl --output path/to/bunshin-comparison.json`. It checks the seven single-target echoes against an inferred parent weapon input at the same runtime/generation/owner/source clock, rejects duplicate receipts, ambiguous parents, target mismatches and invalid numerical/timing evidence, and labels missing parent rows as incomplete. A shadow may apply before its parent. An empty or unrelated recording does not pass. The exported schema has no explicit native parent ID, target-life token, rendered pet identity or Ninki resource receipt; this audit cannot certify those properties or infer that every weapon hit requires an echo. Tests use synthetic offline fixtures, not fabricated game recordings.

`analyze_composite_hits.py --output path/to/composites` audits the retained30 CN7.5 reports for Refulgent Arrow packet groups and Ninja-owned Bunshin echoes. It preserves individual outcomes, cast/calculated/application timestamps and raw-event pointers. Exact packet identity permits an explicitly absent cast target but never a known different target/life; Bunshin parent casts require a unique owner/name/target match and remain labelled inference. Overkill and terminal target HP stay separate from nominal calculation. Run `python -m unittest discover -s Tools/CombatCalibration -p test_composite_hits.py -v` for the focused ambiguity/life/missing-packet/lethal-hit checks. This audit fits no damage multipliers and does not certify native packet timing or change runtime behavior.

The user rejected re-estimating established buff/crit/DH multipliers as the main task. Treat published formulas, versioned skill/trait rules, equipment synchronization and consumable attributes as inputs. Logs verify predictions or supply empirical skill baselines where player attributes are absent. Do not rerun the historical regression pipeline merely to produce more known multipliers.

```powershell
python Tools/CombatCalibration/collect_reference_profiles.py
python Tools/CombatCalibration/run_known_rules.py
python Tools/CombatCalibration/buff_context.py
python Tools/CombatCalibration/analyze_known_jobs.py
python Tools/CombatCalibration/finalize_known_report.py
```

Published outfit responses and retrieval/hash receipts are in `Sources/Combat/FFLogs/ReferenceProfiles`. The static registry is commit-pinned; the independently moving live computed API is checked against its numeric inputs, ignoring only materia optimizer UI locks. It uses at most two simultaneous public requests. DNC sheets incorrectly configured to i635 are rejected by the i605 calculator. Exact structure and numeric-input identity are recorded separately. International source versions and CN availability are separate; neither a set title nor a recent guide-page date establishes current CN BiS.

`known_formula.py` independently expresses the referenced level90 physical/caster direct-damage factors, role scaling and guaranteed-DH DET adjustment. Food-included profiles accept explicit party/medicine attribute adjustments; medicine caps must be supplied, not guessed. Known critical/DH factors produce conditional reference amounts, not estimates from logs. Healing/pets/DoT snapshots and native settlement are outside this module.

`run_known_rules.py` preserves the DRG direct-damage example: historical published outfit plus current CN90 potency branches; separate no-party/5%-party scenarios; known damage-buff normalization of CN7.5 normal/natural-DH events; equal-player skill means; and a held-out-action empirical scale check. It never reads parser multiplier fields for normalization or replaces missing player attributes with a BiS outfit.

`buff_context.py` resolves dance finish strengths and observed song codas from raw casts, retaining unknown pre-pull states. `job_rules.py` scopes known source/target buffs, role-dependent cards, personal debuffs, healing-spell versus received-healing effects and residual potency/forced-hit states. `analyze_known_jobs.py` uses only the30 CN7.5 reports:38,489 damage events across21 jobs plus11,309 fixed direct-healing events, yielding307 damage and92 healing state means. Its hit classes remain separate, unlike the DRG ordinary/natural-DH combined table. There are302 explicit CN benchmark action calculations and1,021 action/outfit rows across15 jobs with retained published gear; neither table is an observed player's profile. `finalize_known_report.py` verifies input identities, runs all46 offline tests, checks49,798 arithmetic ledger rows and200 raw-event pointers, and writes the current report/manifest. Use the retained sources for reproduction; the collector is only needed for an intentional source refresh.

Read `Evidence/CombatCalibration20261030/known-rules/REPORT.md` for current results and exclusions. BLM/DRK gauge state, conditional potency branches, periodic/pet/shield effects, current healing-formula certification and incoming mitigation remain open. A reference row, a log sample or a passing script test does not establish complete job/native acceptance.

## CN DSR cohort

`collect_cn_dsr.py` selects public Chinese-region DSR kills in the inclusive local date window 2024-10-30 through 2026-10-30. The selection contains 45 distinct reports: 30 in the CN 7.5 partition and three each in 7.4, 7.3, 7.2, 7.1 and 7.05. Returned logs actually range from 2025-01-23 through 2026-10-29 UTC. No eligible 7.0 results were returned for the queried partition/window. This is a ranked convenience sample, not a random population sample or complete coverage of every date in two years.

Raw metadata, exact GraphQL queries/variables and compressed response pages are under `Sources/Combat/FFLogs/PublicExports/cn-dsr-20241030-20261030`. Per-fight manifests retain page counts, cursors, hashes, region and selection provenance. Only public reports are requested; configured credentials are used in memory and are not printed or copied into evidence. The event query is explicitly `All` event types with `Friendlies` hostility; cursor completion is completeness of that query, not proof of every hostility or P1 coverage. These checkpoint clears reach P7 but do not establish full P1-to-P7 continuous coverage.

The earlier international exploratory download in `dsr-multijob-20261030` is excluded from the CN analysis. The original three DSR exports and their separate DRG audit are also not pooled into the new cohort.

## Historical exploratory pipeline reproduction

Use the bundled Python runtime, or Python with NumPy installed. Run from the workspace root:

```powershell
python Tools/CombatCalibration/collect_cn_dsr.py
python Tools/CombatCalibration/analyze_cn_dsr.py
python Tools/CombatCalibration/refine_cn_models.py
python Tools/CombatCalibration/extend_cn_statistics.py
python Tools/CombatCalibration/viper_state_audit.py
python -m unittest discover -s Tools/CombatCalibration -p 'test_*.py' -v
python Tools/CombatCalibration/finalize_cn_report.py
```

The collector resumes complete cached pages without overwriting original exports and stops before the configured API point budget. Its public API adapter is `fetch_public_dsr.py`. Analysis checks retained hashes and pagination before reading events. Results are written to `Evidence/CombatCalibration20261030/cn-multijob`.

## Statistical contracts

- Calculation/application pairing uses packet, source and target IDs **and instances**, action, amount and bounded delay. Healing compares calculation total with applied amount plus overheal. Absorption and negative/unknown fields are not silently coerced into base damage. Periodic events, pets and consumed shields are retained separately.
- Ordinary, direct, critical and critical-direct hits stay separate. Player/action/phase/potency-state groups preserve `bonusPercent`; it is not automatically interpreted as a positional-success flag. Independent hit-ratio comparisons match relevant buffs and reported multipliers without first dividing by assumed crit/DH multipliers.
- Native Chinese tooltip macros resolve only explicit job/level conditions. Unknown expressions remain unsupported. Current DRG90 Fang and Claw/Wheeling Thrust combo branches are 260/300; 300/340 is the local level94+ branch. Current tooltips do not prove historical potency branches.
- Means weight players equally after within-player aggregation, with a five-hit minimum per state. A trimmed player mean additionally requires ten players. The untrimmed mean, sample counts and between-player spread remain available. Name/server identity is a proxy; missing server identity remains report-local. More observations cannot recover a skill/state that never occurs.
- Dividing by the event's rounded `multiplier` yields a **descriptive parser-adjusted observation**, not an independent formula derivation. Raw-amount regressions are separate fixed-effect models, with rank checks and retained errors. Collinear status effects are not individually identified. Report-held-out validation centers unknown action/profile intercepts using that report's means and tests relative effects only; it is not absolute prediction for an unseen player's equipment.
- Fixed direct healing is separated from missing-HP, percentage, lifesteal, HoT and pet rules. Spell-only and ability-only healing bonuses still require explicit scope contracts. Consumed shield amounts do not establish shield creation capacity.
- Incoming raw-amount fits and parser-field reconstruction are separate. The latter uses `(amount + absorbed) / unmitigatedAmount` only when available arithmetic fields agree. `unmitigatedAmount` can already be reconstructed by FF Logs; fitting it cannot independently prove the retail armor formula. Reported ability-type categories remain separate in the refinement, without assuming undocumented numeric type semantics.
- Base crit/DH probability and crit-multiplier equations are named level90 candidates. Simulated crit/DH estimates are never substituted for actual character stats. Rate estimates exclude recognized guaranteed actions/statuses but remain provisional where historical or conditional guarantees are unresolved.

`fit-quality-decisions.json` separates rejected broad fits from candidates. No exported fit is authorized for runtime use. Read this file and held-out failures before using any number from a CSV.

## Reuse for another duty

Pairing, raw-field extraction, aura/actor provenance, player-balanced estimates, hit-ratio comparisons and conditional fits are reusable functions. A different duty still needs an explicit adapter/configuration for encounter IDs, region/patch window, effective level, stable phase/target rules, action branches and snapshot behavior. The current loader intentionally accepts only verified DSR encounter IDs; changing an input path alone does not authorize applying its level90 constants to another duty or level100.
