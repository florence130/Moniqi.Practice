using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP7ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new([new DragonsongP7Scenario()]);
        internal readonly List<bool> Finished = [];

        internal Fixture(bool numbers = true, bool ready = true, bool? customSwords = null)
        {
            if (ready) Fake.BattleCharas.PreloadedActors.Add(BNpcBaseId.DragonKingThordan);
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Game.RunFinished += Finished.Add;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            if (customSwords == true)
                Run.ConfigureTargets([new() { mechanic = "p7.swords", seat = (int)PartyRole.MainTank, choice = "3" },
                    new() { mechanic = "p7.swords", seat = (int)PartyRole.OffTank, choice = "6" }]);
            Game.StartScenario(new(Run, new LocalPartyProvider(), customSwords.HasValue ? 0 : null, 0, 2026));
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void Until(float time)
        {
            for (var i = 0; i < 10000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame();
        }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        internal uint Kill(SimCharacter? source) => Boss.ApplyDamage(Boss.Health, 7, source: source);
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void DelayedModelStillGrantsTheFullPullAndCastAndNeverRetargetsTheFirstTriangle()
    {
        using var f = new Fixture(ready: false);
        f.Until(4.5f);
        Assert.That(f.Boss.Targetable || f.Boss.IsCasting, Is.False);
        f.Fake.BattleCharas.ActorAt(f.Boss.Proxy!.Slot)!.IsModelReady = true;
        f.Frame();
        f.Frame();
        Assert.That(f.Boss.Targetable, Is.True);
        var ready = f.Game.Events.Elapsed;
        var mt = f.Game.World.Party.Get(PartyRole.MainTank)!;
        mt.SetPosition(new Vector3(7f, 0, 0));
        f.Until(ready + 3.55f);
        Assert.That(f.Boss.IsCasting, Is.False);
        Assert.That(f.Boss.Rotation, Is.EqualTo(MathF.PI / 2).Within(.01f));
        f.Until(ready + 4f);
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.ExaflaresEdge));
        Assert.That(f.Boss.Casting.Total, Is.EqualTo(5.7f).Within(.01f));
        mt.SetPosition(new Vector3(0, 0, 7f));
        f.Until(ready + 5f);
        Assert.That(f.Boss.Rotation, Is.EqualTo(MathF.PI / 2).Within(.01f));
        Vector3[] Helpers(uint id) => f.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.Casting.ActionId == id).Select(e => e.Position).ToArray();
        Assert.That(Helpers(ActionId.ExaflaresEdgeFirst), Is.EquivalentTo(new Vector3[]
            { new(4, 0, 6.93f), new(4, 0, -6.93f), new(-8, 0, 0) }));
        f.Until(ready + 25.4f);
        Assert.That(Helpers(ActionId.AkhMornsEdgeTankTower), Is.EqualTo(new Vector3[] { new(0, 0, -8) }));
    }

    [Test]
    public void MissingModelPausesWithALoadFailureInsteadOfStartingAnInvisibleCast()
    {
        using var f = new Fixture(ready: false);
        var failures = new List<string>();
        f.Game.World.Failed += (reason, freeze) => { if (freeze) failures.Add(reason); };
        f.Until(12f);
        Assert.That(failures.Single(), Does.Contain("龙王模型"));
        Assert.That(f.Boss.Targetable || f.Boss.IsCasting, Is.False);
        Assert.That(f.Run.CanComplete, Is.False);
    }

    [TestCase(5f)]
    [TestCase(208f)]
    [TestCase(215f)]
    public void OriginalPartyKillCompletesOnlyAfterTheDeathPresentationAndCancelsLaterMechanics(float at)
    {
        using var f = new Fixture();
        f.Until(at);
        var boss = f.Boss;
        Assert.That(boss.HealthFloor, Is.Zero);
        Assert.That(f.Kill(f.Game.Player), Is.GreaterThan(0));
        f.Frame();
        var killAt = DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        var releases = f.Fake.BattleCharas.ActionEffects.Count;
        Assert.That(boss.Dead, Is.True);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(f.Run.CanComplete, Is.False);
        var actorId = boss.EntityId.ToString("X8");
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "ac" && row["actor"] == actorId && row["id"] == "0xE"), Is.EqualTo(1));
        Assert.That(f.Run.ShowingVictory, Is.True);
        f.Until(killAt + SimEnemy.DefaultCorpseFadeDelay - .1f);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(f.Finished, Is.Empty);
        f.Until(killAt + DragonsongRun.FinalVictoryDelay + .2f);
        Assert.That(boss.IsActive, Is.False);
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "ac" && row["actor"] == actorId && row["id"] == "0x27"), Is.EqualTo(1));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId is BNpcBaseId.NidhoggP6 or BNpcBaseId.HraesvelgrP6), Is.False);
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "bgm" && row["id"] == "18"), Is.EqualTo(1));
        Assert.That(f.Run.CanComplete, Is.True);
        f.Until(killAt + DragonsongRun.FinalVictoryDelay + 1.2f);
        Assert.That(f.Finished, Has.Count.EqualTo(1));
        if (at == 5f) Assert.That(f.Finished[0], Is.True);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(f.Game.ActiveScenario, f.Game.LastRun!.Status), Is.EqualTo(f.Finished[0]));
        Assert.That(GameRuntimeControlAdapter.DutyComplete(null, f.Game.LastRun.Status), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count, Is.EqualTo(releases));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.MornAfahsEdge), Is.False);
    }

    [Test]
    public void EmptyExecutionTowersWipeAtTheFirstTowerHit()
    {
        using var f = new Fixture();
        f.Until(219);
        Assert.That(f.Boss.IsAlive(), Is.True);
        Assert.That(f.Boss.Health, Is.EqualTo(f.Boss.MaxHealth));
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.MornAfahsEdge));
        Assert.That(f.Finished, Is.Empty);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.False);
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        f.Game.GodMode = false;
        foreach (var member in f.Game.World.Party.AllMembers()) member.SetPosition(System.Numerics.Vector3.Zero);
        f.Until(225);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.MornAfahsEdge), Is.True);
        Assert.That(failures.Any(reason => reason.Contains("Morn Afah's Edge")), Is.True);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.True);
        Assert.That(GameRuntimeControlAdapter.DutyComplete(f.Game.ActiveScenario, f.Game.LastRun!.Status), Is.False);
        f.Kill(f.Game.Player);
        f.Until(240);
        Assert.That(f.Finished, Is.Empty);
        Assert.That(f.Run.CanComplete, Is.False);
    }

    [Test]
    public void InterruptedEnrageCannotInventAReleaseOrACompletion()
    {
        using var f = new Fixture();
        f.Until(215);
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.MornAfahsEdge));
        f.Boss.CancelCast(CastCancelReason.Interrupted);
        f.Until(230);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.MornAfahsEdge), Is.False);
        Assert.That(f.Finished, Is.Empty);
        Assert.That(f.Run.CanComplete, Is.False);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void FinalSwordsExecuteEachOccupiedTowerAndSurvivorsCanFinishTheBoss(int waves)
    {
        using var f = new Fixture();
        f.Until(219);
        var party = f.Game.World.Party.AllMembers().ToArray();
        var helpers = f.Game.World.Children.OfType<SimEnemy>().Where(e => e.Casting.ActionId is >= 29455 and <= 29457)
            .OrderBy(e => e.Casting.ActionId).ToArray();
        Assert.That(helpers.Length, Is.EqualTo(3));
        foreach (var member in party) member.SetPosition(System.Numerics.Vector3.Zero);
        f.Game.GodMode = false;
        var unexpected = 0;
        f.Game.UnplannedPartyDeath += () => unexpected++;
        for (var wave = 0; wave < Math.Min(waves, 2); wave++)
        {
            for (var i = 0; i < 3; i++) party[wave * 3 + i].SetPosition(helpers[i].Position);
            f.Until(222f + wave * 3.2f);
            Assert.That(party.Count(m => m.IsAlive()), Is.EqualTo(5 - 3 * wave));
            Assert.That(unexpected, Is.Zero);
            Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.False);
        }
        if (waves < 3)
        {
            Assert.That(f.Kill(party[^1]), Is.Positive);
            f.Until(f.Game.Events.Elapsed + DragonsongRun.FinalVictoryDelay + 1f);
            Assert.That(f.Run.CanComplete, Is.True);
            Assert.That(party.Count(m => m.Dead), Is.EqualTo(3 * waves));
        }
        else
        {
            f.Until(230);
            Assert.That(unexpected, Is.EqualTo(2));
            Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.True);
            Assert.That(f.Run.CanComplete, Is.False);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FinalSwordsUseTheMoguOrderOrThePinnedPositionsOnBothWaves(bool custom)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var f = new Fixture(customSwords: custom);
            f.Until(220);
            var towers = f.Game.World.Children.OfType<SimEnemy>()
                .Where(e => e.Casting.ActionId is >= 29455 and <= 29457).OrderBy(e => e.Casting.ActionId).ToArray();
            Assert.That(towers, Has.Length.EqualTo(3));
            PartyRole[] expected = custom
                ? Enum.GetValues<PartyRole>().OrderBy(role => f.Run.Targets!.Choice("p7.swords", (int)role)).ToArray()
                : [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.OffTank, PartyRole.PhysRangedDps,
                    PartyRole.CasterDps, PartyRole.MainTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];
            Assert.That(expected[2], Is.EqualTo(custom ? PartyRole.MainTank : PartyRole.OffTank));
            Assert.That(expected[5], Is.EqualTo(custom ? PartyRole.OffTank : PartyRole.MainTank));
            f.Game.GodMode = false;
            for (var wave = 0; wave < 2; wave++)
            {
                f.Until(220 + 3.6f * wave);
                for (var i = 0; i < 3; ++i)
                {
                    if (wave == 0)
                        Assert.That(Vector3.Distance(f.Game.World.Party.Get(expected[3 + i])!.Position, towers[i].Position * .25f),
                            Is.LessThan(.2f), $"second-wave standby {i}");
                    var occupants = f.Game.World.Party.ActiveMembers().Where(m => m.IsAlive() &&
                        Vector3.Distance(m.Position, towers[i].Position) <= 4f).ToArray();
                    Assert.That(occupants, Is.EqualTo(new[] { f.Game.World.Party.Get(expected[wave * 3 + i]) }), $"wave={wave}, tower={i}");
                }
                f.Until(222 + 3.2f * wave);
                Assert.That(f.Game.World.Party.ActiveMembers().Where(m => m.IsAlive()),
                    Is.EquivalentTo(expected.Skip((wave + 1) * 3).Select(r => f.Game.World.Party.Get(r))));
            }
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase("script")]
    [TestCase("environment")]
    [TestCase("old-context")]
    [TestCase("clone")]
    public void AnUnattributedOrUnownedDeathCannotCompleteTheDuty(string kind)
    {
        using var f = new Fixture();
        f.Until(3);
        if (kind == "script") f.Boss.Defeat();
        else if (kind == "environment") f.Kill(null);
        else if (kind == "old-context")
        {
            f.Kill(f.Game.Player);
            f.Game.World.SetDamageContext("superseded P7 damage");
        }
        else
        {
            var clone = f.Game.World.SpawnEnemy(new(BNpcBaseId.DragonKingThordan, Level: 90, Targetable: true))!;
            clone.ApplyDamage(clone.Health, 7, source: f.Game.Player);
        }
        f.Until(230);
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(f.Finished, Is.Empty);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
    }

    [Test]
    public void ResetDuringTheDeathPresentationCannotCompleteTheNextRun()
    {
        using var f = new Fixture();
        f.Until(3);
        f.Kill(f.Game.Player);
        f.Frame();
        f.Game.Reset();
        f.Finished.Clear();
        f.Game.StartScenario(new(f.Run, new LocalPartyProvider(), null, 0, 2026));
        f.Until(35);
        Assert.That(f.Boss.Health, Is.EqualTo(f.Boss.MaxHealth));
        Assert.That(f.Finished, Is.Empty);
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
    }

    [TestCase(2f, false)]
    [TestCase(9f, false)]
    [TestCase(9f, true)]
    public void SkippingTheEndingRequiresThePartyKillAndCancelsOutstandingCues(float skipAt, bool mute)
    {
        using var f = new Fixture();
        Plugin.Config.SuppressBgm = mute;
        f.Run.FinishVictory();
        Assert.That(f.Run.CanComplete, Is.False);
        f.Until(3);
        f.Kill(f.Game.Player);
        f.Until(3 + skipAt);
        f.Run.FinishVictory();
        f.Run.FinishVictory();
        f.Until(35);
        Assert.That(f.Finished, Is.EqualTo(new[] { true }));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.SpawnConfig is { IsHostile: false, MaxHealth: 1 }), Is.False);
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "bgm" && row["id"] == "18"), Is.EqualTo(mute ? 0 : 1));
    }

    [Test]
    public void NonNumericalPracticeRetainsItsOriginalFixedScore()
    {
        using var f = new Fixture(numbers: false);
        f.Until(225);
        Assert.That(f.Finished, Has.Count.EqualTo(1));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.MornAfahsEdge), Is.False);
    }
}
