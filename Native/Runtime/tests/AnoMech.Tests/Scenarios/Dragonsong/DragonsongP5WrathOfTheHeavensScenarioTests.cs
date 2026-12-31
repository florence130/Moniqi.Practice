using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// Dive from the north with Ser Grinnaux there (pocket 9y north). Blue marker D1; tethers H1 (to 5:15)
// and caster (to 6:45); Thunderstruck off tank and ranged; green marker main tank; Liquid Heaven
// shield healer; Altar Flare H1. The idle five spread 2 to 4 o'clock in party order: MT, OT, H2, D2,
// ranged. Only green is anchored across from Grinnaux during Revealed.
public class DragonsongP5WrathOfTheHeavensScenarioTests
{
    // The block opens with the rewind's last IntroLead seconds; the times below are P5 log time.
    private const float Lead = DragonsongP5WrathOfTheHeavensScenario.IntroLead;

    internal static void Fixed(DragonsongP5WrathOfTheHeavensStateOverrides o)
    {
        o.DiveCardinal = 0;
        o.GrinnauxOnDiveSide = true;
        o.LeapTarget = PartyRole.MeleeDpsA;
        o.SpiralTargets = [PartyRole.RegenHealer, PartyRole.CasterDps];
        o.Thunderstruck = [PartyRole.OffTank, PartyRole.PhysRangedDps];
        o.GreenTarget = PartyRole.MainTank;
        o.LiquidTarget = PartyRole.ShieldHealer;
        o.AltarTarget = PartyRole.RegenHealer;
    }

    [Test]
    public void BothFlameBaitsExcludeLightningButGreenCanTakeEitherLightningOrAltar()
    {
        var greenAltar = false;
        var greenLightning = false;
        for (var i = 0; i < 512; i++)
        {
            var state = new DragonsongP5WrathOfTheHeavensState(new Rng(i));
            Assert.That(state.Thunderstruck, Has.Count.EqualTo(2));
            Assert.That(state.Thunderstruck, Does.Not.Contain(state.AltarTarget));
            Assert.That(state.Thunderstruck, Does.Not.Contain(state.LiquidTarget));
            Assert.That(state.Vulnerable(state.LiquidTarget) || state.LiquidTarget == state.GreenTarget, Is.False);
            Assert.That(state.Vulnerable(state.AltarTarget) || state.AltarTarget == state.GreenTarget, Is.True);
            greenAltar |= state.AltarTarget == state.GreenTarget;
            greenLightning |= state.Thunderstruck.Contains(state.GreenTarget);
        }
        Assert.That(greenAltar && greenLightning, Is.True);
    }

    [Test]
    public void ConflictingFireOverridesCannotRouteLightningPlayersAsFireBaits()
    {
        var overrides = new DragonsongP5WrathOfTheHeavensStateOverrides();
        Fixed(overrides);
        overrides.Thunderstruck = [overrides.LiquidTarget!.Value, overrides.AltarTarget!.Value];
        var state = new DragonsongP5WrathOfTheHeavensState(new Rng(18), overrides);
        Assert.That(state.Thunderstruck, Does.Not.Contain(state.AltarTarget));
        Assert.That(state.Thunderstruck, Does.Not.Contain(state.LiquidTarget));
    }

    [Test]
    public void RevealedDoesNotPredictEitherChase([Values] bool sameSide)
    {
        Vector3[]? baseline = null;
        var baits = new[] { PartyRole.ShieldHealer, PartyRole.MeleeDpsB };
        var altars = new[] { PartyRole.RegenHealer, PartyRole.CasterDps, PartyRole.MeleeDpsA, PartyRole.MainTank };
        foreach (var liquid in baits)
        foreach (var altar in altars)
        {
            Vector3[]? revealed = null;
            var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
            {
                PlayerRole = PartyRole.MainTank, StopAt = Lead + 58.2f, WriteArtifactsOnFailure = false,
                Overrides = settings =>
                {
                    var o = (DragonsongP5WrathOfTheHeavensStateOverrides)settings;
                    Fixed(o);
                    o.GrinnauxOnDiveSide = sameSide;
                    o.LiquidTarget = liquid;
                    o.AltarTarget = altar;
                },
                Probe = p =>
                {
                    if (p.Crossed(Lead + 46.9f))
                        revealed = Enum.GetValues<PartyRole>().Select(r => p.Member(r)!.Position).ToArray();
                },
            });
            Assert.That(revealed, Is.Not.Null);
            baseline ??= revealed;
            Assert.That(revealed, Is.EqualTo(baseline), $"Liquid {liquid}, Altar {altar}");
            Assert.That(run.Passed, Is.True, run.ToString);
        }
    }

    private sealed class SprintOnCooldown : IDutyNumbers, IPartyNavigation
    {
        public bool Requested { get; private set; }
        public bool UseSteeredArrival => false;
        public bool UsesCasterArrival(SimParty party, SimCharacter member) => false;
        public float? CastDeadline(SimParty party, SimCharacter member, float? casterArrival, float? arrival) => null;
        public IncomingHit? Hit(EnemyAction action, SimCharacter caster) => null;
        public float? TravelSpeed(SimWorld world, SimCharacter member, float distance, bool sprint)
        {
            if (sprint && world.Events.Elapsed > Lead + 51f) Requested = true;
            return AiManager.RunSpeed;
        }
    }

    [Test]
    public void AllFourLiquidStartsCanReturnWithoutAnotherSprint([Values] bool sameSide)
    {
        foreach (var liquid in new[] { PartyRole.OffTank, PartyRole.ShieldHealer, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps })
        {
            var navigation = new SprintOnCooldown();
            var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
            {
                PlayerRole = PartyRole.MainTank, StopAt = Lead + 58.2f, WriteArtifactsOnFailure = false,
                Overrides = settings =>
                {
                    var o = (DragonsongP5WrathOfTheHeavensStateOverrides)settings;
                    Fixed(o);
                    o.GrinnauxOnDiveSide = sameSide;
                    o.Thunderstruck = [PartyRole.RegenHealer, PartyRole.CasterDps];
                    o.LiquidTarget = liquid;
                    o.AltarTarget = o.GreenTarget;
                },
                Probe = p =>
                {
                    if (p.Crossed(Lead + 40f)) p.World.Numbers = navigation;
                },
            });
            Assert.That(run.Passed, Is.True, $"{liquid}: {run}");
            Assert.That(navigation.Requested, Is.True);
        }
    }

    [Test]
    public void GreenAltarBaitLocksBothDivesBeforeTakingTheWestRoute([Range(0, 3)] int cardinal, [Values] bool sameSide)
    {
        var south = Bearing(cardinal * 90f + (sameSide ? 180f : 0f), 18f);
        var checkedLock = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank, StopAt = Lead + 57f,
            Overrides = settings =>
            {
                var o = (DragonsongP5WrathOfTheHeavensStateOverrides)settings;
                Fixed(o);
                o.DiveCardinal = cardinal;
                o.GrinnauxOnDiveSide = sameSide;
                o.AltarTarget = o.GreenTarget;
            },
            Probe = p =>
            {
                if (!p.Crossed(Lead + DragonsongP5WrathOfTheHeavensState.CauterizeCastAt)) return;
                Assert.That(Vector3.Distance(p.Member(PartyRole.MainTank)!.Position, south), Is.LessThan(.6f));
                checkedLock = true;
            },
        });
        Assert.That(run.Passed && checkedLock, Is.True, run.ToString);
    }

    [TestCase(false, false, 2)]
    [TestCase(false, true, 1)]
    [TestCase(true, false, 0)]
    public void OnlyConfirmedExpiringThunderstruckMarksExplode(bool reject, bool remove, int explosions)
    {
        var checkedMarks = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = Lead + 55.4f,
            Overrides = o => Fixed((DragonsongP5WrathOfTheHeavensStateOverrides)o),
            Probe = p =>
            {
                if (reject && p.Crossed(Lead + 37.9f))
                    foreach (var dragon in p.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.Darkscale))
                        ((FakeBattleChara)dragon.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == ActionId.ChainLightning ? 0u : null;
                if (p.Crossed(Lead + 38.9f))
                    Assert.That(p.World.Party.ActiveMembers().Any(m => m.ActiveStatuses.Any(s => s.StatusId == StatusId.Thunderstruck)), Is.False);
                if (!p.Crossed(Lead + 39.6f)) return;
                var marked = Enum.GetValues<PartyRole>()
                    .Where(r => p.Member(r)!.ActiveStatuses.Any(s => s.StatusId == StatusId.Thunderstruck)).ToArray();
                Assert.That(marked, Is.EquivalentTo(reject ? Array.Empty<PartyRole>() : new[] { PartyRole.OffTank, PartyRole.PhysRangedDps }));
                if (remove)
                {
                    var status = p.Member(PartyRole.OffTank)!.ActiveStatuses.Single(s => s.StatusId == StatusId.Thunderstruck);
                    p.Member(PartyRole.OffTank)!.RemoveStatus(StatusId.Thunderstruck, status.SourceObject);
                }
                checkedMarks = true;
            },
        });
        Assert.That(run.Passed && checkedMarks, Is.True, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.ChainLightningAoe), Is.EqualTo(explosions));
    }

    [TestCase(PartyRole.ShieldHealer)]
    [TestCase(PartyRole.RegenHealer)]
    public void KillingAFireBaitDoesNotCancelRemainingDrops(PartyRole bait)
    {
        var checkedDrops = false;
        uint source = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank, StopAt = Lead + 51.9f, WriteArtifactsOnFailure = false,
            Overrides = o => Fixed((DragonsongP5WrathOfTheHeavensStateOverrides)o),
            Probe = p =>
            {
                if (p.Crossed(Lead + 47.6f)) p.Member(bait)!.ApplyDamage(uint.MaxValue, 7);
                if (!p.Crossed(Lead + 51.85f)) return;
                source = p.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.Vedrfolnir).EntityId;
                Assert.That(p.Member(bait)!.Dead, Is.True);
                Assert.That(p.World.Children.OfType<SimEnemy>().Count(e => e.IsCasting && e.Casting.ActionId == ActionId.AltarFlareAoe), Is.EqualTo(3));
                checkedDrops = true;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(checkedDrops, Is.True, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.LiquidHeaven), Is.EqualTo(5));
        Assert.That(effects.Count(e => e.Source == source && e.Effect.ActionId == ActionId.LiquidHeaven), Is.EqualTo(5));
    }

    [Test]
    public void NeitherFireReassignsToFormerLightningWhenOnlyThoseTwoSurvive()
    {
        var checkedDrops = false;
        uint dragon = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = Lead + 50.3f, WriteArtifactsOnFailure = false,
            Overrides = o => Fixed((DragonsongP5WrathOfTheHeavensStateOverrides)o),
            Probe = p =>
            {
                if (p.Crossed(Lead + 47.6f))
                {
                    dragon = p.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.Vedrfolnir).EntityId;
                    foreach (var role in Enum.GetValues<PartyRole>())
                    {
                        var member = p.Member(role)!;
                        if (role is PartyRole.OffTank or PartyRole.PhysRangedDps) member.RemoveStatus(StatusId.Thunderstruck);
                        else member.ApplyDamage(uint.MaxValue, 7);
                    }
                }
                if (!p.Crossed(Lead + 50.2f)) return;
                Assert.That(p.World.Party.ActiveMembers().Count(), Is.EqualTo(2));
                Assert.That(p.World.Children.OfType<SimEnemy>().Count(e => e.IsCasting && e.Casting.ActionId == ActionId.AltarFlareAoe),
                    Is.EqualTo(1));
                checkedDrops = true;
            }
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(checkedDrops, Is.True);
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Count(e =>
            e.Source == dragon && e.Effect.ActionId == ActionId.LiquidHeaven), Is.EqualTo(1));
    }

    // The blue marker joins the east group: the 24y leap takes all five and H1 at 5:15 (19y off).
    [Test]
    public void SkywardLeapInTheGroupKillsIt()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(Lead + 39.5f, to: new Vector2(15, 0))
            .ShouldKill(ActionId.SkywardLeapP5, PartyRole.MainTank, PartyRole.OffTank, PartyRole.ShieldHealer, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps,
                PartyRole.RegenHealer);

    [Test]
    public void StayingWhereTheTwisterFormsDies()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.OffTank)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .FreezeAt(Lead + 40.9f)
            .ShouldKill(ActionId.Twister, PartyRole.OffTank);

    // The ranged shares D2's spoke: both take two cones.
    [Test]
    public void SharingAProteanSpokeKillsBoth()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.PhysRangedDps)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(Lead + 46.6f, to: new Vector2(14, 0))
            .ShouldKill(ActionId.AscalonsMercyRevealedAoe, PartyRole.PhysRangedDps, PartyRole.MeleeDpsB);

    // D2 waits at the centre, 9y from Ser Grinnaux, clear of every lane and puddle.
    [Test]
    public void StayingOutOfGrinnauxsPocketDiesToEmptyDimension()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.MeleeDpsB)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(Lead + 50f, to: Vector2.Zero)
            .ShouldKill(ActionId.EmptyDimension, PartyRole.MeleeDpsB);

    // The Thunderstruck off tank stands in the group: Chain Lightning takes the six beside it.
    [Test]
    public void ChainLightningInTheGroupKillsIt()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.OffTank)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .TeleportAt(Lead + 53.5f, to: new Vector2(0, -5))
            .ShouldKill(ActionId.ChainLightningAoe, PartyRole.MainTank, PartyRole.RegenHealer, PartyRole.ShieldHealer,
                PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.CasterDps);

    // The green-marked main tank stays where the dragons aimed.
    [Test]
    public void GreenMarkerStayingInTheLanesDies()
        => Negative<DragonsongP5WrathOfTheHeavensScenario>(PartyRole.MainTank)
            .Overrides<DragonsongP5WrathOfTheHeavensStateOverrides>(Fixed)
            .FreezeAt(Lead + 47.5f)
            .ShouldKillSomeone(ActionId.CauterizeDarkscale);
}
