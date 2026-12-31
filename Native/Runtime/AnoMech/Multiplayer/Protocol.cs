using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Umad.P1TeleTrouncing;
using AnoMech.Scenarios.Umad.P2Forsaken;
using AnoMech.Scenarios.Umad.P3BlackHole;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

// Wire format; the relay is a per-session broadcaster that knows nothing of it. Positions are
// flattened to floats: System.Text.Json doesn't serialize Vector3's fields without a converter.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToBaseType)]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(LobbyStateMessage), "lobby")]
[JsonDerivedType(typeof(ClaimRoleMessage), "claim")]
[JsonDerivedType(typeof(ReleaseRoleMessage), "release")]
[JsonDerivedType(typeof(EnterMessage), "enter")]
[JsonDerivedType(typeof(EnteredMessage), "entered")]
[JsonDerivedType(typeof(StartMessage), "start")]
[JsonDerivedType(typeof(StartCheckMessage), "startCheck")]
[JsonDerivedType(typeof(StartCheckResponseMessage), "startCheckResponse")]
[JsonDerivedType(typeof(StartAbortMessage), "startAbort")]
[JsonDerivedType(typeof(PeerPlatformFallMessage), "platformFall")]
[JsonDerivedType(typeof(SelfPoseMessage), "pose")]
[JsonDerivedType(typeof(PeerEmotesMessage), "peerEmotes")]
[JsonDerivedType(typeof(SeatEmotesMessage), "seatEmotes")]
[JsonDerivedType(typeof(GamePacketsMessage), "packets")]
[JsonDerivedType(typeof(RolesSnapshotMessage), "rolesSnapshot")]
[JsonDerivedType(typeof(RoleKilledMessage), "killed")]
[JsonDerivedType(typeof(ResurrectionOfferMessage), "resurrectionOffer")]
[JsonDerivedType(typeof(AttractMessage), "attract")]
[JsonDerivedType(typeof(KnockbackMessage), "knockback")]
[JsonDerivedType(typeof(TeleportMessage), "teleport")]
[JsonDerivedType(typeof(SkillMoveMessage), "skillMove")]
[JsonDerivedType(typeof(IceSlideMessage), "iceSlide")]
[JsonDerivedType(typeof(PushMessage), "push")]
[JsonDerivedType(typeof(CarryMessage), "carry")]
[JsonDerivedType(typeof(FollowMessage), "follow")]
[JsonDerivedType(typeof(EndMessage), "end")]
[JsonDerivedType(typeof(BriefingMessage), "briefing")]
[JsonDerivedType(typeof(RunReportMessage), "runReport")]
[JsonDerivedType(typeof(PingMessage), "ping")]
[JsonDerivedType(typeof(PongMessage), "pong")]
[JsonDerivedType(typeof(PeerStatusMessage), "status")]
[JsonDerivedType(typeof(SessionEndedMessage), "sessionEnded")]
[JsonDerivedType(typeof(ResetRequestMessage), "resetRequest")]
[JsonDerivedType(typeof(LeaveRequestMessage), "leaveRequest")]
[JsonDerivedType(typeof(AiReplayStateMessage), "aiReplayState")]
[JsonDerivedType(typeof(P2AiReplayStateMessage), "p2AiReplayState")]
[JsonDerivedType(typeof(P2LockonsUpdateMessage), "p2LockonsUpdate")]
[JsonDerivedType(typeof(AnnouncementMessage), "announcement")]
[JsonDerivedType(typeof(P4AiReplayStateMessage), "p4AiReplayState")]
[JsonDerivedType(typeof(P5AiReplayStateMessage), "p5AiReplayState")]
[JsonDerivedType(typeof(TopP6WaveCannon2AiReplayStateMessage), "topP6Wc2AiReplayState")]
[JsonDerivedType(typeof(TopP2PartySynergyAiReplayStateMessage), "topP2PsAiReplayState")]
[JsonDerivedType(typeof(TopP5SigmaAiReplayStateMessage), "topP5SigmaAiReplayState")]
[JsonDerivedType(typeof(TopP5OmegaAiReplayStateMessage), "topP5OmegaAiReplayState")]
[JsonDerivedType(typeof(UltimatePredationAiReplayStateMessage), "ultimatePredationAiReplayState")]
[JsonDerivedType(typeof(TopP5DeltaAiReplayStateMessage), "topP5DeltaAiReplayState")]
[JsonDerivedType(typeof(UmadP3LimitCutAiReplayStateMessage), "umadP3LimitCutAiReplayState")]
[JsonDerivedType(typeof(UmadP1TeleTrouncingAiReplayStateMessage), "umadP1TeleTrouncingAiReplayState")]
[JsonDerivedType(typeof(UmadP5FloodAiReplayStateMessage), "umadP5FloodAiReplayState")]
[JsonDerivedType(typeof(UcobP5ExaflaresAiReplayStateMessage), "ucobP5ExaflaresAiReplayState")]
[JsonDerivedType(typeof(UmadP5CelestriadAiReplayStateMessage), "umadP5CelestriadAiReplayState")]
[JsonDerivedType(typeof(UltimateSuppressionAiReplayStateMessage), "ultimateSuppressionAiReplayState")]
[JsonDerivedType(typeof(TopP5DeltaBeyondDefenseUpdateMessage), "topP5DeltaBeyondDefenseUpdate")]
[JsonDerivedType(typeof(TopP5OmegaHelloWorld2UpdateMessage), "topP5OmegaHelloWorld2Update")]
[JsonDerivedType(typeof(PeerAppliedEnemyStatusMessage), "peerAppliedEnemyStatus")]
[JsonDerivedType(typeof(PeerAppliedRoleStatusMessage), "peerAppliedRoleStatus")]
[JsonDerivedType(typeof(KickMessage), "kick")]
[JsonDerivedType(typeof(ActedMessage), "acted")]
[JsonDerivedType(typeof(PeerCombatResultMessage), "peerCombatResult")]
[JsonDerivedType(typeof(PeerCombatOwnershipMessage), "peerCombatOwnership")]
[JsonDerivedType(typeof(PeerStatusResultMessage), "peerStatusResult")]
[JsonDerivedType(typeof(RoomShieldStateMessage), "roomShields")]
[JsonDerivedType(typeof(RoomCombatFeedbackMessage), "roomCombatFeedback")]
[JsonDerivedType(typeof(SeatInputsMessage), "seatInputs")]
[JsonDerivedType(typeof(SeatChoicesMessage), "seatChoices")]
[JsonDerivedType(typeof(SignRequestMessage), "signRequest")]
[JsonDerivedType(typeof(WaymarkRequestMessage), "waymarkRequest")]
[JsonDerivedType(typeof(StreamStateMessage), "streamState")]
[JsonDerivedType(typeof(StreamGapMessage), "streamGap")]
[JsonDerivedType(typeof(StreamLostMessage), "streamLost")]
public abstract record MpMessage
{
    // Its place in the sender's stream (SessionStream); 0 outside it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Seq { get; init; }

    // On a peer's numbered message, or its StreamLost, which of its streams it's about: each join
    // starts a new one.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Epoch { get; init; }
}

// Sent outside the sender's stream: never numbered, kept or sent again. Only the newest one
// matters (poses, pings, statuses), or it keeps the stream itself in step.
internal interface IUnsequencedMessage;

// Host -> PeerId, answering the Hello of its stream StreamEpoch: the host's latest message (where
// a fresh join starts) and the last of that stream's the host has taken.
public sealed record StreamStateMessage(Guid PeerId, long StreamEpoch, long Sent, long Received) : MpMessage, IHostOnlyMessage, IUnsequencedMessage;

// How far the host has taken one peer's stream, named by its epoch: a peer that joined again only
// trusts what is about its current one.
public sealed record StreamCursor(Guid PeerId, long Epoch, long Received);

// The sender lacks the other end's messages from From on. From a peer, PeerId is the sender;
// from the host, the peer whose stream it is.
public sealed record StreamGapMessage(Guid PeerId, long From) : MpMessage, IPeerMessage, IUnsequencedMessage;

// The answer to a StreamGap that can't be filled any more: go on from Next. PeerId as StreamGap's.
public sealed record StreamLostMessage(Guid PeerId, long Next) : MpMessage, IPeerMessage, IUnsequencedMessage;

// Only the host legitimately sends these; DispatchCore drops one the relay says came from
// elsewhere. A relay without "senderIdentity" can't attest, and the tag then defaults to
// trusted.
internal interface IHostOnlyMessage;

// A peer may send these, naming itself: the only types RelayWire.PeerMessageTypes takes from a
// peer, and the host drops one whose PeerId isn't its sender.
internal interface IPeerMessage
{
    Guid PeerId { get; }
}

// Ordered on the live LAN socket, separate from coalesced movement. A reconnect
// refreshes held poses without replaying old gestures from the combat journal.
internal readonly record struct EmoteFrame(long Life, long Revision, RoomEmotes Emotes, PartyRole? Target = null, long TargetLife = 0);
internal sealed record PeerEmotesMessage(Guid PeerId, Guid Pull, EmoteFrame Frame) : MpMessage, IPeerMessage, IUnsequencedMessage;
internal sealed record SeatEmotesMessage(Guid Pull, PartyRole Role, EmoteFrame Frame) : MpMessage, IHostOnlyMessage, IUnsequencedMessage;

// One generic Dispatch case per interface instead of one per scenario (see IMultiplayerReplayable).
internal interface IScenarioReplayStateMessage : IHostOnlyMessage;
internal interface IScenarioMidRunUpdateMessage : IHostOnlyMessage;

// Peer -> host on connect. Version/Checksum catch a build mismatch before it desyncs. Stream*: the
// peer's stream (a new epoch for each join) and how far it has taken the host's, -1 if not yet.
// DebugBot: the peer's own debug bot plays its seat.
public sealed record HelloMessage(Guid PeerId, string DisplayName, string Version, string Checksum, byte ClassJob = 0,
    long StreamEpoch = 0, long StreamSent = 0, long StreamReceived = -1, bool DebugBot = false) : MpMessage, IPeerMessage, IUnsequencedMessage
{
    public bool LocalCombat { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PartyAppearance? Appearance { get; init; }
}

public sealed record PeerBuildInfo(string Version, string Checksum)
{
    public string ShortChecksum => Checksum.Length >= 6 ? Checksum[..6] : Checksum;
}

// Full state, so a client that missed an update self-heals and a late joiner resolves the same
// scenario/strat/waymark and clock. ScenarioSettings is the display summary; ScenarioSettingsJson
// is the same overrides for a peer to actually apply (see ScenarioSettingsSync). DebugBots: the
// players, the host included, whose own debug bot plays their seat.
public sealed record LobbyStateMessage(
    Guid HostId,
    Dictionary<PartyRole, Guid> ClaimedBy,
    Dictionary<Guid, string> Names,
    Dictionary<Guid, PeerBuildInfo> Builds,
    Dictionary<Guid, byte> Jobs,
    bool Started,
    int ScenarioIndex,
    int SelectedAi,
    int SelectedWaymark,
    List<string>? ScenarioSettings = null,
    string? ScenarioSettingsJson = null,
    RunClockState? Clock = null,
    List<Guid>? DebugBots = null, string? RoomPhase = null, Guid PullId = default,
    bool Checking = false) : MpMessage, IHostOnlyMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float? OpeningSeconds { get; init; }
    // Only a local, hostless preview can use aliases without a build roster.
    [JsonIgnore] internal bool LocalPreview { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LiveSeatAi { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Dictionary<Guid, Guid>? SeatAiRevisions { get; init; }
    // Zero is a deliberate setting. Older hosts omit both fields.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? AiDamageBonusPercent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? AiHealingBonusPercent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? AiTankReductionPercent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? AutomaticMarks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int AiHealingPriority { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool AiAutoStop { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Invincible { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Guid>? ProtectedPlayers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? MobileCast { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<Guid, PartyAppearance>? Appearances { get; init; }
}

// The host's event clock when the message left. A peer starts its run from it instead of from
// zero, which would leave it behind by the host's load time plus the travel time. FrameSeconds is
// the host's average frame, part of the lead the peer takes on top.
public sealed record RunClockState(float EventClock, float FrameSeconds, string? RunId = null, float? CountdownDue = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EncounterGeneration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? EncounterPhase { get; init; }
}

public sealed record ClaimRoleMessage(Guid PeerId, PartyRole Role) : MpMessage, IPeerMessage
{
    // A numbered update to an existing claim cannot acquire or release a role.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid Pull { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid SeatAiRequest { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool? SeatAi { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? PersonalProtection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomLimitBreakChange? LimitBreak { get; init; }
    // The relay already authenticates this reliable seat envelope. A reply never changes the claim.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid ResurrectionId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool? AcceptResurrection { get; init; }
}
public sealed record ReleaseRoleMessage(Guid PeerId) : MpMessage, IPeerMessage;

// The named peer leaves on receipt. Banned: the host also drops everything it sends afterwards,
// a fresh Hello included, until unbanned.
public sealed record KickMessage(Guid PeerId, bool Banned = false) : MpMessage, IHostOnlyMessage;

// After the start check: everyone zones in and sets the run's stage (Game.PrepareRun), answering
// with EnteredMessage. Once seated, the host can start the countdown.
public sealed record EnterMessage(Guid Pull = default) : MpMessage, IHostOnlyMessage;

public sealed record EnteredMessage(Guid PeerId, Guid Pull = default) : MpMessage, IPeerMessage;

public sealed record StartMessage(RunClockState? Clock = null, Guid Pull = default) : MpMessage, IHostOnlyMessage;

// Each attempt has its own id so a delayed reply cannot approve a later roster.
// Sent before StartMessage; every claimed peer answers, so "can't start" reaches the host
// instead of the peer's own start refusing it unseen.
public sealed record StartCheckMessage(Guid CheckId = default) : MpMessage, IHostOnlyMessage;

public sealed record StartCheckResponseMessage(Guid PeerId, bool Ready, string? Reason, Guid CheckId = default) : MpMessage, IPeerMessage;

// The start check is advisory (a host can skip it, and state changes in between), so the
// receiver re-checks on Start; the host then ends the run for everyone and names the reason.
public sealed record StartAbortMessage(Guid PeerId, string Reason, Guid Pull = default) : MpMessage, IPeerMessage;

// Reliable fall report for the original occupant and life. The host decides survival.
internal sealed record PeerPlatformFallMessage(Guid PeerId, Guid Pull, Guid SeatRevision, long Life, long Fall) : MpMessage, IPeerMessage;

// Peer -> host. Applied to that peer's SimNetworkPuppet and republished in the next Roles list.
// VX/VZ: the player's own velocity over the ground, so the others' copies carry on at their pace
// between poses and know when they stopped. Jumping: their own client has them in a jump.
public sealed record SelfPoseMessage(Guid PeerId, float X, float Y, float Z, float Rotation, float VX, float VZ, bool Jumping, Guid Pull = default, uint AutoTarget = 0) : MpMessage, IPeerMessage, IUnsequencedMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MotionGroup { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AppliedMove { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SampleMs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Preparing { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Acting { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SteeringManually { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid SeatRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Frame { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Life { get; init; }
}

// The players' seats, the host's own included, where the host has them.
public sealed record RoleState(PartyRole Role, float X, float Y, float Z, float Rotation, float VX, float VZ, bool Jumping)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Teleport { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Life { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid SeatRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SeatNavigation? Navigation { get; init; }
}

public readonly record struct SeatFacing(float Rotation, float At, float Until);
public sealed record SeatNavigation(float? X, float? Y, float? Z, float Speed, float Tolerance, float? Facing, float? Departure)
{
    public long Life { get; init; }
    public float? CastDeadline { get; init; }
    public float? SprintAt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SeatFacing? FacingWindow { get; init; }
}

public readonly record struct RoomLimitBreakChange(int? Units, bool? Locked, bool? Reserve);
public readonly record struct RoomLimitBreakState(byte Bars, ushort Units, bool Locked, bool Reserve);
public readonly record struct RoomBossRef(uint Actor, long Spawn);
public readonly record struct RoomLiveWindow(RoomBossRef First, RoomBossRef Second, byte Music, float MusicAt,
    bool Cleared, float NextHealing, bool Preparing, PartyRole TankSeat = default, float TankAt = 0,
    PartyDefenseWindow Defense = default);

public sealed record RolesSnapshotMessage(List<RoleState> Roles, Guid Pull = default) : MpMessage, IHostOnlyMessage, IUnsequencedMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomLiveWindow? Live { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public uint VictoryZone { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool StagePreview { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool VictoryConfirmed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomLimitBreakState? LimitBreak { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EncounterGeneration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? EncounterPhase { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MotionGroup { get; init; }
    public long SampleMs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public uint HeldBoss { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HeldGeneration { get; init; }
    public long Frame { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DragonsongRoomPlan? Dragonsong { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomRaiseAssignment? Raise { get; init; }
}

public sealed record RoomRaiseAssignment(PartyRole Caster, long CasterLife, PartyRole Target, long Death);

// One per Game.PartyMemberKilled; the recipient kills whatever holds that role locally.
public sealed record RoleKilledMessage(PartyRole Role, string Cause) : MpMessage, IHostOnlyMessage
{
    public Guid Pull { get; init; }
    public long Death { get; init; }
}

// Zero seconds withdraws only the matching prompt. Life and status changes remain game packets.
internal sealed record ResurrectionOfferMessage(Guid Owner, PartyRole Role, Guid Pull, Guid Id,
    string Caster, string Spell, float Seconds) : MpMessage, IHostOnlyMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Death { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float ExpiresAt { get; init; }
}

// The owning client echoes MoveRevision in later poses. An old location cannot
// overwrite a newer forced move while its reliable message is in flight.
public abstract record RoomMoveMessage(PartyRole Role) : MpMessage, IHostOnlyMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid MovePull { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MoveLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long MoveRevision { get; init; }
}

public sealed record AttractMessage(PartyRole Role, float X, float Y, float Z, float Speed) : RoomMoveMessage(Role);

// Knockback sheet row, whose ActionEffect entry that seat's own client applies itself.
public sealed record KnockbackMessage(PartyRole Role, float SourceX, float SourceY, float SourceZ, uint Row) : RoomMoveMessage(Role)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid PracticePull { get; init; }
}

// The other forced movements a scenario applies to a party member, each from the matching
// ForcedMove on a SimNetworkPuppet. Push takes DurationSeconds when > 0, else Distance / Speed;
// Follow with a null TargetRole releases the follow.
public sealed record SkillMoveMessage(PartyRole Role, float X, float Y, float Z, float Rotation, uint Action) : RoomMoveMessage(Role);
public sealed record TeleportMessage(PartyRole Role, float X, float Y, float Z, float Rotation) : RoomMoveMessage(Role);
public sealed record IceSlideMessage(PartyRole Role, float X, float Y, float Z, float DurationSeconds) : RoomMoveMessage(Role);
public sealed record PushMessage(PartyRole Role, float Heading, float Distance, float Speed, float DurationSeconds) : RoomMoveMessage(Role)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool March { get; init; }
    // Only a scripted push allowed through practice protection names its pull.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid PracticePull { get; init; }
}
public sealed record CarryMessage(PartyRole Role, float X, float Y, float Z) : RoomMoveMessage(Role)
{
    // Only Eden's Return bypasses practice protection. Ordinary carries keep their wire format.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid EdenRewindPull { get; init; }
}
public sealed record FollowMessage(PartyRole Role, PartyRole? TargetRole, uint TargetEnemy, float Speed) : RoomMoveMessage(Role);

// ReturnedToInn distinguishes Reset() (stays in-zone) from Leave() (unloads); both clear
// ActiveScenario identically. Reason is set only when the group couldn't otherwise explain
// the end (see StartAbortMessage).
public sealed record EndMessage(bool ReturnedToInn, string? Reason = null, Guid Pull = default) : MpMessage, IHostOnlyMessage;

// Lobby pings run every two seconds, combat pings every half second. SentAtMs is the host's own clock and only the
// host compares it. StreamSent: the host's latest message; StreamReceived: how far it has taken
// each peer's. Clock: the run's, while one is up.
public sealed record RoomMeterRow(int Role, int Job, long Damage);
public sealed record RoomEnmity(uint Enemy, byte[] Seats);
public sealed record RoomMeter(Guid Pull, string Phase, float Seconds, bool Finished, List<RoomMeterRow> Rows,
    List<RoomEnmity>? Enmity = null);
public sealed record PingMessage(long SentAtMs, long StreamSent = 0, List<StreamCursor>? StreamReceived = null, RunClockState? Clock = null, RoomMeter? Meter = null)
    : MpMessage, IHostOnlyMessage, IUnsequencedMessage;

public sealed record PongMessage(Guid PeerId, long SentAtMs, long StreamEpoch = 0, long StreamSent = 0, long StreamReceived = -1) : MpMessage, IPeerMessage, IUnsequencedMessage;

public sealed record PeerStatusEntry(float? LatencyMs, float SecondsSinceLastSeen);

public sealed record PeerStatusMessage(Dictionary<Guid, PeerStatusEntry> Statuses) : MpMessage, IHostOnlyMessage, IUnsequencedMessage;

// From whoever clicks Leave session. Ends the session for everyone only when
// PeerId == Session.HostId; a departing peer is just dropped from the roster.
public sealed record SessionEndedMessage(Guid PeerId) : MpMessage, IPeerMessage;

// Peer -> host. The host resets its authoritative run, which reaches everyone via EndMessage.
public sealed record ResetRequestMessage(Guid PeerId, Guid Pull = default) : MpMessage, IPeerMessage;

// Peer -> host: end the run for everyone; the session stays up. SessionEndedMessage instead
// disconnects the sender.
public sealed record LeaveRequestMessage(Guid PeerId) : MpMessage, IPeerMessage;

// The host's per-run rolls, the subset UmadP3BlackHoleAi reads (UmadP3BlackHoleState
// .FromNetworkReplay). ThunderSet1/2 carry the host's real plan so a debug-bot peer
// self-applies the right kit.
public sealed record AiReplayStateMessage(
    PartyRole[] Roles, PartyRole[] StackTargets, uint[] SlapAttacks,
    float[] KefkaPositionRadians, uint ImplosionAttack,
    ThunderIIIAssignment ThunderSet1, ThunderIIIAssignment ThunderSet2) : MpMessage, IScenarioReplayStateMessage;

// The whole P2 state surface: every field is a plain value and 7 Ai variants read different subsets.
public sealed record P2AiReplayStateMessage(
    EndAttack[] EndAttacks, float NewNorthRadians, int Rotation, Dictionary<PartyRole, uint> Lockons) : MpMessage, IScenarioReplayStateMessage;

// Lockons are reassigned mid-run by ReapplyLockons (host-only); a stale replay lookup would
// miss and throw inside EventScheduler.Tick, killing every later scheduled move.
public sealed record P2LockonsUpdateMessage(Dictionary<PartyRole, uint> Lockons) : MpMessage, IScenarioMidRunUpdateMessage;

// Replay of SimWorld.Announce: a scenario's own mid-run message to the party.
public sealed record AnnouncementMessage(string Text) : MpMessage, IHostOnlyMessage;

// The subset UmadP4KefkaSaysAi reads (UmadP4KefkaSaysState.FromNetworkReplay); MysteryCast
// reduced to its three scalars.
public sealed record P4AiReplayStateMessage(
    int[] MysteryBlizzardOffset, int[] MysteryLightningOffset, float[] MysteryLightningOrientation,
    bool Wave1First, PartyRole[] Wave1, bool Wave1True, PartyRole[] Wave2, bool Wave2True,
    bool InfernoIsTrue, bool TsunamiIsTrue, PartyRole[] Wave3, bool[] Wounds,
    bool Antilight0IsWhite, float NeoExdeathDirectionRadians) : MpMessage, IScenarioReplayStateMessage;

// LeftOrder/RightOrder is the whole meaningful state; Timeline/SpreadTick are rebuilt locally.
public sealed record P5AiReplayStateMessage(int[] LeftOrder, int[] RightOrder) : MpMessage, IScenarioReplayStateMessage;

// The whole UmadP3LimitCutState roll: first clone spot and walk direction, the eight numbers,
// who carries Headwind, the intercardinal the bosses are held at, and the Umbra Smash bait.
public sealed record UmadP3LimitCutAiReplayStateMessage(
    int StartSpot, bool Clockwise, PartyRole[] Numbers, PartyRole[] Headwinds, int BossSpot, PartyRole BaitRole,
    ThunderIIIAssignment ThunderPlan) : MpMessage, IScenarioReplayStateMessage;

// The whole UmadP1TeleTrouncingState roll, parallel arrays indexed by Roles. Spots derive from
// Debuffs on receipt.
public sealed record UmadP1TeleTrouncingAiReplayStateMessage(
    bool DpsGetsDifferent, bool DpsGetsConfused,
    PartyRole[] Roles, TelePortentDirection[] FirstDirections, TelePortentDirection[] SecondDirections, bool[] Polarity,
    PartyRole ConfettiStackSupport, PartyRole ConfettiStackDps,
    bool GazeInverted, bool FireIsStack, bool FireIsLie, PartyRole FireStackSupport, PartyRole FireStackDps,
    int ThunderRealOffset, bool ThunderOrientationFlipped, bool ThunderIsLie) : MpMessage, IScenarioReplayStateMessage;

// The whole UmadP5FloodState roll; the stack target is rolled per tick on the host and never
// read by the Ai.
public sealed record UmadP5FloodAiReplayStateMessage(
    bool NeSwReversed, bool NwSeReversed, bool NeSwFirst, int StartQuadrant, bool RotationClockwise) : MpMessage, IScenarioReplayStateMessage;

// The set's travel direction plus the order its six lanes fire in; everything else about the
// pattern is derived from those two.
public sealed record UcobP5ExaflaresAiReplayStateMessage(
    float DirectionRadians, float[] LaneOrder) : MpMessage, IScenarioReplayStateMessage;

// Elements and the Catastrophic Choice travel as indices into UmadP5CelestriadState's own fixed
// orders; -1 is "free"/"none". Tower indices index AllTowers, which is fixed for a run.
// TowerElementOrder carries the NE/S/NW sector permutation; null is the legacy fixed layout.
public sealed record UmadP5CelestriadAiReplayStateMessage(
    int[] DoubleElement, Dictionary<PartyRole, int> PlayerDebuffElement,
    int[][] SetActiveTowers, int[] AeroVariant, int[]? TowerElementOrder = null) : MpMessage, IScenarioReplayStateMessage;

// Who has what. The state's other fields are live SimCharacter handles the peer resolves from
// its own party, and LightPillarPlacement is host-only (the Ai never reads it).
public sealed record UltimateSuppressionAiReplayStateMessage(
    PartyRole LightPillar, PartyRole[] MistralSongs, PartyRole[] Eruptions,
    PartyRole Gaol, PartyRole FlamingCrush, int[] SuppressionSpotOrder) : MpMessage, IScenarioReplayStateMessage;

// InFirst is TopP6WaveCannon2Ai's entire read set.
public sealed record TopP6WaveCannon2AiReplayStateMessage(bool InFirst) : MpMessage, IScenarioReplayStateMessage;

// The whole state surface. GlitchType holds a Predicate (not JSON-friendly); it and
// OmegaAttack travel as a bool naming the static instance.
public sealed record TopP2PartySynergyAiReplayStateMessage(
    PartyRole[] Order, PartyRole[] Stacks, float NewNorthARadians, float NewNorthBRadians,
    float AttackDirRadians, bool GlitchIsFar, bool AttackMIsSword, bool AttackFIsStaff) : MpMessage, IScenarioReplayStateMessage;

// The subset TopP5SigmaAi reads; GlitchType/OmegaAttack/Rotation travel as bools naming the
// static instance (see TopP5SigmaState.FromNetworkReplay).
public sealed record TopP5SigmaAiReplayStateMessage(
    PartyRole[] Order, PartyRole[] DynamisTargets, PartyRole[] HelloWorldTargets, PartyRole[] HandBait,
    PartyRole[] HelloWorldJumpOrder,
    float NewNorthARadians, float NewNorthBRadians, bool TowerNorthFlipped, bool GlitchIsFar,
    bool SpinnerIsClockwise, bool OmegaFIsStaff, int FirstMissing, int SecondMissing) : MpMessage, IScenarioReplayStateMessage;

// The subset TopP5OmegaAi reads. MonitorSide travels as a bool; MonitorTargets is the host's
// already-resolved pick.
public sealed record TopP5OmegaAiReplayStateMessage(
    PartyRole[] HelloWorldTargets, PartyRole[] DoubleDynamicTargets, PartyRole[] MonitorTargets,
    PartyRole[] HelloWorld1JumpOrder, float[] AttackDirectionsRadians,
    OmegaAttack[] OmegaAttacks, float BettleSpawnDirectionRadians, bool FirstWaveCannonFront,
    bool MonitorIsLeft) : MpMessage, IScenarioReplayStateMessage;

// Resolved live at t=46s (a status-stack read + shuffle), so it follows the replay state.
public sealed record TopP5OmegaHelloWorld2UpdateMessage(PartyRole[] Roles) : MpMessage, IScenarioMidRunUpdateMessage;

// The subset TopP5DeltaAi reads; Side/NorthSouth/ArmRotation travel as bools. BeyondDefenseTarget is
// resolved at t=35.7s and follows in TopP5DeltaBeyondDefenseUpdateMessage.
public sealed record TopP5DeltaAiReplayStateMessage(
    PartyRole[] TetherOrder, uint[] FistColors, int PlayerMonitorIndex, bool PlayerMonitorSideIsLeft,
    bool OmegaMonitorSideIsLeft, bool EyeSpawnIsNorth, bool SwivelCannonSideIsLeft, bool[] ArmRotatesClockwise,
    PartyRole FarWorldRole, PartyRole NearWorldRole, int FarWorldTetherIndex) : MpMessage, IScenarioReplayStateMessage;

public sealed record TopP5DeltaBeyondDefenseUpdateMessage(PartyRole BeyondDefenseTarget) : MpMessage, IScenarioMidRunUpdateMessage;

// The four boss placements plus the three positions the Ai's live tie-break RNG resolved on
// the host, so a replayed Ai can't land on a different-but-valid safe spot.
public sealed record UltimatePredationAiReplayStateMessage(
    float GarudaX, float GarudaY, float GarudaZ, float GarudaRotation,
    float TitanX, float TitanY, float TitanZ, float TitanRotation,
    float IfritX, float IfritY, float IfritZ, float IfritRotation,
    float UltimaX, float UltimaY, float UltimaZ, float UltimaRotation,
    float SafeCardinalX, float SafeCardinalY, float SafeCardinalZ, float SafeCardinalRotation,
    float SafeFirstSetX, float SafeFirstSetY, float SafeFirstSetZ, float SafeFirstSetRotation,
    float SafeSecondSetX, float SafeSecondSetY, float SafeSecondSetZ, float SafeSecondSetRotation) : MpMessage, IScenarioReplayStateMessage;

// Peer -> host: an enemy debuff (Reprisal) applied locally; the peer's enemy doppels
// are cosmetic, so this is how the host's enemy gets the debuff. Enemies by host entity id.
public sealed record PeerAppliedEnemyStatusMessage(Guid PeerId, List<uint> Enemies, ushort StatusId, float Duration, ushort Param = 0) : MpMessage, IPeerMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid Pull { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Life { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long[]? Spawns { get; init; }
}

// Party counterpart, the peer's own role included: a peer's presses land only on its own
// client, and the host decides who lives from the statuses on its own copies.
public sealed record PeerAppliedRoleStatusMessage(Guid PeerId, List<PartyRole> Roles, ushort StatusId, float Duration, ushort Param = 0) : MpMessage, IPeerMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Guid Pull { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Life { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long[]? TargetLives { get; init; }
}

internal sealed record SeatInputsMessage(Guid Owner, Guid Pull, Guid Stream, int Serial, System.Text.Json.JsonElement[] Inputs) : MpMessage, IHostOnlyMessage, IUnsequencedMessage;
internal sealed record SeatChoicesMessage(Guid PeerId, Guid Pull, Guid Stream, int Serial, ulong Fingerprint, string[] Keys) : MpMessage, IPeerMessage, IUnsequencedMessage;

// Peer -> host: a step of this player's own action (IUserActions.Acted), which the host shows on
// the peer's seat for the rest of the party. Target names an actor as a GamePacket does.
public sealed record ActedMessage(Guid PeerId, PlayerActionStep Step, ActionType ActionType, uint ActionId, uint Target, float CastSeconds, Guid Pull = default, ushort Input = 0,
    float? GroundX = null, float? GroundY = null, float? GroundZ = null) : MpMessage, IPeerMessage
{
    internal System.Numerics.Vector3? Ground => GroundX is { } x && GroundY is { } y && GroundZ is { } z &&
        NetGuard.TryPosition(x, y, z, out var point) ? point : null;
    internal bool HasValidGround => (GroundX == null && GroundY == null && GroundZ == null) || Ground.HasValue;

    // The seat owner settled this action locally. The host shows it for the rest of the party
    // but applies only the owner-result message instead of pressing a host-side job model.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OwnerSettled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? UtilityTargetLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long UtilitySpawn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long UtilityCast { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? OwnerLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoomPreparationCue? Preparation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoomResurrectionCast? Resurrection { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoomVitalCast? Vital { get; init; }
}

public sealed record RoomPreparationCue(long Revision, long SourceLife, long TargetLife);
public sealed record RoomResurrectionCast(Guid Execution, long CasterLife, long Death);
public sealed record RoomVitalCast(Guid Execution, long CasterLife, long TargetLife, double Remaining);

// Peer -> host. One entry per owner-settled hit, heal or periodic result. Target uses the host's
// actor naming: PacketActor.Seat(role) for a party member or the host's enemy entity id.
// ExecutionId is the owner's result identity; repeated delivery applies once per pull.
public sealed record PeerCombatResultEntry(Guid ExecutionId, uint Target, uint Amount, uint AppliedDelta,
    uint HealthBefore, uint HealthAfter, uint ShieldAbsorbed, uint ShieldRemaining, bool Healing,
    bool Critical, bool Direct, bool Automatic = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SourceLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TargetLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TargetSpawn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EncounterGeneration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EyeGrant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ushort? RescueRecovery { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomPartyAction? PartyAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public uint FullRestoreMaximum { get; init; }
}

// Only direct, confirmed actions can feed another seat's source-owned resource
// window. Clocks are mapped into the common pull timeline by the sender.
public sealed record RoomPartyAction(Guid Receipt, PartyRole Caster, long Life, uint Job, uint Action, string Kind,
    uint Sequence, double ConfirmedAt, double AppliedAt);
public sealed record RoomIncomingHit(Guid Receipt, Guid Execution, uint Enemy, PartyRole Target, long Life,
    uint Action, uint Sequence, byte Index, uint Before, uint After, uint Maximum, uint Nominal, uint Absorbed,
    IncomingDamageType? Type, bool AbsorptionKnown, bool Periodic)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ResolvedAt { get; init; }
}
public sealed record RoomProtectionEvent(Guid Lease, Guid Execution, PartyRole Target, long Life, uint Action,
    uint Sequence, uint Before, uint After, uint Maximum, uint Nominal, PartyRole? Healer = null, uint FullRestoreMaximum = 0);
public sealed record RoomCombatFeedbackMessage(Guid Pull, List<RoomPartyAction> Actions, List<RoomIncomingHit> Hits)
    : MpMessage, IHostOnlyMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FruRoomPlan? Eden { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RoomProtectionEvent>? Protection { get; init; }
}

public sealed record PeerCombatResultMessage(Guid PeerId, Guid Pull, ushort Input, uint ActionId,
    List<PeerCombatResultEntry> Results) : MpMessage, IPeerMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PreparationRevision { get; init; }
}

// An older control revision cannot revoke or reclaim a newly assigned seat.
public sealed record PeerCombatOwnershipMessage(Guid PeerId, Guid Pull, bool OwnsJob, bool OwnsAi) : MpMessage, IPeerMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid SeatRevision { get; init; }
}

// Peer -> host: owner-applied status add/refresh/remove on a shared actor. Target and Source use
// the host's actor naming. Only the claimed source may publish its own grants.
public sealed record PeerStatusResultEntry(uint Target, uint Source, ushort StatusId, ushort Stacks,
    float RemainingTime, bool Hidden, bool Active)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SourceLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TargetLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TargetSpawn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? ProtectionLease { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ProtectionFailed { get; init; }
}

public sealed record PeerStatusResultMessage(Guid PeerId, Guid Pull, List<PeerStatusResultEntry> Changes) : MpMessage, IPeerMessage
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PreparationRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ShieldRevision { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RoomShieldLayer>? ShieldChanges { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomSeatViews? Views { get; init; }
}

public readonly record struct RoomShadowTarget(uint Actor, long Life);
public sealed record RoomSeatViews(long Revision, long Life, RoomGroundView[] Fields, RoomSummonView? Summon,
    uint PetAction = 0, uint Target = 0)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomShadowTarget[]? ShadowTargets { get; init; }
}

// The owner publishes grants and withdrawals. Only the host may confirm
// consumption. Both messages use the ordered stream, including on reconnect.
public sealed record RoomShieldStateMessage(Guid Pull, long Revision, List<RoomShieldLayer> Layers,
    List<RoomShieldLayer> Retired, List<RoomShieldBreak> Breaks) : MpMessage, IHostOnlyMessage;
