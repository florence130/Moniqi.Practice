using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

internal sealed partial class PacketReplay
{
    private sealed record VitalProjection(PeerProxy Receiver, CombatVitalWrite Last, long Life,
        uint HostBaseline, uint HostMaximum, ushort[] Effects);
    private readonly Dictionary<SimCharacter, VitalProjection> projectedVitals = [];
    private readonly HashSet<Guid> vitalMutations = [];

    // Each client can have a different baseline for the same seat. Replay the
    // accepted set of modifiers through the shared planner, then scale the
    // host's final HP once. The receiver never rolls or reapplies the heal.
    private bool TryApplyRoomVital(StatusListPacket packet, SimCharacter actor, StatusSlot[] slots, byte? holdSlot)
    {
        if (packet.Vital is not { } change || change.Mutation == Guid.Empty || change.Lease == Guid.Empty ||
            change.Sequence == 0 || change.Baseline is 0 or > NetGuard.MaxHp || packet.MaxHealth > NetGuard.MaxHp ||
            packet.Health > packet.MaxHealth || change.TargetLife != actor.LifeRevision || actor.Proxy is not PeerProxy proxy ||
            !PacketActor.IsSeat(packet.Actor, out _) || !PacketActor.IsSeat(change.Source, out var sourceRole) ||
            world.Party.Get(sourceRole) is not { Proxy: { Exists: true } provider } source ||
            natives.Combat is not { } transport || !transport.TryBind(actor, out var target) ||
            vitalMutations.Contains(change.Mutation) || vitalMutations.Count >= 4096) return false;
        var level = transport.JobSync.SynchronizedLevel();
        var rule = CombatMaxHealthRules.Embedded.Rules.SingleOrDefault(r => r.StatusId == change.Status);
        if (rule == null || level < rule.MinimumLevel || rule.SelfOnly && !ReferenceEquals(actor, source) ||
            !change.Retiring && (source.LifeRevision != change.SourceLife || !source.IsAlive() || !actor.IsAlive() ||
            CombatJobCatalog.Find(provider.ClassJob)?.Key != rule.Job || provider.Level != level ||
            !slots.Any(s => s.StatusId == rule.StatusId && s.SourceEntityId == provider.EntityId &&
                            s.RemainingTime is > 0 and <= 60 && s.Param == 1))) return false;

        projectedVitals.TryGetValue(actor, out var old);
        if (old == null ? change.Retiring || change.Before != change.Baseline :
            !ReferenceEquals(proxy, old.Receiver) || old.Life != actor.LifeRevision || old.Last.Identity.LeaseId != change.Lease ||
            old.HostBaseline != change.Baseline || change.Before != old.HostMaximum || old.Last.Maximum != proxy.MaxHealth)
            return false;
        ushort[] before = old?.Effects ?? [];
        var after = slots.Where(s => MultiplayerManager.IsVitalStatus(s.StatusId)).Select(s => s.StatusId).Order().ToArray();
        if (change.Release != (after.Length == 0) || change.Release && !change.Retiring ||
            change.Retiring && !before.Contains(rule.StatusId) ||
            !change.Release && !after.SequenceEqual(change.Retiring ? before.Where(s => s != rule.StatusId) :
                before.Append(rule.StatusId).Distinct().Order())) return false;

        var baseline = old?.Last.BaselineMaximum ?? proxy.MaxHealth;
        var calculator = Plugin.Game.PartyCombat?.RoomVitalCalculator ?? Plugin.Multiplayer?.PeerCombatRuntime?.RoomVitalCalculator;
        uint Maximum(uint baseMaximum, uint maximum) => calculator!.CalculateVital(new
        {
            op = "vitalPlan", baseMaximum, maximum, health = 0, before, after
        }).GetProperty("maximumAfter").GetUInt32();
        if (calculator == null || packet.MaxHealth != Maximum(change.Baseline, change.Before)) return false;
        var localMax = baseline == change.Baseline ? packet.MaxHealth : Maximum(baseline, proxy.MaxHealth);
        var health = Scale(packet.Health, packet.MaxHealth, localMax);
        // A delayed retirement cannot heal a locally predicted loss. The next
        // regular host packet still owns any later incoming healing.
        if (change.Retiring) health = Math.Min(health, proxy.Health);
        var write = new CombatVitalWrite(change.Mutation,
            old?.Last.Identity ?? new(target!.WorldId, target.Generation, target.InstanceId, change.Lease,
                target.EntityId, target.GameObjectId), baseline, proxy.MaxHealth, proxy.Health, localMax, health,
            provider.EntityId, provider.GameObjectId.Id, provider.ClassJob, level, change.Sequence, change.Release, change.Retiring)
            { StatusId = change.Status };
        proxy.ApplyHostVital(write, slots, SimCharacter.ExactShieldDisplayPercent(actor.ConfirmedShieldHp, localMax), holdSlot);
        vitalMutations.Add(change.Mutation);
        if (change.Release)
        {
            projectedVitals.Remove(actor);
            actor.ClearVitalOwner(this);
        }
        else
        {
            projectedVitals[actor] = new(proxy, write, actor.LifeRevision, change.Baseline, packet.MaxHealth, after);
            actor.SetVitalOwner(this, () => RetireRoomVital(actor), baseline);
        }
        return true;
    }

    private void RetireRoomVital(SimCharacter actor)
    {
        if (!projectedVitals.TryGetValue(actor, out var current)) return;
        var proxy = current.Receiver;
        var prior = current.Last;
        if (proxy.Exists && proxy.EntityId == prior.Identity.EntityId && proxy.GameObjectId.Id == prior.Identity.GameObjectId)
        {
            var release = prior with
            {
                MutationId = Guid.NewGuid(), ExpectedHealth = proxy.Health, ExpectedMaximum = prior.Maximum,
                Maximum = prior.BaselineMaximum, Health = Math.Min(proxy.Health, prior.BaselineMaximum),
                Retirement = true, Release = true
            };
            proxy.ApplyHostVital(release, null, SimCharacter.ExactShieldDisplayPercent(actor.ConfirmedShieldHp, release.Maximum));
        }
        actor.ClearVitalOwner(this);
        projectedVitals.Remove(actor);
    }

    internal void RetireRoomVitals()
    {
        foreach (var actor in projectedVitals.Keys.ToArray()) RetireRoomVital(actor);
        vitalMutations.Clear();
    }
}
