using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2SwingLifecycleTests
{
    [TestCase("cancel")][TestCase("instant")][TestCase("bar")]
    [TestCase("life")][TestCase("context")][TestCase("end")]
    public void TheOldSwingCannotEmitConesAfterItsExecutionIsRetired(string change)
    {
        using var fake = new Fixture();
        fake.Until(26);
        var boss = fake.Boss;
        Assert.That(boss.IsCasting, Is.True);
        if (change == "cancel") boss.CancelCast(CastCancelReason.Interrupted);
        else if (change == "instant") boss.Cast(25532);
        else if (change == "bar") boss.Casting.NativeCast(ActionId.BroadSwingRightLeft,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 4, false);
        else if (change == "life") { boss.Defeat(corpseFadeDelay: 30); boss.ClearRunState(); }
        else if (change == "context") fake.Game.World.SetDamageContext("replacement scene");
        else fake.Scenario.OnRunEnd(fake.Game.World);
        fake.Until(32);
        Assert.That(fake.Cones(), Is.Zero);
    }

    [Test]
    public void EachConeUsesTheActualCastOriginRatherThanAnArenaConstant()
    {
        using var f = new Fixture();
        f.Until(24.9f);
        var at = new Vector3(4, 0, -8);
        f.Boss.SetPosition(at);
        f.Until(32);
        var rows = f.Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == ActionId.BroadSwingAoe.ToString()).ToArray();
        Assert.That(rows, Has.Length.EqualTo(3));
        foreach (var row in rows)
        {
            var source = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.EntityId.ToString("X8") == row["actor"]);
            Assert.That(Vector3.Distance(source.Position, at), Is.LessThan(.01f));
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongP2UltimateEndScenario Scenario = new();
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.KingThordan);
        internal Fixture()
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(Scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 2026));
            Until(.05f);
        }
        internal void Until(float time)
        {
            for (var i = 0; i < 5000 && Game.Events.Elapsed < time; i++) Fake.Frame(.025f, Game.Tick);
        }
        internal int Cones() => Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == ActionId.BroadSwingAoe.ToString());
        public void Dispose() => Game.Dispose();
    }
}
