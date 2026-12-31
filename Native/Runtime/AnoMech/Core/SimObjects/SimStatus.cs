using System;
using AnoMech.Core.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.SimObjects;

public sealed class SimStatus : ISimObject
{
    private readonly SimCharacter target;
    private float duration;
    private float elapsed;

    public ushort StatusId { get; }
    public GameObjectId SourceObject { get; }

    // Who the client is told applied it; unlike SourceObject, not part of the status's identity.
    internal GameObjectId? ShownSource { get; set; }
    public bool IsActive { get; private set; }
    internal bool SurvivesDeath { get; set; }
    internal event Action<SimStatus>? Ended;
    public StatusLossReason? LastLossReason { get; private set; }
    public ushort Stacks { get; private set; }
    public long Revision { get; private set; }
    internal EnemyActions.ConfirmedStatusDamage? DamageOrigin { get; set; }

    // The StatusManager slot the client shows it in; -1 for a status the client never sees.
    internal int Slot { get; }

    // In effect for the sim but left out of the status list until Reveal, like a status the server
    // only shows the client with the action's EffectResult.
    internal bool Hidden { get; private set; }
    internal bool RoomObservation { get; init; }
    // Only the local model's status synchronizer can attest this application.
    internal bool IsPracticeMedicine { get; set; }
    internal long? RoomProviderLife { get; set; }
    internal Guid? ProtectionLease { get; set; }

    // 0 = permanent until removed.
    public float RemainingTime => duration > 0f ? Math.Max(0f, duration - elapsed) : 0f;

    internal SimStatus(SimCharacter target, ushort statusId, float duration, ushort stacks, GameObjectId sourceObject, int slot, bool hidden)
    {
        this.target = target;
        this.duration = duration;
        StatusId = statusId;
        SourceObject = sourceObject;
        IsActive = true;
        Stacks = stacks;
        Slot = slot;
        Hidden = hidden;
    }

    // Shows `applier` as the status's source, e.g. a boss's own transformation.
    public SimStatus ShownAsFrom(SimCharacter applier)
    {
        ShownSource = applier.GameObjectId;
        return this;
    }

    internal void Reveal()
    {
        if (!Hidden) return;
        if (IsActive && target is ISimPartyMember && Combat.CombatReleasedUtility.ConsumePaean(target, StatusId))
        {
            Despawn();
            return;
        }
        Hidden = false;
        if (IsActive && Slot >= 0) target.StatusListChanged();
    }

    // A newer clock sample of the same observed grant is not a new application.
    internal void UpdateRoomObservation(float remaining, ushort param, long? life)
    {
        if (!RoomObservation || !IsActive) return;
        if (Stacks != param || RoomProviderLife != life) Revision++;
        Stacks = param;
        RoomProviderLife = life;
        duration = remaining;
        elapsed = 0;
    }

    public void Reapply(float duration, int stacks)
    {
        IsPracticeMedicine = false;
        RoomProviderLife = null;
        Revision++;
        if (duration > 0f)
        {
            this.duration = duration;
            elapsed = 0f;
        }
        // Negative stacks decrement; clamp to 0 (callers handle removal at 0).
        Stacks = (ushort)Math.Max(0, Stacks + stacks);
    }

    internal bool HoldsOtherTimers { get; private set; }
    internal void HoldingOtherTimers() => HoldsOtherTimers = true;

    public void Tick(float deltaSeconds)
    {
        if (!IsActive || duration <= 0f || target.TimersHeld && !HoldsOtherTimers) return;
        elapsed += deltaSeconds;
        if (elapsed >= duration) End(StatusLossReason.Expired);
    }

    public void Despawn() => End(StatusLossReason.Removed);

    // A null reason raises nothing: the character itself is going away, or leaving the run.
    internal void End(StatusLossReason? reason)
    {
        if (!IsActive) return;
        Revision++;
        IsActive = false;
        LastLossReason = reason;
        if (Slot >= 0 && !Hidden)
        {
            target.StatusListChanged();
            target.ActorControl.LoseEffect(StatusId, Stacks, SourceObject);
        }
        if (RoomObservation) return;
        if (reason.HasValue && target.SimEvents?.Raidboss is { Enabled: true } log) log.Status(target, this, false, null);
        if (reason is { } why) target.SimEvents?.Raise(new StatusLost(target, StatusId, Stacks, why));
        Ended?.Invoke(this);
    }
}
