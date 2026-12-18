#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private CombatPartyBuffCoordinator? healingMagicWindows;
    private long healingMagicRevision=-1;
    private CombatPartyBuffCoordinator? receivedHealingWindows;
    private long receivedHealingRevision=-1;
    private readonly HashSet<CombatActorToken> receivedHealingTargets = [];
    private readonly HashSet<string> changedHealingSequences = [];

    // Healing modifiers must be projected before the tick. Event splitting can return a
    // slightly earlier clock. Only reconcile the exact result of that same advance.
    internal readonly record struct HealingTick(double Endpoint, double Returned)
    {
        public double ObservationTime(double time) =>
            time == Returned && time < Endpoint && double.IsFinite(Endpoint) &&
            Endpoint - time <= 32 * (Math.BitIncrement(Endpoint) - Endpoint) ? Endpoint : time;
    }
    private HealingTick lastHealingTick;

    private void SetFriendlySequence(string sequence, ImmutableArray<CombatActorToken> recipients)
    {
        friendlySequences[sequence] = recipients;
        if (receivedHealingWindows != null) changedHealingSequences.Add(sequence);
    }
    private void ObserveReceivedHealing(double observedAt)
    {
        if(transport is not ICombatSourceHealingMagic reader)return;
        observedAt = lastHealingTick.ObservationTime(observedAt);
        if (receivedHealingWindows == null)
        {
            receivedHealingWindows = new(source.WorldId, source.Generation,
                HealingStatusRules.Received.Select(status => (uint)status)
                    .Concat(CombatDsrRescueRules.Embedded.ReceivedHealing.Select(rule => (uint)rule.StatusId)).ToHashSet(), new HashSet<uint>());
            foreach (var recipients in friendlySequences.Values) receivedHealingTargets.UnionWith(recipients);
        }
        receivedHealingTargets.UnionWith(friendlyParty);
        foreach (var sequence in changedHealingSequences)
            receivedHealingTargets.UnionWith(friendlySequences[sequence]);
        changedHealingSequences.Clear();
        var current=receivedHealingTargets.Where(t=>transport.TryRead(t,out var alive,out _)&&alive is{Alive:true,Hostile:false}).ToArray();
        receivedHealingWindows.Observe(observedAt,current.SelectMany(reader.ReadReceivedHealingEffects).ToArray());
        if(receivedHealingRevision==receivedHealingWindows.Revision)return;
        dispatch(new{op="receivedHealing",id,windows=receivedHealingTargets.SelectMany(t=>receivedHealingWindows.ForRecipient(t,observedAt).Select(w=>new{statusId=w.StatusId,start=w.Start,end=w.End,target=t.InstanceId.ToString("N")})).ToArray()});
        receivedHealingRevision=receivedHealingWindows.Revision;
    }
    private void ObserveSourceHealingMagic(double observedAt)
    {
        if(transport is not ICombatSourceHealingMagic reader)return;
        observedAt = lastHealingTick.ObservationTime(observedAt);
        healingMagicWindows ??= new(source.WorldId, source.Generation,
            HealingStatusRules.SourceModifiers.Select(rule => (uint)rule.StatusId).ToHashSet(),
            new System.Collections.Generic.HashSet<uint>());
        var effects=transport.TryRead(source,out var alive,out _)&&alive is{Alive:true}?reader.ReadSourceHealingMagicEffects(source):[];
        healingMagicWindows.Observe(observedAt,effects);
        if(healingMagicRevision==healingMagicWindows.Revision)return;
        dispatch(new{op="sourceHealingMagic",id,windows=healingMagicWindows.ForRecipient(source,observedAt).Select(w=>new{statusId=w.StatusId,start=w.Start,end=w.End}).ToArray()});
        healingMagicRevision=healingMagicWindows.Revision;
    }
}
