using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP3DiveFromGraceScenarioTests
{
    // Tank High Jump at C, off tank Spineshatter at B, regen healer Elusive at D; shield healer and
    // melee A second; melee B (B), ranged (C) and caster (D) third. Lashing first: in, then out.
    private static void Fixed(DragonsongP3DiveFromGraceStateOverrides o)
    {
        o.JumpOrder = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.MeleeDpsA,
            PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
        o.SecondArrows = true;
        o.LashFirst = true;
        o.FourTowerCounts = [2, 2, 2, 2];
        o.DrachenlanceCardinal = 0;
        o.TetheringDrake = 3;
    }

    [TestCase(1)]
    [TestCase(1079)]
    [TestCase(2026)]
    [TestCase(20261220)]
    [TestCase(17709675)]
    public void OnlyTheTankIsInFrontForAllThreeSetsOfSwings(int seed)
    {
        uint tank = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, seed, new()
        {
            StopAt = 103f, PlayerRole = PartyRole.CasterDps,
            Probe = p => tank = p.Member(PartyRole.MainTank)!.EntityId,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var swings = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Where(e => e.Effect.ActionId == DragonsongAutoAttack.Id.Nidhogg).ToArray();
        Assert.That(swings, Has.Length.EqualTo(DragonsongAutoAttack.Times.P3Nidhogg.Length));
        for (var i = 0; i < swings.Length; i++)
            Assert.That(swings[i].Effect.Targets!.Select(t => t.Id.ObjectId), Is.EqualTo(new[] { tank }), $"swing {i + 1}");
    }

    [TestCase(0)] [TestCase(1)]
    public void JumpBaitsStayOutsideTheirOwnEyeUntilTheStackResolves(int eye)
    {
        var at = DragonsongP3DiveFromGraceState.EyeAt[eye];
        var role = eye == 0 ? PartyRole.RegenHealer : PartyRole.CasterDps;
        var checkedStack = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            Overrides = o => Fixed((DragonsongP3DiveFromGraceStateOverrides)o),
            StopAt = at + .1f,
            Probe = p =>
            {
                if (p.Crossed(.1f)) p.World.Numbers = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P3", [], [])
                    { SourceOwnsActions = true, SourceOwnsP1Support = true };
                if (!p.Crossed(at - .03f)) return;
                var bait = p.World.Party.Get(role)!;
                var stack = new Vector3(0, 0, -6.5f);
                Assert.That(Vector3.Distance(bait.Position, stack), Is.GreaterThan(6));
                Assert.That(p.World.Party.AllMembers().Count(m => Vector3.Distance(m.Position, stack) < 6), Is.EqualTo(5));
                checkedStack = true;
            }
        });
        Assert.That(run.Passed && checkedStack, Is.True, run.ToString);
    }

    [Test]
    public void DirectionalBaitsReserveTheirFacingThroughTheJumpSnapshot()
    {
        var checks = 0;
        var at = DragonsongP3DiveFromGraceState.JumpAt[0];
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            Overrides = o => Fixed((DragonsongP3DiveFromGraceStateOverrides)o),
            StopAt = at + .3f,
            Probe = p =>
            {
                var phase = (DragonsongP3DiveFromGraceScenario)p.Game.ActiveScenario!;
                if (p.Crossed(at - 2) || p.Crossed(at + .1f))
                {
                    Assert.That(phase.HoldingJumpFacing(p.World.Party.Get(PartyRole.RegenHealer)!), Is.False);
                    checks++;
                }
                if (p.Crossed(at - .3f))
                {
                    Assert.That(phase.HoldingJumpFacing(p.World.Party.Get(PartyRole.OffTank)!), Is.True);
                    Assert.That(phase.HoldingJumpFacing(p.World.Party.Get(PartyRole.RegenHealer)!), Is.True);
                    Assert.That(phase.HoldingJumpFacing(p.World.Party.Get(PartyRole.MainTank)!), Is.False);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    // All three kills have five copies: wave 1's three leap off after their Geirskogul and jump again
    // for wave 3.
    [Test]
    public void WaveOneCopiesComeBackForWaveThree()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        var scenario = new DragonsongP3DiveFromGraceScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 2026));
        var jumps = AnoMech.Scenarios.Dragonsong.DragonsongActions.DarkJumps.Select(a => a.ActionId).ToHashSet();
        var seen = 0;
        var byWave = new List<(float At, uint Source)>();
        for (var i = 0; i < 56 * 60; i++)
        {
            fake.Frame(1f / 60f, game.Tick);
            var effects = fake.BattleCharas.ActionEffects;
            for (; seen < effects.Count; seen++)
                if (jumps.Contains(effects[seen].Effect.ActionId)) byWave.Add((game.Events.Elapsed, effects[seen].Source));
        }
        var wave1 = byWave.Where(j => j.At < 35f).Select(j => j.Source).ToHashSet();
        var wave3 = byWave.Where(j => j.At > 50f).Select(j => j.Source).ToHashSet();
        Assert.That(wave1, Has.Count.EqualTo(3));
        Assert.That(wave3, Is.EquivalentTo(wave1));
        Assert.That(game.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>().Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.NidhoggDrake), Is.EqualTo(5));
    }

    // Third in line at B stays in the stack (in for Lashing, out for Gnashing): B's first tower is
    // left empty and wipes the party.
    [Test]
    public void ThirdInLineSkippingTheirTowerWipes()
        => Negative<DragonsongP3DiveFromGraceScenario>(PartyRole.MeleeDpsB)
            .Overrides<DragonsongP3DiveFromGraceStateOverrides>(Fixed)
            .TeleportAt(31f, to: new Vector2(0, -6.5f))
            .TeleportAt(34.5f, to: new Vector2(0, -9.6f))
            .ShouldKill(ActionId.DarkdragonDiveFail, AllBut());

    // Spineshatter at B facing out sends its tower off the arena instead of across to D.
    [Test]
    public void SpineshatterFacingOutSendsTheTowerAwayAndWipes()
        => Negative<DragonsongP3DiveFromGraceScenario>(PartyRole.OffTank)
            .Overrides<DragonsongP3DiveFromGraceStateOverrides>(Fixed)
            .TeleportAt(30f, to: new Vector2(7.5f, 0), facing: MathF.PI / 2)
            .TeleportAt(31f, to: new Vector2(0, -6.5f))
            .TeleportAt(34.5f, to: new Vector2(0, -9.6f))
            .ShouldKill(ActionId.DarkdragonDiveFail, AllBut());

    // The ranged soaker of the south-west tower stays on the last Geirskogul's ray instead of
    // stepping off it. (A tank missing the tethers is covered by the other, who may hold both.)
    [Test]
    public void LastGeirskogulBaitStayingOnTheRayDies()
        => Negative<DragonsongP3DiveFromGraceScenario>(PartyRole.RegenHealer)
            .Overrides<DragonsongP3DiveFromGraceStateOverrides>(Fixed)
            .FreezeAt(79.7f)
            .ShouldKill(ActionId.Geirskogul, PartyRole.RegenHealer);
}
