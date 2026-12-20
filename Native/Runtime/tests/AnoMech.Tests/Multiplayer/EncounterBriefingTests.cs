using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Tests;

public sealed class EncounterBriefingTests
{
    [Test]
    public void NonFreezingFailureKeepsSurvivorTeachingUntilSettlement()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var duty = new UwuControlDuty(game);
        duty.Enter(result => Assert.That(result.Succeeded));
        fake.Frame(.02f, game.Tick);
        duty.Start(nameof(UwuGarudaThermal), 777, result => Assert.That(result.Succeeded));
        for (int i = 0; i < 60 && game.ActiveScenario == null; i++) fake.Frame(.02f, game.Tick);
        game.World.Fail("Non-freezing mistake", freeze: false);
        Assert.That(game.Status, Is.EqualTo(SessionStatus.Failed));
        Assert.That(MechanicTeaching.CanPresent(game), Is.True);
        game.World.Teaching.Enabled = true;
        Assert.That(game.World.Teaching.Read(), Is.Not.Null);
        game.World.SimEvents.Meter.Finish();
        Assert.That(MechanicTeaching.CanPresent(game), Is.False);
    }

    [Test]
    public void ThermalSeparatesMeleeWindowsAndTetherSides()
    {
        FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var teaching = game.World.Teaching;
        teaching.BeginRun();
        UwuGarudaThermal.ExplainThermal(game.World);
        var steps = new List<Func<PartyRole, string>>();
        foreach (var at in new[] { 0, 9, 16, 21, 25, 29 })
        {
            game.Events.Advance(at - game.Events.Elapsed);
            teaching.DrainBriefings((_, _, _, instruction) => steps.Add(instruction));
        }
        Assert.That(steps.Count, Is.EqualTo(6));
        Assert.That(steps[0](PartyRole.OffTank), Does.Contain("独自进圈"));
        Assert.That(steps[1](PartyRole.CasterDps), Does.Contain("第一轮"));
        Assert.That(steps[2](PartyRole.MainTank), Does.Contain("第二轮"));
        Assert.That(steps[3](PartyRole.MeleeDpsA), Does.Contain("先进圈"));
        Assert.That(steps[3](PartyRole.MeleeDpsB), Is.Empty);
        Assert.That(steps[4](PartyRole.MeleeDpsA), Is.Empty);
        Assert.That(steps[4](PartyRole.MeleeDpsB), Does.Contain("再进圈"));
        Assert.That(steps[5](PartyRole.OffTank), Does.Contain("向东"));
        Assert.That(steps[5](PartyRole.CasterDps), Does.Contain("向西"));
    }

    [Test]
    public void FirstWaveHumanMissReachesTheSettledP7Report()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.PreloadedActors.Add(DragonsongConstants.BNpcBaseId.DragonKingThordan);
        using var game = new Game { GodMode = true };
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.Timeline.Clock = () => game.Events.Elapsed;
        var run = new DragonsongRun([new DragonsongP7Scenario()]);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = false;
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = PartyRole.RegenHealer }, 0, 0, 2026));
            for (int i = 0; i < 5000 && game.Events.Elapsed < 219; i++) fake.Frame(.05f, game.Tick);
            string? assignment = null;
            game.World.Teaching.DrainBriefings((_, _, title, instruction) =>
            {
                if (title == "龙王 · 处刑塔") assignment = instruction(PartyRole.RegenHealer);
            });
            Assert.That(assignment, Does.Contain("第一轮进"));
            game.GodMode = false;
            game.Player!.SetPosition(Vector3.Zero);
            for (int i = 0; i < 400 && !game.Paused; i++) fake.Frame(.05f, game.Tick);
            var report = game.CaptureLastRun();
            Assert.That(report, Is.Not.Null);
            Assert.That(report!.summary, Does.Contain("龙王剑塔无人承接（H1）"));
            Assert.That(report.rows[(int)PartyRole.RegenHealer].advice, Is.EqualTo("按顺序进塔"));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void SwordRanksFollowActualSpotOrientation()
    {
        Vector3[] spots = [new(-7, 0, -4), new(7, 0, -4), new(0, 0, 8)];
        Assert.That(DragonsongP7MoguAi.SwordInstruction(0, spots), Does.Contain("第一轮进西北塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(4, spots), Does.Contain("第二轮东北塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(5, Array.ConvertAll(spots, p => -p)), Does.Contain("第二轮北塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(2, DragonsongP7Cycle.Triangle(.01f)), Does.Contain("第一轮进北塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(2, DragonsongP7Cycle.Triangle(-MathF.PI / 2)), Does.Contain("第一轮进东塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(7, spots), Does.Contain("不进塔"));
        Assert.That(DragonsongP7MoguAi.SwordInstruction(-1, spots), Is.Empty);
    }

    [Test]
    public void OnlyOneUncontestedEmptyAssignedTowerCanIdentifyASeat()
    {
        var r = Enum.GetValues<PartyRole>();
        PartyRole? Missing(int wave, bool clean, PartyRole[] alive, PartyRole[][] towers) =>
            DragonsongP7Scenario.SwordEvidence(wave, clean, r, alive, towers).Missing;
        Assert.That(Missing(0, false, r, [[r[0]], [], [r[2]]]), Is.EqualTo(r[1]));
        Assert.That(Missing(0, false, r, [[], [], [r[2]]]), Is.Null);
        Assert.That(Missing(0, false, r, [[r[2]], [], [r[0]]]), Is.Null);
        Assert.That(Missing(0, false, r, [[r[0], r[1]], [], [r[2]]]), Is.Null);
        Assert.That(Missing(0, false, r[1..], [[], [r[1]], [r[2]]]), Is.Null);
        PartyRole[][] second = [[r[3]], [r[4]], []];
        Assert.That(Missing(1, true, r[3..], second), Is.EqualTo(r[5]));
        Assert.That(Missing(1, false, r[3..], second), Is.Null);
        Assert.That(Missing(2, true, r[6..], [[r[6]], [r[7]], []]), Is.Null);
    }
}
