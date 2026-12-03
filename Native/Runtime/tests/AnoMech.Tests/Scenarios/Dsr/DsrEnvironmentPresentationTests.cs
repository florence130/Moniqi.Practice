using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class DsrEnvironmentPresentationTests
{
    [TestCase("resolve")] [TestCase("restart")] [TestCase("jump")] [TestCase("leave")]
    public void ScenarioLifecycleClearsTheEyeBeforeDiscardingItsRun(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.GodMode = true;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame();
        duty.Start("P2Thordan", 7, _ => { }); Frame();
        var scenario = (DsrScenario)game.ActiveScenario!;
        scenario.Encounter.ProtectedPractice = true;
        while (scenario.Encounter.Time < 101.8f) scenario.Encounter.Advance(.1f);
        Frame();
        var effects = fake.Timeline.Rows.Where(row => row["kind"] == "map_effect").ToList();
        Assert.That(effects.Count(row => row["detail"].Contains("flags=0x20001")), Is.EqualTo(1));
        switch (operation)
        {
            case "resolve": scenario.Encounter.Advance(10); Frame(); break;
            case "restart": duty.Restart(8, _ => { }); Frame(); break;
            case "jump": duty.Jump("P7DragonKing", 8, _ => { }); Frame(); break;
            case "leave": game.Leave(); Frame(); break;
        }
        effects = fake.Timeline.Rows.Where(row => row["kind"] == "map_effect").ToList();
        Assert.That(effects.Count(row => row["detail"].Contains("flags=0x40004")), Is.EqualTo(1));
        game.Leave(); Frame();
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "map_effect" && row["detail"].Contains("flags=0x40004")), Is.EqualTo(1));
    }

    [TestCase(0,0,-40)] [TestCase(2,40,0)] [TestCase(4,0,40)] [TestCase(6,-40,0)]
    public void ManagedEyesUseActualLocalRadius(int index,float x,float z)
    {
        var e=new DsrEncounter { GazeEyeIndex=index };
        Assert.That(e.GazeEyePosition.X,Is.EqualTo(x).Within(.001));
        Assert.That(e.GazeEyePosition.Y,Is.EqualTo(z).Within(.001));
    }

    [TestCase(Phase.P2Thordan,101.7f,111.1f)]
    [TestCase(Phase.P5Thordan,111.6f,135.2f)]
    public void ShowAndAssetDerivedClearRetainOldIndexAcrossRestart(Phase phase,float show,float resolve)
    {
        var e=new DsrEncounter { ProtectedPractice=true, EnableNominalAutoAttacks=false };
        e.SelectPhase(phase); e.SetPaused(false);
        var presentation=new DsrEnvironmentPresentation();
        var plan=DsrEnvironmentPresentation.Plan(e)!;
        Assert.That(plan.ShowAt,Is.EqualTo(show).Within(.01));
        Assert.That(plan.ResolveAt,Is.EqualTo(resolve).Within(.01));
        var packets=new List<(uint,byte)>();
        void Send(uint state,byte index)=>packets.Add((state,index));
        Assert.That(presentation.TryShow(e,Send),Is.False);
        while(e.Time<show+.1f)e.Advance(.1f);
        Assert.That(presentation.TryShow(e,Send),Is.True);
        Assert.That(packets,Is.EqualTo(new[]{(0x00020001u,(byte)4)}));
        Assert.That(presentation.TryShow(e,Send),Is.False);
        e.Retry();
        e.GazeEyeIndex=2;
        Assert.That(presentation.TryShow(e,Send),Is.False);
        Assert.That(presentation.RequiresLayoutReset,Is.True);
        Assert.That(packets.Count,Is.EqualTo(1));
        Assert.That(presentation.TryClear(Send),Is.True);
        Assert.That(packets.Last(),Is.EqualTo((0x00040004u,(byte)4)));
        Assert.That(presentation.RequiresLayoutReset,Is.False);
        presentation.TryClear(Send);
        Assert.That(packets.Count,Is.EqualTo(2));
        e.SetPaused(false);
        while(e.Time<show+.1f)e.Advance(.1f);
        Assert.That(presentation.TryShow(e,Send),Is.True);
        Assert.That(packets.Last(),Is.EqualTo((0x00020001u,(byte)2)));
        Assert.That(presentation.NativeValidated,Is.False);
    }
}
