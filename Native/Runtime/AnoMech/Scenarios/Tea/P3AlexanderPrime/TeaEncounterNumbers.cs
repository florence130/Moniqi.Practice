using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P3AlexanderPrime;

// Estimates and source boundaries are recorded in Sources/Tea/INTEGRATION.md.
// The shared transport owns HP, mitigation, shield consumption and healing for every seat.
internal sealed class TeaEncounterNumbers(SimWorld world, TeaP3AlexanderPrimeScenario run) : IDutyNumbers
{
    // Post-squish community measurements for Prime and each P2 robot. P3's
    // return fractions are provisional until checked against a synchronized log.
    internal const uint PrimeHp = 3_180_181;
    internal const uint RobotHp = 2_168_926;
    internal const uint ChaserHp = (RobotHp * 15 + 50) / 100;
    internal const uint JusticeHp = (RobotHp * 10 + 50) / 100;
    public bool ConfirmsIncomingDamage => ReferenceEquals(world.Numbers, this) &&
        ReferenceEquals(world.SimEvents.Listener, run.ParentRun ?? run) && world.PrepareEnemyDamageAbsorption != null;
    public bool OwnsHealingStatusExpiry => ConfirmsIncomingDamage;
    public uint? MaxHealth(uint baseId) => baseId switch
    {
        BNpcBaseId.AlexanderPrime => PrimeHp,
        BNpcBaseId.CruiseChaser => ChaserHp,
        BNpcBaseId.BruteJustice => JusticeHp,
        _ => null
    };
    public uint HealthFloor(uint baseId) => baseId switch
    {
        BNpcBaseId.AlexanderPrime => 2,
        BNpcBaseId.BruteJustice or BNpcBaseId.CruiseChaser => 1,
        _ => 0
    };

    public IEnumerable<ushort> EnemyDebuffs(SimCharacter caster)
    {
        var own = caster.ActiveStatusSnapshot.Select(s => s.StatusId);
        if (caster is not SimEnemy { BNpcBaseId: BNpcBaseId.Helper } helper) return own;
        var owner = helper.SpawnConfig.NameId == BNpcNameId.BruteJustice ? run.Justice : run.Prime;
        if (owner is not { IsActive: true }) return own;
        return own.Concat(owner.ActiveStatusSnapshot.Select(s => s.StatusId).Where(IncomingDamage.IsOutgoingDebuff)).Distinct();
    }

    public float? PartyDamageReduction(ushort status) => Reduction(status);

    internal static float? Reduction(ushort status) => status switch
    {
        1826 or 1934 or 1951 => CombatPartyMitigationRules.Embedded.ByStatus(status)!.ReductionAt(80) / 100f,
        1179 => CombatMnkEarthRules.Rule.ReductionPercent / 100f,
        1176 => .15f,
        _ => null
    };

    private static IncomingHit Raw(uint tank, uint other, int shared = 0) => new(tank, other, tank, other)
        { CasterAndHealer = other, ReferenceRecipients = shared };

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
    {
        if (!ConfirmsIncomingDamage || caster is not SimEnemy { SpawnConfig.IsHostile: true }) return null;
        return action.ActionId switch
        {
            ActionId.AlexanderPrimeAttack => Raw(9_300, 14_500),
            ActionId.ChasteningHeat => Raw(51_000, 80_000),
            ActionId.DivineSpear => Raw(22_500, 35_000) with { AmplifiedBy = (StatusId.MagicVulnerabilityUp, 6) },
            ActionId.AlphaSwordP3 => Raw(8_000, 12_800),
            ActionId.FlarethrowerP3 => Raw(8_400, 13_500),
            ActionId.PlaintOfSeverity => Raw(6_300, 10_000),
            ActionId.PlaintOfSolidarity => Raw(8_500, 13_500, 3),
            ActionId.JudgmentCrystalAoe => Raw(3_500, 5_500),
            ActionId.Aetheroplasm => Orb(caster.FindStatus(StatusId.DamageDown)?.Stacks ?? 0),
            ActionId.ElectromagneticBurst => Raw(9_000, 14_000),
            ActionId.Burst => Raw(20_000, 32_000),
            ActionId.SuperJumpLanding => Raw(6_300, 10_000) with { AmplifiedBy = (StatusId.PhysicalVulnerabilityUp, 4) },
            ActionId.AlphaSword or ActionId.SuperBlasstyChargeP3 => Raw(6_300, 10_000),
            ActionId.Repentance1 or ActionId.Repentance2 or ActionId.Repentance3 => Raw(1_650, 2_600),
            ActionId.IncineratingHeat => Raw(9_500, 15_000, 8),
            ActionId.MegaHoly => Raw(15_000, 24_000),
            ActionId.JStorm => Raw(10_000, 16_000),
            ActionId.JWave => Wave(run.Justice?.FindStatus(StatusId.DamageUpStacking)?.Stacks ?? 0),
            ActionId.DivineJudgmentRaidwide => Raw(95_000, 150_000) with { PiercesTankProtection = true },
            _ => null,
        };
    }

    private static IncomingHit Orb(int stacks)
    {
        var hit = 40_000u >> Math.Clamp(stacks, 0, 4);
        return Raw(hit * 63 / 100, hit);
    }
    private static IncomingHit Wave(int stacks)
    {
        // Reference curve for the post-squish HP scale. The helper snapshots the
        // previous stack before Justice gains the next one, up to sixteen.
        var hit = 3_500u + 950u * (uint)Math.Clamp(stacks, 0, 16);
        return Raw(hit * 63 / 100, hit);
    }
}
