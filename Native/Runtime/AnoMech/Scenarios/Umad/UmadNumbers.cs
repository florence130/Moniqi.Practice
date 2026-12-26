using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Scenarios.Umad.UmadConstants;

namespace AnoMech.Scenarios.Umad;

// Lv.100 raid practice estimates. Sources and calibration limits are in Sources/Encounters/Umad.
// Only routine hits have numbers. Geometry failures and puzzle checks keep their authored severity.
internal sealed class UmadNumbers(SimWorld world) : IDutyNumbers
{
    internal static uint Raidwide(uint id) => id switch
    {
        ActionId.LightOfJudgmentP1 or ActionId.LightOfJudgment or ActionId.Forsaken or ActionId.BowelsOfAgony or ActionId.GrandCross or
        ActionId.Inferno_Visual or ActionId.Tsunami_Visual or
        ActionId.UltimaUpsurge or ActionId.ForsakenP5Cast => id,
        ActionId.ChainUltimaCast => ActionId.ChainUltimaHit,
        _ => 0
    };

    internal static bool WhiteHolePending(IReadOnlyList<SimEnemy> targets) =>
        targets.Any(e => e.Casting is { IsBusy: true, ActionId: ActionId.WhiteHole });

    internal static bool HoldInput(SimCharacter actor) =>
        actor.FindStatus(StatusId.AccelerationBomb) is { RemainingTime: > 0 and < 1.2f };

    // The CN status confirms a penalty, but the magnitude is not in the row. Use a practice estimate.
    internal static int HealingPercent(SimCharacter actor) => actor.HasStatus(StatusId.Accretion) ? 50 : 100;

    internal static (bool Ordered, SimCharacter? Target) RecoveryOrder(SimWorld arena, int stage, float waitUntil)
    {
        if (stage != 3) return default;
        SimCharacter? first = null;
        var resistance = false;
        var critical = 0;
        foreach (var actor in arena.Party.ActiveMembers())
        {
            if (!actor.IsAlive()) continue;
            if (actor.HasStatus(StatusId.Accretion))
            {
                if (first == null || actor is ISimPartyMember { Role: PartyRole.RegenHealer or PartyRole.ShieldHealer })
                    first = actor;
            }
            else if (actor.Health * 3UL < actor.MaxHealth) ++critical;
            resistance |= actor.HasStatus(StatusId.EarthResistanceDownII);
        }
        if (first == null || critical >= 3) return default;
        return (true, resistance || arena.Events.Elapsed < waitUntil ? null : first);
    }

    // Thaliak's phase damage budgets. The first hit below the threshold must meet the
    // budget, so (budget * 100 - 1) / (100 - threshold) recovers a compatible maximum.
    internal const uint P1Health = (uint)((47_882_053UL * 100 - 1) / 85);
    internal const uint P2Health = 44_109_275 + 1; // The original remains alive at 1 HP.
    internal const uint TwinHealth = 75_105_338 / 2;
    internal const uint P4Health = (uint)((32_008_646UL * 100 - 1) / 75);
    internal const uint P5Health = 56_943_803;

    // Practice estimate for an eight-weapon i795 party. Never use an individual job's
    // attributes, medicine, or damage buffs to vary the party's limit break.
    private const uint MeleeThreeEstimate = 1_590_000;

    public uint HealthFloor(uint id) => id is BNpcBaseId.KefkaP3 or BNpcBaseId.GodKefka or BNpcBaseId.Kefka ? 1u : 0u;
    public bool ConfirmsIncomingDamage => world.PrepareEnemyDamageAbsorption != null;
    public bool TracksLethalDamageForLimitBreak => ConfirmsIncomingDamage;
    public bool ConsumeLethalProtection(SimCharacter target)
    {
        if (!target.HasStatus(StatusId.PrimordialCrust)) return false;
        target.RemoveStatus(StatusId.PrimordialCrust);
        return true;
    }
    public float? PartyDamageReduction(ushort status) => ConfirmsIncomingDamage ? IncomingDamage.Level100PartyReduction(status) : null;
    public uint PartyDamageDivisor(SimCharacter source, SimEnemy target, uint actionId) =>
        !LimitBreakHandler.IsDamageLimitBreak(actionId) && source.HasStatus(StatusId.DamageDown) ? 10u : 1u;
    public uint? MeleeLimitBreakDamage(SimCharacter user, SimEnemy target, uint actionId) =>
        LimitBreakHandler.IsMeleeThree(actionId) && user.Proxy is { } proxy &&
        LimitBreakHandler.ActionId(proxy.ClassJob, 3) == actionId && UmadRun.CanHit(world, user, target)
            ? MeleeThreeEstimate : null;

    // Per-hit references, never timeline totals. Stack rows are per person at the
    // stated headcount. IncomingDamage applies reference / actual exactly once.
    public IncomingHit? Hit(EnemyAction action, SimCharacter caster) => action.ActionId switch
    {
        ActionId.AutoAttack1 => caster is SimEnemy enemy ? enemy.BNpcBaseId switch
        {
            BNpcBaseId.KefkaP3 => TankHit(158_451, physical: true),
            BNpcBaseId.GodKefka => TankHit(96_809, physical: true),
            BNpcBaseId.ChaosP3 => TankHit(153_466, physical: true),
            BNpcBaseId.Kefka => TankHit(95_527, physical: true),
            _ => null
        } : null,
        ActionId.AutoAttack2 => TankHit(120_835, physical: true),

        // P1. Two independent cone hits and three independent Hyperdrives.
        ActionId.ViciousDestruction1 => TankHit(1_025_720),
        ActionId.ViciousDestruction2 => TankHit(1_020_666),
        ActionId.Overdrive => TankHit(579_549),
        ActionId.LightOfJudgmentP1 => Magic(309_023),
        ActionId.BlizzardIIIBlowout_Real or ActionId.BlizzardIIIBlowout_FakeAnim => Magic(210_019),
        ActionId.ThrummingThunderIII_Real or ActionId.ThrummingThunderIII_FakeAnim => Magic(194_824),
        ActionId.AveMaria => Magic(192_456),
        ActionId.IndolentWill => Magic(211_863),
        ActionId.FlagrantFireStack => Magic(211_571, 4),
        ActionId.FlagrantFireSpread => Magic(220_657),
        ActionId.WaveCannonLaser => Magic(327_868),
        ActionId.TowerExplosion => Magic(327_595),
        ActionId.TowerBigBang => Magic(14_000),
        ActionId.DoubleTroubleTrapStack => Magic(182_000, 3), // excludes the holder
        ActionId.IndulgentWill => Magic(219_477),
        ActionId.IdyllicWill => Magic(218_222),
        ActionId.GravityBullet => Magic(221_216, 2),
        ActionId.HeavyGravity => Magic(50_000, 4),
        ActionId.RockBullet => Magic(22_199),

        // The Balance quotes the high raw roll with both tanks present. The solo hit doubles.
        ActionId.UltimateEmbrace => TankHit(1_300_000, 2, physical: true),
        ActionId.WingsOfDestructionDoubleHit => TankHit(646_810),
        ActionId.LightOfJudgment => Magic(424_113),
        ActionId.Forsaken => Magic(562_117),
        ActionId.FutureSEnd_Resolve or ActionId.FutureSEnd_CloneResolve => Magic(173_104),
        ActionId.PastSEnd_Resolve or ActionId.PastSEnd_CloneResolve => Magic(230_283),
        ActionId.Spelldriver => Magic(196_816, 3),
        ActionId.Spellscatter => Magic(207_036),
        ActionId.Spellwave => Magic(200_841),
        ActionId.KnockDown => Magic(191_330, 4),
        ActionId.StompAMole => Magic(229_536, 2),

        // P3. Position, first-hit status and tank protection resolve separately for each hit.
        ActionId.ThunderIII_Resolve => TankHit(674_286) with { AmplifiedBy = (StatusId.LightningResistanceDownII, 5f) },
        ActionId.BowelsOfAgony => Magic(174_230),
        ActionId.ChaoticBlaze => Magic(282_622),
        ActionId.BlazeCrystal => Magic(287_705),
        ActionId.ChaoticTsunami => Magic(274_248),
        ActionId.TsunamiCrystal => Magic(262_491),
        ActionId.Shockwave or ActionId.ShockwaveCone => Magic(226_275),
        // The final center circle has no separate public roll. Use the preceding slap.
        ActionId.SlapHappy_Slap or ActionId.SlapHappy_FinalSlap => Physical(200_938),
        ActionId.LookUponMeAndDespair_Omen => Physical(187_902),
        ActionId.ShockingImpact => Magic(225_509, 8),
        ActionId.Earthquake_Cleanse => Magic(101_287),
        ActionId.Cyclone => Magic(202_029, 2) with { AmplifiedBy = (StatusId.WindResistanceDownII, 5f) },
        ActionId.UmbraSmash => Magic(10_442),
        ActionId.UltimaBlasterCharge => Magic(133_817),
        ActionId.UltimaBlaster => Magic(89_341),
        ActionId.Nothingness => Magic(22_079),

        // P4. The question mark changes the shape, not the element.
        ActionId.GrandCross => Magic(306_476),
        ActionId.Inferno_Visual => Magic(226_592),
        ActionId.Tsunami_Visual => Magic(234_208),
        ActionId.DeathBolt_Lie => Magic(174_542, 3),
        ActionId.DeathBolt => Magic(174_542),
        ActionId.DeathWave => Magic(167_701, 3),
        ActionId.DeathWave_Lie => Magic(167_701),
        ActionId.UltimaUpsurge => Magic(229_512),

        // P5. Repeater, Flood and Forsaken have separate scheduled casts for every pulse.
        ActionId.ChainUltimaHit => Magic(133_000),
        ActionId.MagicStrikeTank => TankHit(420_000, 2),
        ActionId.MagicStrikeHealer => Magic(83_781, 2),
        ActionId.MagicStrikeDps => Magic(90_900, 4),
        ActionId.ChaoticFlood => Magic(77_607, 8),
        ActionId.OrchestraFlare => TankHit(369_595),
        ActionId.OrchestraHoly => Magic(176_667),
        ActionId.ChaoticFlare => TankHit(350_000, 2),
        ActionId.FlareSpread => TankHit(333_656),
        ActionId.ChaoticHoly => Magic(151_000, 4),
        ActionId.CelestriadFireIII => Magic(166_806, 2),
        ActionId.CelestriadBlizzardIII => Magic(209_095, 2),
        ActionId.CelestriadThunderIII => Magic(176_249, 2),
        ActionId.ExaflareSpread => Magic(171_722),
        ActionId.ForsakenP5Cast => Magic(426_246),
        ActionId.ForsakenP5Pulse => Magic(331_395),
        ActionId.ForsakenBonds => Magic(303_734, 8),

        // No comparable public per-target sample for these failure hits.
        ActionId.BlackSpark => FromPartyMean(41_500),
        ActionId.StardustFireIII or ActionId.StardustBlizzardIII or ActionId.StardustThunderIII => FromPartyMean(102_000),
        _ => null
    };

    // The source generator retains a high unmitigated hit per action. Recover a
    // practice midpoint before Core rolls variance. Tank samples already include
    // passive defence. Use i790 ratios only to estimate a DIFFERENT recipient.
    private const double TankToPhysicalDps = .60 * .80 * .986 / .78;
    private static uint Mean(uint high) => (uint)System.Math.Round(high / (1 + (double)IncomingDamage.Variance));
    private static IncomingHit Magic(uint high, int share = 0) => FromPartyMean(Mean(high), share);
    private static IncomingHit Physical(uint high)
    {
        var mean = Mean(high);
        return Profile((uint)System.Math.Round(mean * TankToPhysicalDps), mean, 84, 0);
    }
    private static IncomingHit FromPartyMean(uint mean, int share = 0) =>
        Profile((uint)System.Math.Round(mean * TankToPhysicalDps), mean, 72, share);
    private static IncomingHit TankHit(uint high, int share = 0, bool physical = false)
    {
        var tank = Mean(high);
        return Profile(tank, (uint)System.Math.Round(tank / TankToPhysicalDps), physical ? 84u : 72u, share);
    }

    private static IncomingHit Profile(uint tank, uint other, uint casterPercent, int share) =>
        new(tank, other, tank, other)
        {
            CasterAndHealer = (other * casterPercent + 39) / 78,
            ReferenceRecipients = share
        };
}
