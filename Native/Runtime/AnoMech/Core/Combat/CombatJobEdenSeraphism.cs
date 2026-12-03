#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal ActionActorSnapshot? CaptureEdenSeraphismLife(CombatActorToken token) =>
        TryRead(token, out var actor, out _) && actor is { Alive: true, PartyMember: true, Hostile: false }
            ? ActionActorSnapshot.Capture(Get(token).Actor) : null;
}

public sealed partial class CombatJobModelBridge
{
    internal const string EdenSeraphismProfile = "fru-100-sch-seraphism-v1";
    private const uint SeraphismAction = 37014;
    private static readonly CombatAuraHealingRule Seraphism = new("SCH", "SERAPHISM", SeraphismAction, 100,
        "SERAPHISM", "SERAPHISM_REGEN", 3884, 3885, 50, 100, "sps", 5, ExplicitOnly: true);

    internal bool EdenSeraphismEnabled { get; private set; }
    private sealed record SeraphismMember(ActionActorSnapshot Life, double First, double End);
    private sealed class SeraphismCast(string sequence, ActionActorSnapshot owner, double start, double channelEnd)
    {
        public readonly string Sequence = sequence;
        public readonly ActionActorSnapshot Owner = owner;
        public readonly double Start = start;
        public readonly double ChannelEnd = channelEnd;
        public double LastRegenEnd;
        public bool ChannelAttached;
        public readonly Dictionary<CombatActorToken, SeraphismMember> Members = [];
    }
    private SeraphismCast? seraphismCast;

    private void InitializeEdenSeraphism()
    {
        EdenSeraphismEnabled = job == "SCH" && profile.Level == 100 &&
            EncounterPartyDefenseProfile == CombatEncounterPartyDefense.EdenProfile100 &&
            hitSettlement?.PeriodicProfileId == CombatPeriodicSettlement.Level100 && hitSettlement.HealingProfileId == CombatHealingSettlement.Level100 &&
            transport is OwnedWorldCombatTransport { EdenPartyBarriers: true, ScholarPetProfile: OwnedWorldCombatTransport.EdenScholarPets100 };
        if (EdenSeraphismEnabled) ((OwnedWorldCombatTransport)transport).ConfigureAuraResources([Seraphism]);
    }

    private bool EdenSeraphismInput(string sequence) => EdenSeraphismEnabled && inputActions.GetValueOrDefault(sequence) == Seraphism.ActionKey;

    private bool CanReleaseEdenSeraphism() => Resource("IN_COMBAT") > 0 && Resource("DISSIPATION") == 0 &&
        ((OwnedWorldCombatTransport)transport).TryGetEdenFairy(source, out _, out _);

    private double SeraphismRemaining(string key, string sequence)
    {
        foreach (var row in snapshot.GetProperty("resources").EnumerateArray())
            if (row.GetProperty("key").GetString() == key && row.GetProperty("value").GetDecimal() > 0 &&
                row.GetProperty("enabled").GetBoolean() && row.GetProperty("grant") is { ValueKind: JsonValueKind.Object } grant &&
                grant.GetProperty("sequence").GetString() == sequence && grant.GetProperty("actionId").GetUInt32() == SeraphismAction &&
                row.GetProperty("remaining") is { ValueKind: JsonValueKind.Number } remaining) return remaining.GetDouble();
        return 0;
    }

    private void BeginEdenSeraphism(string sequence)
    {
        ClearEdenSeraphism();
        var native = (OwnedWorldCombatTransport)transport;
        var now = snapshot.GetProperty("time").GetDouble();
        var remaining = SeraphismRemaining(Seraphism.ChannelResource, sequence);
        if (remaining <= 0 || native.CaptureEdenSeraphismLife(source) is not { } owner ||
            !native.AddGroundFieldStatus(source, source, Seraphism.ChannelStatusId, (float)remaining))
            throw new InvalidOperationException("Eden Seraphism release lost its original channel grant or owned status receipt.");
        seraphismCast = new(sequence, owner, now + remaining - 20, now + remaining) { ChannelAttached = true };
        SynchronizeEdenSeraphism();
    }

    private void SynchronizeEdenSeraphism()
    {
        if (seraphismCast is not { } cast) return;
        var native = (OwnedWorldCombatTransport)transport;
        var now = snapshot.GetProperty("time").GetDouble();
        if (!cast.Owner.IsCurrent || !native.Ready || InputContextCurrent?.Invoke(cast.Sequence) == false)
        {
            ClearEdenSeraphism();
            return;
        }
        foreach (var (target, member) in cast.Members.ToArray())
        {
            if (now < member.End && member.Life.IsCurrent && friendlyParty.Contains(target)) continue;
            native.RemoveGroundFieldStatus(source, target, Seraphism.RecipientStatusId);
            cast.Members.Remove(target);
        }
        if (!cast.ChannelAttached || SeraphismRemaining(Seraphism.ChannelResource, cast.Sequence) <= 0 ||
            native.PeriodicStatusState(source, source, Seraphism.ChannelStatusId) != CombatPeriodicStatusState.Active)
        {
            if (cast.ChannelAttached) native.RemoveGroundFieldStatus(source, source, Seraphism.ChannelStatusId);
            cast.ChannelAttached = false;
            if (cast.Members.Count == 0) ClearEdenSeraphism();
            return;
        }

        // The source grants itself a HoT immediately, then refreshes it on its separate SCH three-second pulse.
        // In 6MaK/6 the first party applications are +3.341, +3.748, +3.921 and +4.409. Never grant on press.
        var remaining = SeraphismRemaining(Seraphism.PeriodicResource, cast.Sequence);
        var end = now + remaining;
        if (remaining <= 0 || Math.Abs(end - cast.LastRegenEnd) < .001) return;
        cast.LastRegenEnd = end;
        var pulse = end - Seraphism.RecipientDuration;
        if (pulse < cast.Start + 3 - .001 || pulse > cast.ChannelEnd) return;
        foreach (var target in friendlySequences[cast.Sequence])
        {
            if (!friendlyParty.Contains(target) || native.CaptureEdenSeraphismLife(target) is not { } life ||
                Vector3.DistanceSquared(cast.Owner.Actor.Position, life.Actor.Position) > Seraphism.Radius * Seraphism.Radius ||
                !native.CanAttachGroundFieldStatus(source, target, Seraphism.RecipientStatusId, out _)) continue;
            var first = cast.Members.TryGetValue(target, out var prior) && prior.Life.IsCurrent &&
                native.PeriodicStatusState(source, target, Seraphism.RecipientStatusId) == CombatPeriodicStatusState.Active ? prior.First : pulse;
            if (!native.AddGroundFieldStatus(source, target, Seraphism.RecipientStatusId, (float)remaining))
                throw new InvalidOperationException("Eden Seraphism recipient refresh failed native status readback.");
            cast.Members[target] = new(life, first, end);
        }
    }

    private bool EdenSeraphismRecipientAllowed(JsonElement potency, CombatActorToken target) =>
        seraphismCast is { } cast && OriginOf(potency) == cast.Sequence && cast.Owner.IsCurrent &&
        cast.Members.TryGetValue(target, out var member) && member.Life.IsCurrent &&
        potency.GetProperty("applicationTime").GetDouble() is var time && time >= member.First - .001 && time < member.End &&
        ((OwnedWorldCombatTransport)transport).PeriodicStatusState(source, target, Seraphism.RecipientStatusId) == CombatPeriodicStatusState.Active;

    private void ClearEdenSeraphism()
    {
        if (seraphismCast is not { } cast) return;
        seraphismCast = null;
        var native = (OwnedWorldCombatTransport)transport;
        if (cast.ChannelAttached) native.RemoveGroundFieldStatus(source, source, Seraphism.ChannelStatusId);
        foreach (var target in cast.Members.Keys) native.RemoveGroundFieldStatus(source, target, Seraphism.RecipientStatusId);
    }
}
