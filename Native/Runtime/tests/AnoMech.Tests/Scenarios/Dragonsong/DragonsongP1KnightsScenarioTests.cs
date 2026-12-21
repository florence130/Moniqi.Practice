using System.Numerics;
using System.Collections.Generic;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

// The sunny-day run (ScenarioCatalogTests.SunnyDay) proves the Mogu strategy clears P1; these prove a
// mechanic left unsolved actually kills, so a clean run means something.
public class DragonsongP1KnightsScenarioTests
{
    [TestCase(PartyRole.MeleeDpsA, 1)] [TestCase(PartyRole.MeleeDpsA, -1)]
    [TestCase(PartyRole.CasterDps, 1)] [TestCase(PartyRole.CasterDps, -1)]
    public void FirstCircleDpsToClaimASideLeavesTheOtherSideForTheirPartner(PartyRole player, int side)
    {
        var partner = player == PartyRole.MeleeDpsA ? PartyRole.CasterDps : PartyRole.MeleeDpsA;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario), 0, 2026, new()
        {
            PlayerRole = player, StopAt = 88.9f,
            Overrides = settings => ((DragonsongP1KnightsStateOverrides)settings).Playstation = new Dictionary<PartyRole, PlaystationShape>
            {
                [player] = PlaystationShape.Circle, [partner] = PlaystationShape.Circle,
                [PartyRole.MainTank] = PlaystationShape.Cross, [PartyRole.RegenHealer] = PlaystationShape.Cross,
                [PartyRole.OffTank] = PlaystationShape.Square, [PartyRole.MeleeDpsB] = PlaystationShape.Square,
                [PartyRole.ShieldHealer] = PlaystationShape.Triangle, [PartyRole.PhysRangedDps] = PlaystationShape.Triangle,
            },
            Takeovers = [new(81.65f, new Vector2(side, 0))],
            Probe = p =>
            {
                p.World.Teaching.Enabled = true;
                if (p.Crossed(85.6f))
                {
                    Assert.That(p.Member(partner)!.Position.X, Is.EqualTo(-side).Within(.1));
                    Assert.That(p.World.Teaching.Read()!.x, Is.EqualTo(side).Within(.1));
                    checks++;
                }
                if (!p.Crossed(87.9f)) return;
                Assert.That(Vector3.Distance(p.Member(player)!.Position, p.Member(partner)!.Position), Is.GreaterThan(32));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [TestCase(1)] [TestCase(2026)] [TestCase(1574720419)] [TestCase(1447249357)]
    public void SelectedLateP1GeometryAvoidsMechanicKillsWithNumericalAbsorption(int seed)
    {
        var observed=false;
        var run=ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario),0,seed,new ScenarioRunOptions
        {
            Configure=config=>config.DragonsongRealDamage=true,
            StopAt=106,
            Probe=probe=>
            {
                // Isolate numerical HP costs without disabling knockbacks or geometric lethal outcomes.
                probe.World.PrepareEnemyDamageAbsorption=(_,_)=>new(0,()=>true,_=>true,_=>{},_=>{});
                if(AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World) is{} fight)
                {
                    fight.SourceOwnsActions=true;fight.SourceOwnsP1Support=true;observed=true;
                }
            }
        });
        Assert.That(observed,Is.True);
        Assert.That(run.Passed,Is.True,run.ToString);
        Assert.That(run.Warnings.Where(w=>w.Contains("[Game] Kill:")),Is.Empty,"Numerical absorption must not conceal geometric mechanic failures");
    }

    [TestCase(1)] [TestCase(2026)] [TestCase(1574720419)]
    public void SelectedP1ResistanceEndingAfterThePushCannotStrandTheParty(int seed)
    {
        var immunityOwner=new object();var registered=false;
        var run=ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario),0,seed,new ScenarioRunOptions
        {
            Configure=config=>config.DragonsongRealDamage=true,StopAt=106,
            Probe=probe=>
            {
                probe.World.PrepareEnemyDamageAbsorption=(_,_)=>new(0,()=>true,_=>true,_=>{},_=>{});
                if(AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World) is{} fight)
                {fight.SourceOwnsActions=true;fight.SourceOwnsP1Support=true;}
                if(!registered&&probe.Time>=55.5f)
                {
                    foreach(var member in probe.World.Party.AllMembers())
                        member.RegisterKnockbackImmunity(immunityOwner,()=>probe.Time<61f);
                    registered=true;
                }
            }
        });
        Assert.That(registered,Is.True);
        Assert.That(run.Passed,Is.True,run.ToString);
        Assert.That(run.Warnings.Where(w=>w.Contains("[Game] Kill:")),Is.Empty);
    }

    [Test]
    public void LeavingTheDonutDiesToEmptyDimension()
        => Negative<DragonsongP1KnightsScenario>(PartyRole.MeleeDpsA)
            .TeleportAt(22f, to: new Vector2(-15, 10))
            .ShouldKill(ActionId.EmptyDimension, PartyRole.MeleeDpsA);

    // Ser Adelphel's second charge crosses the center whatever the roll.
    [Test]
    public void StandingMidShiningBladeDiesToTheCharge()
        => Negative<DragonsongP1KnightsScenario>(PartyRole.CasterDps)
            .TeleportAt(60.5f, to: Vector2.Zero)
            .ShouldKill(ActionId.ShiningBlade, PartyRole.CasterDps);

    // Cross pinned on M1 (north) and R1 (south), circle on MT (west) and OT (east). R1 stays put west of
    // center from 80s and is pushed onto the main tank's west circle spot. The chain tick
    // lands first, killing R1/M1; R1's already-snapshotted fire circle then kills MT.
    [Test]
    public void StayingOutOfPlaceOverlapsAndKeepsTheChain()
        => Negative<DragonsongP1KnightsScenario>(PartyRole.PhysRangedDps)
            .Seed(1574720419)
            .Overrides<DragonsongP1KnightsStateOverrides>(o => o.Playstation = new Dictionary<PartyRole, PlaystationShape>
            {
                [PartyRole.MeleeDpsA] = PlaystationShape.Cross, [PartyRole.PhysRangedDps] = PlaystationShape.Cross,
                [PartyRole.MainTank] = PlaystationShape.Circle, [PartyRole.OffTank] = PlaystationShape.Circle,
                [PartyRole.RegenHealer] = PlaystationShape.Triangle, [PartyRole.ShieldHealer] = PlaystationShape.Triangle,
                [PartyRole.MeleeDpsB] = PlaystationShape.Square, [PartyRole.CasterDps] = PlaystationShape.Square,
            })
            .FreezeAt(80f)
            .ShouldKill(ActionId.HolyChain, PartyRole.MeleeDpsA, PartyRole.PhysRangedDps)
            .ShouldKill(ActionId.HeavensflameAoe, PartyRole.MainTank);
}

public class DragonsongP1KnightsDiagnostics
{
    [Explicit]
    [Test]
    public void WriteArtifacts()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario), 0, 1, new ScenarioRunOptions
        {
            AlwaysWriteArtifacts = true, PlayerRole = PartyRole.CasterDps,
            Takeovers = [new Takeover(60.5f, Vector2.Zero)],
        });
        TestContext.Out.WriteLine(run.ArtifactDirectory);
        TestContext.Out.WriteLine(run.ToString());
    }
}
