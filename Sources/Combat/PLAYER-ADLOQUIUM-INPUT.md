# Normal player Adloquium input, 2026-10-26 (Asia/Tokyo)

This follow-up connects native player action185 to paired healing and barrier settlement. Scope is an owned local SCH90 player targeting an owned party NPC, with the existing reviewed ordinary noncritical numeric context. This is one normal skill path, not complete Scholar or all eight barrier skills.

## Implementation

`ClientCombatRuntime` routes resolved Adloquium input into `CombatAdloquiumService`. The actual native action manager handles admission, range/target checks, casting, recast and source sequence. Existing cast interruption drops the accepted MP quote. No healing or barrier plan is made at cast start; the adapter runs when the existing native cast-completion path resolves the action. Live cancellation is not part of this batch's evidence.

The input profile is `cn-2026.10.06-sch-adlo-input-v1`, separate from barrier profile `cn-2026.10.06-healer-barriers-v1`. The composite verifies the installed CN action metadata, primary description and complete additional description using exact SHA256 values. Only its private primary resolver omits the additional description, after both healing and barrier plans are prepared. The ordinary public catalog/resolver continues to reject primary-only Adloquium. Mutation of the caller's catalog after admission cannot change the private resolver's retained effects.

Preparation freezes the source sequence, source/target identities, numeric inputs and shield census. Healing HP, native shield statuses and the ledger must still be current immediately before MP spending. The existing player-MP ledger freezes the accepted native cost and rechecks the cost at resolution, before status handlers. Its existing exactly-once debit is reused. One emitted healing result is confirmed before native barrier delivery. A partial or uncertain response cannot replay healing or register a guessed shield.

The installed CN Action185 has primary cost type3/value9, cast20/recast25 tenths, level30 and range30. The pinned Shell source uses `ADLO_MP_COST=900` at `src/Game/Jobs/SCH.ts:637` and the conditional cost expression at line644. `shell-healer-mana.json` adds the supported900-MP baseline. Recitation's zero-cost/critical context is **not** admitted by this normal input profile; no new random critical or ET handling was added here. The source's broader conditional behavior remains retained in the original model.

No existing barrier is overwritten by this profile. If the target already has a barrier, the component refuses before any new heal, MP debit or barrier refresh. The existing input handler still completes its normal processing; this is a bounded unsupported case, not retail reapplication behavior. Normal reapplication, stronger/weaker shield comparison and cross-caster/cross-job rules still need implementation and verification.

The new healer shield statuses297/1918/2607/2608/2609 are recognized as neutral for existing outgoing attacks and friendly healing. They do not authorize an unknown incoming damage context. This prevents adding a shield from suspending the recipient NPC's existing attack loop or rejecting later ordinary friendly healing. No encounter or NPC selection policy was changed.

## Verification

The controlled input command permits at most two fixed native Adloquium requests per run on the owned WAR. It accepts no editable action, target, damage or HP parameter. The first request must yield one paired heal/barrier and an exact900-MP handler delta; the second observes existing-shield refusal with no new debit, heal, shield amount change or expiry refresh. The selected local SCH benchmark, original job/state arrays and controls are restored on leave.

Live readback confirms a1.918-second native cast, MP10000→9100, nominal healing6401 with0 effective recovery on the full-health target, and11521 barrier HP with sourced native status297 and13% HUD. The final run also requires a fresh ordinary attack by the shielded WAR before the second input. Numeric values come from the explicit local reference benchmark; they do not establish retail formula/rounding calibration.

The current deployment, tests, live-run paths and restoration comparison are indexed in `Evidence/native-online/player-adloquium-followup-20261026.json`. The previous component-only evidence remains in `healer-barrier-native-followup-20261026.json`.

Remaining: self/other friendly targets, reapplication and overwrite rules, Recitation/critical/ET variants, the other seven spells and group targeting, live broken-shield/Bell job reactions, fairy targeting/range, HP-threshold healing and full ordinary DSR numeric acceptance. Exactly21 standard jobs remain in scope; BLU remains excluded.
