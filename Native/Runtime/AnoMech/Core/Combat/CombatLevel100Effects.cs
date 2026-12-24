#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// One per selected i735 world. The encounter supplies its eligible actors. The
// same confirmed release drives shields, debuffs and channels in training and duties.
internal sealed partial class CombatLevel100Effects(
    SimWorld world, OwnedWorldCombatTransport transport, Func<SimCharacter, IEnumerable<SimEnemy>> enemies,
    Action<SimCharacter, uint, string> report, Action<CombatResolutionResult> observeSettlement) : IDisposable
{
    // Retain the stream names of existing i735 replays.
    internal const string LegacyLevel100Seed = "fru100";
    internal float? RecoveryOrigin { get; set; }
    private bool disposed;
    private bool Active => !disposed && transport.UsesLevel100Rules && transport.Ready;
    public void Dispose() => disposed = true;

    internal void OnReleased(SimCharacter source, SimCharacter target, CombatJobModelBridge model, string key, uint action)
    {
        if (!Active) return;
        switch (action)
        {
            case 7535 or 7549 or 7560:
                if (action == 7549 && model.JobRotationProfile == CombatJobActionPolicy.Monk100) return;
                if (model.TryGetConfirmedStatusSequence(key, out _)) ScheduleDebuff(source, target, action);
                break;
            case 7385:
                if (model.TryGetConfirmedStatusSequence(key, out _) && model.NativeMetadata(action) is { } passageRow)
                    BeginPassage(source, passageRow.EffectRange);
                break;
            case 36920 or 7432:
                if (!model.TryGetConfirmedStatusSequence(key, out _) || source.Proxy == null ||
                    !CombatGear100.TryStats(source.Proxy.ClassJob, out var stats) || !transport.TryBind(target, out var shielded)) return;
                var calculated = CombatSourceHealingCalculator.Calculate(action == 36920 ? 1000 : 500, CombatGear100.Numeric(stats));
                if (!calculated.Supported || !transport.RegisterPotencyShield100(model.SourceActor, shielded!, action, calculated.Baseline))
                    report(source, action, "Potency shield failed its original recipient readback.");
                break;
            case 37011:
                if (model.HasConfirmedPlannedInput(key) && model.NativeMetadata(action) is { } caress &&
                    !ApplyDivineCaress(source, model, caress.EffectRange, model.BonusForInput(key)))
                    report(source, action, "Divine Caress could not confirm its original party shields.");
                break;
            case 3540:
                if (model.TryGetConfirmedStatusSequence(key, out _) && model.NativeMetadata(action) is { } veil &&
                    !transport.DeployDivineVeil100(model.SourceActor, veil.EffectRange, Guid.NewGuid()))
                    report(source, action, "Divine Veil failed its party shield readback.");
                break;
            case 3585:
                if (model.HasConfirmedPlannedInput(key) && transport.TryBind(target, out var donor) &&
                    model.NativeMetadata(action) is { } row && !transport.DeployGalvanize(model.SourceActor, donor!, row.EffectRange))
                    report(source, action, "Deployment could not confirm Galvanize and its recipients.");
                break;
        }
    }

    private void ScheduleDebuff(SimCharacter source, SimCharacter target, uint action)
    {
        var (status, delay) = action switch
        {
            7535 => ((ushort)1193, .62f),
            7549 => ((ushort)1195, .537f),
            _ => ((ushort)1203, .621f)
        };
        var eligible = enemies(source).Where(enemy => action == 7535
                ? Vector3.Distance(source.Position, enemy.Position) <= source.HitboxRadius + enemy.HitboxRadius + 5
                : ReferenceEquals(enemy, target))
            .Where(enemy => transport.DamageAdmissionPolicy?.Invoke(source, enemy, action, CombatDamageCategory.Direct).State
                is null or CombatDamageAdmissionState.Allowed).ToArray();
        var context = world.DamageContext;
        var sourceId = source.GameObjectId;
        world.Events.AddUnowned(delay, () =>
        {
            if (!Active || world.DamageContext != context) return;
            foreach (var enemy in eligible)
                if (enemy.IsAlive() && enemies(source).Contains(enemy)) enemy.AddStatus(status, 15, sourceObject: sourceId);
        });
    }
}
