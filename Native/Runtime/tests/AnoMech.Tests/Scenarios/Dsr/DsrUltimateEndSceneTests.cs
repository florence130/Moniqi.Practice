using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrUltimateEndSceneTests
{
    private static readonly (uint Oid, uint Name, float Bearing)[] Expected =
    [(0x3159,3636,27),(0x313A,3639,54),(0x315A,3637,81),(0x315D,3641,108),(0x315F,3644,135),(0x315B,3638,162),
     (0x3158,3635,198),(0x315C,3640,225),(0x315E,3643,252),(0x3139,3634,279),(0x313B,3642,306),(0x3130,3633,333)];

    [TestCase(1)] [TestCase(19)]
    public void TwelveOriginalKnightIdentitiesAppearOnceAtTheRetainedRaidwideRelativeAnchor(int seed)
    {
        using var f = new Fixture(seed);
        f.AdvanceTo(156.1f); Assert.That(f.Knights(), Is.Empty);
        var boss = f.Boss; var originalPosition = boss.Position; var hp = boss.Health;
        f.AdvanceTo(156.3f);
        var knights = f.Knights(); Assert.That(knights, Has.Length.EqualTo(12));
        foreach (var (oid, name, bearing) in Expected)
        {
            var knight = knights.Single(actor => actor.BNpcBaseId == oid);
            var angle = bearing * MathF.PI / 180;
            var position = new Vector3(19 * MathF.Sin(angle), 0, -19 * MathF.Cos(angle));
            Assert.That(knight.SpawnConfig.NameId, Is.EqualTo(name));
            Assert.That(Vector3.Distance(knight.Position, position), Is.LessThan(.001f));
            Assert.That(Vector3.Distance(knight.Proxy!.Position, f.Game.World.Coordinates.ToGlobal(position)), Is.LessThan(.001f));
            Assert.That(MathF.Abs(MathF.IEEERemainder(knight.Rotation - MathF.Atan2(-position.X, -position.Z), MathF.Tau)), Is.LessThan(.001f));
            Assert.That(knight.Targetable, Is.False);
            Assert.That(knight.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Never));
            Assert.That(f.Appearance().Count(row => row["actor"] == knight.EntityId.ToString("X8")), Is.EqualTo(1));
        }
        var rows = f.Fake.Timeline.Rows.Count;
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.UltimateEndSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("Actors").GetArrayLength(), Is.EqualTo(12));
        Assert.That(f.Fake.Timeline.Rows.Count, Is.EqualTo(rows));
        Assert.That(f.Scenario.Encounter.Actors.Select(actor => actor.Key), Is.EqualTo(new[] { "BossP2" }));
        Assert.That(f.Scenario.FriendlyCombatActors, Is.Empty);
        ((SimPartyNpc)f.Game.World.Party.Get(7)!).OnKilled(false);
        f.AdvanceTo(165.85f); Assert.That(knights.All(actor => actor.IsActive), Is.True);
        f.AdvanceTo(166.1f); Assert.That(knights.Any(actor => actor.IsActive), Is.False);
        Assert.That(f.Appearance(), Has.Length.EqualTo(12));
        Assert.That(boss.Position, Is.EqualTo(originalPosition)); Assert.That(boss.Health, Is.EqualTo(hp));
        var release = f.Fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25534");
        var source = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.EntityId.ToString("X8") == release["actor"]);
        Assert.That(source.BNpcBaseId, Is.EqualTo(0x233C));
        Assert.That(release["actor"], Is.Not.EqualTo(boss.EntityId.ToString("X8")));
        Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(f.Game.World.Party.AllMembers().Where(actor => !actor.Dead).Select(actor => actor.EntityId.ToString("X8"))));
        Assert.That(release["damage_type"], Is.Empty);
        foreach(var id in new[]{"25532","25533"})
        {
            var visual=f.Fake.Timeline.Rows.Single(row=>row["kind"]=="ability"&&row["id"]==id);
            Assert.That(visual["actor"],Is.EqualTo(boss.EntityId.ToString("X8")));
            Assert.That(visual["targets"],Is.EqualTo(boss.EntityId.ToString("X8")));
            Assert.That(visual["damage_type"],Is.Empty);
        }
    }

    [TestCase("jump-before")] [TestCase("restart-before")] [TestCase("leave-before")]
    [TestCase("jump-after")] [TestCase("restart-after")] [TestCase("leave-after")]
    [TestCase("transition-before")] [TestCase("transition-after")]
    public void SceneCannotLeakOrReplayAcrossItsOwnedRunOrNaturalStageBoundary(string operation)
    {
        using var f = new Fixture(19);
        f.AdvanceTo(operation.EndsWith("before") ? 156 : 156.3f);
        var original = f.Knights();
        var appeared = f.Appearance().Length;
        if (operation.StartsWith("leave")) f.Game.Leave();
        else if (operation.StartsWith("transition")) f.Boss.ApplyDamage(f.Boss.Health, 7, "original P2owner completes");
        else f.Game.StartScenario(new(new DsrScenario(operation.StartsWith("restart") ? DsrStart.P2Thordan : DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19));
        for (var i = 0; i < 30; i++) f.Frame();
        Assert.That(original.Any(actor => actor.IsActive), Is.False);
        Assert.That(f.Knights(), Is.Empty);
        Assert.That(f.Appearance(), Has.Length.EqualTo(appeared));
        if (operation.StartsWith("transition")) Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P3Nidhogg)));
    }

    [Test]
    public void ADeadPresentationKnightIsNotReplacedOrMadeARuleBoss()
    {
        using var f = new Fixture(19); f.AdvanceTo(156.3f);
        var original = f.Knights().Single(actor => actor.BNpcBaseId == 0x3139);
        original.ApplyDamage(original.Health, 7, "owned knight presentation ends");
        f.AdvanceTo(159);
        Assert.That(f.Knights().Count(actor => actor.BNpcBaseId == original.BNpcBaseId), Is.EqualTo(1));
        Assert.That(f.Appearance().Count(row => row["actor"] == original.EntityId.ToString("X8")), Is.EqualTo(1));
        Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P2Thordan)));
        Assert.That(f.Scenario.Encounter.Actors, Has.Count.EqualTo(1));
    }

    [Test]
    public void EachOriginalKnightWaitsForItsOwnReadyModelAndDoesNotRequireVisibilityOrReplay()
    {
        using var f = new Fixture(19) { AutoReady = false }; f.AdvanceTo(156.3f);
        var knights = f.Knights(); Assert.That(knights, Has.Length.EqualTo(12)); Assert.That(f.Appearance(), Is.Empty);
        var ready = f.Fake.BattleCharas.ActorAt(knights[0].Proxy!.Slot)!;
        ready.IsModelReady = true; ready.IsDrawObjectVisible = false;
        f.Frame(); Assert.That(f.Appearance(), Has.Length.EqualTo(1));
        for(var i=0;i<10;i++) f.Frame(); Assert.That(f.Appearance(), Has.Length.EqualTo(1));
        foreach(var knight in knights.Skip(1)) f.Fake.BattleCharas.ActorAt(knight.Proxy!.Slot)!.IsModelReady=true;
        f.Frame(); Assert.That(f.Appearance(), Has.Length.EqualTo(12));
        Assert.That(f.Knights(), Is.EqualTo(knights));
        using var snapshot=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.UltimateEndSceneSnapshot));
        Assert.That(snapshot.RootElement.GetProperty("Actors").EnumerateArray().All(actor=>actor.GetProperty("AppearanceSubmitted").GetBoolean()),Is.True);
        f.AdvanceTo(165.8f); Assert.That(f.Appearance(), Has.Length.EqualTo(12));
    }

    [TestCase("expired")] [TestCase("dead")] [TestCase("jump")]
    public void DelayedModelNeverReplaysAfterItsOriginalOwnerOrWindowEnds(string ending)
    {
        using var f=new Fixture(19){AutoReady=false}; f.AdvanceTo(156.3f);
        var knights=f.Knights();
        if(ending=="expired")f.AdvanceTo(166.1f);
        else if(ending=="dead")foreach(var knight in knights)knight.ApplyDamage(knight.Health,7,"presentation actor died before model ready");
        else {f.Game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));f.Frame();}
        foreach(var knight in knights)
            if(f.Fake.BattleCharas.ActorAt(knight.Proxy?.Slot??-1) is {} actor)actor.IsModelReady=true;
        for(var i=0;i<10;i++)f.Frame();
        Assert.That(f.Appearance(),Is.Empty);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario = new(DsrStart.P2Thordan, () => true);
        internal bool AutoReady=true;
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        internal Fixture(int seed)
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        }
        internal SimEnemy[] Knights() => Game.World.Children.OfType<SimEnemy>().Where(actor => Expected.Any(entry => entry.Oid == actor.BNpcBaseId)).ToArray();
        internal Dictionary<string, string>[] Appearance() => Fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x197" && row["p"] == SimTimeline.Params(4562) && float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) >= 156.13f).ToArray();
        internal void Frame()
        {
            if(AutoReady)foreach(var actor in Game.World.Children.OfType<SimEnemy>())
                if(actor.Proxy is {} proxy && Fake.BattleCharas.ActorAt(proxy.Slot) is {} native)native.IsModelReady=true;
            Fake.Frame(.05f, Game.Tick);
        }
        internal void AdvanceTo(float time) { for (var i = 0; i < 4000 && Scenario.Encounter.Time < time; i++) Frame(); }
        public void Dispose() => Game.Dispose();
    }
}

