# Room combat ownership

2026-12-26 JST · Working tree. Earlier slices record historical behavior and their original checks.

## Current ownership

**Healer shields, 2026-12-26 JST.** The host applies the shared [healer shield rules](Combat/SOURCE-CONFIRMED-SHIELD-FEEDBACK.md) to remote grants. If a conflicting grant loses to a shield already present, the next balance explicitly withdraws the losing prediction by source, recipient, status and original execution. An invalid seat or mismatched life does not authorize a withdrawal. A guest processes withdrawals before the current balances. Pepsis uses the existing owner withdrawal and healing paths. Replacing or converting a shield sends no damage-break receipt. The wire format is unchanged. Simultaneous casts and delayed delivery still need live two-client verification.

**Seat status lifetime, 2026-12-26 JST.** A guest records an ordinary grant,
refresh or removal as sent only after it can enqueue the change for the same
actor on the ordered room stream. A missing seat or spawn mapping leaves the
change pending. A withdrawal from an earlier source or target life cannot
remove a grant after revival. Exact barriers, maximum HP and resurrection
retain their dedicated transports. Enqueueing alone does not confirm delivery.

The host stamps LAN party status lists and checkpoints with the recipient's
life. Replay drops older lives and invalid slot layouts before replacing the
last complete list. A redrawn party seat resolves its current source entity.
Network and presentation delay consume finite durations. Refreshing one half
of the native list ages the other against the same combat clock. A permanent
status has no expiry. [REMOVED] Reapplying the original remaining duration
whenever the other half changes. The host identifies the visible slot holding
other timers during Lv.80 stasis. Guests observe that slot passively and pause
the other status timers while the hold itself runs down.

Lv.80 i475, Lv.90 i605/i635 and Lv.100 i735 select the same level for both
ends of the room's shared effects. Lv.80 now participates in source death and
revival handling. A tank stance can return only if death removed it and the
job model still owns it. A failed engine request during death retirement stops
that model and logs the operation while the actor finishes its other cleanup.
The next room preparation waits up to five seconds for native input to settle.
It rechecks the room, pull and selected scenario before switching jobs.

**Room controls, 2026-12-26 JST.** Each guest controls protection for their own
seat. The host switch covers the host and unclaimed AI seats. Delegation leaves
the human owner's setting intact. The host validates the sender and seat, then
publishes the protection settings in the lobby state. [REMOVED] The independent
whole-party switch could override another participant's choice. Both direct
damage and scripted deaths now consult the recipient's protection. The room
discards personal protection on departure.
Raise immunity and practice protection cover delayed damage and knockback
separately from tank invulnerability. A confirmed death from the host still
applies. Scripted sacrifices and some forced scenario movement remain distinct.

**Shared limit break, 2026-12-26 JST.** A seated guest can request a preset,
lock or AI reservation through the reliable claim envelope for the current
pull. The host validates the seat, build and request shape before applying it.
The existing role snapshot carries capacity, units, lock and reservation.
A gauge change forces a fresh sample even when all seats stand still. Guests
follow the current pull and frame and skip unchanged gauge writes. The usual
party teardown restores the saved native gauge. A snapshot never casts an LB.

The host can reopen setup without disbanding. Both panels offer duty and
opening selection for Dragonsong, Eden, TOP, TEA and Lv.80/90/100 training.
Changing zones retires the old encounter. Changing training level in place
rebuilds the party at the selected level. Local save continuation and Action
Lab remain local. TEA P1, P2 and P4 have no encounter simulation. Eden
mechanics drills retain their local scope. The host publishes the damage
generation for scaled encounters and training. A guest result must match
the active pull, actor life, enemy spawn and damage generation. An interrupt
also has to identify the same interruptible cast. The host resolves dispels
against the shared target's currently visible eligible effects.

**LAN practice rooms, 2026-12-25 JST.** The host enters one IPv4 address shown by
the selected virtual-LAN provider. The listener binds only that address and
uses an OS-assigned TCP port. The host privately shares a key containing the
endpoint and join credentials. Up to seven guests connect over separate
TLS connections. Everyone must already have a route over the
same LAN, UU room or Radmin network. Each machine has its own virtual IP. The
card table uses the same `LanRoomConnection` transport with a separate
application protocol and controller. `127.0.0.1` supports multiple local
clients. Each practice client derives its seat identity from its own in-memory
secret and the room certificate fingerprint. A shared configuration file
cannot cause two running instances to claim the same connection on reconnect.
[REMOVED] Adapter selection, suggested addresses and manual port input.

**Room and table isolation, 2026-12-25 JST.** `MQL2-` carries the practice
endpoint and `MQH2-` carries the card-table endpoint. Each 84-character key
uses a type discriminator and a checksum to catch paste errors. It includes
the host certificate fingerprint and a fresh join credential. Keep both out of
reports and logs. Practice negotiates `moniqi-practice/1` and Dou Dizhu negotiates
`starlit.ddz.3` as of 2026-12-26 JST. [DEPRECATED] `starlit.ddz.2` did not
project player models or emotes. All three peers must run the same updated
plugin. The table accepts two guests. Each connection receives the
public board and only that seat's hand. A reconnect requests the current board
with the same seat identity and sequence. It cannot deal another hand.
Public model and floor updates are bound to that seat. They do not advance the
round, reveal selected cards or transfer game character names or account IDs.
[DEPRECATED] Both parsers retain their separate v1 wire formats.
[REMOVED] The public six-digit card join flow. The closed Action Lab entry
has no multiplayer transport.

**Preparation and changes, 2026-12-25 JST.** A seated guest can request a
return to the selected opening during countdown or combat. The host ends the
current pull, preserves the room and seats, then starts a new readiness barrier
with a new pull ID. `roomSetup` ends the pull and stays in the room lobby in
the current instance. Job, alias, seat, targeting and entry edits use the
existing lobby admission checks. Launching a different duty can change zones.
An explicit departure remains a separate operation.

**Opening actors and guest effects, 2026-12-25 JST.** The host records the staged
actors before the countdown. A LAN guest skips the local enemy preview and waits
for the host's opening list, native party members and loaded targetable enemies.
Each visible target needs the expected generation, a draw object, a ready model
and the targetable bit. [REMOVED] Blocking entry on the local camera visibility
flag. The same flag can be clear for both a working target and an offscreen one.
The same local copy backs selection, presentation and action routing across the
countdown. Its identity is the pull, host actor ID and spawn generation. Distinct
host actors can share a BNpcBase. Legacy replay can still retire a matching preview.
A LAN guest echoes the target's spawn generation in settled enemy damage,
healing and status changes. The host checks this identity before consuming an
execution receipt. Reusing a native slot in the same phase cannot redirect an
old result. A held boss also has to match the generation on the guest.
A LAN mechanics-only seat keeps its existing action handler. A mitigation
report includes its pull, source life and one enemy spawn or target life
per recipient. Mismatched lists fail before any recipient is updated. The
host skips a stale recipient even when others in that cast are still current.
A fairy summoned by the host while seated travels with the opening actors.
An admitted guest can publish a confirmed persistent companion before the pull.
The job and level determine which companion and friendly fields the owner can
show. A presentation message never executes a helper, hits a target or grants a
status. [DEPRECATED] The earlier opening accepted only companion changes.
In Dragonsong the delegated player's own job model can recover a missed
Scholar summon or a guest Summoner's Carbuncle before the next planned damage
spell. A raise reservation or critical patient takes priority. Switching back
to manual control keeps the same confirmed companion. A missing native pet
retires only its recorded owner and spawn generation. On an observer, replacing
the owner's party slot also rebinds that pet. Never delete an unrelated occupant
that has taken over either slot.

**Preparation actions, 2026-12-25 JST.** A seated player owns one job model
before and during the countdown. Input reports the start and interruption of
a cast. Only the model's confirmed release can show a successful action on
the host and observers. The caster does not receive a second animation. The
ordered stream identifies the pull, source and target lives and preparation
revision. A seat's first combat acknowledgement closes its preparation window
for this pull, even if the seat later needs to reconnect.

**Shared button handling, 2026-12-25 JST.** Preparation and combat spend
elapsed player time once before checking a button. A nested ground request
shares the original admission. A later cursor click checks again. The seat
can resolve a native replacement that was absent from its initial catalog.
The issued ID and sequence still address the response. A queued request
retains its selected skill and target. A declined request restores the
current display when no cast is pending. It cannot trigger a second cast
on the host. Standalone and mechanics-only sessions retain their owners.

The host accepts separate messages for status changes, exact barriers and
effective healing. [DEPRECATED] The guest restriction that kept raises, death
protection and maximum HP changes out of preparation was specific to the earlier
build. In the 2026-12-25 source, these effects retain their dedicated messages
and host validation during preparation. The host checks the pull, seat, life,
preparation revision and the job's rule. A raise still requires the recipient's
choice. Only an actual host hit can trigger a subsequent protection state.
Preparation grants no encounter damage or meter credit. A late preparation heal
cannot recover a combat hit. The host confirms remaining shield HP by the
original application and recipient. Resynchronization and Deployment Tactics
preserve the age of Galvanize even while the encounter clock is zero. Once
all seats are ready, the two-second scene checkpoint includes party status
and HP. Earlier checkpoints omit provisional party vitals.

**Target signs, 2026-12-25 JST.** Read native marker changes before consuming
the incoming stream. A guest sends the changed slot, intended assignment or
clear and a party seat or enemy generation. The host orders edits and returns
the accepted state. An assignment followed immediately by a clear remains
two edits even before the first acknowledgement. Replayed signs never become
new input. Field waymarks have their own layout and editing path. The room
diagnostics report a native sign bit mask per actor and the party's confirmed
shield HP, displayed shield percentage and native status IDs. A missing read
is distinct from a successful read with no signs, shield or statuses.

**Recovery, 2026-12-25 JST.** After the ordered events, the host sends a scene
checkpoint on entry, start, reconnection and every two seconds. Guests reconcile
actor identities, statuses, health, targetability, resting map states and active
ground fields. A failed native allocation holds dependent events for bounded
retry. Four consecutive checkpoints with a missing draw object or unloaded
model permit one replacement of a loaded host target until it loads again. Explicit warps
and invisible helpers are excluded. Checkpoints never execute an action, restart
a mechanic timeline or settle a hit. The numbered stream owns those events.

Periodic healing and damage text follows the host's `0x17` presentation
event. Replay accepts only the two locally emitted variants and a bounded
positive amount. The presentation has no HP writer. Reconciliation cannot
replay a tick or show a second copy of its number. Native text rendering
still needs a live client check.

A disconnected guest keeps its job, input revision and seat during the eight-second
recovery window. An explicit leave frees the seat immediately. After the window,
the lobby removes stale entries when their sockets are gone. During a pull the
listener accepts only previously registered identities with the same stream
epoch. A fresh process must wait for the lobby. A recovering seat rebinds the
combat callbacks and reports readiness. A missing job remains reserved and is
reported to the room. A gap that cannot be filled ends the affected run. On
teardown discard the scene registry, pending effects and local practice leases.
See [transport checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/LanRoomTests.cs)
and [scene checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/LanSceneTests.cs).

**Seat recovery and motion, 2026-12-25 JST.** The entry barrier checks all
eight slots, including empty slots after failed allocations. A replacement uses
the last complete HP, MP, life and outfit sample from this pull. A host holds
its encounter clock while restoring the same slot and native identity. If that
identity cannot return in four seconds, the room prepares a fresh opening.
The guest can replace a lost mirror. Scene checkpoints reconcile same-life
statuses and motionless unclaimed bots. A checkpoint alone cannot revive a
character. A replacement cannot delete the new occupant of a reused slot.
Each batch of asynchronously created native seats gets its own ownership pass
before replay. The first native copy of each human seat starts at the same
entrance as its owner, including delegated seats and retries. Only unclaimed
bots take the host's resting formation. Players can walk during preparation.
Adoption preserves their last position. Lv.90 i605 party copies use the eight
selected jobs for starting HP.

**Encounter progress, 2026-12-25 JST.** The host publishes a numbered clock
hold while repairing its party. Both sides keep processing network and recovery
events during the hold. The guest takes the accepted encounter phase and the
presentation clock from the host stream. Movement prediction does not advance
the panel, a cast or a phase. Subtract time spent in the incoming batch and
any subsequent wait for the local actor once. An expired cast cannot delay
the following hit. Reconnect restores the current phase and retry keeps the
selected opening. See [progress checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/RoomProgressTests.cs).

The host and observers present remote players using sender timestamp deltas,
up to 32 samples, a 75 ms display delay and up to 120 ms of prediction.
Encounter checks read the latest accepted position immediately. Forced moves
carry pull, role, life and a move revision. A guest defers a move for a future
life until that life exists, drops stale moves and echoes the last consumed
revision in its pose. The host rejects earlier poses. Explicit teleports
reset interpolation. Repeated samples cannot extend prediction.
After 1.2 seconds at rest, a discrepancy above 0.25 yalms or 0.1 radians
restarts interpolation from the remote model's actual transform. This check
skips casts, jumps and movement locks and never changes the encounter pose.

**LAN emotes, 2026-12-25 JST.** The owner samples the local emote controller
and timeline slots. A guest sends `PeerEmotesMessage` and the host relays an
accepted `SeatEmotesMessage` to observers. Pull, seat, owner, life and revision
scope each update. An optional target uses a seat and life, never a native ID.
Only rows mapped by the installed Emote sheet and a weapon stance are accepted.
The receiver uses the other-player controller on its own guarded party copy.
Pending one-shots expire after 850 ms at the receiver and do not enter the
reconnection history. A held loop, pose, expression or drawn weapon refreshes
every two seconds and expires after six. Refresh checks the active rows before
playing anything. No room input executes a local player command or grants an
unlock. Use the typed `SetPose` overload when the installed SDK provides it.
The Blue SDK uses `PlayEmote` for a supported pose and the local pose list's
base timeline for reset. The network never selects a raw timeline.
See [CN row checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/RoomEmoteTests.cs).

**Independent LAN writers, 2026-12-25 JST.** Continuous motion uses a minimum
25 ms send interval. A stop, reversal, jump, teleport, life change, input
handoff, new navigation target, encounter plan, raise assignment or offense
hold starts a new motion group immediately. Each socket writer and the
receiver can collapse adjacent, unnumbered samples of the same group in the
same pull. A numbered event breaks the group of queued samples. A slow
reader no longer changes the other players' event cadence. The bounded
writer retains its disconnect and replay behavior for a sustained backlog.
See [motion checks](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/LanMotionTests.cs).

**Appearance and privacy, 2026-12-25 JST.** The selected alias persists locally.
A verified participant can send the visible customization bytes, ten equipment
slots with dyes, two weapon models and job. The lobby publishes appearances
only for occupied seats and freezes them for a pull. World, account, actual
character name and inventory are excluded. A job change uses weapons valid
for the practice job. Missing or incompatible models use the local fallback.
AI outfit and voice choices are local. A changed model is adopted at the next
seating, including a return to the opening. A delegated player keeps the
human participant's appearance and voice.

The host applies a guest's confirmed Arm's Length or Surecast to that guest's
current life for resistible knockbacks. The immunity ends on status loss, expiry
or a change of life. Piercing effects still resolve. The replay action catalog
includes scenario `EnemyAction[]` fields, including all four outer Heavy Impact
rings after the initial Dragonsong hit.

**Host AI settings, 2026-12-23 JST.** Room creation copies the host's saved damage and healing percentages. A host edit publishes a full `LobbyStateMessage`, including during play. Late joins, retries and reconnects use the same snapshot. Explicit zeroes survive serialization. A missing, incomplete or invalid pair clears the session override and disables the adjustment for that guest. A guest never writes the pair to personal configuration. Leaving discards the session. The host settles unclaimed AI teammates and any seats it actually drives. A guest who owns a delegated model scales the original action locally. The host credits the resulting delta without scaling the replay. [RoomAiBonusTests](../Native/Runtime/tests/AnoMech.Tests/Multiplayer/RoomAiBonusTests.cs) exercises the host and guest consoles, transport, reconnection and a delegated Lv.100 combat seat.

**AI settings extension, 2026-12-25 JST.** Healing priority and automatic
offense pauses follow the same host snapshot. The currently running mode
selects the source, so a pending room cannot override a local session. The
host sends a held boss ID and a life-bound rescue assignment on role updates.
The guest maps the ID to its current mirror and expires an unrefreshed hold
after 1.5 simulation seconds. The job owner handles mana, casts, healing and
raise execution. A human accepts a raise on the receiving client. See the
[healing policy](Combat/NPC-HEALING-POLICY.md).

**Offense windows, 2026-12-25 JST.** Automatic stopping is opt-in. The
single-target predictor estimates time to kill from confirmed damage and
the current targetable window. It requires eight living members, at most
4% remaining HP above the floor and enough time to resume with a margin.
It releases the hold if anyone dies. Dragonsong uses the final windows
of P2, P3 and P7. Eden uses P1 and P5 enrage windows and can hold at the
confirmed P2 and P3 checks. Alexander uses the last Prime window in P3.
Omega uses its existing P1–P3 forecasts and the P6 enrage clock. Mandatory
phase checks, surrender rules, manual actions, incoming heals and damage
already in flight retain their own rules. This estimate cannot guarantee
an exact kill time.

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

**Shared recovery and protection, 2026-12-25 JST.** The host identifies the original
recipient and life before applying an owner's release. Healing modifiers retain the
provider's job, life, stacks and remaining time. In Dragonsong's rescue, the guest binds
the actual ally and spear penalty to the current encounter window. Changing that window
invalidates an older heal. The player who casts a raise spends the resource locally.
The host validates the offer against the same death and preserves the recipient's choice.
Acceptance projects the shared raise, penalty and remaining immunity on that life.
Queued actions, delayed impacts and status recipients retain their original life.
A new life cannot inherit an old cast or regenerate its expired status. The lethal
impact can still play once. Raise immunity blocks knockback in both the simulation
and local packet playback. A scripted teleport or attraction keeps its own rules.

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

**Guest fields and summons, 2026-12-25 JST.** `CombatRoomPresentation` reads started
placements and confirmed native summons from the owner's existing model. A change
publishes `RoomSeatViews` on the ordered status stream. Each update carries the
owner's life, an increasing revision, the active placement identities and the current
summon. Pet movement alone is limited to ten updates per simulation second. A helper
release carries its reviewed action and target immediately. `MultiplayerManager.SeatPresentation`
resolves the job's local asset definitions, mirrors the view and feeds the existing host
recorder with `ShownBy` set to the owner. A helper has no damage entry, job input or
resource write on the host. The original player does not replay their own summon.
An idle LAN pet with no fields refreshes every two seconds. The opening uses a
monotonic clock and combat uses the encounter clock. A lost host copy retires
only its own recorded generation. An observer rebinds a companion if the same
owner returns in a new local slot. A reused pet slot must still match the
expected entity, owner, model and subkind before it can be released.
Each Scholar's model owns its fairy, control orders and automatic healing timer.
[REMOVED] The extra local bar in the 2026-12-25 Lan-Controls package.
Native pet commands address the confirmed practice actor. Place binds to
the selected pet until native ground confirmation or cancellation.
Only the owner chooses a patient. The host validates the resulting shared changes
and observers display the pet without running another healing decision.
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
