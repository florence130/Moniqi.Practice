using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHyperdimensionalPreparationTests
{
    [TestCase(1)]
    [TestCase(18)]
    public void SourceProfilePreparesOriginalHelpersBeforeBothUnchangedImpactClocks(int spawnFrames)
    {
        using var f = new Fixture();
        f.Advance(35); f.Fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
        f.Advance(43);
        var prepared = f.Snapshot.GetProperty("Actors").EnumerateArray().ToArray();
        Assert.That(prepared, Has.Length.EqualTo(10));
        Assert.That(prepared.All(actor => actor.GetProperty("NativeExists").GetBoolean()), Is.True);
        Assert.That(f.Packets(), Is.Empty);
        f.Advance(53);
        var cues = f.Scenario.Encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId is 25303 or 25582).ToArray();
        var packets = f.Packets();
        Assert.That(cues.Select(cue => cue.AssociatedHazard.Resolve),
            Is.EqualTo(Enumerable.Repeat(44f, 5).Concat(Enumerable.Repeat(51.1f, 5))).Within(.001f));
        Assert.That(packets, Has.Length.EqualTo(10));
        Assert.That(packets.Select(packet => packet["actor"]).Distinct().Count(), Is.EqualTo(10));
        for (var i = 0; i < packets.Length; ++i)
        {
            Assert.That(packets[i]["target"], Is.EqualTo(packets[i]["actor"]));
            Assert.That(packets[i]["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(cues[i].ResolvedHitSlots.Select(slot => f.Game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
        Assert.That(f.Snapshot.GetProperty("Attempts").EnumerateArray().All(attempt => attempt.GetProperty("ReadyAtOriginalCue").GetBoolean()), Is.True);
    }

    [Test]
    public void MissedFirstWaveCannotAllocateFallbackOrReplayAfterTheOriginalHelpersBind()
    {
        using var f = new Fixture();
        f.Advance(37.8f); f.Fake.BattleCharas.PacketSpawnFrames = (18, 18);
        f.Frame(43.9f - f.Scenario.Encounter.Time);
        Assert.That(f.Snapshot.GetProperty("Actors").EnumerateArray().All(actor =>
            !actor.GetProperty("NativeExists").GetBoolean()), Is.True);
        f.Advance(44.2f);
        Assert.That(f.Packets(), Is.Empty);
        var first = f.Snapshot.GetProperty("Attempts").EnumerateArray().ToArray();
        Assert.That(first, Has.Length.EqualTo(5));
        Assert.That(first.All(attempt => !attempt.GetProperty("ReadyAtOriginalCue").GetBoolean()), Is.True);
        f.Advance(44.7f);
        Assert.That(f.Snapshot.GetProperty("Actors").EnumerateArray().All(actor =>
            actor.GetProperty("NativeExists").GetBoolean()), Is.True);
        Assert.That(f.Packets(), Is.Empty);
        f.Advance(53);
        Assert.That(f.Packets(), Has.Length.EqualTo(5));
        var attempts = f.Snapshot.GetProperty("Attempts").EnumerateArray().ToArray();
        Assert.That(attempts, Has.Length.EqualTo(10));
        Assert.That(attempts.Skip(5).All(attempt => attempt.GetProperty("ReadyAtOriginalCue").GetBoolean()), Is.True);
        Assert.That(f.Snapshot.GetProperty("Actors").GetArrayLength(), Is.EqualTo(10));
    }

    [Test]
    public void ArrivalBeyondTheNativeBindingTimeoutCannotBeReplacedOrReplayedForEitherWave()
    {
        using var f = new Fixture();
        f.Advance(35); f.Fake.BattleCharas.PacketSpawnFrames = (80, 80);
        f.Advance(53);
        Assert.That(f.Scenario.Encounter.Cues.Count(cue => cue.Kind == "Resolve" && cue.ActionId is 25303 or 25582), Is.EqualTo(10));
        var attempts = f.Snapshot.GetProperty("Attempts").EnumerateArray().ToArray();
        Assert.That(attempts, Has.Length.EqualTo(10));
        Assert.That(attempts.All(attempt => !attempt.GetProperty("ReadyAtOriginalCue").GetBoolean()), Is.True);
        Assert.That(f.Packets(), Is.Empty);
        Assert.That(f.Snapshot.GetProperty("Actors").GetArrayLength(), Is.EqualTo(10));
    }

    [Test]
    public void DeadPreparedOwnerCannotBeReplacedByTheGenericCueFallback()
    {
        using var f = new Fixture(); f.Advance(43);
        var id = f.Snapshot.GetProperty("Actors")[0].GetProperty("EntityId").GetUInt32();
        var original = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.EntityId == id);
        f.Game.GodMode = false; original.ApplyDamage(original.Health, 9); f.Game.GodMode = true;
        f.Advance(53);
        Assert.That(f.Packets(), Has.Length.EqualTo(9));
        Assert.That(f.Packets().Any(packet => packet["actor"] == id.ToString("X8")), Is.False);
        Assert.That(f.Snapshot.GetProperty("Attempts").EnumerateArray().Count(attempt =>
            !attempt.GetProperty("ReadyAtOriginalCue").GetBoolean()), Is.EqualTo(1));
        Assert.That(f.Snapshot.GetProperty("Actors").GetArrayLength(), Is.EqualTo(10));
    }

    [TestCase("jump")]
    [TestCase("restart")]
    [TestCase("leave")]
    [TestCase("natural")]
    public void PendingHelperOwnersAreRetiredAtEveryRunOrNaturalPhaseBoundary(string operation)
    {
        using var f = new Fixture(); f.Advance(40);
        var ids = f.Snapshot.GetProperty("Actors").EnumerateArray().Select(actor => actor.GetProperty("EntityId").GetUInt32()).ToArray();
        var owners = f.Game.World.Children.OfType<SimEnemy>().Where(actor => ids.Contains(actor.EntityId)).ToArray();
        Assert.That(owners, Has.Length.EqualTo(10));
        if (operation == "leave") f.Game.Leave();
        else if (operation == "natural")
        {
            f.Scenario.Encounter.DamageBoss("SerAdelphel", 100);
            f.Scenario.Encounter.DamageBoss("SerGrinnaux", 100);
        }
        else f.Game.StartScenario(new(new DsrScenario(operation == "restart" ? DsrStart.P1Knights : DsrStart.P3Nidhogg,
            () => true, profileSet: DsrProfileSet.PinnedDevelopment), new LocalPartyProvider(), null, 0, 19));
        for (var frame = 0; frame < 600; ++frame) f.Frame();
        Assert.That(owners.All(actor => !actor.IsActive), Is.True);
        Assert.That(f.Packets(), Is.Empty);
        if (operation == "natural") Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo("P1PureHeart"));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal JsonElement Snapshot
        {
            get
            {
                using var document = JsonDocument.Parse(JsonSerializer.Serialize(Scenario.HyperdimensionalSceneSnapshot));
                return document.RootElement.Clone();
            }
        }
        internal Fixture()
        {
            Fake.BattleCharas.Player.ClassJob = 24;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(DsrStart.P1Knights, () => true, profileSet: DsrProfileSet.PinnedDevelopment);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        }
        internal Dictionary<string, string>[] Packets() => Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] is "25303" or "25582").ToArray();
        internal void Advance(float at)
        {
            var budget = 3000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        internal void Frame(float delta = .025f) => Fake.Frame(delta, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
