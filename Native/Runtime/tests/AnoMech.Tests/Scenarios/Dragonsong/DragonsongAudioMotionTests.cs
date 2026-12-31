using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Tests;

public class DragonsongAudioMotionTests
{
    [TestCase(37)]
    [TestCase(2026)]
    public void SacredSeverMarksTwoDistinctPlayersInOrder(int seed)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityOfTheWardScenario), 0, seed, new() { StopAt = 10f });
        Assert.That(run.Passed, Is.True, run.ToString);
        var marks = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["id"] == "0x22").ToArray();
        Assert.That(marks.Select(r => r["p"].Split(',')[0]), Is.EqualTo(new[] { "0x32", "0x33" }));
        Assert.That(marks.Select(r => r["actor"]).Distinct().Count(), Is.EqualTo(2));
        Assert.That(marks.All(r => Math.Abs(float.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture) - 9.44f) < .05f), Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void P7TowerOmensFollowTheThreeLocalLandingsForEitherFacing(bool north)
    {
        var checkedCast = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            Overrides = value => ((DragonsongP7StateOverrides)value).FirstUp = north,
            Probe = p =>
            {
                if (!p.Crossed(25.2f)) return;
                var actors = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
                var boss = actors.Single(e => e.BNpcBaseId == 0x3148);
                var forward = boss.Placement().MoveForward(7).Position;
                Assert.That(Vector3.Distance(forward, new(0, 0, north ? -7 : 7)), Is.LessThan(.05f));
                Assert.That(boss.Position, Is.EqualTo(Vector3.Zero), "Native cast hops must not be doubled by server-side teleports.");
                var towers = actors.Where(e => e.IsCasting && e.Casting.ActionId is 29452 or 29453 or 29454)
                    .OrderBy(e => e.Casting.OmenDelay).ToArray();
                Assert.That(towers, Has.Length.EqualTo(3));
                var front = boss.Placement().MoveForward(4);
                Vector3[] expected = [front.MoveRight(6.93f).Position, front.MoveRight(-6.93f).Position,
                    boss.Placement().MoveForward(-8).Position];
                for (var i = 0; i < towers.Length; i++)
                {
                    Assert.That(Vector3.Distance(towers[i].Position, expected[i]), Is.LessThan(.001f));
                    Assert.That(towers[i].Casting.OmenDelay, Is.EqualTo(0.9f + i).Within(0.001f));
                    Assert.That(towers[i].Casting.Total, Is.EqualTo(6.4f).Within(0.001f), "All three still resolve on the original shared hit clock.");
                }
                checkedCast = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedCast, Is.True);
    }

    [TestCase(2f, 1f)][TestCase(1f, .5f)][TestCase(0f, 0f)][TestCase(-.1f, 0f)]
    public void PhaseMusicTailScalesTheOutgoingTrack(float remaining, float gain)
        => Assert.That(AnoMech.Core.Native.Implementations.Bgm.FadeGain(remaining, 2f), Is.EqualTo(gain));

    [Test]
    public void UltimateEndUsesThordansOwnModelAndAllTwelveKnightShows()
    {
        var checkedScene = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2UltimateEndScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                foreach (var actor in p.World.Children.OfType<SimEnemy>())
                    if (actor.Proxy is { } proxy && fake.ActorAt(proxy.Slot) is { } native)
                    { native.HasDrawObject = true; native.IsModelReady = true; }
                if (!p.Crossed(15f)) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordan);
                foreach (var id in new uint[] { 25532, 25533 })
                {
                    var hit = fake.ActionEffects.Single(x => x.Effect.ActionId == id);
                    Assert.That(hit.Source, Is.EqualTo(boss.EntityId));
                    Assert.That(hit.Effect.Targets, Is.Not.Null);
                Assert.That(hit.Effect.Targets.Select(t => t.Id), Is.EqualTo(new[] { boss.GameObjectId }));
                }
                var shows = fake.Timeline.Rows.Where(r => r["kind"] == "ac" && r.GetValueOrDefault("p") == "0x11D2");
                var knights = p.World.Children.OfType<SimEnemy>().Where(e => DragonsongP2UltimateEndState.Knights.Any(k => k.BaseId == e.BNpcBaseId));
                Assert.That(knights.Count(), Is.EqualTo(12));
                Assert.That(knights.All(k => !k.SpawnConfig.Engaged && !k.Targetable), Is.True);
                Assert.That(fake.Timeline.Rows.Where(r => r["kind"] == "yell_balloon").Select(r => r["id"]),
                    Is.EqualTo(new[] { "2545", "2546" }));
                Assert.That(shows.Select(r => r["actor"]), Is.EquivalentTo(knights.Select(e => e.EntityId.ToString("X8"))));
                Assert.That(fake.Timeline.Rows.Where(r => r["kind"] == "voice").Select(r => r["id"]),
                    Is.EqualTo(new[] { "8201188", "8201189" }));
                checkedScene = true;
            }
        });
        Assert.That(run.Passed && checkedScene, Is.True, run.ToString);
    }

    [TestCase(typeof(AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartScenario))]
    [TestCase(typeof(AnoMech.Scenarios.Dragonsong.P45Rescue.DragonsongP45RescueScenario))]
    public void PrisonKnightsVoiceBothPasses(Type scene)
    {
        var run = ScenarioRun.Execute(scene, 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var voices = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["kind"] == "voice");
        Assert.That(voices.Select(r => r["id"]), Is.EqualTo(new[] { "8201208", "8201215" }));
    }

    [Test]
    public void OpeningKnightsDeliverTheirRecordedDialogueAndVoicesInOrder()
    {
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsScenario), 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        Assert.That(rows.Where(r => r["kind"] == "voice").Select(r => r["id"]),
            Is.EqualTo(new[] { "8201205", "8201209", "8201207", "8201212", "8201214" }));
        Assert.That(rows.Where(r => r["kind"] == "yell_balloon").Select(r => r["id"]),
            Is.EqualTo(new[] { "2519", "2520", "2522", "2523" }));
    }

    // Video 2: P7's track (907) starts 2.1s after P7 0; the block opens on silence.
    [Test]
    public void LateSanctityHandoffKeepsOneMusicStream()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        var run = new DragonsongRun([new MusicBlock(93.42f, 30f), new MusicBlock(120.03f, 3f)]);
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), null, 0, 2026));
        for (var i = 0; i < 32 * 60; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(run.BlockIndex, Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Where(r => r["kind"] == "bgm" && r["id"] == "921")
            .Select(r => r["detail"]), Is.EqualTo(new[] { "seconds_in=" + SimTimeline.F(93.42f) }));
    }

    private sealed class MusicBlock(float offset, float duration) : IScenario
    {
        public string Name => "Music handoff";
        public IPhase Phase => DragonsongZone.Thordan;
        public float BgmSecondsAtStart => offset;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? selectedAi) => world.Events.Add(duration, () => { });
    }

    [Test]
    public void P7MusicStartsTwoSecondsIn()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var bgm = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["kind"] == "bgm").ToList();
        Assert.That(bgm.Select(r => r["id"]).Take(2), Is.EqualTo(new[] { "1", "907" }));
        Assert.That(float.Parse(bgm[1]["t"], System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(2.1f).Within(0.1f));
    }

    // P6's track plays on through the slash and fades out over 3s from the shatter.
    [Test]
    public void P6MusicFadesOutAfterTheShatter()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var bgm = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["kind"] == "bgm").ToList();
        Assert.That(bgm.Select(r => r["id"]), Is.EqualTo(new[] { "926", "fade" }));
        Assert.That(bgm[1]["detail"], Is.EqualTo("fade_seconds=3.00"));
        Assert.That(float.Parse(bgm[1]["t"], System.Globalization.CultureInfo.InvariantCulture) + 107f, Is.EqualTo(219.1f).Within(0.1f));
    }

    [Test]
    public void P7CorrectTowerGroupsLoseHealthOnBothFirstAndRepeatImpacts()
    {
        var checks = 0;
        var before = new Dictionary<ulong, uint>();
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            StopAt = 34.7f,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                var party = p.World.Party.AllMembers().ToArray();
                if (p.Time >= 30 && DragonsongFight.Of(p.World) is { } fight) fight.SourceOwnsActions = true;
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                // Isolate both HP deltas from other hits and from the continuous party healing plan.
                if (p.Time < 30 || p.Crossed(33.3f)) foreach (var member in party) fake.Find(member.EntityId)!.Health = member.MaxHealth;
                if (p.Crossed(31f) || p.Crossed(33.5f))
                    foreach (var m in party) before[m.GameObjectId.Id] = m.Health;
                var first = p.Crossed(32.2f);
                if (!first && !p.Crossed(34.65f)) return;
                var hits = fake.ActionEffects.Where(e => first ? e.Effect.ActionId is 29452 or 29453 or 29454 : e.Effect.ActionId is 28054 or 28055).ToArray();
                Assert.That(hits, Has.Length.EqualTo(3));
                var targets = hits.SelectMany(h => h.Effect.Targets!).Where(t => t.Effects?.Any(e => e.Type == 3) == true).Select(t => t.Id.Id).ToArray();
                Assert.That(targets, Is.EquivalentTo(party.Select(m => m.GameObjectId.Id)));
                foreach (var m in party) Assert.That(m.Health, Is.LessThan(before[m.GameObjectId.Id]), m.ToString());
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void P7TowersEmitOneFirstImpactPerTowerAndOnlyTheScheduledRepeats()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var expected = p.Crossed(40f) ? (First: 3, Repeat: 12)
                    : p.Crossed(120f) ? (First: 6, Repeat: 27)
                    : p.Crossed(200f) ? (First: 9, Repeat: 45) : default;
                if (expected.First == 0) return;
                var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
                Assert.That(effects.Count(x => x.Effect.ActionId is 29452 or 29453 or 29454), Is.EqualTo(expected.First),
                    "Do not restart the cast-time tower action when checking the first impact.");
                Assert.That(effects.Count(x => x.Effect.ActionId is 28054 or 28055), Is.EqualTo(expected.Repeat));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [Test]
    public void SanctityExplosionsUseEighteenRealSpheresAndLeaveNoSpheresBehind()
    {
        var sources = new HashSet<SimEnemy>();
        var checkedEffects = 0;
        var checkedEnd = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP2SanctityOfTheWardScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var spheres = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId == 0x330E).ToArray();
                foreach (var sphere in spheres) sources.Add(sphere);
                var emitted = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(x => x.Effect.ActionId == 25295).ToArray();
                foreach (var hit in emitted.Skip(checkedEffects))
                    Assert.That(spheres.Any(s => s.EntityId == hit.Source), Is.True, "The native source must still be a live Brightsphere when the explosion is sent.");
                checkedEffects = emitted.Length;
                if (!p.Crossed(25.5f)) return;
                Assert.That(sources, Has.Count.EqualTo(18));
                Assert.That(emitted, Has.Length.EqualTo(18));
                Assert.That(spheres, Is.Empty);
                checkedEnd = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedEnd, Is.True);
    }

    [TestCase(typeof(DragonsongP2StrengthOfTheWardScenario), 25565u, 49.5f + DragonsongP2StrengthOfTheWardScenario.IntroLead, 3)]
    [TestCase(typeof(DragonsongP3DiveFromGraceScenario), 26396u, 84.5f, 2)]
    [TestCase(typeof(DragonsongP6WyrmsbreathScenario), 27972u, 37.5f + DragonsongP6State.DescentLead, 1)]
    [TestCase(typeof(DragonsongP6WyrmsbreathScenario), 27970u, 37.5f + DragonsongP6State.DescentLead, 1)]
    public void ModelSpecificHitsComeFromTheVisibleCasterAndCarryTheActualTarget(Type type, uint action, float at, int count)
    {
        var checkedHit = false;
        var run = ScenarioRun.Execute(type, 0, 2026, new()
        {
            Probe = p =>
            {
                if (!p.Crossed(at)) return;
                var emitted = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(x => x.Effect.ActionId == action).ToArray();
                Assert.That(emitted, Has.Length.EqualTo(count));
                var actors = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
                var expected = action switch
                {
                    25565 => new uint[] { 0x3159, 0x315A, 0x315B },
                    26396 => new uint[] { 0x313D, 0x313E },
                    27972 => new uint[] { 0x3144 },
                    _ => new uint[] { 0x3145 },
                };
                foreach (var hit in emitted)
                {
                    var caster = actors.Single(e => e.EntityId == hit.Source);
                    Assert.That(expected, Does.Contain(caster.BNpcBaseId));
                    Assert.That(hit.Effect.Targets, Is.Not.Empty, "A targetless visual cannot play the intended incoming hit.");
                }
                Assert.That(emitted.Select(x => x.Source).Distinct().Count(), Is.EqualTo(count));
                checkedHit = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedHit, Is.True);
    }

    [TestCase(typeof(DragonsongP3DiveFromGraceScenario), 2.3f)]
    [TestCase(typeof(DragonsongP2SanctityOfTheWardScenario), 93.42f)]
    [TestCase(typeof(DragonsongP2SanctityMeteorsScenario), 120.03f)]
    [TestCase(typeof(DragonsongP2UltimateEndScenario), 148.64f)]
    [TestCase(typeof(DragonsongP5DeathOfTheHeavensScenario), 81f)]
    [TestCase(typeof(DragonsongP6WrothFlamesScenario), 62f)]
    [TestCase(typeof(DragonsongP6TouchdownScenario), 107f)]
    public void DirectEntryStartsMusicAtTheSelectedFragment(Type type, float expected)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        var scenario = (IScenario)Activator.CreateInstance(type)!;
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        for (var i = 0; i < 30; i++) fake.Frame(1f / 60f, game.Tick);
        var music = fake.Timeline.Rows.Single(r => r.GetValueOrDefault("kind") == "bgm");
        Assert.That(music["detail"], Is.EqualTo("seconds_in=" + SimTimeline.F(expected)));
    }

    [Test]
    public void LeapSendsTheLandingPointBeforeMovingTheActor()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        Install(game);
        var scenario = new LeapProbe();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        for (var i = 0; i < 90; i++) fake.Frame(1f / 60f, game.Tick);
        var effect = fake.BattleCharas.ActionEffects.Single(x => x.Effect.ActionId == 25540).Effect;
        Assert.That(effect.Position, Is.EqualTo(game.World.Coordinates.ToGlobal(LeapProbe.Destination.Position)));
        Assert.That(scenario.Actor!.Position, Is.EqualTo(Vector3.Zero), "Do not teleport during the departure frames.");
        for (var i = 0; i < 30; i++) fake.Frame(1f / 60f, game.Tick);
        Assert.That(scenario.Actor.Position, Is.EqualTo(LeapProbe.Destination.Position));
    }

    private static void Install(Game game)
    {
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
    }

    private sealed class LeapProbe : IScenario
    {
        public static readonly Placement Destination = new(new Vector3(10, 0, -12), 0);
        public string Name => "leap probe";
        public IPhase Phase => DragonsongZone.Thordan;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public SimEnemy? Actor;
        public void Run(SimWorld world, int? ai)
        {
            world.Events.Add(0, () => Actor = world.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.KingThordan)));
            world.Events.Add(1, () => DragonsongThordanMotion.Leap(world, Actor, Destination));
            world.Events.Add(3, () => { });
        }
    }
}
