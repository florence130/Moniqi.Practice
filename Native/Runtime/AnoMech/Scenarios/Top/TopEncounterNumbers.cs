using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

// Defense-group estimates and reference pull methodology are documented in
// Sources/Top/INTEGRATION.md. Only the live party's buffs and shields are spent.
internal sealed class TopEncounterNumbers(SimWorld world, TopRun run) : IDutyNumbers
{
    private readonly List<PendingSwing> swings = [];

    internal sealed class PendingSwing(SimEnemy enemy, uint action, float impact)
    {
        internal SimEnemy Enemy { get; } = enemy;
        internal uint Action { get; } = action;
        internal float Impact { get; } = impact;
        internal SimCharacter? ReleasedOn { get; set; }
    }

    internal PendingSwing TrackSwing(SimEnemy actor, uint action, float impact)
    {
        var swing = new PendingSwing(actor, action, impact);
        swings.Add(swing);
        return swing;
    }

    internal void ForgetSwing(PendingSwing swing) => swings.Remove(swing);

    internal (SimEnemy Owner, uint Action, float In)? NextSwing(SimCharacter member)
    {
        var now = world.Events.Elapsed;
        PendingSwing? next = null;
        foreach (var swing in swings)
        {
            if (swing.Impact <= now || next != null && swing.Impact >= next.Impact ||
                !swing.Enemy.IsActive || !swing.Enemy.Targetable ||
                (swing.ReleasedOn ?? ((IPartyEnmitySource)run).EnmityHolder(swing.Enemy)) != member) continue;
            next = swing;
        }
        return next == null ? null : (next.Enemy, next.Action, next.Impact - now);
    }

    public bool ConfirmsIncomingDamage => ReferenceEquals(world.Numbers, this) &&
        ReferenceEquals(world.SimEvents.Listener, run) && world.PrepareEnemyDamageAbsorption != null;
    public bool OwnsHealingStatusExpiry => ConfirmsIncomingDamage;

    public float? PartyDamageReduction(ushort status) => status switch
    {
        1826 or 1934 or 1951 => CombatPartyMitigationRules.Embedded.ByStatus(status)!.ReductionAt(90) / 100f,
        1179 => CombatMnkEarthRules.Rule.ReductionPercent / 100f,
        1176 => .15f,
        _ => ConfirmsIncomingDamage ? CombatJobModelBridge.SamuraiDamageReduction90(status) : null
    };

    public IEnumerable<ushort> EnemyDebuffs(SimCharacter caster)
    {
        var own = caster.ActiveStatusSnapshot.Select(s => s.StatusId);
        // The invisible emitter is not the hostile target players can debuff.
        // There is no unique fallback owner while both P2 forms are up.
        if (caster is not SimEnemy { BNpcBaseId: BNpcBaseId.OmegaHelper } ||
            run.Boss is not { IsActive: true } boss || !world.Children.Contains(boss)) return own;
        return own.Concat(boss.ActiveStatusSnapshot.Select(s => s.StatusId)
            .Where(id => id is 1193 or 1195 or 1203)).Distinct();
    }

    private static IncomingHit Sample(uint tank, uint other, int shared = 0, float through = 1f) =>
        new(tank, other, tank, other, RetailThrough: through) { ReferenceRecipients = shared };

    private static IncomingHit Raw(uint tank, uint physical, uint magical, int shared = 0) =>
        new(tank, physical, tank, physical) { CasterAndHealer = magical, ReferenceRecipients = shared };

    // Only tanks were hit by these attacks. The mechanic checks a buster's
    // recipient separately. A normal swing still hits a substitute holder.
    private static IncomingHit Tank(uint value) => Sample(value, value);

    // 31668 has three marked hits and 21 collateral hits. No tank was
    // marked, so retain the physical-party estimate for that unobserved case.
    internal static readonly IncomingHit MarkedMeteor = Raw(68_500, 68_500, 63_700);
    private static readonly IncomingHit MeteorSplash = Raw(4_600, 7_300, 6_600);

    public IncomingHit? AssignedDamage(EnemyAction action, SimCharacter caster)
    {
        var single = Hit(action, caster);
        // Forecast only. Both Patch emitters and the stack still resolve
        // independently against the actual recipients and remaining shields.
        if (single is { } stack && action.ActionId == ActionId.CriticalSynchronizationBug &&
            Hit(TopActions.HwTetherBreak, caster) is { AmplifiedBy: { } vuln } patch)
        {
            var scale = 1 + (uint)vuln.Multiplier;
            return Raw(stack.Tank + scale * patch.Tank, stack.Other + scale * patch.Other,
                stack.CasterAndHealer!.Value + scale * patch.CasterAndHealer!.Value);
        }
        if (single == null || action.ActionId is not (ActionId.MeteorStack or ActionId.MeteorFlare)) return single;
        var marked = action.ActionId == ActionId.MeteorFlare;
        var main = marked ? MarkedMeteor : single.Value;
        var count = marked ? 2u : 3u;
        return Raw(main.Tank + count * MeteorSplash.Tank, main.Other + count * MeteorSplash.Other,
            main.CasterAndHealer!.Value + count * MeteorSplash.CasterAndHealer!.Value);
    }

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
    {
        if (!ConfirmsIncomingDamage || caster is not SimEnemy { SpawnConfig.IsHostile: true }) return null;
        var p5 = run.Phase == TopZone.P5;
        return action.ActionId switch
        {
            ActionId.BeetleAuto => Tank(34_200),
            ActionId.StorageViolationSolo => Raw(22_000, 35_500, 33_000),
            ActionId.Blaster_7B0A => Raw(21_700, 32_200, 32_100),
            ActionId.GuidedMissileKyrios => Raw(39_200, 61_400, 55_500),
            ActionId.CondensedWaveCannonKyrios => Raw(33_400, 60_000, 56_200, 3),
            ActionId.DiffuseWaveCannonKyrios => Tank(60_600),
            ActionId.WaveCannonKyrios => Raw(21_000, 34_500, 32_300),

            ActionId.Unknown7bfe => Tank(37_500),
            ActionId.Unknown7bff => Tank(37_800),
            ActionId.SolarRay_7E6A => Tank(191_600),
            ActionId.SolarRay_7E6B => Tank(183_800),
            ActionId.OptimizedFireIII => Raw(18_100, 32_700, 28_500),
            ActionId.Spotlight => Raw(34_500, 56_500, 51_400, 4),
            ActionId.CosmoMemoryP2 => Raw(57_700, 93_700, 90_600),
            ActionId.OptimizedMeteorHit => Sample(8_362, 13_536),
            ActionId.BladedanceHit => Tank(223_200),
            ActionId.BeyondDefenseAOE => Raw(20_300, 26_100, 26_100),
            ActionId.PilePitch => p5 ? Raw(23_700, 47_300, 45_500, 3) : Raw(23_700, 29_300, 35_000, 4),

            // Only non-tanks took the solo sniper in this pull.
            ActionId.SniperCannon => Raw(47_800, 79_900, 71_900),
            ActionId.HighPoweredSniperCannon => Raw(47_800, 78_300, 71_900, 2),
            ActionId.FinalAuto => Tank(36_900),
            ActionId.HelloWorld => Raw(47_500, 78_300, 69_800),
            ActionId.CriticalSynchronizationBug => Raw(25_000, 42_900, 38_800, 2),
            ActionId.CriticalOverflowBug => Raw(25_000, 39_900, 37_900),
            // Both ends emit 31587. In each unshielded pair the second release
            // sees the first release's short vulnerability (roughly sixfold).
            ActionId.HwTetherBreak => Raw(2_100, 3_300, 3_050) with
                { AmplifiedBy = (StatusId.MagicVulnerabilityUpMini, 6) },
            ActionId.CriticalError => Raw(55_100, 87_700, 81_100),
            ActionId.OversampledWaveCannonAoe => p5 ? Raw(23_500, 50_100, 46_100) : Raw(29_900, 49_800, 45_800),
            ActionId.WaveCannonP4Protean => Raw(23_200, 35_000, 32_000),
            ActionId.WaveCannonP4Stack => Raw(34_400, 52_000, 48_500, 4),
            ActionId.BlueScreenEffect => Raw(43_700, 76_000, 72_500),

            // Successful swaps only. An immunity and a double hit on the same
            // vulnerable target are not samples of a clean second Solar Ray.
            ActionId.SolarRay => Tank(299_700),
            ActionId.SolarRay_7B01 => Tank(281_600),
            ActionId.SolarRay_81AD => Tank(284_900),
            ActionId.SolarRay_7B02 => Tank(294_500),
            ActionId.Unknown7c01 => Tank(35_700),
            ActionId.Unknown7c02 => Tank(30_900),
            ActionId.RunMiDeltaVersion or ActionId.RunMiSigmaVersion or ActionId.RunMiOmegaVersion =>
                Raw(83_400, 138_000, 128_500),
            ActionId.StorageViolationPair => Raw(22_300, 35_300, 31_100),
            ActionId.HyperPulseSigma => Raw(43_500, 69_300, 61_400),
            ActionId.WaveCannonAoe => Raw(41_900, 70_700, 65_700),
            ActionId.BlasterAoe => Raw(28_800, 49_600, 44_000),
            ActionId.HelloNearWorld or ActionId.HelloNearWorldJump => Raw(28_800, 49_600, 44_900),
            ActionId.HelloDistantWorld or ActionId.HelloDistantWorldJump => Raw(28_600, 51_300, 46_200),
            ActionId.BlindFaithEffect => Raw(48_100, 73_800, 70_500),

            ActionId.CosmoMemory => Raw(229_100, 378_600, 371_100),
            ActionId.MagicNumber => Raw(179_700, 300_200, 265_200),
            // 12 shield-free hits constrain the tank base to 37,215–37,360 at ±5%.
            // Other recipients use the median defense ratios from 31649, 31659 and 32699.
            ActionId.FlashGale => Raw(37_300, 61_600, 58_600) with { PiercesTankProtection = true },
            ActionId.CosmoDive_7BA7 => Tank(257_100),
            ActionId.CosmoDive_7BA8 => Raw(97_200, 97_200, 91_800, 6),
            ActionId.WaveCannonWildCharge => Raw(359_800, 112_600, 105_000),
            ActionId.WaveCannonProtean => Raw(54_700, 87_900, 79_100),
            ActionId.MeteorStack => Raw(35_200, 58_800, 55_000, 5),
            ActionId.MeteorFlare => MeteorSplash,
            ActionId.MeteorSpread => Raw(59_500, 102_300, 93_500),
            _ => null
        };
    }
}
