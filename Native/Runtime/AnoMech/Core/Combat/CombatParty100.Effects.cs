using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal partial class CombatParty100
{
    private CombatPartyBuffCoordinator? partyBuffs;
    private HashSet<uint> buffStatuses = [];
    private HashSet<uint> enemyStatuses = [];
    private readonly Dictionary<CombatJobModelBridge, long> buffRevisions = [];

    private readonly Dictionary<(uint Status, int Stacks), (CombatHitFactor Factor, decimal Crit, decimal Direct)> dragoonBuffs = [];

    internal CombatHitInput SnapshotDragoonPartyEffects(CombatHitInput hit, SimPlayer player, SimEnemy enemy)
    {
        if (player.Proxy is not { ClassJob: 22, Level: 100 } || !ReferenceEquals(player, world.Party.Player) ||
            !arena.DamageTargets.Contains(enemy) || models.Count == 0) return hit;
        if (models.TryGetValue(player, out var dose) && !dose.Faulted)
        {
            hit = hit with { TinctureRequiresAttributeProfile = !dose.Faulted && dose.Resource("TINCTURE") > 0 };
        }
        // Cards resolve for the recipient's role. A tank or melee session has the same card table as DRG.
        var resolver = models.FirstOrDefault(pair => pair.Key is ISimPartyMember member &&
            (member.Role.IsTank() || member.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB)).Value;
        if (resolver == null) return hit;
        var factors = hit.Factors.ToList();
        var crit = hit.CriticalRateBonus;
        var direct = hit.DirectRateBonus;
        var applied = new HashSet<uint>();
        foreach (var recipient in new SimCharacter[] { player, enemy })
        foreach (var status in recipient.ActiveStatuses)
        {
            uint id = status.StatusId;
            if (!status.IsActive || status.RemainingTime <= 0 || !buffStatuses.Contains(id) ||
                enemyStatuses.Contains(id) != ReferenceEquals(recipient, enemy) ||
                id == 786 || !partyEffectOwners.ContainsKey(status.SourceObject.Id) || !applied.Add(id)) continue;
            int stacks = status.Stacks;
            if (!dragoonBuffs.TryGetValue((id, stacks), out var buff))
            {
                var info = resolver.ResolveBuff(id, stacks).GetProperty("info");
                buff = (new(info.GetProperty("name").GetString()!, info.GetProperty("damageFactor").GetDecimal()),
                    info.GetProperty("critBonus").GetDecimal(), info.GetProperty("dhBonus").GetDecimal());
                dragoonBuffs.Add((id, stacks), buff);
            }
            if (buff.Factor.Factor != 1) factors.Add(buff.Factor);
            crit += buff.Crit;
            direct += buff.Direct;
        }
        return hit with { Factors = factors, CriticalRateBonus = crit, DirectRateBonus = direct };
    }

    private void SynchronizePartyEffects(float now)
    {
        if (models.Count == 0) return;
        if (partyBuffs == null)
        {
            var first = models.Values.First();
            var catalog = first.PartyBuffCatalog();
            buffStatuses = catalog.GetProperty("buffs").EnumerateArray().Select(r => r.GetProperty("statusId").GetUInt32()).ToHashSet();
            enemyStatuses = catalog.GetProperty("bossStatusIds").EnumerateArray().Select(r => r.GetUInt32()).ToHashSet();
            partyBuffs = new(first.SourceActor.WorldId, first.SourceActor.Generation, buffStatuses, enemyStatuses);
        }
        partyEffectOwners.Clear();
        foreach (var (actor, model) in models)
        {
            partyEffectOwners[actor.GameObjectId.Id] = model.SourceActor;
            if (model.Faulted || !actor.IsAlive()) continue;
            var grants = model.ConfirmedGrants().Where(g => buffStatuses.Contains(g.StatusId) ||
                g.Scope == "party" && g.StatusId is 1826 or 1934 or 1951 or 1894 or 2707 or 2711 or 2712).ToArray();
            transport.SynchronizePartyEffects(model.SourceActor, grants, id => Metadata(actor, id));
        }
        partyEffectObservations.Clear();
        foreach (var actor in world.Party.ActiveMembers().Concat<SimCharacter>(arena.DamageTargets))
        {
            if (!actor.IsAlive() || !transport.TryBind(actor, out var target) || target == null) continue;
            foreach (var status in actor.ActiveStatuses)
            {
                if (!status.IsActive || !buffStatuses.Contains(status.StatusId) || enemyStatuses.Contains(status.StatusId) != (actor is SimEnemy) ||
                    status.RemainingTime <= 0 || !partyEffectOwners.TryGetValue(status.SourceObject.Id, out var source)) continue;
                partyEffectObservations.Add(new(source, target, status.StatusId, status.Stacks, status.RemainingTime, status.Revision, actor is SimEnemy));
            }
        }
        partyBuffs.Observe(now, partyEffectObservations);
        foreach (var (actor, model) in models)
        {
            if (model.Faulted || !actor.IsAlive() || buffRevisions.TryGetValue(model, out var previous) && previous == partyBuffs.Revision) continue;
            model.SetPartyEffects(partyBuffs.ForRecipient(model.SourceActor, model.Snapshot.GetProperty("time").GetDouble()));
            buffRevisions[model] = partyBuffs.Revision;
        }
    }

    protected Vector3 FieldCentre(SimCharacter source, CombatGroundEffectRule rule)
    {
        var living = world.Party.AllMembers().Where(m => m.IsAlive()).ToArray();
        var average = living.Aggregate(Vector3.Zero, (sum, member) => sum + member.Position) / living.Length;
        return living.Select(m => m.Position).Prepend(average)
            .Where(point => Vector3.Distance(source.Position, point) <= rule.PlacementRange)
            .OrderByDescending(point => living.Count(m => Vector3.Distance(point, m.Position) <= rule.HealingRadius + m.HitboxRadius))
            .ThenBy(point => Vector3.DistanceSquared(point, average)).First();
    }

    protected bool Release(SimCharacter source, SimCharacter target, CombatJobModelBridge model, string key, uint action)
    {
        bool opener = countdownCasts.Remove(key);
        if (!model.CompleteInput(key)) return false;
        // A manual release can fall between model ticks. Publish the cost in the same frame.
        if (source is SimPlayer) SynchronizeMana(source, model);
        if (opener) releasedOpeners.Add(action);
        if (action is 7535 or 7549 or 7560 && !(action == 7549 && model.JobRotationProfile == CombatJobActionPolicy.Monk100) && model.TryGetConfirmedStatusSequence(key, out _))
        {
            var (status, delay) = action switch { 7535 => ((ushort)1193, .62f), 7549 => ((ushort)1195, .537f), _ => ((ushort)1203, .621f) };
            var eligible = (action == 7535 ? arena.DamageTargets.Where(b => Vector3.Distance(source.Position, b.Position) <=
                source.HitboxRadius + b.HitboxRadius + 5) : arena.DamageTargets.Where(b => ReferenceEquals(b, target)))
                .Where(b => arena.CanApplyPartyDamage(world, source, b, action, world.DamageContext)).ToArray();
            var context = world.DamageContext;
            world.Events.AddUnowned(delay, () =>
            {
                if (disposed || !current() || world.DamageContext != context) return;
                foreach (var enemy in eligible)
                    if (enemy.IsAlive() && arena.DamageTargets.Contains(enemy)) enemy.AddStatus(status, 15, sourceObject: source.GameObjectId);
            });
        }
        if (action == 7385 && model.TryGetConfirmedStatusSequence(key, out _) && Metadata(source, action) is { } passageRow)
            BeginPassage(source, passageRow.EffectRange);
        if (action is 36920 or 7432 && model.TryGetConfirmedStatusSequence(key, out _) &&
            source.Proxy != null && CombatGear100.TryStats(source.Proxy.ClassJob, out var stats) && transport.TryBind(target, out var shielded))
        {
            var calculated = CombatSourceHealingCalculator.Calculate(action == 36920 ? 1000 : 500, CombatGear100.Numeric(stats));
            if (!calculated.Supported || !transport.RegisterPotencyShield100(model.SourceActor, shielded!, action, calculated.Baseline))
                Report(source, action, "Potency shield failed its original recipient readback.");
        }
        if (action == 37011 && model.HasConfirmedPlannedInput(key) && Metadata(source, action) is { } caress &&
            !ApplyDivineCaress(source, model, caress.EffectRange))
            Report(source, action, "Divine Caress could not confirm its original party shields.");
        if (action == 3540 && model.TryGetConfirmedStatusSequence(key, out _) && Metadata(source, action) is { } veil &&
            !transport.DeployDivineVeil100(model.SourceActor, veil.EffectRange, Guid.NewGuid()))
            Report(source, action, "Divine Veil failed its party shield readback.");
        if (action == 3585 && model.HasConfirmedPlannedInput(key) && transport.TryBind(target, out var donor) &&
            Metadata(source, action) is { } row && !transport.DeployGalvanize100(model.SourceActor, donor!, row.EffectRange))
            Report(source, action, "Deployment could not confirm Galvanize and its recipients.");
        return true;
    }

    protected void Withdraw(CombatJobModelBridge model, string key)
    {
        countdownCasts.Remove(key);
        inputWindows.Remove(key);
        if (!model.Faulted) model.CancelInput(key);
    }
}
