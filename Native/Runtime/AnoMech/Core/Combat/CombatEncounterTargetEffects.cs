#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatEncounterTargetWindow(CombatActorToken Target, long LifeRevision, ushort StatusId, double Start, double End);
public sealed record CombatEncounterTargetSnapshot(string Profile, long Revision);

public interface ICombatEncounterTargetEffectTransport
{
    IReadOnlyList<CombatEncounterTargetWindow> ReadEncounterTargetEffects(CombatActorToken source, IReadOnlyList<CombatActorToken> targets);
}

public sealed class CombatEncounterTargetGrant
{
    public const string Profile90 = "cn-2026.10.06-dsr-target-effects90-v1";
    public const string FactorSource = "dsr-discomposed2733";
    public const string DamageDownFactor = "dsr-damage-down3166";
    internal SimCharacter Target { get; }
    internal IBattleCharaProxy Proxy { get; }
    internal SimStatus Status { get; }
    internal long LifeRevision { get; }
    private long statusRevision;
    internal double StartedAt { get; }
    internal double? EndedAt { get; private set; }

    internal CombatEncounterTargetGrant(SimWorld world, SimCharacter target, SimStatus status)
    {
        Target = target; Status = status; Proxy = target.Proxy ?? throw new InvalidOperationException("Encounter status has no native target.");
        LifeRevision = target.LifeRevision; statusRevision = status.Revision; StartedAt = world.Events.Elapsed;
        ConfirmCurrent();
        status.Ended += End;
        void End(SimStatus ended)
        {
            EndedAt = world.Events.Elapsed;
            ended.Ended -= End;
        }
    }

    internal void ConfirmDamageDownRefresh(SimCharacter recipient)
    {
        if (EndedAt != null || !ReferenceEquals(recipient, Target) || Status.StatusId != 3166 ||
            Status.RemainingTime != 180f || Status.Revision != statusRevision + 1)
            throw new InvalidOperationException("Damage Down refresh requires the next confirmed application on the original target.");
        ConfirmCurrent(Status.Revision);
        statusRevision = Status.Revision;
    }

    internal void ConfirmCurrent() => ConfirmCurrent(statusRevision);

    private void ConfirmCurrent(long expectedRevision)
    {
        var admitted = Status.StatusId switch
        {
            2733 => Target is SimEnemy && Status.RemainingTime == 0,
            3166 => Target is ISimPartyMember && Status.RemainingTime is > 0 and <= 180f && Status.SourceObject.ObjectId != 0,
            _ => false,
        };
        if (!admitted || Target is not { IsActive: true, Dead: false, Health: > 0 } || !ReferenceEquals(Target.Proxy, Proxy)
            || !Proxy.Exists || Target.LifeRevision != LifeRevision || !Status.IsActive
            || Status.Hidden || Status.Revision != expectedRevision || Status.Stacks != 1
            || !ReferenceEquals(Target.FindStatus(Status.StatusId, Status.SourceObject), Status))
            throw new InvalidOperationException("Encounter status lost its original target life or logical grant.");
        Target.FlushPendingStatuses();
        var shownSource = (Status.ShownSource ?? Status.SourceObject).ObjectId;
        if (Proxy is not ICombatStatusReadback reader || reader.ReadCombatStatuses() is not { } native
            || native.Count(s => s.StatusId == Status.StatusId && (Status.StatusId == 2733 || s.SourceEntityId == shownSource)) != 1
            || !native.Any(s => s.StatusId == Status.StatusId && s.Param == Status.Stacks && s.SourceEntityId == shownSource
                && (Status.StatusId == 2733 ? s.RemainingTime == 0 : s.RemainingTime is > 0 and <= 180.01f)))
            throw new InvalidOperationException("Encounter status did not confirm its exact native status-list handoff.");
    }
}

public sealed partial class OwnedWorldCombatTransport : ICombatEncounterTargetEffectTransport
{
    public Func<SimCharacter, IReadOnlyList<CombatEncounterTargetGrant>>? EncounterTargetEffectPolicy { get; set; }

    public IReadOnlyList<CombatEncounterTargetWindow> ReadEncounterTargetEffects(CombatActorToken source, IReadOnlyList<CombatActorToken> targets)
    {
        if (EncounterTargetEffectPolicy == null || !TryRead(source, out var owner, out _) || owner is not { Hostile: false, PartyMember: true })
            throw new InvalidOperationException("Encounter effects require the current owned friendly source and encounter policy.");
        if (!owner.Alive) return [];
        var result = new List<CombatEncounterTargetWindow>();
        Collect(source, 3166);
        foreach (var token in targets)
        {
            if (!TryRead(token, out var actor, out _) || actor is not { Alive: true, Hostile: true }) continue;
            Collect(token, 2733);
        }
        return result;

        void Collect(CombatActorToken token, ushort statusId)
        {
            var binding = Get(token);
            foreach (var grant in EncounterTargetEffectPolicy(binding.Actor))
            {
                if (grant.Status.StatusId != statusId || !ReferenceEquals(grant.Target, binding.Actor) || !ReferenceEquals(grant.Proxy, binding.Proxy)
                    || binding.Actor.LifeRevision != grant.LifeRevision) continue;
                if (grant.EndedAt == null) grant.ConfirmCurrent();
                var end = grant.EndedAt ?? double.MaxValue;
                if (end > grant.StartedAt) result.Add(new(token, grant.LifeRevision, statusId, grant.StartedAt, end));
            }
        }
    }
}
