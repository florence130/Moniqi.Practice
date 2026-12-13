# Native practice weapon context

## Verified cause

The practice override changed job, level, attributes and gauge while retaining the real Scholar weapon. The BRD read-only capture `Evidence/native-online/player-job-inputs-20261026T0321399869764Z/job-23-pre-input-0.json` records actual equipped Item 37867 and `NativeActionRange=3` for weapon-range actions. Their distance rejection is 566. This is independent of NIN 573, whose installed CN LogMessage is “该技能还没有学会。”; for example, Throwing Dagger 2247 has explicit range 20 and UnlockLink 65680. Unlock/account data is not changed by this adapter.

BossMod's author describes the `Action.Range == -1` weapon dependency in [ActionDefinition.cs, pinned commit](https://github.com/awgil/ffxiv_bossmod/blob/11867936fd87cfe38728deeb4f987a3a249584c4/BossMod/ActionQueue/ActionDefinition.cs#L322). This adapter does not use BossMod's offline 3/25 fallback. It uses the installed client's complete Item data through the typed FFCS accessor.

## Disk-only native trace

Executable: `D:/WeGameApps/rail_apps/ffxiv(2000340)/game/ffxiv_dx11.exe`, build `2026.10.06.0000.0000`, SHA256 `958B78E278AD896493C484EB313FF605AB41EDEFEF74F92B0EE078E69B281BF9`.

Installed FFCS SHA256: `546145FF698794283464A407096B695920D02334A29DFFA17C5CEF9786C0BCD7`.

The installed FFCS GetActionRange pattern has one executable match at RVA `008EFF06`, resolving to `008DC100`. The negative-one branch reads the real equipped slot's Item ID, then obtains the native Item cache at `InventoryManager+2490h+slot*A0h`, guarded by valid bit `slot` at `+2D50h`. At `008DC177`, the native range is read from cache byte `+57h`. Subsequent status adjustments remain original client behavior.

The helper called at `008DC15B` only reads InventoryItem.GetItemId; it does not overwrite the valid cache. The inventory updater at `0086A1D0` checks real slot occupancy and its valid bit. For a nonempty invalid slot, `0086A3DE` calls Item lookup `00835910`, copies ten 16-byte chunks through `0086A453`, and sets that slot's valid bit. Installed FFCS `ExdModule.GetItemRowById` resolves to this same lookup (`00D3255D -> 00835910`).

The installed Lumina `Item.Unknown3` getter reads byte offset `57h`, matching the native range read. The unmodified Item rows and getter IL are retained in `cn-practice-weapons-20261026.json`. All 21 existing preset weapon IDs were checked for actual job category, equipped slot and level compatibility. No range number is assigned by job or skill.

## Context and restoration

`PracticeWeaponContext.cs` defines an explicit `A0h` native Item structure. The native provider verifies the exact executable, FFCS, version and reviewed offsets before touching its cache. Complete rows come from `ExdModule.GetItemRowById`; the provider checks their range field against the installed sheet, then copies the complete structure.

`PracticeJobOverride.Apply`, `Restore` and `VerifyRestore` own its lifecycle. The first snapshot remains the original across repeated practice job selections. Every native write checks the captured player, entity, manager, inventories pointer, inventory type, slot addresses and complete actual InventoryItem bytes. No InventoryItem is changed and no inventory operation or outbound equip request is sent.

Owned cache slots and valid bits are dynamic. The primary weapon must have a real nonempty equipped slot. Offhand projection is supported only when both the real inventory and target profile have an occupied offhand. A mismatch leaves the real offhand cache and bit untouched, and reports an explicit unsupported shield-context contract. If a previously projected offhand becomes incompatible, its original block/bit are restored before ownership is released. Later legitimate native offhand refresh is neither rejected nor overwritten at leave.

This limitation follows the actual updater: a real empty offhand unconditionally clears its valid bit, while a real occupied invalid offhand refills from the real inventory. Fabricating an empty valid row or continually rewriting those bits would misrepresent that behavior.

`ValidateActiveWeaponContext()` returns a failure without repairing drift or replaying writes. The Framework session guard consumes that failure and keeps the session contained. Unknown replacement cache data is not blindly overwritten. Known partial local writes retain the original snapshot for restoration; manager or actual inventory identity changes block further writes. Restoration restores only currently owned blocks/bits and verifies the entire copied data, including originally invalid cache bytes.

## Scope and checks

The adapter fixes the native weapon-data context. It does not override native range/LoS/facing/learned-skill checks, change account equipment, claim unlocked NIN skills, or change source cooldown/resource formulas. Weapon appearance remains an independent unimplemented layer; existing `DrawData.LoadWeapon`/preset ModelMain/ModelSub code is insufficient evidence that range changed.

Typed-memory tests cover all 21 profile selections, full-byte preservation, original valid and invalid masks, offhand ownership release, asynchronous native refresh, changed real inventory/manager/owner, preflight drift, readback mismatch, partial writes, repeated restore and identity changes between writes. Results: `Builds/AllJobsPercentSource20261026/results/weapon-context.trx`.

## Package 13 client evidence

`Evidence/native-online/player-job-inputs-20261026T0410186040420Z` records BRD with preset Item 35249, native main range 25, owned mask 1 and no offhand projection. Actions 7406/7407/3560/3558/110 read range 25. Action 7406 was accepted with native sequence 0 to 1 and confirmed source delivery (GlobalSequence 31, SourceSequence 1): target HP changed from 3238908 to 3234706. The driver restored the original context and left offline with no errors. Numerical calibration remains `source-normalized-reference-unvalidated`; this verifies one actual input and its weapon context, not every BRD skill. Some candidates retain the native 573 learned-skill rejection.

The next DNC attempt, `Evidence/native-online/player-job-inputs-20261026T0410507119185Z`, failed before writes because `ExdModule.GetItemRowById(35261)` returned null. Its diagnostic identifies ExdRow, job 38, slot 0, lookup address `0x7FF601C15910`, address zero and query size zero. VirtualQuery was deliberately not called on a null row. This does not establish that earlier failures were caused by VirtualQuery layout, or that the row lookup is necessarily asynchronous. Static lookup branches can return null for an unavailable sheet or row wrapper. Original context restoration succeeded.

## Bounded row preparation

`BeginWeaponPreparation` and `PollWeaponPreparation` prepare all required full Item rows on Framework ticks before changing job, gauge, attributes, recasts or weapon cache. Only an actual null Item lookup is pending; invalid nonnull memory, identity changes and guard failures terminate preparation. The native deadline is five seconds. Successful rows are frozen and are not looked up again while waiting for another required row.

`CommitWeaponPreparation` consumes the ready token once, rechecks the original player/inventory identity immediately before the first mutation and supplies the frozen rows to the existing cache transaction. Cancellation, timeout and repeated commit cannot apply a partial preparation. Full inventory identity arrays are copied when captured. `CaptureSnapshot().WeaponPreparation` reports state, reason, job and ready/required row counts without writing native state. The synchronous compatibility entry point also refuses unavailable rows before mutation.

`Builds/AllJobsPercentSource20261026/results/weapon-preparation.trx` records 95 passing preparation, memory-region, cache-context and override tests. These include pending-to-ready, independently available offhand rows, timeout, cancellation, changed ownership, ready expiration, invalid nonnull rows, immutable prepared data and duplicate-token rejection. Existing offhand compatibility, learned-skill and appearance limitations remain.

## Package 14 DNC acceptance

`Evidence/native-online/player-job-inputs-20261026T0421205970503Z` records the bounded-preparation package on runtime `11620143-e3d4-45da-9dc1-f8f840de78ab`. The selection receipt `c6e5bcaf-f7c0-4329-81a1-c8cc17ed9515` completed with `WeaponPreparation.State=committed`, ready rows 1 of 1. Pre-input and post-input captures show preset cache Item 35261, native main range 25 and owned mask 1. Independent equipment observations still read actual Item 37867 and an empty real offhand in all three captures. Appearance and real inventory write flags remain false.

Cascade 15989 was accepted at native sequence 1, with source confirmation GlobalSequence 24 / SourceSequence 1 and target HP 3252740 to 3247134 (5606). The original native facing check changed 565 to 0 through the option-respecting native auto-face request. The driver reports restored, offline and no errors. This is one confirmed source/native input; numerical calibration and full-kit acceptance remain separate.

The saved selection response contains hello, queued and completed receipt records, not intermediate preparation snapshots. It therefore proves successful preparation and commit in this run, but does not prove that this run observed null-to-pending-to-ready. The previous null failure and subsequent success must not be presented as direct evidence of asynchronous row loading or as proof that waiting caused the row to become available.
