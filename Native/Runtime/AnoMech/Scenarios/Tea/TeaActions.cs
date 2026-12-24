using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea;

public static class TeaActions
{

    private static readonly VulnSpec MagicallyVulnerable = VulnerableTo(StatusId.MagicVulnerabilityUp);
    private static readonly VulnSpec PhysicallyVulnerable = VulnerableTo(StatusId.PhysicalVulnerabilityUp);

    // A second Limit Cut hit lands on the first's Physical Vulnerability Up.
    private static readonly VulnSpec LimitCutHit = VulnerableTo(StatusId.PhysicalVulnerabilityUp);

    // 90° wide. The bait takes it, and anyone else in it dies.
    public static EnemyAction AlphaSword(SimCharacter bait) => new(ActionId.AlphaSword)
    {
        Cast = new() { AnimationLock = 1.5f },
        Area = new() { Size = MathF.PI / 4f },
        Effects =
        [
            OnOnly(bait, Damage(LimitCutHit), ApplyStatus(StatusId.MagicVulnerabilityUp, 10f), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 17f),
                Knockback(KnockbackId.AlphaSword, resistance: KnockbackResistance.Resistible)),
            OnAllBut(bait, Damage(Lethal)),
        ],
        Timing = new() { DamageDelay = 0.31f },
    };

    public static readonly EnemyAction LinkUp = Visual(ActionId.LinkUp, 2.1f);

    public static readonly EnemyAction MissileCommand = Visual(ActionId.MissileCommand, 3.1f);

    public static readonly EnemyAction SuperJump = Visual(ActionId.SuperJump, 0.2f);
    public static readonly EnemyAction ApocalypticRay = Visual(ActionId.ApocalypticRay, 7.1f);

    public static readonly EnemyAction EyeOfTheChakram = new(ActionId.EyeOfTheChakram)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(Lethal)],
        Timing = new() { DamageDelay = 1.15f },
    };

    // Exactly three in it and it goes off on nobody; otherwise everyone in it dies.
    public static readonly EnemyAction Enumeration = new(ActionId.Enumeration)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { AdjustTargets = (ctx, hits) => hits.Count == 3 ? [] : hits },
        Effects = [Damage(Lethal)],
        Timing = new() { DamageDelay = 0.5f },
        DeathExplanation = "not exactly three in an Enumeration",
    };

    // Its farthest player takes it; anyone it lands on beside them dies. UNVERIFIED in P2: the animation lock.
    public static readonly EnemyAction SuperJumpLanding = new(ActionId.SuperJumpLanding)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [OnTarget(Damage()), OnOthers(Damage(Lethal))],
        Timing = new() { DamageDelay = 0.98f },
    };

    // UNVERIFIED: 90 degrees wide, and P2's animation lock.
    public static readonly EnemyAction ApocalypticRayHit = new(ActionId.ApocalypticRayHit)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { Size = MathF.PI / 4f },
        Effects = [Damage(Lethal)],
        Timing = new() { DamageDelay = 0.18f },
    };

    // -- Temporal Stasis --
    public static readonly EnemyAction TemporalStasis = Visual(ActionId.TemporalStasis, 5.1f);

    // UNVERIFIED: 90 degrees wide. Cruise Chaser fires it on himself along his facing, having turned to
    // `bait`: the bait takes it unless a Flarethrower already burnt them, and anyone else in it dies.
    public static EnemyAction AlphaSwordP3(SimCharacter bait) => new(ActionId.AlphaSwordP3)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { Size = MathF.PI / 4f },
        Effects =
        [
            OnOnly(bait, Damage(PhysicallyVulnerable.VulnerableTo(StatusId.FireResistanceDownII)), ApplyStatus(StatusId.MagicVulnerabilityUp, 5f), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 5f)),
            OnAllBut(bait, Damage(Lethal)),
        ],
        Timing = new() { DamageDelay = 0.3f },
    };

    // About 90 degrees wide: everyone in it takes it, and a second one on its Fire Resistance Down II kills.
    public static readonly EnemyAction FlarethrowerP3 = new(ActionId.FlarethrowerP3)
    {
        Cast = new() { AnimationLock = 2.1f },
        Area = new() { Size = MathF.PI / 4f },
        Effects = [Damage(MagicallyVulnerable.VulnerableTo(StatusId.FireResistanceDownII)), ApplyStatus(StatusId.FireResistanceDownII, 6f)],
        Timing = new() { DamageDelay = 0.8f },
    };

    // Brute Justice fires it on himself along his facing, having turned to `bait`: the bait takes
    // it, and anyone else in it dies.
    public static EnemyAction FlarethrowerStasis(SimCharacter bait) => FlarethrowerP3 with
    {
        Effects =
        [
            OnOnly(bait, Damage(MagicallyVulnerable.VulnerableTo(StatusId.FireResistanceDownII)), ApplyStatus(StatusId.FireResistanceDownII, 6f)),
            OnAllBut(bait, Damage(Lethal)),
        ],
    };

    public static readonly EnemyAction PlaintOfSeverity = new(ActionId.PlaintOfSeverity)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [Damage(MagicallyVulnerable), ApplyStatus(StatusId.MagicVulnerabilityUp, 4f), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 11f)],
        Timing = new() { DamageDelay = 0.66f },
    };

    // On a tethered pair alone: `shown` damage each, or both die when `broken` says how the pair broke
    // its tether's rule.
    public static EnemyAction PlaintOfSurety(SimCharacter first, SimCharacter second, string? broken, uint shown = 1) => new(ActionId.PlaintOfSurety)
    {
        Cast = new() { AnimationLock = 1.1f },
        Area = new() { AdjustTargets = (_, hits) => hits.Where(h => h == first || h == second).ToList() },
        Effects = [broken == null ? new SuretyDamage(shown) : Damage(Lethal)],
        Timing = new() { DamageDelay = 0.66f },
        DeathExplanation = broken,
    };

    private sealed class SuretyDamage(uint amount) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var target in hits) ctx.ShowDamage(target, amount, DamageKind.Magic);
        }
    }

    // -- P3 --
    public static readonly EnemyAction AlexanderPrimeAttack = AutoAttack(ActionId.AlexanderPrimeAttack, 0.5f);

    public static readonly EnemyAction ChasteningHeat = new(ActionId.ChasteningHeat)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(TankBuster), ApplyStatus(StatusId.MagicVulnerabilityUp, 10f)],
        Timing = new() { DamageDelay = 1.10f },
    };

    // UNVERIFIED: 90 degrees wide. On Chastening Heat's Magic Vulnerability Up it takes an invuln.
    public static readonly EnemyAction DivineSpear = new(ActionId.DivineSpear)
    {
        Cast = new() { AnimationLock = 2.1f },
        Area = new() { Size = MathF.PI / 4f },
        Effects = [Damage(VulnerableTo(StatusId.MagicVulnerabilityUp, 1f) with { TankInvulnerabilityCoversVulnerability = true }, TankBuster)],
        Timing = new() { DamageDelay = 0.80f },
    };

    public static readonly EnemyAction InceptionFormation = Visual(ActionId.InceptionFormation, 3.1f);
    public static readonly EnemyAction InceptionVisual = Visual(ActionId.InceptionVisual, 3.1f);
    public static readonly EnemyAction JudgmentCrystal = Visual(ActionId.JudgmentCrystal, 3.1f);
    public static readonly EnemyAction UndyingAffection = Visual(ActionId.UndyingAffection, 3.1f);
    public static readonly EnemyAction TetrashatterVisual = Visual(ActionId.TetrashatterVisual, 1.1f);
    // Its animation hides Alexander Prime until he reappears for Sacrament.
    public static readonly EnemyAction Inception = Visual(ActionId.Inception, 4.1f);
    public static readonly EnemyAction WormholeFormation = Visual(ActionId.WormholeFormation, 3.1f);
    public static readonly EnemyAction LimitCutP3 = Visual(ActionId.LimitCutP3, 3.1f);
    public static readonly EnemyAction VoidOfRepentance = Visual(ActionId.VoidOfRepentance, 2.1f);
    public static readonly EnemyAction SummonAlexander = Visual(ActionId.SummonAlexander, 4.1f);
    public static readonly EnemyAction DivineJudgment = Visual(ActionId.DivineJudgment, 2.1f);
    public static readonly EnemyAction DivineJudgmentSuccess = Visual(ActionId.DivineJudgmentSuccess, 2.1f);
    public static readonly EnemyAction DivineJudgmentCountdown = Visual(ActionId.DivineJudgmentCountdown, 13.4f);

    // On Physical Vulnerability Up the landing is a tank's to take: 22-29k on a tank, 43k on anyone else.
    public static readonly EnemyAction SuperJumpLandingVulnerable = SuperJumpLanding with
    {
        Effects = [OnTarget(Damage(TankBuster)), OnOthers(Damage(Lethal))],
    };

    // Its own player takes it. UNVERIFIED: anyone else in it dies.
    public static readonly EnemyAction JudgmentCrystalAoe = new(ActionId.JudgmentCrystalAoe)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [OnTarget(Damage()), OnOthers(Damage(Lethal))],
        Timing = new() { DamageDelay = 0.6f },
        DeathExplanation = "stood in another player's Judgment Crystal",
    };

    // Its own player takes it, weakened by the orb's Damage Down. UNVERIFIED: anyone else in it dies.
    public static readonly EnemyAction Aetheroplasm = new(ActionId.Aetheroplasm)
    {
        Cast = new() { AnimationLock = 1.3f },
        Effects = [OnTarget(Damage()), OnOthers(Damage(Lethal))],
        Timing = new() { DamageDelay = 0.31f },
        DeathExplanation = "caught in another player's Plasmasphere",
    };

    // Before its first shrink it hits its own player for about 40k: past any non-tank's HP.
    public static readonly EnemyAction AetheroplasmUnshrunk = Aetheroplasm with
    {
        Effects = [OnTarget(Damage(TankBuster)), OnOthers(Damage(Lethal))],
        DeathExplanation = "caught in a Plasmasphere that hadn't shrunk",
    };

    // Two orbs' blasts overlapping: 5-18k on everyone, who live through it, and death for the two who set them off.
    public static EnemyAction ElectromagneticBurst(SimCharacter first, SimCharacter second) => Raidwide(ActionId.ElectromagneticBurst, 1.1f, 0.6f) with
    {
        Effects = [OnOnly(first, Damage(Lethal)), OnOnly(second, Damage(Lethal)), Damage()],
        DeathExplanation = "their Plasmasphere went off over another",
    };

    // An orb nobody set off goes off over everyone: 11-35k in real pulls. Its own player, who let it,
    // dies here.
    public static readonly EnemyAction Burst = Raidwide(ActionId.Burst, 1.1f, 0.4f) with
    {
        Effects = [OnTarget(Damage(Lethal)), OnOthers(Damage(MagicallyVulnerable))],
        DeathExplanation = "an orb nobody set off burst",
    };

    // About 150k on everyone: a tank's LB3 takes enough off, nothing short of it does.
    public static readonly EnemyAction DivineJudgmentRaidwide = new(ActionId.DivineJudgmentRaidwide)
    {
        Cast = new() { AnimationLock = 3.1f },
        Effects = [Damage(Normal.MinMit(0.8f)), ApplyStatus(StatusId.DownForTheCount, 57f, delayToEffectResult: true)],
        Timing = new() { DamageDelay = 0.18f },
        DeathExplanation = "no tank LB3 for Divine Judgment",
    };

    // Every shatter hits everyone, harder the closer: about 52.9k less 2.37k a yalm, never under 3.3k.
    // What a player takes from the four adds up and kills past their HP; a tank lives through it on the
    // mitigation that keeps the sum under it. UNVERIFIED inside 10y, where one crystal may hit harder still.
    public static EnemyAction Tetrashatter(Dictionary<SimCharacter, float> taken) => new(ActionId.Tetrashatter)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [new TetrashatterEffect(taken, 52900f, 2370f)],
        Timing = new() { DamageDelay = 0.80f },
        DeathExplanation = "the Judgment Crystals' shatters added up past their HP",
    };

    // A crystal set off on its own blows up telegraphed, out of the True Heart's reach: everyone takes
    // about 86.7k less 3.96k a yalm, never under 3.3k, added to what `taken` holds. `cause` names what
    // set it off; `spent` runs at its snapshot. UNVERIFIED inside 10y, where real hits at 6-8y ran
    // anywhere from 41k to 61k.
    public static EnemyAction TetrashatterFail(Dictionary<SimCharacter, float> taken, string cause, Action spent) => new(ActionId.TetrashatterFail)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [new TetrashatterEffect(taken, 86700f, 3960f, spent)],
        Timing = new() { DamageDelay = 1.21f },
        DeathExplanation = cause,
    };

    // Each hit adds to what its target took from the shatters before it.
    private sealed class TetrashatterEffect(Dictionary<SimCharacter, float> taken, float atCentre, float perYalm, Action? spent = null) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            spent?.Invoke();
            if (ctx.Numbers?.ConfirmsIncomingDamage == true)
            {
                new DamageEffect(VulnSpec.None, Normal, Distribution.Each, null, (_, target) =>
                {
                    var dx = target.Position.X - ctx.Origin.Position.X;
                    var dz = target.Position.Z - ctx.Origin.Position.Z;
                    var raw = (uint)MathF.Max(3300f, atCentre - perYalm * MathF.Sqrt(dx * dx + dz * dz));
                    return new IncomingHit(raw, raw, raw, raw);
                }).Apply(ctx, hits);
                return;
            }
            foreach (var target in hits)
            {
                var dx = target.Position.X - ctx.Origin.Position.X;
                var dz = target.Position.Z - ctx.Origin.Position.Z;
                var sum = taken[target] = taken.GetValueOrDefault(target) + MathF.Max(3300f, atCentre - perYalm * MathF.Sqrt(dx * dx + dz * dz));
                var hp = HitPoints(target);
                var severity = sum < hp ? Normal : DamageCheck.IsTank(target) ? TankBuster.MinMit(1f - hp / sum) : Lethal;
                Damage(severity).Apply(ctx, [target]);
            }
        }

        // Real max HP at the fight's item level.
        private static float HitPoints(SimCharacter target) => (target as ISimPartyMember)?.Role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => 46500f,
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => 32300f,
            PartyRole.PhysRangedDps => 32200f,
            _ => 29300f,
        };
    }

    public static readonly EnemyAction TrueHeartSuccess = new(ActionId.TrueHeartSuccess)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects = [ApplyStatus(StatusId.EnigmaCodex, 0f)],
    };

    public static readonly EnemyAction SacramentInception = new(ActionId.SacramentInception)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(Lethal)],
        Timing = new() { DamageDelay = 0.6f },
    };

    // Without the gold heart's flight nothing shows where it comes from, so the party can but guess
    // where to stand clear. Whoever `mistakes` names, whose crystal kept the heart from turning gold,
    // dies to it wherever they stand, which the real one doesn't do. `why` says how the heart failed.
    public static EnemyAction SacramentUnforeseen(string? why, IReadOnlyDictionary<SimCharacter, string> mistakes) => SacramentInception with
    {
        Area = new() { AdjustTargets = (_, hits) => hits.Union(mistakes.Keys.Where(m => m.IsAlive())).ToList() },
        Effects = [new MistakesKill(mistakes), Damage(Lethal)],
        DeathExplanation = Because("the True Heart never turned gold to show where Sacrament would come from", why),
    };

    private sealed class MistakesKill(IReadOnlyDictionary<SimCharacter, string> mistakes) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var target in hits)
                if (mistakes.TryGetValue(target, out var mistake)) ctx.Kill(target, mistake);
        }
    }

    private static string Because(string what, string? why) => why is null ? what : $"{what} ({why})";

    // Alexander Prime powered up by the True Heart: 130-145k, past anyone's HP.
    public static EnemyAction PlaintOfSeverityPoweredUp(string? why) => PlaintOfSeverity with
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = Because("the True Heart reached Alexander Prime", why),
    };

    public static readonly EnemyAction SacramentWormhole = new(ActionId.SacramentWormhole)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(Lethal)],
        Timing = new() { DamageDelay = 0.6f },
    };

    // UNVERIFIED: that fewer than three in it die.
    public static readonly EnemyAction PlaintOfSolidarity = new(ActionId.PlaintOfSolidarity)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects =
        [
            Damage(MagicallyVulnerable, split: Distribution.Stack(3)),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 4f),
            ApplyStatus(StatusId.PhysicalVulnerabilityUp, 11f),
        ],
        Timing = new() { DamageDelay = 0.66f },
    };

    // 93-168k each on Alexander Prime powered up by the True Heart, however many share it.
    public static EnemyAction PlaintOfSolidarityPoweredUp(string? why) => PlaintOfSolidarity with
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = Because("the True Heart reached Alexander Prime", why),
    };

    // Fired on himself, having turned to `bait`: the bait takes it, and anyone else in it dies.
    // UNVERIFIED: the knockback Limit Cut's charge has; every even number takes it knockback-immune.
    public static EnemyAction SuperBlasstyChargeP3(SimCharacter bait) => new(ActionId.SuperBlasstyChargeP3)
    {
        Cast = new() { AnimationLock = 1.7f },
        Effects =
        [
            OnOnly(bait, Damage(PhysicallyVulnerable), ApplyStatus(StatusId.MagicVulnerabilityUp, 10f), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 17f),
                new FilteredEffect([Knockback(KnockbackId.SuperBlasstyCharge, resistance: KnockbackResistance.Resistible)],
                    (ctx, hits) => hits.Where(m => !m.Placement().IsLookingAt(ctx.Caster.Position)))),
            OnAllBut(bait, Damage(Lethal)),
        ],
        Timing = new() { DamageDelay = 0.53f },
    };

    public static readonly EnemyAction Confession = Raidwide(ActionId.Confession, 1.1f, 0.6f) with
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a wormhole nobody soaked",
    };

    public static readonly EnemyAction Repentance1 = Repentance(ActionId.Repentance1);
    public static readonly EnemyAction Repentance2 = Repentance(ActionId.Repentance2);
    public static readonly EnemyAction Repentance3 = Repentance(ActionId.Repentance3);

    // UNVERIFIED: anything short of all eight in it kills those who are.
    public static readonly EnemyAction IncineratingHeat = new(ActionId.IncineratingHeat)
    {
        Cast = new() { AnimationLock = 2.1f },
        Effects = [Damage(split: Distribution.Stack(8))],
        Timing = new() { DamageDelay = 1.10f },
    };

    public static readonly EnemyAction MegaHoly = Raidwide(ActionId.MegaHoly, 2.1f, 1.19f);
    public static readonly EnemyAction JStorm = Raidwide(ActionId.JStorm, 2.1f, 1.16f);
    public static readonly EnemyAction JWave = Raidwide(ActionId.JWave, 1.1f, 0.6f);

    public static readonly EnemyAction EternalDarknessP3 = Raidwide(ActionId.EternalDarknessP3, 3.1f, 0.6f) with
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "Cruise Chaser wasn't down in time",
    };

    private static EnemyAction AutoAttack(uint actionId, float damageDelay) => new(actionId)
    {
        Cast = new() { AnimationLock = 0.1f },
        Effects = [Damage()],
        Timing = new() { DamageDelay = damageDelay },
    };

    // A soak on a Magic Vulnerability Up, or a second one within 3s, kills; nobody in it and the
    // wormhole goes off on everyone.
    private static EnemyAction Repentance(uint actionId) => new(actionId)
    {
        Cast = new() { AnimationLock = 1.1f },
        Effects =
        [
            Damage(MagicallyVulnerable.VulnerableTo(StatusId.VulnerabilityUp)),
            ApplyStatus(StatusId.MagicVulnerabilityUp, 10f),
            ApplyStatus(StatusId.VulnerabilityUp, 3f),
        ],
        Timing = new() { DamageDelay = 0.15f },
    };

    private static EnemyAction Visual(uint actionId, float animationLock) => new(actionId)
    {
        Cast = new() { AnimationLock = animationLock },
    };

    // Survivable by everyone.
    private static EnemyAction Raidwide(uint actionId, float animationLock, float damageDelay, VulnSpec? vulns = null) => new(actionId)
    {
        Cast = new() { AnimationLock = animationLock },
        Effects = [Damage(vulns ?? VulnSpec.None)],
        Timing = new() { DamageDelay = damageDelay },
    };
}
