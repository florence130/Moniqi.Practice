# Reviewed Shake It Off shield component

## Selected DSR90 source bridge (2026-11-17, selected regression and native receipts)

The component below remains the narrow historical calculator; it is not the new complete-action contract.
The independently selected `cn-2026.10.06-dsr-war-shake90-v1` bridge is restricted to owned numerical
WAR90 sessions. Its source adapter is `Tools/JobEngineBuild/headless/dsr-war-shake.ts`; pinned upstream
WAR callbacks remain unchanged. The original callback consumes Thrill of Battle, Vengeance and/or
Bloodwhetting and supplies the 30-second shield lifetime. The bridge validates the actual consumed
resource set and derives 15% plus 2% per consumed buff. It delivers the reviewed 300-potency direct
party heal and 100-potency, 15-second HoT through frozen actual recipients and ordinary healing receipts.
The exact shield ledger accepts coexistence with already registered shields only for this explicit
contract and checks the complete existing native/logical/HUD census. HoT ticks cannot regrant shields;
shield and healing are recorded in a single receipt per recipient. Generic/unselected percent barriers
retain their prior requirements. The shield integer floor remains a reference implementation, not a
retail calibration claim. Candidate66 exposed a coexistence defect;67 corrected it. Frozen68 passed361/361 selected tests. Native68-clean and69 each delivered eight actual shields;69 also recorded direct recovery for every recipient. Evidence: Builds/DsrFullDuty20261117/full69/receipt-audit.json. This is selected simulator validation, not a retail-calibration claim.
Native acceptance is open; consult the current handoff rather than treating this design as a passing run.


Primary local CN2026.10.06 source: `cn-player-actions.raw.json`, row7388, typed fields plus full DescriptionMacro. Fresh plain description/status1457 exports are `cn-shake-description.raw.json` / `cn-shake-status.raw.json`.

The original text specifies “目标最大体力15%”, duration30s, and “每解除一个状态，防护罩的效果量上升2%”. It applies to self and nearby party. Typed fields: ClassJob21, category22, IsRoleAction=false, unlock68, Cast100ms0, Recast100ms900, EffectRange30, Range0, CanTargetSelf=true. Self-target flags describe the chosen cast target; they do not contradict the party AoE description.

At WAR90 the consumed named buffs are Thrill of Battle, Vengeance and Bloodwhetting. At92 the Vengeance branch changes to Damnation; at82 Raw Intuition changes to Bloodwhetting. No consumed-buff algorithm is implemented here. Any source status or nonzero consumed-buff count is rejected by the baseline calculator, including unknown statuses; caller must attest complete context. This deliberately narrow component accepts only WAR21 level90 and target maximumHP.

Formula candidate is floor(targetMaxHP*15/100), using widened integer multiplication. Example target84760 gives12714. The client text establishes the fraction, not native integer-boundary calibration. NativeValidated=false.

The level90 action additionally heals300 potency immediately (>=76 branch) and applies a100-potency15-second regen. They are not implemented in this definition. A controlled shield-ledger/HUD fixture may identify itself as the7388 shield component, but cannot claim complete Shake It Off behavior. Existing shields, overwrite/stack priorities, buff consumption, healing/regen and native response timing need separate implementation/evidence. A training incoming-damage test remains synthetic; this source does not establish a DSR boss base.

For the selected level 90 DSR release, an exact Shake It Off and Galvanize pair absorbs damage from Shake It Off first. The original JTYXp1dVZB3xGaKA fight 17 contains 38 individual hits that partially consumed Shake while both balances were positive. Shake was applied last in 34 cases and first in four. At event line 13304 target 20 absorbed 16,545 from Shake with 20,674 available while Galvanize still held 24,537. The original file is `Sources/DSR/FFLogs/JTYXp1dVZB3xGaKA-17/events.jsonl`. Source identity, line references, amounts and both application orders are in `Builds/DpsOptimization20261117/native-tune173/shake-galvanize-reference.json`.
