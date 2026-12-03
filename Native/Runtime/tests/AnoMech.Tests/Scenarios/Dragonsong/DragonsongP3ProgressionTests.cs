using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP3ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new([new DragonsongP3DiveFromGraceScenario(), new DragonsongP4EyesScenario()]);
        internal readonly List<bool> Finished = [];

        internal Fixture(bool numbers = true)
        {
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Game.RunFinished += Finished.Add;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider(), null, 0, 2026));
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void Until(float time)
        {
            for (var i = 0; i < 10000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame();
        }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.Nidhogg);
        internal uint Kill(SimCharacter? source) => Boss.ApplyDamage(Boss.Health, 7, source: source);
        public void Dispose() => Game.Dispose();
    }

    [TestCase(5f)]
    [TestCase(114f)]
    [TestCase(119f)]
    public void ActualPartyKillStartsTheRetailEyeJoinAndCancelsUnfinishedMechanics(float at)
    {
        using var f = new Fixture();
        f.Until(at);
        var boss = f.Boss;
        Assert.That(boss.HealthFloor, Is.Zero);
        Assert.That(f.Kill(f.Game.Player), Is.GreaterThan(0));
        f.Frame();
        var killAt = DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        var releases = f.Fake.BattleCharas.ActionEffects.Count;
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(f.Fake.Timeline.Rows.Any(row => row.GetValueOrDefault("kind") == "ac"
            && row.GetValueOrDefault("actor") == boss.EntityId.ToString("X8")
            && row.GetValueOrDefault("p") == "0x11DF"), Is.True);
        f.Until(killAt + 12.20f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count, Is.EqualTo(releases));
        Assert.That(f.Finished, Is.Empty);
        f.Until(killAt + 12.48f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.RevengeOfTheHordeP3), Is.False);
    }

    [Test]
    public void FullHealthNidhoggDoesNotFallAtTheOldTimestampAndHisEnrageActuallyReleases()
    {
        using var f = new Fixture();
        f.Until(119.5f);
        var boss = f.Boss;
        Assert.That(boss.IsAlive(), Is.True);
        Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
        Assert.That(boss.Casting.ActionId, Is.EqualTo(ActionId.RevengeOfTheHordeP3));
        Assert.That(f.Run.BlockIndex, Is.Zero);
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        f.Game.GodMode = false;
        f.Until(123);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.RevengeOfTheHordeP3), Is.True);
        Assert.That(failures.Any(reason => reason.Contains("Revenge of the Horde")), Is.True);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.True);
        f.Kill(f.Game.Player);
        f.Until(140);
        Assert.That(f.Game.Paused, Is.True);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(f.Finished, Is.Empty);
    }

    [TestCase("script")]
    [TestCase("environment")]
    [TestCase("old-context")]
    [TestCase("clone")]
    public void AnUnattributedOrUnownedDeathCannotStartTheJoin(string kind)
    {
        using var f = new Fixture();
        f.Until(3);
        if (kind == "script") f.Boss.Defeat();
        else if (kind == "environment") f.Kill(null);
        else if (kind == "old-context")
        {
            f.Kill(f.Game.Player);
            f.Game.World.SetDamageContext("superseded P3 damage");
        }
        else
        {
            var clone = f.Game.World.SpawnEnemy(new(BNpcBaseId.Nidhogg, Level: 90, Targetable: true))!;
            clone.ApplyDamage(clone.Health, 7, source: f.Game.Player);
        }
        f.Until(19);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
        Assert.That(f.Finished, Is.Empty);
    }

    [Test]
    public void PhaseJoinKeepsPartyStateAndResetCancelsIt()
    {
        using var f = new Fixture();
        f.Until(3);
        var player = f.Game.Player!;
        player.AddStatus(1211, 100);
        Assert.That(player.TrySpendMana(1234), Is.True);
        var mana = player.Proxy!.Mana;
        var ran = false;
        f.Game.Events.Add(8, () => ran = true);
        f.Kill(player);
        f.Until(18);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(f.Game.Player, Is.SameAs(player));
        Assert.That(player.Proxy!.Mana, Is.EqualTo(mana));
        Assert.That(player.HasStatus(1211), Is.True);
        Assert.That(ran, Is.True);
        f.Game.Reset();
        f.Until(40);
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
    }

    [Test]
    public void ResetDuringTheJoinCannotSpawnTheEyesLater()
    {
        using var f = new Fixture();
        f.Until(3);
        f.Kill(f.Game.Player);
        f.Frame();
        f.Game.Reset();
        for (var i = 0; i < 400; i++) f.Frame();
        Assert.That(f.Run.BlockIndex, Is.Zero);
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
    }

    [Test]
    public void NonNumericalPracticeRetainsItsOriginalFixedScore()
    {
        using var f = new Fixture(numbers: false);
        f.Until(125.5f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.RevengeOfTheHordeP3), Is.False);
    }
}
