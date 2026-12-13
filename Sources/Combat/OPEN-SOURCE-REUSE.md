# Combat reuse decision — 2026-10-25

The original target remains a full native DSR practice runtime, with Unity supplying controls and readback. The user requested faster progress by reusing existing FFXIV combat projects. The current user instruction continues to decline independent jury review.

Server-side behavior needs a local implementation when the retail server is absent. It does not need to be invented from scratch. Reuse established job state transitions, numeric models and timelines; write the native ownership, event mapping, data-version adaptation and restoration once at the boundary.

## Compared primary projects

| Project | Source inspected | Useful role | Integration boundary |
| --- | --- | --- | --- |
| [XIV in the Shell](https://github.com/xivintheshell/xivintheshell) | Pinned `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, MIT; `src/Game/GameState.ts`, `Jobs/{WHM,SCH,AST,SGE}.ts`, `Data/Jobs`, `XIVMath.ts`, `Common.ts` | Job resources, conditional costs, status consumption, cooldowns, spell confirmation and recurring events; level70/80/90/100 configuration exists | TypeScript and UI/controller dependencies prevent dropping it directly into the C# Framework loop. Import compatible rules and adapt shared state transitions; preserve the MIT notice. Current global values can differ from installed CN values. |
| [ffxivcalc](https://github.com/IAmPythagoras/FFXIV-Combat-Simulator) | Repository metadata and README; main revision `56b01283535296ff0b3755d4f9fc8e3f9fb6f24d` dated 2024-06-22; MIT | Multi-player offline combat simulation, MP, HP, DoTs, cooldowns and buffs; useful level90 behavior/reference comparisons | Python and older job definitions; not a native client transport or a verified current-CN server. No code adopted from this project in this batch. |
| [Ama's Combat Sim source](https://github.com/Amarantine-xiv/Amas-FF14-Combat-Sim_source) | Actual source repository README; Apache-2.0 | Damage distributions, rotation timing, raid buffs, full-party kill-time estimation | Numeric comparison and headless rotation/balance tooling; not the current native client/encounter runtime. Do not confuse its notebook frontend repository with the source repository. No code adopted in this batch. |
| [Sapphire](https://github.com/SapphireServer/Sapphire) | Master `aab9cb2347eb0ec42e85ee3e117a0c177b9b3070`; README explicitly targets3.3; AGPL-3.0; tree contains `src/world/Manager/ActionMgr.cpp` and `src/world/Math/CalcBattle.cpp` | Actual server-emulator action/status/combat architecture | Its repository tagline says4.0+ but the inspected branch targets3.3. It is not a compatible current-CN/full-DSR backend; a wholesale replacement would create protocol/version work. No Sapphire code copied in this batch. |
| [XivGear](https://github.com/xiv-gear-planner/gear-planner) | Existing project formula provenance; repository and simulation docs checked | Damage/healing math, rounding, stats, gear and selected rotation simulators | Already a formula reference here; continue using it rather than independently deriving every numeric term. It does not supply our actor transport or full encounter state. |

## First actual adoption

`Import/import-shell-mana.py` extracts literal MP costs and the explicit CureII Freecure conditional from the pinned Shell healer spell declarations without executing the external project. Action IDs come from that project's action metadata. Paid spells through level90 must exist in the installed CN Action export with matching unlock level and MP cost type; installed CN numeric costs take precedence, with differences retained rather than silently overwritten.

The generated `shell-healer-mana.json` contains49 paid-spell rules: WHM14, SCH10, AST14, SGE11.22 declarations remain excluded because they are outside this scope, have no paid literal rule, require a different resource adapter, or do not match local metadata. These are **cost definitions**, not49 completely implemented skills.

Two concrete numeric differences were found: SCH Physick190 and Biolysis16540 cost300 in the inspected Shell source, while the installed CN Action export says400. The generated rules retain both values and use CN400. This is why wholesale international-version constant copying is inappropriate.

`HealerManaRules` embeds the generated document and MIT notice in the native assembly. `ClientCombatRuntime` uses it for paid actions that the current direct or periodic resolver already admits. Candidate catalog coverage includes15 selected-target direct definitions and3 existing periodic definitions; actual job availability, stats, target, modifier and native-input gates still apply. Other effects remain subject to their existing coverage checks.

The shared MP ledger now follows Shell's spell-confirmation behavior: re-check contextual cost before status handlers consume the modifier, then debit from the current balance. Legitimate MP gains or other spending during a cast are preserved. A cost increase after a proc expires is permitted only when the current native quote is supported and affordable. Identity, generation, sequence, maximum MP, uncertain-write and duplicate/reentrant protections remain at the native boundary.

This imports rules and adapts a common behavior. It does **not** run Shell's complete simulation engine inside the client. The local callback/sequence/readback logic remains project-specific code.

## Next batches

The user subsequently requested importing all job combat systems in one batch. This has now been implemented as the full executable source core:21 standard-job modules plus source BLU, rather than continuing literal rule translation. `Native/JobEngine` runs the bundled source through Jint inside the game process. Its fixed Framework validation ran all22 jobs, source attacks and event clocks.147 engine checks and57 plugin integration/regression checks passed; the native SCH400MP path was rechecked separately. See `Evidence/native-online/all-jobs-engine-followup-20261025.json` and `Tools/JobEngineBuild/README.md`.

This advances the implementation route beyond the earlier TypeScript adaptation assessment above: source logic is retained and executed, with headless display/reporting adapters. It does not establish native ownership for all job effects. The source marks four healers and BLU asTESTING. The exported source/CN index matches745 of1112 per-job entries to the retained CN player-action export; those are metadata matches, not745 validated native actions. Continue with one common native ownership/effect adapter rather than separate job-by-job rewrites. The earlier priorities below remain component requirements inside that migration.

1. Adapt job-level resource and status transitions in coherent groups, starting with existing WHM/SCH paths: shared MP regeneration/Lucid, Thin Air/Recitation consumption, lilies/Aetherflow and available heals. Use existing AnoMech handlers where they already implement the behavior; avoid installing two owners of the same resource.
2. Expand the common effect resolver to source-defined multi-component and party-target effects, then let the imported job rules operate through it. Imported MP metadata alone cannot authorize an incomplete effect.
3. Use a pinned offline damage/rotation simulator to compare sustained full-party output against the observed-HP DSR progression fixtures. Keep current CN values and original completion assertions.
4. Keep native scene/actor/action delivery and restoration in the current adapter. Boss incoming amounts, blue-eye/rescue rules and environment remain encounter-source work, independently of job-rule reuse.

Current build, tests, native observations and remaining limits are recorded in `Evidence/native-online/combat-reuse-followup-20261025.json`. Historical source/MP records retain their own observed version and scope.

## Post7.0 audit

The pinned Shell core explicitly declares7.5 and includes the Dawntrail job reworks and VPR/PCT. A fresh comparison against21 official PvE guides found real implementation gaps despite the version label. Local guarded fixes now cover Star Prism's missing heal, healer periodic effects and Recitation consumption, session-local SGE durations,16 unlock levels, and two obsolete Action IDs. Source-linked extraction now retains transformed/non-player rows omitted by the old player-only export. See `Sources/Combat/POST70-RULE-AUDIT.md` and `Evidence/native-online/post70-rule-audit-followup-20261025.json`; full native effect ownership and CN calibration remain unaccepted.
