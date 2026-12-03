using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrGrinnauxMotionTests
{
    [Test]
    public void TeleportStartsAtTheOriginalActorAndArrivesBeforeTheFirstSlashCast()
    {
        using var f = new Fixture(true); f.Advance(36);
        var teleport = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25321);
        Assert.That(teleport.Source, Is.EqualTo(f.Boss.EntityId));
        Assert.That(teleport.Effect.Position, Is.EqualTo(DsrZone.Instance.Origin));
        var row = f.Fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25321");
        Assert.That(float.Parse(row["x"], CultureInfo.InvariantCulture), Is.EqualTo(105).Within(.01));
        Assert.That(f.Boss.Position, Is.EqualTo(new Vector3(5, 0, 0)));
        Assert.That(f.Scenario.Encounter.SourceGrinnauxRelocating, Is.True);
        var before = f.Fake.Timeline.Rows.Count; f.Advance(37.5f);
        Assert.That(f.Fake.Timeline.Rows.Skip(before).Any(row => row["actor"] == f.Boss.EntityId.ToString("X8") &&
            row["kind"] is "move" or "set_pos"), Is.False, "Routine sync must not pull the relocating model back.");
        f.Advance(38);
        Assert.That(f.Boss.Position, Is.EqualTo(Vector3.Zero));
        var rows = f.Fake.Timeline.Rows.ToList();
        var cast = rows.Single(row => row["kind"] == "cast" && row["id"] == "25302");
        Assert.That(cast["target"], Is.EqualTo(f.Boss.EntityId.ToString("X8")));
        var centered = rows.Last(row => row["kind"] == "set_pos" && row["actor"] == f.Boss.EntityId.ToString("X8") &&
            float.Parse(row["x"], CultureInfo.InvariantCulture) == 100 && float.Parse(row["z"], CultureInfo.InvariantCulture) == 100);
        Assert.That(rows.IndexOf(centered), Is.LessThan(rows.IndexOf(cast)));
    }

    [Test]
    public void SecondSlashVisualUsesTheOriginalCenteredBossBeforeItsHelperImpacts()
    {
        using var f = new Fixture(true); f.Advance(52);
        var firstVisual = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25302);
        Assert.That(firstVisual.Effect.AnimationTarget!.Value.ObjectId, Is.EqualTo(f.Boss.EntityId));
        Assert.That(firstVisual.Effect.Targets!.Select(target => target.Id.ObjectId), Is.EqualTo(new[] { f.Boss.EntityId }));
        var visual = f.Fake.BattleCharas.ActionEffects.Single(packet => packet.Effect.ActionId == 25365);
        Assert.That(visual.Source, Is.EqualTo(f.Boss.EntityId));
        Assert.That(visual.Effect.AnimationTarget!.Value.ObjectId, Is.EqualTo(f.Boss.EntityId));
        Assert.That(visual.Effect.Targets, Is.Empty);
        var rows = f.Fake.Timeline.Rows;
        var at = float.Parse(rows.Single(row => row["kind"] == "ability" && row["id"] == "25365")["t"], CultureInfo.InvariantCulture);
        var impacts = rows.Where(row => row["kind"] == "ability" && row["id"] is "25303" or "25582")
            .Select(row => float.Parse(row["t"], CultureInfo.InvariantCulture)).Where(time => time > 45).ToArray();
        Assert.That(impacts, Has.Length.EqualTo(5));
        Assert.That(impacts.All(time => time - at > 1.15f && time - at < 1.25f), Is.True);
    }

    [Test]
    public void LegacyRetainsItsOriginalPositionAndDoesNotReceiveTheNewMotionCues()
    {
        using var f = new Fixture(false); f.Advance(52);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId is 25321 or 25365), Is.False);
        Assert.That(f.Boss.Position, Is.EqualTo(new Vector3(5, 0, 0)));
    }

    [Test]
    public void AStalledFrameCannotReplayTheTeleportAfterTheBossHasAlreadyLanded()
    {
        using var f = new Fixture(true); f.Advance(35); f.Frame(4);
        Assert.That(f.Scenario.Encounter.Time, Is.GreaterThan(37.9f));
        Assert.That(f.Boss.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(packet => packet.Effect.ActionId == 25321), Is.False);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313A);
        internal Fixture(bool source)
        {
            Fake.BattleCharas.Player.ClassJob = 24;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(DsrStart.P1Knights, () => true,
                profileSet: source ? DsrProfileSet.PinnedDevelopment : DsrProfileSet.Independent);
            Fake.Timeline.Clock = () => Scenario.Encounter?.Time ?? 0;
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
            foreach (var npc in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        }
        internal void Advance(float at)
        {
            var budget = 4000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        internal void Frame(float delta = .025f) => Fake.Frame(delta, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
