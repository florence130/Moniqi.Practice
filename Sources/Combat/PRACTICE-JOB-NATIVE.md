# Local practice job override: native scope and restoration

`PracticeJobOverride` is a contained local-player state adapter for WHM24 and SCH28 at effective level90. It does not equip an inventory item, request a server job change, unlock an account quest/job, persist a hotbar, or implement a complete job rotation. The caller supplies a Ready/local/owned-world predicate; native admission additionally requires the Framework thread, active containment, matching local pointer and EntityId, matching PlayerState/Character/gauge job, no cast/queued/ground-targeting input, no positive/nonfinite animation lock and equal used/handled action sequences. Unknown or partially restored ownership blocks further apply.

## Concrete API

**Exit restoration, 2026-12-26 JST.** `UserActions.OnSessionEnd` cancels
pending practice input and gives the active override its pre-entry gauge
snapshot. The packet must match the original job. An in-place restoration
uses the override's original capture. A stay without an active override still
uses `JobGaugeEdit.Restore` for its own entry snapshot. [REMOVED] A second
unverified gauge write after a successful override restoration.

Restoration checks the framework thread, containment, captured player and
native managers before clearing the queued action. It restores class, stats,
vitals and recasts before delivering the original gauge packet. If the
original job is confirmed on the character, UI and gauge manager and the
job's mapped fields still differ, it retries that same packet once.
`[PracticeGauge]` records the expected and observed payloads, field mask,
jobs and pending input before delivery, on a retry and after delivery.
The final readback and containment guard remain mandatory. The live gauge
mirror uses the same mapped fields when the complete payload differs.

- Constructor `PracticeJobOverride(Func<bool> readyContained)`; static `Current` is assigned when a captured operation first owns native restoration.
- `CanApply(uint jobId, int level, out string reason)` and `Apply(uint jobId, int level = 90)`.
- `Restore()` and `RestorationBlockedReason()`; restore requires containment and the captured local player but does not require Ready, a live party or an active scenario.
- `Active`, `SelectedJob`, `EffectiveJob`, `EffectiveLevel`, `OriginalJob`, `OriginalLevel`, `RestorationPending`, `State`, `Reason`, `CaptureSnapshot()`.
- `ConfirmedProfile` is nonnull only for an active reviewed benchmark with the same owner, native PlayerState/Character/gauge90, mapped benchmark attributes and HP/MP maxima read back. Active with a null profile must not fall back to the captured original job profile.
- `CanUse(uint actionId, ulong targetId = 0xE0000000)` only reads the existing typed GetActionStatus entry and returns its raw code. It does not request an action or force acceptance. Native status0 is reported separately from the override's limited coverage.

Apply captures the original Ready state once, before any write. Re-selecting while still active retains that same original snapshot; a later new session captures a fresh baseline. The snapshot contains all35 class levels and35 experience entries, current class-row pointer, current/class/effective levels, rested experience, all mapped PlayerStats packet fields and six base attributes, HP/MP/maxima, original gauge packet and80 recast groups. ClassJob.ExpArrayIndex comes from the installed CN ClassJob row rather than treating JobId as an array index. This also preserves shared base-class/job level entries. The EXP packet field is uint32; the signed source array entry is checked before conversion.

Apply invokes only already-bound local delivery entries: UpdateClassInfo, preserved-status Character job/level, the ActorGauge cross-job branch, mapped PlayerStats, preserved-status HP/MP, and the existing recast clear. The explicit practice benchmark changes MND/VIT/DET/TEN/SPS/SKS/PIE and AttackMagicPotency/HealingMagicPotency. HP/maxHP and MP/maxMP use the reviewed PracticeJobProfile. Crit/DH, armor, weapon damage/delay, equipment identity and all other unmodelled attributes remain original; that retained mixture is not presented as a full synchronized equipment profile. The numerical resolver uses the separately labelled benchmark profile, not the original SCH weapon as a WHM equipment claim.

If any application or readback fails after native mutation begins, `Apply` immediately attempts `Restore` and still reports the rejection. A successful rollback retains the last rejection for observation. A failed rollback retains the original snapshot and blocks release. Cooldowns advance by elapsed wall time. Restoration checks mapped attributes, base attributes, identity, class row, level and experience arrays, mapped gauge fields and vitals. Each written recast is checked immediately. Only after that may `LevelSync` restore the original inn state. The containment guard checks `RestorationBlockedReason`.

## Fixed CN evidence

The disk-only inspection uses the already pinned CN2026.10.06 executable SHA256958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9 and FFCS SHA256546145FF698794283464A407096B695920D02334A29DFFA17C5CEF9786C0BCD7. No process was opened or native function invoked. `Builds/PracticeJobOverrideAudit/metadata.json` records actual installed typed members; `handlers.json` records exact existing signature matches and bounded disassembly.

- UpdateClassInfo matches once atRVA0xB37340. It calls the current-job setter0xBE09F0, current-level setter0xBE6410, class-level setter0xBE6430 and sync setter0xBE12C0. The EXP load at0xB373EE is `mov r8d,[rbx+8]`; rested EXP is a dword at+0xC. The class setter writes CurrentClassJobId and the resolved row pointer, so directly changing Character.ClassJob alone would be insufficient.
- ActorGauge matches once at0x8FD580. Same-job packets dispatch the current gauge's packet consumer. A missing/different gauge branches to0x8FD7B0, which destroys the previous gauge, clears its pointer, writes the new ClassJobId and selects a new job-specific gauge implementation. The implementation calls this existing handler rather than copying a SCH object/vtable into a WHM gauge. The original JobGaugeEdit.Restore alone would skip mismatched jobs and is therefore not the cross-job restore primitive.
- StatusDouble matches once at0xB372B0 and forwards its vitals block to0xB36820. That consumer resolves the actor, calls the character class setter0x89E7B0, then writes level, HP/MP/maxima and the shield byte. Preserved status slots accompany these writes; no empty-status wipe is introduced.
- Installed typed metadata includes PlayerState.CurrentClassJobId/CurrentClassJobRow/CurrentLevel/SyncedLevel/IsLevelSynced, class arrays, JobGaugeManager.CurrentGauge/ClassJobId, ActionManager.GetActionStatus and UIState.IsUnlockLinkUnlocked/IsUnlockLinkUnlockedOrQuestCompleted. No offset/signature was invented or added to production.

Primary type declarations also exist in fixed [FFCS JobGaugeManager](https://github.com/aers/FFXIVClientStructs/blob/b72bc1f73e5f2b09ba460a9238fbf3b9a5bbeb3c/FFXIVClientStructs/FFXIV/Client/Game/JobGaugeManager.cs), [PlayerState](https://github.com/aers/FFXIVClientStructs/blob/b72bc1f73e5f2b09ba460a9238fbf3b9a5bbeb3c/FFXIVClientStructs/FFXIV/Client/Game/UI/PlayerState.cs) and [CharacterData](https://github.com/aers/FFXIVClientStructs/blob/b72bc1f73e5f2b09ba460a9238fbf3b9a5bbeb3c/FFXIVClientStructs/FFXIV/Client/Game/Character/CharacterData.cs). Modern source is supporting API documentation, not a replacement for the installed CN layout.

## Deliberate remaining boundaries

The retained runtime contains no QuestUnlockHooks or GetActionStatus bypass. LocalPlayerInputHooks forwards Original and only emits ActionExecuted after the native call succeeds. UnlockLink/quest checks, tracked unlock caches, equipped-weapon restrictions and adjusted-action rules may therefore reject a low-level/unlocked-account mismatch. A confirmed local job/profile does not establish that every action can be pressed. This implementation neither forces GetActionStatus to0 nor changes quest/unlock bitsets or tracked maps. Read and retain actual rejection codes before selecting a reversible, narrowly scoped unlock adaptation.

Weapon draw-model replacement is a separate operation from PlayerState/Character/gauge changes. Typed DrawDataContainer.LoadWeapon exists, but this candidate neither calls it nor changes inventory appearance. No claim is made about a staff animation rendered with the original SCH book. The installed hotbar module has separate active and saved hotbars, ActiveHotbarClassJobId, LoadSavedHotbar and nonpersistent HotbarSlot.Set, alongside clearly persistent SetAndSave/WriteSaved/SaveFile functions. None is called here. Native UI notifications caused by a job update and any automatic bar refresh still require direct readback; the candidate does not claim completed hotbar/appearance switching or verified file-persistence behavior.

The initial disk-only audit and17 offline checks in `Builds/ShieldReadbackValidation/results/practice-job-override.trx` did not operate a game process or deploy artifacts. Subsequent integration evidence follows separately.

## Actual client integration, 2026-10-25

The final managed candidate was deployed at idle in the same process without relog: DLL SHA256 `4B09B3071BC81AC831CB1A96BB204AAAB214E0F7BFBFB90D57CEADD2686DB908`, runtime `72c0351c-5cee-4580-b826-1e4ac24d964a`. Source admission remains WHM/SCH effective90; target selection is WHM90/SCH90. Unity exposes the original/WHM/SCH choices through capability-gated Ready commands. Manual restore also rejects pending native input; session recovery uses its separate restoration path.

Live source SCH90 had recorded WHM82/EXP3676427. The native switch confirmed WHM90 in Character/PlayerState/gauge and benchmark vitals. Original GetActionStatus returned0 for135/137/25861/25862. Only CureII135 was actually requested: a real native sequence/cast completed and one shared response applied, nominal17074, actual delta0 because self was fullHP53183. Read-only gates for86/90 actions do not establish their execution or effects, and no wholly quest-locked job was tested.

Exit independently confirmed original SCH90, WHM82/EXP, all level/experience slots, gauge, stats and vitals restored; original recasts were checked before ordinary LevelSync recovery. Final independent reads confirmed inn990, containmentfalse, no owned actors, and exact current-entry pose/HP57168/settings restoration. Focused native55/55, bridge38/38, Unity client39, driver mocks6/6, loader14 and nine deployment hashes pass. See `Evidence/native-online/practice-job-followup-20261025.json` and `Evidence/control-v2/native-full-flow-20261025T1206487613871Z/summary.json`.

The retained first Cure120 attempt exposed an unsupported catalog component, not native job-switch failure. Freecure trailing text causes BuildCatalog to discard the direct heal. Existing status155 logic still needs explicit job/level admission, modifier classification and native MP-consumption ordering. Complete jobs, positive injured-player healing, weapon appearance and hotbar usability remain separate work.
