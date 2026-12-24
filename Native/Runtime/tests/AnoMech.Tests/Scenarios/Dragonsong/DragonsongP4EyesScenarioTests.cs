using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP4EyesScenarioTests
{
    [Test]
    public void TheSameOrbsGrowOnTheirOwnClocksBeforeTheSoaks()
    {
        FakeBattleChara? yellow = null, blue = null;
        var samples = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            StopAt = 30f,
            Probe = p =>
            {
                if (p.Crossed(20))
                {
                    FakeBattleChara Orb(uint id) => (FakeBattleChara)p.World.Children.OfType<SimEnemy>()
                        .First(e => e.IsActive && e.BNpcBaseId == id).Proxy!;
                    yellow = Orb(BNpcBaseId.GildedPrice);
                    blue = Orb(BNpcBaseId.AzurePrice);
                    Assert.That(yellow.ModelScale, Is.EqualTo(.5f));
                    Assert.That(blue.ModelScale, Is.EqualTo(.5f));
                    samples++;
                }
                if (p.Crossed(24.5f))
                {
                    Assert.That(yellow!.ModelScale, Is.EqualTo(1.5f));
                    Assert.That(blue!.ModelScale, Is.EqualTo(.5f));
                    samples++;
                }
                if (p.Crossed(28))
                {
                    Assert.That(blue!.ModelScale, Is.EqualTo(1.5f));
                    samples++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(samples, Is.EqualTo(3));
    }

    // The DPS start red, so nobody swaps before the yellow orbs; the first two dives take the main
    // tank and the off tank, the second the main tank again (if still red) and the regen healer.
    private static void Fixed(DragonsongP4EyesStateOverrides o)
    {
        o.InitialRed = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
        o.DivePicks = [(0, 1), (0, 1), (0, 1), (0, 1)];
    }

    // Video 2: Estinien at the centre all phase with each eye tethered to him (178/179); the eyes enter
    // 2y beside him with 29050 and stand 10y out after it.
    [Test]
    public void EstinienHoldsBothEyesOnTheirTethersAllPhase()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var actors = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
                SimEnemy Eye(uint id) => actors.Single(e => e.BNpcBaseId == id);
                if (p.Crossed(0.2f))
                {
                    Assert.That(Vector3.Distance(Eye(BNpcBaseId.LeftEye).Position, Vector3.Zero), Is.EqualTo(2f).Within(0.01f));
                    checks++;
                }
                if (!p.Crossed(3f) && !p.Crossed(66f)) return;
                var estinien = actors.Single(e => e.BNpcBaseId == 0x333F);
                Assert.That(estinien.Position, Is.EqualTo(Vector3.Zero));
                var tethers = p.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.B == estinien).ToArray();
                Assert.That(tethers.Select(t => (t.TetherId, ((SimEnemy)t.A!).BNpcBaseId)), Is.EquivalentTo(new[]
                    { (TetherId.LeftEyeToEstinien, BNpcBaseId.LeftEye), (TetherId.RightEyeToEstinien, BNpcBaseId.RightEye) }));
                Assert.That(Eye(BNpcBaseId.LeftEye).Position, Is.EqualTo(DragonsongP4EyesScenario.RedEye));
                Assert.That(Eye(BNpcBaseId.RightEye).Position, Is.EqualTo(DragonsongP4EyesScenario.BlueEye));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
        var entrances = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(x => x.Effect.ActionId == ActionId.TeleportEye).ToArray();
        Assert.That(entrances, Has.Length.EqualTo(2), "One 29050 per eye, not a second one from the stage.");
    }

    // D1 wanders off: D2 pops the west yellow orb alone and takes the whole burst.
    [Test]
    public void PoppingAYellowOrbAloneKills()
        => Negative<DragonsongP4EyesScenario>(PartyRole.MeleeDpsA)
            .Overrides<DragonsongP4EyesStateOverrides>(Fixed)
            .TeleportAt(22f, to: new Vector2(-6, -12))
            .ShouldKill(ActionId.FlareNova, PartyRole.MeleeDpsB);

    [Test]
    public void LateSouthwestHandoffKeepsBothPartnersUntilTheBlueOrbPops()
    {
        var locked = false;
        var verified = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            StopAt = 38f,
            Overrides = value => Fixed((DragonsongP4EyesStateOverrides)value),
            Probe = p =>
            {
                if (p.Crossed(25.5f))
                {
                    var dragoon = p.World.Party.Get(PartyRole.MeleeDpsB)!;
                    Assert.That(dragoon.HasStatus(StatusId.Clawbound), Is.True);
                    dragoon.AddStatus(StatusId.BoundAndDetermined, 6f);
                    locked = true;
                }
                if (p.Crossed(36f))
                {
                    Assert.That(p.World.Party.Get(PartyRole.RegenHealer)!.HasStatus(StatusId.Clawbound), Is.True);
                    Assert.That(p.World.Party.Get(PartyRole.MeleeDpsB)!.HasStatus(StatusId.Fangbound), Is.True);
                    verified = true;
                }
            }
        });
        Assert.That(locked && verified, Is.True);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [Test]
    public void LateDiveHandoffKeepsThePiercedHolderOutsideUntilItsPartnerActuallyTakesRed()
    {
        var observedWait = false;
        var observedHandback = false;
        var first = DragonsongP4EyesState.DiveAt[0];
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            StopAt = DragonsongP4EyesState.DiveAt[3] + 1.2f,
            Overrides = value => Fixed((DragonsongP4EyesStateOverrides)value),
            Probe = p =>
            {
                var incoming = p.World.Party.Get(PartyRole.MeleeDpsA)!;
                var outgoing = p.World.Party.Get(PartyRole.MainTank)!;
                if (p.Crossed(first + .1f)) incoming.AddStatus(StatusId.BoundAndDetermined, 3.2f);
                if (p.Crossed(first + 3f))
                {
                    Assert.That(outgoing.HasStatus(StatusId.Clawbound), Is.True);
                    Assert.That(Vector3.Distance(outgoing.Position, DragonsongP4EyesScenario.BlueEye), Is.GreaterThan(5.5f));
                    observedWait = true;
                }
                if (p.Crossed(first + 4.9f))
                {
                    Assert.That(incoming.HasStatus(StatusId.Clawbound), Is.True);
                    Assert.That(outgoing.HasStatus(StatusId.Fangbound), Is.True);
                    Assert.That(Vector3.Distance(outgoing.Position, DragonsongP4EyesScenario.BlueEye), Is.LessThan(1));
                    observedHandback = true;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(observedWait && observedHandback, Is.True);
    }

    // The main tank never reaches the north-west blue orb, which grows to its end and wipes.
    [Test]
    public void LeavingABlueOrbUnpoppedWipes()
        => Negative<DragonsongP4EyesScenario>(PartyRole.MainTank)
            .Overrides<DragonsongP4EyesStateOverrides>(Fixed)
            .FreezeAt(28f)
            .ShouldKill(ActionId.FlareStarFail, AllBut());

    // The main tank, dived first, runs off before D1 reaches slot 1 to take the red: still red and
    // pierced, it is dived again.
    [Test]
    public void DivedRedKeepingTheColourDiesOnTheNextDive()
        => Negative<DragonsongP4EyesScenario>(PartyRole.MainTank)
            .Overrides<DragonsongP4EyesStateOverrides>(Fixed)
            .TeleportAt(45.8f, to: new Vector2(-16, -12))
            .ShouldKill(ActionId.MirageDiveAoe, PartyRole.MainTank);
}
