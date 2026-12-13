# All-job engine build

The2026-10-30 numerical integration adds opt-in `numericProfile` contracts for90 and independently versioned100. Run `node Tools/JobEngineBuild/tests/numeric-inputs.cjs <evidence.json>` to compare owned/unowned outputs and inspect per-target numerical snapshots. These fields describe actual source modifiers and timing rather than normalized expected damage. Native integration and limits are documented in the first section of `Sources/Combat/SHARED-JOB-MODEL-BRIDGE.md`; source-level output alone does not certify native settlement or all-job completeness.

The shared native event connection is documented in `Sources/Combat/SHARED-JOB-MODEL-BRIDGE.md`. All21 standard NPC jobs now use embedded source sessions and one shared native executor. Confirmed local practice player profiles use the same source ownership path. The source-owned actors do not fall back to legacy skill settlement. Mechanism coverage and native acceptance are recorded separately; see `Sources/Combat/ALL21-BRIDGE-COVERAGE.md`.

Current user scope is21 standard combat jobs, excluding Blue Mage. The adapter rejects BLU session construction and the build verifies that its executable job module is absent. Historical source and evidence remain retained. Additive mechanism/profile contracts and current native ownership limits are documented in `Sources/Combat/MECHANISM-ADDITIONS.md`. Run `verify-additive-rules.cjs` after building for CN conditional-rule/provenance checks; current regression output is `Builds/JobMechanisms`.

The post7.0 audit and confirmed local corrections are documented in `Sources/Combat/POST70-RULE-AUDIT.md`. The pinned source declares combat patch7.5; current global guides and installed CN data are distinct references. Build-time source fixes and16 guarded unlock-level corrections preserve the original checkout. The generated manifest includes every local correction input. Run `audit-official.cjs` for the retained official guide comparison; it reuses cached HTML snapshots rather than silently replacing historical pages. `JobEngineCnAudit` extracts source-linked CN rows without filtering out transformed actions; keep the original extraction as evidence. Jint regression output is now saved under `Builds/Post70Audit`.

The runtime bundle includes the actual pinned XIV in the Shell job modules, GameState, Skills, Resources, Potency, Buffs, job data, role actions, math and ActionNode implementation. It is not a tooltip/MP table transpiler. Source: `Sources/Combat/External/xivintheshell`, commit `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`.

Run `node Tools/JobEngineBuild/build.cjs` from the workspace. Build dependencies are pinned esbuild0.25.12 (including its Windows binary) and seedrandom3.0.5, retained under `vendor/`. The resulting JavaScript and input-hash manifest are saved under `Native/JobEngine/Generated`. `node Tools/JobEngineBuild/export-index.cjs` exports the job/action cross-reference against the installed CN Action export. Node is a build/export tool only.

Build `Native/JobEngine/Moniqi.JobEngine.csproj` with the existing .NET10 SDK. Jint4.17.0 and Acornima1.7.0 run the bundle without a browser, external worker, filesystem, network or CLR access from JavaScript. The main native plugin embeds those assemblies and loads them in a collectible, separate AssemblyLoadContext. Its default assembly references and the existing frozen package file list remain independent of Jint. The job core remains in the client process.

## Headless boundary

- The original combat modules and their callbacks remain intact. Controller reporting is replaced by an event sink that calls the original potency resolution and exports snapshots, modifiers, per-target modifiers, expected potency, DoT/HoT events, warnings and resource events.
- Display-only imports are replaced with localization/data placeholders; invoking an actual display constructor throws. Browser cache calls use an empty memory adapter. This does not emulate or display the original web UI.
- The original `ensureRecord` identity helper is emitted as a hoisted function with identical return behavior, resolving the original module cycle under this standalone entry.
- The original ActionNode implementation is retained. Job and role-action registration are both imported. Missing/foreign job actions are rejected before the source fallback can create placeholder skills.
- Independent sessions retain resources, cooldowns, events, seeded RNG and target debuffs. SourceSequence-equivalent strings freeze the action and target list; accepted and rejected requests are retained, duplicates cannot apply again, and rebinding a sequence is rejected. Session count, sequence ledger, targets, output, statement count, memory and execution time are bounded.
- Interface operations are create, catalog, actions, press, advance, snapshot, markers and dispose. The public managed entry is `Moniqi.JobEngine.EngineSession.Dispatch(string)`; the plugin wrapper is `AnoMech.Control.EmbeddedJobEngine`.

## Scope and next connection

The complete source modules for21 standard jobs are imported; the BLU executable module is excluded. The source is a community7.5 model and its own implementation gaps remain. Imported job/action counts do not certify every retail skill. Standard-job validation uses level90. Costs/potencies/traits must be adapted to the installed CN version, and actor/gauge/status/effect ownership must be transferred coherently before replacing the existing native handlers. The full source engine is currently executable and callable inside the client; it does not yet own all live actors' combat.

`--validate-all-jobs` is a fixed idle Framework-thread command. It creates each imported job, checks its action/resource registrations, executes one actual source attack, advances its event clock and verifies positive emitted damage potency. It does not invoke21 native player jobs or write character/actor state. Additional .NET tests verify resource transitions and duplicate/session isolation. This separation is explicit in the retained evidence.

Licenses are retained and embedded: XIV in the Shell (MIT), seedrandom source notice (MIT), Jint (BSD-2-Clause), Acornima (BSD-3-Clause). The main AnoMech fork retains its own AGPL license. Build-time esbuild's MIT license is in its retained package.
