# Room combat ownership

2026-12-19 JST · Working tree. The current release scope is described below. Earlier slices record historical behavior and their original checks.

## Current ownership

**Host AI settings, 2026-12-23 JST.** Room creation copies the host's saved damage and healing percentages. A host edit publishes a full `LobbyStateMessage`, including during play. Late joins, retries and reconnects use the same snapshot. Explicit zeroes survive serialization. A missing, incomplete or invalid pair clears the session override and disables the adjustment for that guest. A guest never writes the pair to personal configuration. Leaving discards the session. The host settles unclaimed AI teammates and any seats it actually drives. A guest who owns a delegated model scales the original action locally. The host credits the resulting delta without scaling the replay. [RoomAiBonusTests](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/RoomAiBonusTests.cs) exercises the host and guest consoles, transport, reconnection and a delegated Lv.100 combat seat.

| Seat | Job state and decisions | Shared effects |
| --- | --- | --- |
| Dragonsong guest, manual or automatic | One local Lv.90 i605 `ClientCombatRuntime` player model, including the shared player AI, preparation, healing and planned support | Host publishes `DragonsongRoomPlan` and applies each accepted result once |
| Eden guest, manual or automatic | One local Lv.100 i735 `FruPartyCombat` player model with the same `IFruCombatTimeline` as local practice | Host publishes `FruRoomPlan` and owns enemy registration, HP, aggro and phase changes |
| Host player and unclaimed NPCs | Host runs its own player and fills unclaimed seats | Each guest remaps actors and presents the ordered stream |

**2026-12-19 JST.** A verified `HelloMessage.LocalCombat` reserves the claimed role before
the host constructs the party. `RemoteCombatSeat` excludes it from host job creation,
auto attacks, AI presses and the legacy `SeatRotation` stream. A missing or paused model
cannot start a second rotation. `SeatRevision` acknowledges the player's choice of input.
Changing it preserves the job clock, charges, gauges, medicine, accepted casts, queued
presses and delayed applications. Manual input takes priority. An interruption, death,
replacement, stale target or new damage window still invalidates the corresponding work.
The host deduplicates HP results by pull, owner, execution and target.

The host sends shared positions, deadlines and encounter assignments. The owner steers its
player, yields to manual movement, checks Sprint against its own job model and reports
poses by pull, revision, life and frame. Forced movement remains an encounter event. The
Dragonsong view includes the Thordan reset, cease-fire, eye permissions, meteor lanes,
healing paths and final burst windows. Eden uses the opening actor, generation, actual
target list, HP floors and intermission times. Music and lobby labels do not set job time.

`PeerStatusResultMessage` carries the owner's ordinary status changes and exact barrier
grants or withdrawals. Only the host consumes shared barrier HP. `RoomShieldStateMessage`
returns balances, retirements and confirmed breaks for the original source, target, lives
and barrier execution. Only that source may react to a break. A HUD percentage cannot supply
an amount. `RoomCombatFeedbackMessage` returns confirmed hits and actions to the receiving
jobs' existing reaction and party-resource code. These receipts do not apply HP again.

**Shared recovery and protection, 2026-12-19 JST.** The host identifies the original
recipient and life before applying an owner's release. Healing modifiers retain the
provider's job, life, stacks and remaining time. In Dragonsong's rescue, the guest binds
the actual ally and spear penalty to the current encounter window. Changing that window
invalidates an older heal. The player who casts a raise spends the resource locally.
The host validates the offer against the same death and preserves the recipient's choice.
Acceptance projects the shared raise, penalty and remaining immunity on that life.

An owner keeps its tank protection timer and job transitions. The host applies the
confirmed protection to shared hits, including the cost of Superbolide and a lethal hit
at 1 HP. It sends the ordered damage and healing receipts back to the Dark Knight.
Only the original lease can signal failed recovery. A change in maximum HP uses the
existing shared vital planner and a separate native lease on each recipient. Each
client checks the change against its own baseline. Death, removal, reset and zone exit
retire the corresponding effects before a replacement can take ownership.

**Host input and playback, 2026-12-19 JST.** For seats using host fallback, `PeerCombatInput`
applies the shared manual targeting and admission rules. `PeerCast` matches the sender, pull,
sequence, action, target and original ground point before a completion can consume a cast.
Only a validated queued placement can keep its point when the caster moves. Use matching
client builds for the new room messages. For a slow model, `PacketReplay` holds presentation separately from settlement.
An outstanding summon waits for its original owner and life and is discarded on replacement.

**Guest fields and summons, 2026-12-19 JST.** `CombatRoomPresentation` reads started
placements and confirmed native summons from the owner's existing model. A change
publishes `RoomSeatViews` on the ordered status stream. Each update carries the
owner's life, an increasing revision, the active placement identities and the current
summon. Pet movement alone is limited to ten updates per simulation second. A helper
release carries its reviewed action and target immediately. `MultiplayerManager.SeatPresentation`
resolves the job's local asset definitions, mirrors the view and feeds the existing host
recorder with `ShownBy` set to the owner. A helper has no damage entry, job input or
resource write on the host. The original player does not replay their own summon.
On teardown the retiring model can withdraw its field effects on party members after
input has closed. Their final HP, MP and shield display remain intact.

[REMOVED] Handing a declared guest's job to the host on delegation, the partial Dragonsong
guest rotation and the second Eden guest party. [DEPRECATED] Using `SeatRotation` to write
a locally owned gauge or recast. Compatibility handling remains for sessions without a
declared local combat runtime and for mechanics-only practice. Live input, presentation,
latency and sustained eight-client performance still need field evidence.

## [DEPRECATED] Evidence before the ownership changes

- `MultiplayerManager.OnActed` sends peer `ActionType.Action` presses to the host.
  `OnPeerActed` resolves them on the host with `RoomPlayerCombat.Act` (Dragonsong room) or
  `CombatParty100.ActPeer` (Eden).
- `Protocol.cs` has peer-reported mitigation/Sprint statuses
  (`PeerAppliedEnemyStatusMessage`, `PeerAppliedRoleStatusMessage`) but no peer-reported
  damage, healing or HP-result message.
- `SeatRotation.localRotation` is a guest-side `EmbeddedJobEngine` driven by
  `SeatInputsMessage`. It supplies a job snapshot and recast buttons; it is not a settlement
  owner and receives no local `ActionType.Item` input.
- `ClientCombatRuntime.OnRunStarted` returns for peer rooms (`!local && !RoomCombatHost`).
  Peer rooms also do not create `game.PartyCombat`, so the local item/medicine entry added
  for host/local players does not run on a guest.
- `ActionEffect` on a guest locally applies some statuses and reports only mitigation and
  Sprint through `HostReport`. Its damage/heal paths remain host-side.

## [DEPRECATED] Slice 1: Dragonsong peer local seat and manual medicine (2026-12-17 JST)

- `ClientCombatRuntime` now recognizes a Dragonsong room peer (`SessionMode.Peer` with
  `RoomDragonsongCombatRun`) as a local seat owner. `OnRunStarted`, the transport lifetime, the
  Lv.90 i605 job sync, the per-hit/medicine settlement contract and player-model initialization
  cover that peer seat. Host-owned party AI, `PublishDragonsongOwnership`, NPC models and
  `DragonsongPartyCombat` stay host-only.
- The peer's local `SimPlayer` gets its own `CombatJobModelBridge` through
  `CombatSyncedJob.Preset90` and `CombatMedicineProfile`, including when the live practice
  override is not present in a headless harness. `ObserveAccepted` routes a manual
  `ActionType.Item` press into that model's shared `TINCTURE` source input. The owner settles the
  Tincture status, `TINCTURE` resource and `cd_TINCTURE` locally; no `ActedMessage` is sent.
- The peer tick advances only its local player model. Auto attacks are temporarily disabled in the
  local model because the host still settles them. Peer-only native gauge/recast presentation
  failures are caught so a missing client hook does not abort the simulation.
- `PeerSeatMedicineTests.DragonsongPeerOwnsLocalSeatModelAndConsumesOneManualTincture` runs a host
  and a manual peer through a Dragonsong room, injects one manual item press on the peer, and
  asserts one local Tincture status/resource, a running `cd_TINCTURE`, a rejected repeated press,
  no item `ActedMessage`, and no host boss HP change.

Still not migrated in this slice:

- Manual and AI job actions (`ActionType.Action`) still take `ActedMessage` to the host, where
  `RoomPlayerCombat.Act` / `CombatParty100.ActPeer` settle them. There is no peer-settled
  damage/heal/HP result message in `Protocol.cs`, and the host still recalculates those actions.
- Delegated peer AI, including AI medicines, still runs on the host. `SeatRotation` remains a
  mirror. Peer Tincture is local to the owner and is not written to host or party state.
- Eden peer rooms are unchanged; this slice's peer local ownership is Dragonsong-only.

## [DEPRECATED] Slice 2: Dragonsong peer local actions, auto attacks and AI (2026-12-17 JST)

- `Protocol.cs` now has `PeerCombatResultMessage` (pull, peer, native input, resolved action,
  per-execution entries with host actor target, amount/applied delta, HP/shield before/after,
  keeping critical/direct/automatic presentation flags). The host deduplicates by pull +
  `ExecutionId` and applies one `ApplyDamage`/`ApplyHealing` to the shared actor; it never calls
  `RoomPlayerCombat.Act`, `CombatParty100.ActPeer`, `CombatJobModelBridge.Press` or a second
  numeric settlement for an owner-settled action.
- `ActedMessage.OwnerSettled` is presentation/coordination only for locally settled manual and AI
  inputs; the host shows the animation and skips the host job model. Manual peer job inputs and
  accepted peer AI actions enter the local `ClientCombatRuntime` owner model; owner receipts go
  through `MultiplayerManager.ReportPeerLocalCombatResult`.
- Auto attacks now run in the peer's local model (`AdvancePlayerTime` uses the native auto target
  for a manual seat and the shared party target for local AI). Their receipts use the same result
  message with `Input=0` and `Automatic=true`; the host stops setting a host-side auto target for
  an owner-combat seat. Host `RoomPlayerCombat` is not created for that auto stream.
- `PeerCombatOwnershipMessage` and the peer `LocalOwnsCombat` flag announce a healthy local seat
  model. The host treats an owner-combat delegated seat as a host-manual room role, retires the
  host bot AI/auto path for it, and keeps delegated seats that do not announce ownership on the
  previous host path. Peer `PeerProxy` forwards local-player action effects/damage text and target
  status/result writes to `inner` only while `LocalOwnsCombat`; all other peer writes remain
  host-owned.
- `TickPlayerAi` has an explicit `RoomCombatPeer` branch (`TickPeerPlayerAi`). It uses the shared
  `DragonsongPartyCombat.Target` and `CombatDragonsong90ActionPolicy.Select` policy and the
  local model's `TINCTURE` medicine entry; the host/local native `ActionManager` gate is unchanged.
  The peer branch currently accepts instant targeted/self actions; cast-time, ground-targeted,
  party-targeted and encounter-specific opening/support/mechanic actions are not yet selected
  there. AI medicine uses the local owner entry at the first valid opportunity rather than the
  host DSR phase/burst schedule.
- `PeerStatusResultMessage` transports owner-applied status add/reapply/remove results (with
  stacks, remaining time, hidden flag and owner/host actor identities) for party members and
  enemies. The host applies them with `SimCharacter.AddStatus(overrideStacks: true)` or
  `RemoveStatus` once to the mapped shared actor; it does not run a job model or validate the
  owner's numbers. This covers Tincture, shield/buff statuses and enemy debuffs on the shared
  actors; exact numeric shield absorption (`ShieldRemaining`) is still only carried in the HP
  result entry and is not applied as a host shield ledger.
- `PeerSettledActionTests` and `PeerLocalAiTests` cover manual action settlement, manual local
  auto attacks with no host `RoomPlayerCombat`, and delegated peer local AI plus local AI Tincture
  with the host bot stopped. `PeerSeatMedicineTests` remains the local manual item check.

Still not migrated / known limits after slice 2:

- The peer-local AI is the shared instant-action policy, not the host encounter controller:
  DSR phase/burst planning, P1/P6 support, encounter-specific movement/positioning, limit breaks
  and cast-time/ground/party actions still need owner-side equivalents. A delegated peer that
  announces ownership no longer receives host AI, so those gaps are real risks until matched.
- The result message carries HP deltas (and shield fields for future use). Status add/remove is
  now transported separately through `PeerStatusResultMessage`; exact numeric shield absorption
  and periodic reapplication timing still need transport beyond the status list.
- Auto attacks are sent as `Input=0` automatic results. The host applies their HP but the owner
  presentation is authoritative; existing `SeatRotation` remains a mirror for non-migrated data.
- Eden peer rooms and delegated seats that do not publish local ownership keep their old host
  paths. No live-client validation has been done for the new effect/status forwarding.

## [DEPRECATED] Slice 3: Eden peer self-controlled local seat (2026-12-18 JST)

- `PeerEdenParty100` derives from the existing `CombatParty100`; `PeerEdenEncounter` maps the
  owner's local mirrored enemies into the existing `ICombatEncounter100` admission. The local
  level-100 job model uses the unchanged `CombatSyncedJob.Preset100` gear/medicine contract and
  the shared `CombatParty100.AcceptPlayer` / `AcceptMedicineItem` / `AdvanceModel` paths. Host
  encounter NPC AI and scholar-fairy scheduling stay off on this peer party owner.
- `ClientCombatRuntime` creates and attaches that party for an Eden peer only when the claimed
  seat is self-controlled (not `DelegatedSeat`); local manual `ActionType.Action` (including
  cast start/resolve) is routed into the party model and local `ActionType.Item` goes through
  `ObserveAccepted`. Local auto attacks run through the same `CombatParty100` player model and
  `PeerEdenEncounter` targets. Owner results and statuses use the existing
  `PeerCombatOwnershipMessage` / `PeerCombatResultMessage` / `PeerStatusResultMessage` paths; the
  host applies them to the shared actor and skips its host `PartyCombat.ActPeer`/auto path.
- `PeerEdenOwnershipTests` cover a cast-time manual Eden action (PCT 34650) and local manual
  item + auto attack. They assert the peer owns `PeerEdenParty100`, sends owner results, the
  host's CasterDps meter equals the owner result delta, the host receives the Tincture status,
  and no host `RoomPlayerCombat` is created.

Still not migrated in slice 3:

- [SUPERSEDED by slice 4] Eden AI delegation (host Bot seat/AI medicine/recorded phase and burst schedule) is left on
  the existing host path: `DelegatedSeat` peers do not attach `PeerEdenParty100`, so host
  `FruPartyCombat` AI and `ActPeer` behavior remain unchanged. `FruEncounterScenario` phase and
  `FruPartyProfile` scheduling are not run on the peer, so local Eden AI is not claimed.
- Ground-targeted and party-targeted manual actions are intended to reuse the shared
  `CombatParty100` routing but are not separately covered by this slice's tests. Limit Break
  remains on the legacy host path (`OwnsPlayerAction` excludes it). Exact numeric shield
  absorption (`ShieldRemaining`) is still not applied as a host ledger.
- Eden peer natural-recovery/other `CombatParty100.Tick` side effects were not validated on a
  live client; peer mirror max-health scaling and presentation remain unverified.

## [DEPRECATED] Slice 4: Eden delegated local AI (2026-12-18 JST)

- A `DelegatedSeat` Eden peer now attaches the existing `FruPartyCombat` through
  `PeerFruPartyEncounter` (instead of `PeerEdenParty100`). That adapter supplies only already
  received room state: `CombatPhase` from `Session.RoomPhase`, `PartyPreparation` from the peer
  opening countdown, and local mirrored available enemies as `DamageTargets` /
  `CanApplyPartyDamage`. No new job rules or AI priorities are introduced.
- `FruPartyCombat` runs its existing recorded/alternate Fru policy and selects actions for the
  local player; `ClientCombatRuntime.SubmitPeerEdenAiAction` / `SubmitPeerEdenAiField` feed
  those choices into the local `CombatParty100` model through the same `ObserveAccepted` /
  `Prepare` / `Commit` path, scheduling cast resolution on the shared event clock. Results and
  statuses go through the existing owner result/status messages. `DebugBotControl.Enabled` is
  set for this owner-AI seat. The host stops its SimPartyNpc AI/auto for the seat and keeps
  applying only owner-settled results; switching between manual ownership and AI ownership
  detaches the old party and creates the matching local party.
- `CombatParty100.TickScholarFairy` is disabled on peer clients so the host remains the only
  scheduler for a remote scholar's fairy.
- `PeerEdenOwnershipTests.EdenDelegatedPeerRunsExistingFruAiLocallyAndHostStopsBot` covers a
  delegated MCH (job 31, alternate Fru rotation) peer: local FruPartyCombat, owner AI/auto
  results and host meter delta after ownership. The combined multiplayer filter passed
  35 total / 31 passed / 4 skipped / 0 failed.

Known limits of slice 4:

- Headless peer tests use MCH 31 because PCT 42, BLM 25 and MNK 20 hit native-readback guards in
  the fake peer (`Received-healing context...`, `Brotherhood capacity...`). The live client
  native readback path for those recorded/alternate policies is untested.
- `PeerFruPartyEncounter` does not implement the `FruEncounterScenario`-only extras
  (`CountdownTarget`, `TargetableFor`, `PreparingEntry`, phase/burst hints); `FruPartyCombat`
  therefore uses only RoomPhase, countdown preparation and local mirrored enemy availability.
  Late-phase recorded rotations, phase-specific support/precast and burst hints remain
  unverified in local Eden AI.
- Ground/party-targeted AI requests are routed through the shared `CombatParty100` field
  helper, but only the MCH cast-time/instant path is covered headlessly. Limit Break and exact
  numeric shield absorption remain unmigrated; live-client presentation is unverified.

### [DEPRECATED] DSR delegated AI rollback (2026-12-18 JST)

Live feedback identified missing heals and casts when the incomplete guest rotation disabled
the full host bot. [REMOVED] The guest planner. `ApplyPeerCombatOwnership` checks the current
pull and seat revision. A delegated Dragonsong seat retains the host bot even if an older
manual ownership message arrives. Eden can delegate rotation choice on the guest's own model.

## Local-result contract

2026-12-19 JST · A declared owner reports the pull, sender, original input sequence, released
action and execution, source and target lives, host actor address and presentation flags.
An ordinary HP receipt supplies the nominal amount, before and after HP and actual delta.
The host checks the recipient and current damage or recovery window before consuming
the execution key. It applies that delta once, bounded by current shared HP. The input
sequence alone can wrap and cannot identify a settlement. A replayed animation carries
no authority to execute the job again.

`ActedMessage.OwnerSettled` coordinates presentation. Its dedicated raise and vital
payloads carry the original identities needed for a shared offer or maximum-HP change.
Neither effect can also enter the ordinary HP or status path. For a barrier, the host
consumes the exact shared balance and returns the confirmed break to its original
source. A reversed status, a stale life or a repeated break cannot credit the next
cast. The host never calls `RoomPlayerCombat.Act`, `CombatParty100.ActPeer` or
`CombatJobModelBridge.Press` to reproduce a declared guest's decision.

## [DEPRECATED] Original migration order

1. Give every peer seat its local `ClientCombatRuntime` model, including local manual
   `ActionType.Item` handling. Medicines and AI medicines use the same local `TINCTURE`
   entry as local/host seats. No medicine network message is needed.
2. Add the local-result transport and let the host apply peer-settled enemy HP changes.
3. Move manual and AI skill actions for guest seats to the local model and retire their
   `ActedMessage` settlement path. Keep only non-combat coordination on the old path.
4. Do Dragonsong first, then Eden. Remove the peer branches of `RoomPlayerCombat` and
   `CombatParty100.ActPeer` after both rooms are migrated.
5. Retire the `SeatRotation` mirror once the owner's local model supplies the same gauge,
   recast and prompt presentation. Keep the host's own seat path unchanged.

Each slice needs a multi-client or paired-runtime test that asserts: one medicine input,
one Tincture buff, one cooldown, one resource cost, one enemy HP delta, same numbers on owner
and host, and no second host settlement.

## [DEPRECATED] Implementation snapshot (2026-12-17 23:15 JST)

- Done and tested: a Dragonsong peer owns a local `ClientCombatRuntime` player model;
  local manual `ActionType.Item` enters that model once and shows Tincture.
- Done and tested: a Dragonsong peer's manual `ActionType.Action` is routed through
  `ClientCombatRuntime.TryRoutePeerManualAction`, settled locally, and reported in one
  `PeerCombatResultMessage`. The host applies the result once and does not construct
  `RoomPlayerCombat` for that action. The owner-settled `ActedMessage` is presentation only.
- Not yet migrated: peer auto-attacks and peer AI/AI medicine scheduling; these still follow
  the host path. Eden peer rooms and the removal of `SeatRotation`, `RoomPlayerCombat` and
  `CombatParty100.ActPeer` host settlement remain outstanding.
- This status is working-tree only; the installed plugin package has not yet been rebuilt
  from it.
