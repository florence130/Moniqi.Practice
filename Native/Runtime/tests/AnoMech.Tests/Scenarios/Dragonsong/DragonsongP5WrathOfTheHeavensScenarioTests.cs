using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// Dive from the north with Ser Grinnaux there (pocket 9y north). Blue marker D1; tethers H1 (to 5:15)
// and caster (to 6:45); Thunderstruck off tank and ranged; green marker main tank; Liquid Heaven
// shield healer; Altar Flare H1. The idle five spread 2 to 4 o'clock in party order: MT, OT, H2, D2,
// ranged. Protean spokes: MT 6 (green), H2 4:30 (liquid), H1 7:30 (altar), OT 12, D1 1:30, D2 3,
// ranged 9, caster 10:30.
public class DragonsongP5WrathOfTheHeavensScenarioTests
{
    // The block opens with the rewind's last IntroLead seconds; the times below are P5 log time.
    private const float Lead = DragonsongP5WrathOfTheHeavensScenario.IntroLead;

    private static void Fixed(DragonsongP5WrathOfTheHeavensStateOverrides o)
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
