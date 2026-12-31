using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.SimObjects;

// Common base for anything in the simulated world that has a BattleChara behind it
public abstract class SimCharacter : ISimObject, IPositioned
{
    // createMotion gets the character itself, which a derived constructor can't hand its base.
    private protected SimCharacter(Coordinates coordinates, Func<SimCharacter, CharacterMotion> createMotion)
    {
        Coordinates = coordinates;
        Motion = createMotion(this);
        Casting = new SimCast(this, coordinates);
    }

    // Authoritative list of statuses for character. In-game status list can be be little different and it's ok by design.
    private readonly List<SimStatus> statusList = [];

    // Null once the character has no native object to stand for (despawned).
    internal abstract IBattleCharaProxy? Proxy { get; }

    // Slot zero can be claimed before the client's packet spawn has materialized.
    internal SimTether? TetherVfxOwner { get; set; }

    internal event Action<uint>? ActionBegan;
    internal void ObserveActionBegin(uint actionId) => ActionBegan?.Invoke(actionId);

    private protected CharacterMotion Motion { get; }
    internal SimulatedMotion? SimulatedWalk => Motion as SimulatedMotion;

    internal SimCast Casting { get; }

    protected readonly Coordinates Coordinates;

    public virtual bool IsActive => Proxy is { Exists: true };

    // True while the character is rooted by an in-progress action (cast bar up or
    // release animation still playing): an ordered walk holds in place until it ends.
    // Types that simulate casts (SimEnemy) override it.
    public virtual bool AnimationLock => false;

    private readonly Dictionary<object,Func<bool>> knockbackImmunity=[];
    public bool HasConfirmedKnockbackImmunity=>knockbackImmunity.Values.Any(read=>read());
    internal void RegisterKnockbackImmunity(object owner,Func<bool> read)=>knockbackImmunity[owner]=read;
    internal void UnregisterKnockbackImmunity(object owner)=>knockbackImmunity.Remove(owner);

    public GameObjectId GameObjectId => Proxy?.GameObjectId ?? default;
    public float HitboxRadius => Proxy?.HitboxRadius ?? 0f;
    public uint EntityId => Proxy?.EntityId ?? 0u;

    internal bool TimersHeld { get; private set; }
    internal byte? TimerHoldSlot => statusList.Find(static s => s.IsActive && s.HoldsOtherTimers &&
        !s.Hidden && s.Slot >= 0 && s.RemainingTime > 0) is { } hold ? (byte)hold.Slot : null;

    public virtual void Tick(float deltaSeconds)
    {
        TimersHeld = statusList.Exists(static s => s.IsActive && s.HoldsOtherTimers);
        statusList.Update(deltaSeconds);
        if (TimersHeld) statusListChanged = true;
        FlushStatusList();
        ResurrectionOffer?.Tick();
        Casting.Tick(deltaSeconds);
        var expedience = this is SimPartyNpc or SimPlayer && statusList.Exists(static s => s.IsActive && s.StatusId == 2712);
        Motion.Tick(deltaSeconds, new MotionGates(this.IsAlive(), MovementLocked, AnimationLock || CastMovePauseRemaining > 0,
            LimitSprintSpeed && !expedience && !HasStatus(50) ? AnoMech.Core.Game.Ai.AiManager.RunSpeed : float.PositiveInfinity,
            expedience));
        if (this is SimPartyNpc && ClientPosition is { } displayed)
        {
            if (stationaryOrigin == null || Vector3.DistanceSquared(displayed, stationaryOrigin.Value) > .0025f)
            {
                stationaryOrigin = displayed;
                stationarySeconds = 0;
            }
            else stationarySeconds += deltaSeconds;
        }
        CastMovePauseRemaining = MathF.Max(0, CastMovePauseRemaining - deltaSeconds);
        confusedChaseHold = MathF.Max(0f, confusedChaseHold - deltaSeconds);
    }

    private float confusedChaseHold;

    // A confused character (ActorControl.Confused) chases its nearest ally; this stands the chase
    // still for a while, as a mechanic's own pause. A forced move in flight holds it too.
    public void HoldConfusedChase(float seconds) => confusedChaseHold = MathF.Max(confusedChaseHold, seconds);

    internal bool ConfusedChaseHeld => confusedChaseHold > 0f || Motion.IsForcedMoving;


    public virtual void Despawn()
    {
        knockbackImmunity.Clear();
        EndVitalOwner();
        EndStatuses(null);
        Motion.Clear();
    }

    // Set by whoever seats or spawns the character in a world.
    internal SimEvents? SimEvents { get; set; }

    private void EndStatuses(StatusLossReason? reason)
    {
        foreach (var status in statusList)
            if (reason != StatusLossReason.Died || !status.SurvivesDeath) status.End(reason);
        if (reason == StatusLossReason.Died) statusList.RemoveAll(status => !status.IsActive);
        else statusList.Clear();
        if (exactShieldOwner != null)
        {
            exactShieldOwner = null;
            exactShieldAmount = null;
            statusListChanged = true;
        }
    }

    // -------------------------
    // Location Subsystem
    // -------------------------

    // What mechanics and the AI read, like the server's position; CharacterMotion says where each
    // kind of character gets it.
    public Vector3 Position => Motion.Position;
    internal Vector3? ClientPosition => Proxy is { Exists: true } actor ? Coordinates.ToLocal(actor.Position) : null;
    internal bool IsForcedMoving => Motion.IsForcedMoving;
    public float Rotation => Motion.Rotation;

    // Yalms (XZ) between Position and the model at the start of the last tick.
    public float ModelDivergence => Motion.ModelDivergence;
    public float MaxModelDivergence => Motion.MaxModelDivergence;

    // Teleport: an ActorSetPos.
    public void SetPosition(Vector3 position)
    {
        Motion.SetPosition(position);
        if (this is SimEnemy enemy && SimEvents?.Raidboss is { Enabled: true } log) log.SceneActor(enemy, false);
    }
    public void SetPosition(Placement placement)
    {
        Motion.SetPlacement(placement);
        if (this is SimEnemy enemy && SimEvents?.Raidboss is { Enabled: true } log) log.SceneActor(enemy, false);
    }
    public void SetRotation(float rotation) => Motion.SetPlacement(new Placement(Position, rotation));

    public void TurnTo(float rotation)
    {
        if (!AiNavigationDisabled) Motion.TurnTo(rotation);
    }
    public void Face(Vector3? target)
    {
        if (!AiNavigationDisabled && target is { } t) Motion.Face(t);
    }
    public void Face(IPositioned? target) => Face(target?.Position);

    // While a status locks movement only forced moves run (a forced Follow included); an AI order
    // is dropped, not deferred.
    public void MoveTo(Vector3 target, float speed = 6f, float? finalRotation = null)
    {
        if (this.IsAlive() && !MovementLocked && !AiNavigationDisabled)
        {
            ClearCastMove();
            Motion.MoveTo(target, speed, finalRotation);
        }
    }
    public void MoveTo(Placement p) => MoveTo(p.Position);
    public void MovePreciselyTo(Vector3 target, float speed = 6f, float tolerance = .05f)
    {
        if (!float.IsFinite(tolerance) || tolerance <= 0 || tolerance > .4f) throw new ArgumentOutOfRangeException(nameof(tolerance));
        if (this.IsAlive() && !MovementLocked && !AiNavigationDisabled)
        {
            ClearCastMove();
            Motion.MovePreciselyTo(target, speed, tolerance);
        }
    }
    private void ClearCastMove()
    {
        CastMoveDeadline = null;
        CastMovePauseRemaining = 0;
    }

    public void StopMoving()
    {
        ClearCastMove();
        Motion.Stop();
    }

    public void Intercept(SimTether? tether, float margin = 3f)
    {
        if (!MovementLocked && !AiNavigationDisabled) Motion.Intercept(tether, margin);
    }
    public bool IsIntercepting => Motion.IsIntercepting;
    public Vector3? MoveDestination => Motion.Destination;
    // World time at which the party AI will start this character's next scripted move (set when a move with an
    // arrival time is scheduled to leave as late as possible, cleared when it starts). Bots read it so a hard cast that
    // would not finish before it is not started: the move cancels the cast and the hit is lost (BLM P7: 41 Fire IV
    // casts, 31 hits; game run 2026-11-14 23:48).
    public float? PlannedDepartureAt { get; set; }
    internal bool LimitSprintSpeed { get; set; }
    internal float? CastMoveDeadline { get; set; }
    internal float CastMoveSpeed { get; set; }
    internal float CastMovePauseRemaining { get; set; }
    // The player navigator may retain its destination after arrival. Dragonsong uses a half-yalm
    // tolerance for that seat. A simulated NPC drops its order at its actual arrival tolerance.
    internal bool NeedsCastTravel => this is SimPlayer ? HasTravelToDestination : MoveDestination.HasValue;
    internal bool HasTravelToDestination => MoveDestination is { } to &&
        Vector2.DistanceSquared(new(to.X, to.Z), new(Position.X, Position.Z)) > .25f;

    internal float CastMoveBudget(float now)
        => CastMoveDeadline is { } deadline && MoveDestination is { } destination && CastMoveSpeed > 0 && !Motion.IsForcedMoving
            ? MathF.Max(0, deadline - now - Vector3.Distance(Position, destination) / CastMoveSpeed - .25f) : 0;
    internal bool CastFitsBeforeDeparture(float now, float castSeconds) =>
        PlannedDepartureAt is not { } departure || now + castSeconds - Plugin.Config.CastInterruptThreshold <= departure;

    private Vector3? stationaryOrigin;
    private float stationarySeconds;

    internal bool ReadyForLeyLines(float now)
    {
        if (IsForcedMoving || NeedsCastTravel || ClientPosition is not { } displayed) return false;
        if (PlannedDepartureAt is { } departure && departure <= now + Combat.CombatDsrLeyLinesRules.ApplicationDelay) return false;
        return this is not SimPartyNpc || HasStationarySample(displayed);
    }

    internal bool HasStationarySample(Vector3 displayed) => stationaryOrigin is { } origin &&
        stationarySeconds >= ModelSync.SendInterval && Vector3.DistanceSquared(displayed, origin) <= .0025f;

    internal bool ReadyForStationaryCast(float now, float castSeconds)
    {
        if (castSeconds <= 0) return true;
        if (Motion.IsForcedMoving || !CastFitsBeforeDeparture(now, castSeconds)) return false;
        if (ClientPosition is not { } displayed) return false;
        if (MoveDestination is { } target)
        {
            if (CastMoveDeadline is not { } deadline || CastMoveSpeed <= 0 || Motion is not SimulatedMotion walk) return false;
            var stationary = MathF.Max(0, castSeconds - Plugin.Config.CastInterruptThreshold);
            var travel = Vector3.Distance(displayed, target) / CastMoveSpeed;
            if (now + stationary + travel + .25f > deadline) return false;
            walk.StopAtDisplayedPosition(displayed);
            CastMovePauseRemaining = stationary;
            return true;
        }
        return Vector3.DistanceSquared(displayed, Position) <= .0025f || HasStationarySample(displayed);
    }

    internal bool TryPauseNavigationForCast(float now, float castSeconds)
    {
        var stationary = MathF.Max(0, castSeconds - Plugin.Config.CastInterruptThreshold);
        if (stationary > CastMoveBudget(now)) return false;
        CastMovePauseRemaining = stationary;
        return true;
    }
    internal bool PracticeProtected => Plugin.Game is { } game &&
        (this is ISimPartyMember member && game.Mode is SessionMode.Host or SessionMode.Peer &&
         Plugin.Multiplayer is { InSession: true } room
            ? room.Session.Protects(member.Role)
            : game.GodMode && (this is ISimPartyMember || this is SimEnemy { SpawnConfig.ProtectWithParty: true }));
    private bool AiNavigationDisabled => this is SimPartyNpc { NavigationEnabled: false };

    // An AI order; a mechanic that takes control uses ForceFollow. A null or dead target releases it.
    public void Follow(SimCharacter? target = null, float speed = 6f)
    {
        if ((MovementLocked || AiNavigationDisabled) && target.IsAlive()) return;
        Motion.Follow(target, speed);
    }

    // Forced movement says what the mechanic does; the motion sends what retail shows for this kind
    // of character. Each call below names the replay packets it stands for and what the sim sends:
    // the local player gets the packet retail sends the pushed player; a bot gets what a replay shows
    // for another player, ActorMoves its own client reports (flag 0x08 on a slide). A KO'd character
    // isn't moved.

    // Replay: ActionEffect entry 0x1F on the target, value = Knockback row; for a Direction 6 row
    // also ActorControlSelf 0xE1 to the pushed player; for an NPC, the NPC knockback packet. Usually
    // reached through an EnemyAction's Knockback(knockbackId) effect, which also puts the entry in
    // the ActionEffect.
    // Sim: player - nothing (the client slides itself from the entry), or 0xE1 for Direction 6;
    // bot - ActorMove slide with flag 0x08; NPC - the NPC knockback packet.
    public void Knockback(Vector3 source, uint knockbackRow) => Knockback(source, knockbackRow, false);

    internal void Knockback(Vector3 source, uint knockbackRow, bool keepInPractice)
    {
        if (Natives.Data.Knockback(knockbackRow) is { } row)
            Force(new ForcedMove.Knockback(source, row) { KeepInPractice = keepInPractice });
    }

    // Replay: ActorControlSelf 0xE1 to the pushed player with no Knockback entry in the
    // ActionEffect; p1 heading, p2 distance x10000, p3 duration x10000. Away from a caster through
    // an EnemyAction's Push(distance, speed) effect (UMAD Vacuum Wave).
    // Sim: player - 0xE1; bot - ActorMove slide with flag 0x08; NPC - the NPC knockback packet.
    public void Push(float heading, float distance, float durationSeconds)
        => Push(heading, distance, durationSeconds, keepInPractice: false);

    internal void Push(float heading, float distance, float durationSeconds, bool keepInPractice)
        => Force(new ForcedMove.Push(heading, distance, durationSeconds) { KeepInPractice = keepInPractice });

    public void Push(Vector3 source, float distance, float durationSeconds, bool keepInPractice = false)
        => Force(new ForcedMove.PushAway(source, distance, durationSeconds) { KeepInPractice = keepInPractice });

    // Replay: ActorControl 0xF1 on the carried character, p1/p2 the quantized destination (UMAD P1
    // arrows); chained carries ~1s apart, each after the first following 0xE5 WarpEnd.
    // Sim: 0xF1 for player and bot alike; no ActorMove while it plays.
    public void CarryTo(Vector3 destination, ushort? timeline = null, bool keepInPractice = false)
        => Force(new ForcedMove.Carry(destination, timeline) { KeepInPractice = keepInPractice });

    internal void RewindTo(Vector3 destination, ushort timeline)
        => CarryTo(destination, timeline, keepInPractice: true);

    // The local client receives the attract entry on the action; bots also need their simulated trajectory.
    internal void ApplyAttract(Vector3 destination, float speed) => Force(new ForcedMove.Attract(destination, speed));

    internal void ForceMarchTo(Vector3 destination, float durationSeconds)
        => Force(new ForcedMove.March(destination, durationSeconds) { KeepInPractice = true });

    // Replay (FRU P2 Frost Armor): ActorControl 0xDF on every sliding player, p1/p2 the quantized
    // destination and the slide's heading, p4 ActionTimeline icefloor_short.
    // Sim: 0xDF for player and bot alike; no ActorMove while it plays.
    public void IceSlideTo(Vector3 destination, float durationSeconds) => Force(new ForcedMove.IceSlide(destination, durationSeconds));

    // A mechanic's snap, which a remote player's own client has to make; SetPosition is the
    // engine-side one. Replay and sim: ActorSetPos.
    public void TeleportTo(Placement placement) => Force(new ForcedMove.Teleport(placement));

    internal void MoveBySkill(Placement landing, uint action)
    {
        if (ForcedMove.Skill.Frames(action).Length > 0)
            Force(new ForcedMove.Skill(landing, action) { KeepInPractice = true });
    }

    // Replay (UMAD P1 Confusion): the confused player's own movement, nothing that names the
    // target. Live, never in a replay: forced-move end + follow {target, 1} to the confused player
    // about every 0.1s, which only turns them; what walks them in retail is UNVERIFIED. A null or
    // dead target releases it, which always applies.
    // Sim: player - forced-move end + approach {range, target}, which the client walks itself;
    // bot - ActorMoves of the navigator's chase.
    public void ForceFollow(SimCharacter? target, float speed = 6f)
    {
        if (target is null || this.IsAlive())
            Motion.Force(new ForcedMove.Follow(target.IsAlive() ? target : null, speed));
    }

    private void Force(ForcedMove move)
    {
        if (ResurrectionActionLocked && move is ForcedMove.Knockback or ForcedMove.Push or ForcedMove.PushAway) return;
        if (this.IsAlive()) Motion.Force(move);
    }

    internal bool WalksWith(INavigated walker) => ReferenceEquals(Motion, walker);


    public void AttachLockonVfx(uint lockonId, string? personalMarker = null)
    {
        ActorControl.HeadMarker(lockonId);
        if (SimEvents?.Raidboss is { Enabled: true } log) log.Marker(this, lockonId);
        if (personalMarker != null && this is SimPlayer player) player.Teaching?.PersonalMarker(personalMarker);
    }

    // FIXME: minor, keep track of tethers and slots attached to character
    public bool HasTetherInSlot0(ushort tetherId)
        => Proxy is { Exists: true } chara && chara.GetTetherId(0) == tetherId;

    // -------------------------
    // Status Subsystem
    // -------------------------

    // sourceObject distinguishes independent same-id instances (UMAD P1 Tele-portent applies
    // the same id twice with separate expiries). broadcastAddEvent false leaves a new status's
    // gain flytext to the caller, e.g. an ActionEffect's status entry. hidden keeps a new status out
    // of the status list until SimStatus.Reveal; refreshing one the client already shows ignores it.
    public SimStatus? AddStatus(ushort statusId, float duration = 0f, int stacks = 1, bool overrideStacks = false, GameObjectId sourceObject = default, bool broadcastAddEvent = true, bool hidden = false)
        => AddStatus(statusId, duration, stacks, overrideStacks, sourceObject, broadcastAddEvent, hidden, appliedBy: null);

    // appliedBy: the action whose effect applies it, for StatusAdded.
    internal SimStatus? AddStatus(ushort statusId, float duration, int stacks, bool overrideStacks, GameObjectId sourceObject, bool broadcastAddEvent,
        bool hidden, (EnemyAction Action, SimCharacter Caster)? appliedBy)
    {
        if (PracticeProtected && IsControlStatus(statusId)) return null;
        if (!hidden && stacks > 0 && this is ISimPartyMember && CombatReleasedUtility.ConsumePaean(this, statusId))
            return null;
        Core.DiagnosticLog.Info($"[SimCharacter] AddStatus: {DiagnosticName} gets status {statusId} (duration={duration:F1}, stacks={stacks}, overrideStacks={overrideStacks}, source=0x{sourceObject.ObjectId:X}).");
        if (FindStatus(statusId, sourceObject) is {} status)
        {
            var previous = status.Stacks;
            // overrideStacks: stacks is the absolute target; otherwise it's a
            // relative delta (negative consumes stacks).
            int delta = overrideStacks ? stacks - status.Stacks : stacks;
            // Reapplying refreshes a status; it gains stacks only up to the sheet's MaxStacks.
            if (!overrideStacks && delta > 0 && Natives.Data.Status(statusId) is { } row)
                delta = Math.Clamp(Math.Max((int)row.MaxStacks, 1) - status.Stacks, 0, delta);
            status.Reapply(duration, delta);
            if (status.Stacks == 0)
            {
                status.Despawn();   // last stack consumed → remove the status
                return null;
            }
            if (status.Slot >= 0 && !status.Hidden) statusListChanged = true;
            // Consuming a stack or holding an override where it is applies nothing.
            if (overrideStacks ? status.Stacks > previous : stacks > 0) RaiseStatusAdded(status, previous, appliedBy);
            return status;
        }

        // No existing status: a non-positive request has nothing to remove.
        if (stacks <= 0) return null;
        var added = SpawnStatus(statusId, duration, (ushort)stacks, sourceObject, broadcastAddEvent, hidden);
        RaiseStatusAdded(added, 0, appliedBy);
        return added;
    }

    private void RaiseStatusAdded(SimStatus status, ushort previousStacks, (EnemyAction Action, SimCharacter Caster)? appliedBy)
    {
        if (SimEvents?.Raidboss is { Enabled: true } log) log.Status(this, status, true, appliedBy?.Caster);
        SimEvents?.Raise(new StatusAdded(this, status.StatusId, status.Stacks, previousStacks, appliedBy?.Action, appliedBy?.Caster));
    }

    // For logging: the party role when available, else the type name.
    private string DiagnosticName => (this as ISimPartyMember)?.Role.ToString() ?? GetType().Name;

    public SimStatus? AddStatusParam(ushort statusId, int param, float duration = 0f)
    {
        if (PracticeProtected && IsControlStatus(statusId)) return null;
        if (this is ISimPartyMember && CombatReleasedUtility.ConsumePaean(this, statusId)) return null;
        var added = SpawnStatus(statusId, duration, (ushort)param, default, broadcastAddEvent: true, hidden: false);
        RaiseStatusAdded(added, 0, appliedBy: null);
        return added;
    }

    // A status as the server grants it from an action: the caster is its source, Param carries the
    // status's own value (0 for most), and reapplying refreshes it in place.
    internal SimStatus? GrantFrom(ushort statusId, float duration, ushort param, GameObjectId source, bool hidden = false)
    {
        if (PracticeProtected && IsControlStatus(statusId)) return null;
        if (!hidden && this is ISimPartyMember && CombatReleasedUtility.ConsumePaean(this, statusId)) return null;
        if (FindStatus(statusId, source) is { } existing)
        {
            var previous = existing.Stacks;
            existing.Reapply(duration, param - existing.Stacks);
            if (!hidden) existing.Reveal();
            if (existing.Slot >= 0 && !existing.Hidden) statusListChanged = true;
            RaiseStatusAdded(existing, previous, appliedBy: null);
            return existing;
        }
        var added = SpawnStatus(statusId, duration, param, source, broadcastAddEvent: true, hidden: hidden);
        RaiseStatusAdded(added, 0, appliedBy: null);
        return added;
    }

    // One the spawn packet already carried: tracked like any other, with nothing sent for it.
    internal void AdoptSpawnStatus(ushort statusId, ushort param)
        => statusList.Add(new SimStatus(this, statusId, 0f, param, default, FreeStatusSlot(statusId), hidden: false));

    // Replay already delivered the host's native list. Make foreign party
    // grants visible to the combat model without another native slot, gain,
    // loss, combat log event or outgoing grant.
    internal void ObserveRoomStatuses(IReadOnlyDictionary<(ushort Id, GameObjectId Source), (StatusSlot Slot, long? Life)> observed)
    {
        foreach (var status in statusList)
            if (status.RoomObservation && status.IsActive && !observed.ContainsKey((status.StatusId, status.SourceObject)))
                status.End(null);
        foreach (var ((id, source), (slot, life)) in observed)
        {
            if (FindStatus(id, source) is not { } old)
                statusList.Add(new SimStatus(this, id, slot.RemainingTime, slot.Param, source, -1, false)
                    { RoomObservation = true, RoomProviderLife = life });
            else if (old.RoomObservation && (old.Stacks != slot.Param || old.RoomProviderLife != life ||
                Math.Abs(old.RemainingTime - slot.RemainingTime) > .2f))
                old.UpdateRoomObservation(slot.RemainingTime, slot.Param, life);
        }
    }

    private SimStatus SpawnStatus(ushort statusId, float duration, ushort param, GameObjectId sourceObject, bool broadcastAddEvent, bool hidden)
    {
        // Feint has one owner per enemy. Retire the old grant so its model cannot restore it on the next tick.
        if (statusId == 1195 && this is SimEnemy)
            foreach (var previous in statusList.Where(s => s.IsActive && s.StatusId == statusId && s.SourceObject != sourceObject).ToArray())
                previous.Despawn();
        var status = new SimStatus(this, statusId, duration, param, sourceObject, FreeStatusSlot(statusId), hidden);
        statusList.Add(status);
        if (status.Slot < 0 || hidden) return status;
        statusListChanged = true;
        if (broadcastAddEvent) unannouncedGains.Add(status);
        return status;
    }

    private const int StatusSlots = 60;

    // The lowest free slot, as the server fills them. Ids without a sheet row get none: the party
    // list and nameplates look the row up.
    private int FreeStatusSlot(ushort statusId)
    {
        if (SimOnlyStatus.Is(statusId) || Natives.Data.Status(statusId) is null) return -1;
        ulong occupied = 0;
        foreach (var status in statusList)
            if (status.IsActive && (uint)status.Slot < StatusSlots)
                occupied |= 1UL << status.Slot;
        var first = BitOperations.TrailingZeroCount(~occupied);
        return first < StatusSlots ? first : -1;
    }

    private bool statusListChanged;
    private readonly List<SimStatus> unannouncedGains = [];

    internal void StatusListChanged() => statusListChanged = true;
    internal void FlushPendingStatuses() => FlushStatusList();

    // Once per tick, however many statuses changed. A status removed and re-added within one tick
    // keeps its slot, so the client sees a refresh and doesn't replay the gain effects.
    private void FlushStatusList()
    {
        if (statusListChanged) SendStatusList(Proxy?.Health ?? 0, Proxy?.Mana ?? 0);
        foreach (var status in unannouncedGains)
            if (status.IsActive)
                ActorControl.GainEffect(status.StatusId, status.Stacks);
        unannouncedGains.Clear();
    }

    private void SendStatusList(uint health, uint mana, CombatVitalWrite? vital = null)
    {
        statusListChanged = false;
        if (Proxy is not { } chara) return;
        var (slots, shield) = CaptureStatusList(vital?.Maximum ?? chara.MaxHealth);
        if(vital!=null)
        {
            if(chara is not ICombatVitalState writer)throw new InvalidOperationException("Typed native vital transport unavailable.");
            if(!writer.TryWriteVitalState(vital,slots,mana,shield,out var reason))throw new InvalidOperationException("Vital native write failed: "+reason);
        }
        else chara.ReceiveStatusList(slots, health, mana, shield);
    }

    // A room checkpoint reads the same visible slots without flushing pending
    // gains, writing the native, or consuming a maximum-HP transition.
    internal (StatusSlot[] Slots, byte Shield) CaptureStatusList(uint maximum)
    {
        var slots = new StatusSlot[StatusSlots];
        foreach (var status in statusList)
            if (status.IsActive && status.Slot >= 0 && !status.Hidden)
                slots[status.Slot] = new StatusSlot(status.StatusId, status.Stacks, status.RemainingTime, (status.ShownSource ?? status.SourceObject).ObjectId);
        var shield = exactShieldAmount != null
            ? ExactShieldDisplayPercent(exactShieldAmount(), maximum)
            : (byte)Math.Clamp(Mitigation.ShieldFraction(statusList.Where(s => s.IsActive).Select(s => s.StatusId)) * 100f, 0f, 100f);
        return (slots, shield);
    }

    private readonly Dictionary<object, Action> lifeCleanups = [];
    private object? vitalOwner;
    private Action? retireVitals;
    private uint? vitalBaselineMaxHealth;

    internal void SetVitalOwner(object owner, Action retire, uint? baseline = null)
    {
        if (vitalOwner != null && !ReferenceEquals(vitalOwner, owner))
            throw new InvalidOperationException("Another vital lease owns this actor.");
        vitalOwner = owner;
        retireVitals = retire;
        if (baseline.HasValue) vitalBaselineMaxHealth = baseline.Value;
    }

    internal void ClearVitalOwner(object owner)
    {
        if (!ReferenceEquals(vitalOwner, owner)) return;
        vitalOwner = null;
        retireVitals = null;
        vitalBaselineMaxHealth = null;
    }

    internal void RegisterLifeCleanup(object owner, Action cleanup)
    {
        if (!lifeCleanups.TryAdd(owner, cleanup))
            throw new InvalidOperationException("Life cleanup owner already registered");
    }

    internal void UnregisterLifeCleanup(object owner) => lifeCleanups.Remove(owner);

    private void EndVitalOwner()
    {
        if (lifeCleanups.Count > 0)
        {
            var cleanup = new CleanupSteps();
            foreach (var release in lifeCleanups.Values.ToArray())
                cleanup.Run(release, release.Method.Name);
            cleanup.ThrowIfFailed();
        }
        retireVitals?.Invoke();
        vitalBaselineMaxHealth = null;
    }

    internal void ApplyVitalWrite(CombatVitalWrite write)
    {
        if(Proxy is not{Exists:true} proxy||proxy.EntityId!=write.Identity.EntityId||proxy.GameObjectId.Id!=write.Identity.GameObjectId||proxy.Health!=write.ExpectedHealth||proxy.MaxHealth!=write.ExpectedMaximum)throw new InvalidOperationException("Vital compare-and-swap owner changed.");
        vitalBaselineMaxHealth=write.Release?null:write.BaselineMaximum;
        SendStatusList(write.Health,proxy.Mana,write);
    }
    private object? exactShieldOwner;
    private Func<uint>? exactShieldAmount;
    internal uint ConfirmedShieldHp => exactShieldAmount?.Invoke() ?? 0;
    internal static byte ExactShieldDisplayPercent(uint amount, uint maximum) => maximum == 0 ? (byte)0 :
        (byte)Math.Min(100UL, (ulong)amount * 100 / maximum);
    internal void SetExactShieldDisplay(object owner, Func<uint> amount)
    { exactShieldOwner = owner; exactShieldAmount = amount; statusListChanged = true; }
    internal void ClearExactShieldDisplay(object owner)
    { if (ReferenceEquals(exactShieldOwner, owner)) { exactShieldOwner = null; exactShieldAmount = null; statusListChanged = true; } }
    internal void RefreshExactShieldDisplay(object owner)
    { if (ReferenceEquals(exactShieldOwner, owner) && Proxy is { Exists: true } proxy) SendStatusList(proxy.Health, proxy.Mana); }

    // Presentation-only actors have no numerical HP owner. A capped enemy must advance by damage.
    internal void SetHpFraction(float fraction)
    {
        if (this is not SimEnemy { SpawnConfig.MaxHealth: null, HealthFloor: 0 } ||
            Proxy is not { Exists: true, MaxHealth: > 0 } actor || Dead || !float.IsFinite(fraction)) return;
        SendStatusList(Math.Clamp((uint)(actor.MaxHealth * Math.Clamp(fraction, 0f, 1f)), 1u, actor.MaxHealth), actor.Mana);
    }

    public uint Health => Proxy?.Health ?? 0;
    public uint MaxHealth => Proxy?.MaxHealth ?? 0;
    internal uint BaseMaxHealth => vitalBaselineMaxHealth is > 0 and var baseline ? baseline : MaxHealth;

    // A hostile split transfers current HP to a new actor. It is not a hit, a heal or party threat.
    internal uint SplitCurrentHealth()
    {
        if (this is not SimEnemy { IsActive: true, Targetable: true, SpawnConfig.IsHostile: true, HealthFloor: 1 } ||
            Dead || Proxy is not { Exists: true, Health: >= 4 } actor) return 0;
        var entity = actor.EntityId;
        var amount = actor.Health / 2;
        var retained = actor.Health - amount;
        SendStatusList(retained, actor.Mana);
        return ReferenceEquals(Proxy, actor) && actor.Exists && actor.EntityId == entity && actor.Health == retained ? amount : 0;
    }

    // Publish the HP cost with the new status. This is neither damage nor healing and consumes no shields.
    internal void ApplySuperbolideCost()
    {
        if (this is not ISimPartyMember || Dead || Proxy is not { Exists: true, ClassJob: 37, Health: > 0, MaxHealth: > 0 } actor)
            throw new InvalidOperationException("Superbolide requires its living Gunbreaker.");
        var maximum = actor.MaxHealth;
        var health = Math.Min(actor.Health, maximum - maximum / 2);
        SendStatusList(health, actor.Mana);
        if (!ReferenceEquals(Proxy, actor) || !actor.Exists || actor.Health != health || actor.MaxHealth != maximum)
            throw new InvalidOperationException("Superbolide HP readback failed.");
    }

    internal void PayPracticeHealth(uint before, uint cost)
    {
        if (this is not SimPlayer || Dead || cost >= before || Proxy is not { Exists: true, ClassJob: 32 } actor ||
            actor.Health != before || !ReferenceEquals(Plugin.Game?.World?.Party.Player, this))
            throw new InvalidOperationException("Practice HP cost requires its living Dark Knight.");
        var maximum = actor.MaxHealth;
        SendStatusList(before - cost, actor.Mana);
        if (!ReferenceEquals(Proxy, actor) || !actor.Exists || actor.Health != before - cost || actor.MaxHealth != maximum)
            throw new InvalidOperationException("Practice HP cost readback failed.");
    }

    public uint ApplyDamage(uint amount, uint actionId, string? explanation = null, SimCharacter? source = null, Guid? executionId = null)
        => ApplyDamageCore(amount, actionId, explanation, source, executionId, false);

    internal uint ApplyDamageCore(uint amount, uint actionId, string? explanation, SimCharacter? source, Guid? executionId, bool bypassResurrection)
    {
        var world = Plugin.Game?.World;
        bool Owned(SimCharacter actor) => world != null && (world.Party.AllMembers().Any(a => ReferenceEquals(a, actor)) || world.Children.Any(a => ReferenceEquals(a, actor)));
        if (world?.Map.IsInInstance != true || !Owned(this) || Dead || Proxy is not { Exists: true } chara ||
            PracticeProtected || ResurrectionActionLocked && !bypassResurrection) return 0;
        if (source != null && (!Owned(source) || source.Proxy is not { Exists: true })) return 0;
        var before = chara.Health;
        var floor = this is SimEnemy { HealthFloor: var held } ? Math.Min(before, held) : 0u;
        var taken = Math.Min(before - floor, amount);
        if (taken == 0) return 0;
        var remaining = before - taken;
        var identity = new DamageActorIdentity(this, chara.EntityId, chara.GameObjectId.Id);
        var sourceIdentity = source?.Proxy is { } sourceProxy ? new DamageActorIdentity(source!, sourceProxy.EntityId, sourceProxy.GameObjectId.Id) : null;
        var statuses = Array.AsReadOnly(statusList.Where(s => s.IsActive).Select(s => s.StatusId).ToArray());
        var context = world.DamageContext;
        SendStatusList(remaining, chara.Mana);
        if (!ReferenceEquals(Proxy, chara) || !chara.Exists || chara.EntityId != identity.EntityId || chara.GameObjectId.Id != identity.GameObjectId
            || chara.Health != remaining || !Owned(this)) return 0;
        // This confirms the synchronous HP write/readback, not a later EffectResult acknowledgement.
        if (this is SimEnemy { SpawnConfig.IsHostile: true } hostile && source is ISimPartyMember partySource && source.Proxy is { } partyProxy)
        {
            // A party limit break cannot recur at the cadence of ordinary hits.
            // Its HP discontinuity starts a fresh rate sample on the next hit.
            var limitBreak = AnoMech.Core.UserActions.LimitBreakHandler.IsDamageLimitBreak(actionId);
            if (!limitBreak)
            {
                hostile.ObservePartyDamage(context, world.Events.Elapsed, before, remaining);
                world.SimEvents.Threat.Damage(world, hostile, source, taken);
            }
            world.SimEvents.Meter.Add((int)partySource.Role, partyProxy.ClassJob, source is SimPlayer,
                limitBreak,
                taken, world.Events.Elapsed, actionId, chara.EntityId);
        }
        SimEvents?.Raise(new DamageApplied(executionId, actionId, sourceIdentity, identity, before, remaining, taken, statuses, context));
        if (remaining == 0 && taken > 0)
        {
            if (this is SimEnemy enemy) enemy.OnHealthDepleted();
            else if (bypassResurrection && this is ISimPartyMember member && Plugin.Game is { } game)
                game.KillFromResurrectionBypass(member, actionId);
            else this.Die(actionId, explanation);
        }
        return taken;
    }

    public uint ApplyHealing(uint amount)
    {
        if (Plugin.Game?.World.Map.IsInInstance != true || Dead || Proxy is not { Exists: true } chara || chara.Health == 0) return 0;
        var healed = Math.Min(amount, chara.MaxHealth - Math.Min(chara.Health, chara.MaxHealth));
        SendStatusList(chara.Health + healed, chara.Mana);
        return healed;
    }

    public bool TrySpendMana(uint amount)
    {
        var world = Plugin.Game?.World;
        if (world?.Map.IsInInstance != true || !world.Party.AllMembers().Any(a => ReferenceEquals(a, this)) && !world.Children.Any(a => ReferenceEquals(a, this))
            || Dead || Proxy is not { Exists: true } chara || chara.Mana < amount) return false;
        if (amount == 0) return true;
        var entityId = chara.EntityId;
        var expected = chara.Mana - amount;
        SendStatusList(chara.Health, expected);
        return Proxy is { Exists: true } current && current.EntityId == entityId && current.Mana == expected;
    }

    public uint RestoreMana(uint amount)
    {
        var world = Plugin.Game?.World;
        if (world?.Map.IsInInstance != true || !world.Party.AllMembers().Any(a => ReferenceEquals(a, this)) && !world.Children.Any(a => ReferenceEquals(a, this))
            || Dead || Proxy is not { Exists: true } chara || chara.Mana > chara.MaxMana) return 0;
        var restored = Math.Min(amount, chara.MaxMana - chara.Mana);
        if (restored == 0) return 0;
        var entityId = chara.EntityId;
        var expected = chara.Mana + restored;
        SendStatusList(chara.Health, expected);
        return Proxy is { Exists: true } current && current.EntityId == entityId && current.Mana == expected ? restored : 0;
    }

    public void RemoveStatus(ushort statusId)
    {
        RemoveStatus(statusId, default);
    }

    // Source-aware: an id the character holds twice (two appliers) needs the right one named.
    public void RemoveStatus(ushort statusId, GameObjectId sourceObject)
    {
        if (FindStatus(statusId, sourceObject) is not {} status) return;
        Core.DiagnosticLog.Info($"[SimCharacter] RemoveStatus: {DiagnosticName} loses status {statusId}.");
        status.Despawn();
    }

    public SimStatus? FindStatus(ushort statusId, GameObjectId sourceObject = default)
    {
        foreach (var status in statusList)
        {
            if (status.IsActive && status.StatusId == statusId && status.SourceObject == sourceObject)
                return status;
        }
        return null;
    }

    public bool ShowsStatus(ushort statusId) => FindStatus(statusId) is { Hidden: false };
    public bool HasStatus(ushort statusId) => FindStatus(statusId) != null;

    internal bool HasStatusFromAnySource(ushort statusId)
    {
        foreach (var status in statusList)
            if (status.IsActive && status.StatusId == statusId) return true;
        return false;
    }

    public IReadOnlyList<(ushort StatusId, ushort Stacks, float RemainingTime)> ActiveStatusSnapshot =>
        statusList.Where(s => s.IsActive).Select(s => (s.StatusId, s.Stacks, s.RemainingTime)).ToList();

    public IReadOnlyList<SimStatus> ActiveStatuses => statusList.Where(s => s.IsActive).ToList();

    // A status's Lock* flags don't stop anyone client-side: the local player only through the
    // server's conditions (SimPlayer), doppels not at all, so the sheet is read here.
    public bool MovementLocked => !PracticeProtected && AnyActiveStatusRow(row => row.LockMovement || row.LockControl);
    internal CombatResurrectionOffer? ResurrectionOffer { get; set; }
    internal long? DeclinedAutoRaiseLife { get; set; }
    internal bool ResurrectionPending => ResurrectionOffer != null;
    internal bool DecideResurrection(bool accept) => ResurrectionOffer?.Decide(accept) == true;
    // Room, party and local combat models can bind the same character through separate transports.
    internal List<OwnedWorldCombatTransport.ResurrectionWindow> ResurrectionWindows { get; } = [];
    internal long? ConfirmedResurrectionLife { get; set; }
    internal long? SpellResurrectionLife { get; private set; }
    internal SimStatus? ResurrectionProtection { get; set; }
    internal double RemoteResurrectionProtectionUntil { get; set; }
    // Only a confirmed local or replayed raise owns the action lock and damage immunity.
    internal bool ResurrectionActionLocked => !Dead && (ResurrectionProtection is { IsActive: true } ||
        RemoteResurrectionProtectionUntil > 0 && Plugin.Game?.World.Events.CombatElapsed < RemoteResurrectionProtectionUntil);
    public bool ActionsLocked => ResurrectionActionLocked || !PracticeProtected && AnyActiveStatusRow(row => row.LockActions || row.LockControl);

    // ActorControl drives the swing. Confused itself locks voluntary control, but
    // a second control lock or any action lock still prevents the forced attack.
    internal bool CanSwingWhileConfused => ActorControl.Confused && !PracticeProtected && !ResurrectionActionLocked &&
        !AnyActiveStatusRow(row => row.LockActions || row.LockControl && row.Id != CommonActions.ConfusedStatus);

    private static bool IsControlStatus(ushort id)
        => Natives.Data.Status(id) is { } row && (row.LockMovement || row.LockActions || row.LockControl);

    internal void ReleasePracticeControl()
    {
        foreach (var status in statusList.Where(s => s.IsActive && IsControlStatus(s.StatusId)).ToList()) status.Despawn();
        if (ActorControl.Confused) ActorControl.SetConfused(false);
        confusedChaseHold = 0f;
        Motion.Clear();
    }

    private protected bool AnyActiveStatusRow(Func<StatusRow, bool> predicate)
    {
        foreach (var status in statusList)
        {
            if (status.IsActive && Natives.Data.Status(status.StatusId) is { } row && predicate(row))
                return true;
        }
        return false;
    }


    // -------------------------
    // Other Subsystem
    // -------------------------

    public void PlayActionTimeline(ushort timelineId)
    {
        ActorControl.PlayActionTimeline(timelineId);
        if (this is SimEnemy enemy && SimEvents?.Raidboss is { Enabled: true } log) log.Timeline(enemy, timelineId);
    }

    public void VoiceLine(uint voiceLineId) => ActorControl.PlayVoiceLine(voiceLineId);

    public virtual void SetTargetable(bool targetable) => ActorControl.SetTargetable(targetable);

    public bool Dead { get; private set; }
    internal long LifeRevision { get; private set; }
    private Guid lastRoomPull;

    // Room actions are keyed by (pull, seat, life). The two clients may reuse
    // different native actors between pulls, e.g. after a local AI outfit change.
    internal void BeginRoomPull(Guid pull)
    {
        if (pull == Guid.Empty || pull == lastRoomPull || Dead || this is not ISimPartyMember) return;
        lastRoomPull = pull;
        LifeRevision = 0;
        DeclinedAutoRaiseLife = null;
        ConfirmedResurrectionLife = SpellResurrectionLife = null;
    }
    internal IReadOnlyList<ushort> LastDeathStatuses { get; private set; } = [];

    // Retail's death, all on one tick: 0x50 first for a death no action dealt (wall, falling off).
    protected bool GoDown(bool byEnvironment)
    {
        if (!MarkDead()) return false;
        if (byEnvironment) ActorControl.WallDeath(Proxy?.MaxHealth ?? 0);
        PlayDeath();
        return true;
    }

    protected bool GoDownWithTimeline(ushort timelineId)
    {
        if (!MarkDead()) return false;
        SetTargetable(false);
        EndStatuses(StatusLossReason.Died);
        SendStatusList(0, 0);
        PlayActionTimeline(timelineId);
        return true;
    }

    // Split from PlayDeath for a death the client animates later than the server records it.
    protected bool MarkDead()
    {
        if (Dead) return false;
        RemoteResurrectionProtectionUntil = 0;
        LastDeathStatuses = ActiveStatuses.Select(s => s.StatusId).ToArray();
        Dead = true;
        if (SimEvents?.Raidboss is { Enabled: true } log) log.Death(this);
        LifeRevision++;
        EndVitalOwner();
        StopMoving();
        if (Proxy is { Exists: true } chara && chara.GetTetherId(0) != 0) ActorControl.ClearTether();
        return true;
    }

    protected void PlayDeath()
    {
        ActorControl.PlayDeathAnimation();
        ActorControl.SetMode(CharacterModes.Dead);
        EndStatuses(StatusLossReason.Died);
        SendStatusList(0, 0);
    }

    internal void AcceptOwnedResurrection(long deathRevision, uint health, uint mana)
    {
        if (this is not (SimPartyNpc or SimPlayer or SimNetworkPuppet) || !Dead || LifeRevision != deathRevision || Proxy is not { Exists: true, Health: 0 } native || health == 0 || health > native.MaxHealth || mana > native.MaxMana)
            throw new InvalidOperationException("Resurrection requires its exact owned party death instance and bounded accepted HP/MP");
        Dead = false;
        LifeRevision++;
        SpellResurrectionLife = LifeRevision;
        ActorControl.ReviveFromSpell();
        SendStatusList(health, mana);
    }

    // Host packets already carried the animation and will supply the exact HP, MP and statuses.
    internal void MirrorNetworkResurrection()
    {
        if (!Dead) return;
        ResurrectionOffer?.Dispose();
        Dead = false;
        LifeRevision++;
        LastDeathStatuses = [];
    }

    internal void ConfirmNetworkSpellResurrection(long life)
    {
        if (this is SimPlayer && !Dead && life == LifeRevision)
            ConfirmedResurrectionLife = SpellResurrectionLife = life;
    }

    internal void ReviveFromLimitBreak() => Revive();

    protected void Revive()
    {
        if (!Dead) return;
        MirrorNetworkResurrection();
        ActorControl.Revive();
        if (Proxy is { } chara) SendStatusList(chara.MaxHealth, chara.MaxMana);
    }

    // A party member outlives the run: back on its feet at full HP, with nothing the run put on it.
    internal virtual void ClearRunState()
    {
        LastDeathStatuses = [];
        RemoteResurrectionProtectionUntil = 0;
        ResurrectionWindows.Clear();
        ConfirmedResurrectionLife = SpellResurrectionLife = null;
        LimitSprintSpeed = false;
        PlannedDepartureAt = null;
        ClearCastMove();
        Casting.EndRun();
        EndVitalOwner();
        EndStatuses(null);
        if (ActorControl.Confused) ActorControl.SetConfused(false);
        confusedChaseHold = 0f;
        Motion.Clear();
        if (Dead) Revive();
        else if (Proxy is { Exists: true } chara) SendStatusList(chara.MaxHealth, chara.MaxMana);
    }

    private ActorControl? actorControl;
    public ActorControl ActorControl => actorControl ??= new ActorControl(() => Proxy, () => PracticeProtected);
}
