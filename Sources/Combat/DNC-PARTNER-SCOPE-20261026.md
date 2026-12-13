# Dancer partner identity evidence and integration boundary

Pinned source: `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`.

The source initializes `CLOSED_POSITION` and `DANCE_PARTNER` to1 in `External/xivintheshell/src/Game/Jobs/DNC.ts`. This is a timeline assumption, not an owned party identity. Standard Finish's original `applyStandardFinish` grants separate self/partner resources, and the original Ending callback consumes partner resources. Closed Position and Ending already define their cooldowns, readiness and resource changes. Native integration must retain these callbacks rather than reproduce them.

Native status identity evidence:

| Effect | Own status | Received status | Evidence |
| --- | ---: | ---: | --- |
| Closed Position / Dance Partner |1823|1824|Installed CN rows `cn-job-bridge-data-v4.json`; local source FFLogs fixture combatantinfo source31 has Dance Partner1824 from source36 |
| Standard Finish |1821|2105|BossMod DNC SID explicitly identifies1821 as the self application; pinned source's FFLogs fixture applies2105 from DNC36 to PCT31 |
| Devilment |1825|1825|Installed CN description and original source Buff catalog; actual partner delivery still requires confirmed binding |

The external primary implementation is [BossMod DNC definitions, fixed commit93b96ac6c0f75dfc97ee0148c5c5141c785a3ec9](https://github.com/awgil/ffxiv_bossmod/blob/93b96ac6c0f75dfc97ee0148c5c5141c785a3ec9/BossMod/ActionQueue/Ranged/DNC.cs). Its SID section has a regeneration TODO, so this supports identity matching but is not CN live validation. The local existing native action table also uses self1821: `Native/Runtime/AnoMech/Core/UserActions/JobActions.cs`.

Local raw event fixture: `Sources/Combat/External/xivintheshell/src/__test__/Asset/fflogs_responses/shanzhe_pct_fru_response.json`. The initial combatantinfo identifies target31 with Dance Partner1824 from source36. At timestamp3578895 it records applybuff2105 from source36 to target31 for60000ms. This distinguishes an actual receiving party actor from the Dancer's self effect without relying on equal localized status names.

Single-step and double-step amounts come from `Modifiers.SingleStandardFinish` / `Modifiers.DoubleStandardFinish`, and the chosen tier comes from the source's frozen `STANDARD_BONUS`. The general source Buff catalog assumes a double-step external Standard Finish; native integration must not grant its fixed double-step value when only one step completed. The CN same-name2024/2113 rows describe recast reduction, so name matching alone is insufficient.

`CombatPartnerBinding` is connected to the shared source/native execution chain. Native-owned DNC sessions explicitly clear the source's abstract initial partner; ordinary standalone source sessions preserve their existing defaults. A native-confirmed Closed Position binds an exact world/generation/instance token and projects permanent own1823/recipient1824. Effect inputs capture the binding revision. Ending, partner departure or a later selection invalidate delayed deliveries from the prior binding; replayed old confirmations cannot restore it. A native confirmation failure cannot publish partner identity or party grants. The source callbacks still own resource and cooldown arithmetic.

Standard Finish exports its source-confirmed `STANDARD_BONUS` tier. Both source `ResolveBuff` and cross-model effect windows reuse the existing single/double-step Modifiers, while native projection preserves self1821 versus partner2105. Devilment supplies separate self and exact-partner grants with original source duration. The transport accepts partner effects only while that exact source-owned1823/1824 link remains active; no unrelated party member receives the effect. Secondary partner distance is not inferred from Devilment's self-only Action.Range0 metadata.

The normal NPC support preparer selects an actual owned damage-role party member and prepares the source Closed Position. It waits for ordinary source readiness and native successful release. It does not set the binding or grant a cooldown-free synthetic cast. Ending/reselection fixtures follow the original source cooldown and charge contracts; live CN parity of toggle reactivation remains unverified.

Evidence: `Builds/AllJobsBridge2/results/partner-source-mitigation.trx` (18/18, includes four-tank shared mitigation selection), `partner-mitigation-combined.trx` (53/53), and20 separate source party-effect checks. Tests include failure, source defaults, Ending/switching, departure/entity reuse, exact recipients, native statuses and one/two-step tiers. These are source/fake-native results; live DNC partner projection remains unverified.
