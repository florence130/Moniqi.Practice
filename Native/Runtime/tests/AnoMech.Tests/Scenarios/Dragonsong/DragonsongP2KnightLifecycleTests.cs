using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;

namespace AnoMech.Tests;

public sealed class DragonsongP2KnightLifecycleTests
{
    private sealed class Prelude(float seconds) : IScenario
    {
        public string Name => "Ultimate End lifecycle prelude";
        public IPhase Phase => DragonsongZone.Thordan;
        public float BgmSecondsAtStart => 148.64f - seconds;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) => world.Events.Add(seconds, () => { });
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongP2UltimateEndScenario Scenario = new();
        private readonly DragonsongRun? run;
        internal float Started;
        internal bool Ready;

        internal Fixture(float prelude = 0)
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(Scenario.Phase.Zone, SessionMode.Local);
            run = prelude > 0 ? new DragonsongRun([new Prelude(prelude), Scenario]) : null;
            Game.StartScenario(new(run is null ? Scenario : run, new LocalPartyProvider(), null, 0, 2026));
            Frame();
            if (run is not null)
            {
                for (var i = 0; i < 4000 && run.BlockIndex == 0; i++) Frame();
                Assert.That(run.BlockIndex, Is.EqualTo(1));
                Started = Game.Events.Elapsed;
            }
        }

        internal SimEnemy[] Knights() => Game.World.Children.OfType<SimEnemy>()
            .Where(actor => DragonsongP2UltimateEndState.Knights.Any(entry => entry.BaseId == actor.BNpcBaseId)).ToArray();
        internal Dictionary<string, string>[] Shows() => Fake.Timeline.Rows.Where(row => row["kind"] == "ac"
            && row["id"] == "0x197" && row["p"] == SimTimeline.Params(4562)
            && Knights().Any(actor => actor.EntityId.ToString("X8") == row["actor"])).ToArray();
        internal int ShowCountFor(SimEnemy[] original) => Fake.Timeline.Rows.Count(row => row["kind"] == "ac"
            && row["id"] == "0x197" && row["p"] == SimTimeline.Params(4562)
            && original.Any(actor => actor.EntityId.ToString("X8") == row["actor"]));
        internal void MarkReady(SimEnemy actor)
        {
            var native = Fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;
            native.IsModelReady = true;
            native.IsDrawObjectVisible = false;
        }
        internal void Frame()
        {
            if (Ready)
                foreach (var actor in Knights()) MarkReady(actor);
            Fake.Frame(.05f, Game.Tick);
        }
        internal void Until(float elapsed)
        {
            for (var i = 0; i < 5000 && Game.Events.Elapsed < Started + elapsed; i++) Frame();
        }
        public void Dispose() => Game.Dispose();
    }

    [TestCase(0f)][TestCase(130f)]
    public void ASlowModelNeverConsumesItsShowAtTheOldOneSecondDeadline(float prelude)
    {
        using var f = new Fixture(prelude);
        f.Until(10);
        var knights = f.Knights();
        Assert.That(knights, Has.Length.EqualTo(12));
        Assert.That(f.ShowCountFor(knights), Is.Zero);
        f.MarkReady(knights[0]);
        f.Frame();
        Assert.That(f.ShowCountFor(knights), Is.EqualTo(1));
        f.Until(11);
        Assert.That(f.ShowCountFor(knights), Is.EqualTo(1));
        foreach (var knight in knights.Skip(1)) f.MarkReady(knight);
        f.Frame();
        Assert.That(f.ShowCountFor(knights), Is.EqualTo(12));
        f.Until(16.8f);
        Assert.That(f.ShowCountFor(knights), Is.EqualTo(12));
        foreach (var knight in knights)
        {
            Assert.That(knight.Targetable, Is.False);
            Assert.That(knight.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilPopIn));
            Assert.That(knight.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Manual));
            Assert.That(knight.InEnemyList, Is.True);
        }
    }

    [Test]
    public void KnightsAreVisibleBeforeTheyRaiseTheirWeapons()
    {
        using var f = new Fixture();
        f.Ready = true;
        f.Until(DragonsongP2UltimateEndState.KnightsAppearAt + .2f);
        var knights = f.Knights();
        Assert.That(knights, Has.Length.EqualTo(12));
        Assert.That(knights.All(k => k.InEnemyList), Is.True);
        Assert.That(f.ShowCountFor(knights), Is.Zero);
        f.Until(DragonsongP2UltimateEndState.SwordAt + .2f);
        Assert.That(f.ShowCountFor(knights), Is.EqualTo(12));
        f.Until(DragonsongP2UltimateEndState.KnightsLeaveAt + .2f);
        Assert.That(knights.Any(k => k.InEnemyList), Is.False);
    }

    [TestCase("window")][TestCase("dead")][TestCase("revived")][TestCase("despawn")]
    [TestCase("context")][TestCase("end")][TestCase("reset")][TestCase("leave")]
    public void ADelayedShowCannotOutliveItsOriginalActorOrScene(string ending)
    {
        using var f = new Fixture();
        f.Until(8);
        var knights = f.Knights();
        Assert.That(knights, Has.Length.EqualTo(12));
        Assert.That(f.ShowCountFor(knights), Is.Zero);
        if (ending == "window") f.Until(17.5f);
        else if (ending is "dead" or "revived")
        {
            foreach (var knight in knights)
            {
                knight.Defeat(corpseFadeDelay: 30);
                if (ending == "revived") knight.ClearRunState();
            }
        }
        else if (ending == "despawn") foreach (var knight in knights) knight.Despawn();
        else if (ending == "context") f.Game.World.SetDamageContext("replacement block");
        else if (ending == "end") f.Scenario.OnRunEnd(f.Game.World);
        else if (ending == "reset") f.Game.Reset();
        else f.Game.Leave();
        foreach (var knight in knights)
            if (knight.IsActive && knight.Proxy is { Exists: true }) f.MarkReady(knight);
        for (var i = 0; i < 25; i++) f.Frame();
        Assert.That(f.ShowCountFor(knights), Is.Zero);
        if (ending is "end" or "context" or "reset" or "leave")
            Assert.That(knights.Any(actor => actor.IsActive), Is.False);
    }

    [Test]
    public void RestartingTheSameScenarioHasIndependentPresentationActors()
    {
        using var f = new Fixture();
        f.Until(8);
        var old = f.Knights();
        f.Game.StartScenario(new(f.Scenario, new LocalPartyProvider(), null, 0, 2027));
        for (var i = 0; i < 220; i++) f.Frame();
        var current = f.Knights();
        Assert.That(current, Has.Length.EqualTo(12));
        Assert.That(old.Any(actor => actor.IsActive), Is.False);
        Assert.That(f.ShowCountFor(old), Is.Zero);
        foreach (var knight in current) f.MarkReady(knight);
        f.Frame();
        Assert.That(f.ShowCountFor(current), Is.EqualTo(12));
    }
}
