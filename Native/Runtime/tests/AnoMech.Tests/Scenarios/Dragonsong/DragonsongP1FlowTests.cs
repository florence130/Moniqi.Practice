using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using System.Globalization;

namespace AnoMech.Tests;

// Stable seeds and packet observations: random catalog passes alone do not establish timing
// or prove that the visible knight actually releases every scheduled auto attack.
public class DragonsongP1FlowTests
{
    private static IEnumerable<int> Seeds => Enumerable.Range(0, 32);

    [TestCaseSource(nameof(Seeds))]
    public void KnightsClears(int seed)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario), 0, seed);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [TestCaseSource(nameof(Seeds))]
    public void PureOfHeartClears(int seed)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, seed);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [Test]
    public void KnightsNativeReleasesMatchTheAuthoredLog()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        var run = ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario), 0, 1, new()
        {
            TimelinePath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "p1-knights-timeline.csv"),
            Probe = p => rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var sword = Releases(rows, 28531);
        Assert.That(sword, Has.Count.EqualTo(14));
        Assert.That(sword.Any(r => Math.Abs(Time(r) - 11.05f) < .06f), Is.True);
        Assert.That(sword.Any(r => Math.Abs(Time(r) - 78.06f) < .06f), Is.True);
        Assert.That(Releases(rows, 28532), Has.Count.EqualTo(27));
        Assert.That(Releases(rows, 25299), Has.Count.EqualTo(6));
        Assert.That(Releases(rows, 25295), Has.Count.EqualTo(11));
        Assert.That(Releases(rows, 25303), Has.Count.EqualTo(8));
        AssertClock(rows, "cast", 25300, 6.149f);
        AssertClock(rows, "ability", 25300, 10.117f);
        AssertClock(rows, "impact", 25300, 10.786f);
        AssertClock(rows, "ability", 25297, 23.308f);
        AssertClock(rows, "impact", 25297, 23.933f);
        AssertClock(rows, "ability", 25308, 59.838f);
        AssertClock(rows, "impact", 25308, 60.461f);
        AssertClock(rows, "ability", 25311, 88.617f);
        AssertClock(rows, "impact", 25311, 89.285f);
    }

    [Test]
    public void PrisonHasAnAllyTargetedSpearAndSevenPulses()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        uint heroId = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 1, new()
        {
            TimelinePath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "p1-prison-timeline.csv"),
            Probe = p =>
            {
                rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
                if (p.Crossed(13))
                {
                    var hero = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x333D);
                    Assert.That(hero.SpawnConfig.IsHostile, Is.False);
                    heroId = hero.EntityId;
                }
                if (p.Crossed(37)) Assert.That(p.World.Party.ActiveMembers().Any(m => m.FindStatus(2662) != null), Is.False);
                if (p.Crossed(40)) Assert.That(p.World.Children.OfType<SimEventObject>().Any(e => e.EObjRowId == 0x1EB681 && e.IsActive), Is.False);
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var spear = Releases(rows, 25314).Single();
        Assert.That(spear["target"], Is.EqualTo(heroId.ToString("X8")));
        Assert.That(Time(spear), Is.EqualTo(13.6f).Within(.05f));
        Assert.That(Releases(rows, 25315), Has.Count.EqualTo(7));
        Assert.That(Releases(rows, 25369), Has.Count.EqualTo(8));
        Assert.That(Releases(rows, 25370), Has.Count.EqualTo(8));
        var wall = Releases(rows, 25580);
        Assert.That(wall, Has.Count.EqualTo(88));
        Assert.That(Time(wall[0]), Is.EqualTo(5.563f).Within(.04f));
        Assert.That(Time(wall[^1]), Is.EqualTo(36.558f).Within(.05f));
        AssertClock(rows, "ability", 25315, 15.402f);
        AssertClock(rows, "ability", 25369, 19.458f);
        AssertClock(rows, "impact", 25369, 19.861f);
        AssertClock(rows, "cast", 25370, 24.939f);
        AssertClock(rows, "ability", 25370, 27.430f);
        AssertClock(rows, "ability", 25316, 39.633f);
        AssertClock(rows, "impact", 25316, 40.255f);
    }

    [Test]
    public void SkyblindMistakeLandsAfterItsCastAndVisualRelease()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 1, new()
        {
            PlayerRole = PartyRole.RegenHealer,
            Takeovers = [new Takeover(25f, null)],
            Probe = p => rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows,
            WriteArtifactsOnFailure = false,
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == PartyRole.RegenHealer && d.ActionId == 25370), Is.True);
        AssertClock(rows, "cast", 25370, 24.939f);
        AssertClock(rows, "ability", 25370, 27.430f);
        AssertClock(rows, "impact", 25370, 27.832f);
    }

    [Test]
    public void ReturningInsideBeforeTheNextPrisonPulseAvoidsTheWall()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 1, new()
        {
            PlayerRole = PartyRole.CasterDps,
            Takeovers = [new Takeover(12f, new System.Numerics.Vector2(5, 0)),
                new Takeover(12.2f, new System.Numerics.Vector2(-11, 0))],
            StopAt = 14f,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [Test]
    public void TouchingATearLandsWithoutTheDefaultOneSecondDelay()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        var run = ScenarioRun.Execute(typeof(DragonsongP1KnightsScenario), 0, 1, new()
        {
            PlayerRole = PartyRole.RegenHealer,
            Takeovers = [new Takeover(46f, null)],
            StopAt = 47f,
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
                if (p.Crossed(46f))
                {
                    var tear = p.World.Children.OfType<SimEnemy>().First(e =>
                        e.BNpcBaseId == AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.AetherialTear);
                    p.Member(PartyRole.RegenHealer)!.TeleportTo(new Placement(tear.Position, 0));
                }
            },
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.Role == PartyRole.RegenHealer && d.ActionId == 25304), Is.True);
        var release = Releases(rows, 25304).Single();
        var impact = rows.Single(r => r["kind"] == "impact" && r["id"] == "25304");
        Assert.That(Time(impact) - Time(release), Is.EqualTo(.178f).Within(.035f));
    }

    [Test]
    public void SacrificeDialogueUsesItsOwnCuesAndHasNoRescueSuccessLine()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 1, new()
        {
            Probe = p => rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var lines = rows.Where(r => r["kind"] is "battletalk" or "yell_balloon").ToArray();
        Assert.That(lines.Select(l => l["id"]), Is.EqualTo(new[] { ((1u << 30) | 13578u).ToString(), "13579", "32623" }));
        Assert.That(Time(lines[0]), Is.EqualTo(10f).Within(.05f));
        Assert.That(Time(lines[1]), Is.EqualTo(13.6f).Within(.05f));
        Assert.That(Time(lines[2]), Is.EqualTo(41.8f).Within(.05f), "The poet introduces P2 after the sacrifice.");
        Assert.That(rows.Where(r => r["kind"] == "voice").Select(r => r["id"]), Is.EqualTo(new[] { "8201208", "8201215" }));
    }

    [Test]
    public void SacrificeReceivesEveryPulseThenDiesBeforeItsCorpseFades()
    {
        IReadOnlyList<Dictionary<string, string>> rows = [];
        FakeBattleCharas native = null!;
        SimEnemy? hero = null;
        uint heroId = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 1, new()
        {
            Probe = p =>
            {
                native = (FakeBattleCharas)Natives.BattleCharas;
                rows = native.Timeline.Rows;
                if (p.Crossed(13))
                {
                    hero = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 0x333D);
                    heroId = hero.EntityId;
                    Assert.That(hero.Position, Is.EqualTo(System.Numerics.Vector3.Zero));
                    Assert.That(hero.Targetable, Is.True);
                }
                if (p.Crossed(14.5f)) Assert.That(hero!.FindStatus(2193)?.Stacks, Is.EqualTo(0x126));
                if (p.Crossed(19.2f)) Assert.That(hero!.FindStatus(2056)?.Stacks, Is.EqualTo(0x127));
                if (p.Crossed(22.1f)) Assert.That(hero!.IsAlive(), Is.True, "the final hit has not landed");
                if (p.Crossed(22.3f))
                {
                    Assert.That(hero!.Dead, Is.True);
                    Assert.That(hero.IsActive, Is.True, "death must leave a corpse");
                    Assert.That(native.Find(heroId)!.Health, Is.Zero);
                    Assert.That(hero.FindStatus(2193), Is.Null);
                    Assert.That(hero.FindStatus(2056), Is.Null);
                    Assert.That(hero.FindStatus(2978), Is.Null);
                    Assert.That(hero.FindStatus(2659)?.Stacks, Is.EqualTo(0x8B4));
                }
                if (p.Crossed(24.4f)) Assert.That(hero!.Targetable, Is.False);
                if (p.Crossed(27)) Assert.That(hero!.IsActive, Is.True, "corpse fade is still playing");
                if (p.Crossed(28.2f)) Assert.That(hero!.IsActive, Is.False);
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var pulses = native.ActionEffects.Where(e => e.Effect.ActionId == 25315).ToList();
        Assert.That(pulses, Has.Count.EqualTo(7));
        foreach (var pulse in pulses)
        {
            var targets = pulse.Effect.Targets!;
            Assert.That(targets.Count(t => t.Id.ObjectId == heroId), Is.EqualTo(1));
            Assert.That(targets.Count, Is.EqualTo(9), "eight party recipients and the shield bearer");
            Assert.That(targets.SelectMany(t => t.Effects!).Any(e => e.Type == 3), Is.False,
                "presentation must not invent numerical damage");
        }
        var heroRows = rows.Where(r => r["actor"] == heroId.ToString("X8")).ToList();
        var death = heroRows.Single(r => r["kind"] == "ac" && r["id"] == "0xE");
        var fade = heroRows.Single(r => r["kind"] == "ac" && r["id"] == "0x27");
        Assert.That(Time(death), Is.EqualTo(22.221f).Within(.05f));
        Assert.That(Time(fade), Is.EqualTo(26.38f).Within(.05f));
        Assert.That(Time(heroRows.Single(r => r["kind"] == "despawn")), Is.EqualTo(28.08f).Within(.05f));
    }

    [TestCase(typeof(DragonsongP1KnightsScenario), 24.1f)]
    [TestCase(typeof(DragonsongP1KnightsScenario), 64.8f)]
    [TestCase(typeof(DragonsongP1KnightsScenario), 87.5f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 6f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 13.4f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 21.9f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 22.3f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 26f)]
    [TestCase(typeof(DragonsongP1PureOfHeartScenario), 40f)]
    public void ResetCancelsOldEffectsAndTheSameScenarioCanRestart(Type type, float stopAt)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = game.Catalog.Scenarios.Single(s => s.GetType() == type);
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        DebugBotControl.Enabled = true;
        try
        {
            for (var iteration = 0; iteration < 2; iteration++)
            {
                game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 1));
                for (var i = 0; i < stopAt * 60; i++) fake.Frame(1f / 60f, game.Tick);
                Assert.That(game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive), Is.True);
                game.Reset();
                var sent = fake.BattleCharas.ActionEffects.Count;
                for (var i = 0; i < 45 * 60; i++) fake.Frame(1f / 60f, game.Tick);
                Assert.Multiple(() =>
                {
                    Assert.That(fake.BattleCharas.ActionEffects.Count, Is.EqualTo(sent), "cancelled work emitted a late action");
                    Assert.That(game.Events.IsEmpty, Is.True);
                    Assert.That(game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive), Is.False);
                    Assert.That(game.World.Children.OfType<SimEventObject>().Any(e => e.EObjRowId == 0x1EB681 && e.IsActive), Is.False);
                    Assert.That(game.World.Party.ActiveMembers().Any(m => m.FindStatus(2662) != null), Is.False);
                });
            }
        }
        finally { DebugBotControl.Enabled = false; }
    }

    private static void AssertClock(IReadOnlyList<Dictionary<string, string>> rows, string kind, uint action, float expected)
    {
        var row = rows.First(r => r["kind"] == kind && r["id"] == action.ToString());
        Assert.That(Time(row), Is.EqualTo(expected).Within(.09f), $"{kind} {action}");
    }

    private static List<Dictionary<string, string>> Releases(IReadOnlyList<Dictionary<string, string>> rows, uint action)
        => rows.Where(r => r["kind"] == "ability" && r["id"] == action.ToString()).ToList();
    private static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
}
