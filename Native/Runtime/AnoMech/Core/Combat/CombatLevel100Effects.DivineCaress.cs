using System;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed partial class CombatLevel100Effects
{
    // First observed Divine Aura ticks per recipient in 6MaK1w4hXbt3cZvQ/6, modulo three seconds.
    private static readonly float[] DivineAuraOffsets = [.421f, .348f, .438f, .527f, 1.122f, .482f, .989f, .438f];

    private bool ApplyDivineCaress(SimCharacter source, CombatJobModelBridge model, float radius, CombatAiBonus bonus)
    {
        if (source.Proxy?.ClassJob != 24 || !CombatGear100.TryStats(24, out var stats, transport.JobSync)) return false;
        var profile = CombatGear100.Numeric(stats);
        var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
        var medicine = new CombatMedicineProfile(profile, attributes, stats.Job, stats.MedicineItem);
        bool medicated = model.Snapshot.GetProperty("resources").EnumerateArray().Any(row => row.GetProperty("key").GetString() == "TINCTURE" && row.GetProperty("value").GetDecimal() > 0);
        var barrier = CombatSourceHealingCalculator.Calculate(400, medicated ? medicine.BoostedNumeric : profile);
        if (!barrier.Supported) return false;
        var speed = (1000 + decimal.Floor(130m * (stats.SpellSpeed - profile.BaseSub) / profile.LevelDiv)) / 1000;
        var potency = 200 * speed;
        var applied = world.Events.Elapsed;
        var clock = RecoveryOrigin ?? applied;
        return transport.BeginDivineCaress(model.SourceActor, profile.Level, radius, barrier.Baseline, (member, aura) =>
        {
            if (member is not ISimPartyMember seat) return;
            var rng = world.Stream($"{LegacyLevel100Seed}.{seat.Role}.divineAura");
            var origin = clock + DivineAuraOffsets[(int)seat.Role];
            var start = world.Events.Elapsed;
            var first = origin + (MathF.Floor((start - origin) / 3) + 1) * 3;
            var revision = aura.Revision;
            for (var tick = first; tick < start + 15; tick += 3)
            {
                world.Events.AddUnowned(tick - start, () =>
                {
                    if (!Active || !member.IsAlive() || !aura.IsActive || aura.Revision != revision) return;
                    var input = new CombatHitInput(CombatHitSettlement.Level100, 1, "periodic", potency, 0, potency,
                        [], 1, 0, 0, false, false, true, false, false, false, medicated, applied, applied, world.Events.Elapsed,
                        attributes, Periodic: new(200, "sps"));
                    var heal = CombatPeriodicSettlement.Healing(CombatPeriodicSettlement.Level100, CombatHealingSettlement.Level100,
                        profile, input, CombatHealingRolls.Draw(rng.NextDouble), medicine);
                    heal = bonus.Apply(heal, healing: true);
                    var before = member.Health;
                    var restored = member.ApplyHealing(heal.Amount);
                    observeSettlement(new(Guid.NewGuid(), "applied", "Divine Aura tick", heal.Amount, restored,
                        before, member.Health, FormulaRevision: CombatPeriodicSettlement.HealingRevision,
                        ActionId: 37011, SourceEntityId: source.EntityId, TargetEntityId: member.EntityId,
                        CalculationSteps: bonus.HealingPercent > 0 ? heal.Steps : null));
                });
            }
        });
    }
}
