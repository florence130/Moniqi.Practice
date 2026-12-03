using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrWildChargeSourceTests
{
    [Test]
    public void CenterTieIsOnlyInTheExistingLightSideActualHitSnapshot()
    {
        var e = new AnoMech.Scenarios.Dsr.Rules.DsrEncounter(73) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P6Dragons); e.SetPaused(false);
        while (e.Time < 166) e.Advance(.05f);
        e.Party[2].Position = new(0, 0);
        var lanes = e.Hazards.Where(h => h.IsWildCharge).ToArray();
        while (e.Time < 168.6f) e.Advance(.05f);
        Assert.That(lanes.Single(h => h.ActionId == 27966).ResolvedHitSlots, Does.Not.Contain(2));
        Assert.That(lanes.Single(h => h.ActionId == 27967).ResolvedHitSlots, Does.Contain(2));
        foreach (var lane in lanes)
            Assert.That(e.Cues.Single(c => c.Kind == "Resolve" && c.ActionId == lane.ActionId && c.At > 168).ResolvedHitSlots,
                Is.EqualTo(lane.ResolvedHitSlots));
    }

    [TestCase(1, false)] [TestCase(7, false)] [TestCase(19, false)] [TestCase(19, true)]
    public void BothReappearingDragonsUseTheirActualLanesCastsAndOneReleaseOrCancel(int seed, bool jump)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        var dark = game.World.Children.OfType<SimEnemy>().Single(a => a.BNpcBaseId == 0x3144);
        var light = game.World.Children.OfType<SimEnemy>().Single(a => a.BNpcBaseId == 0x3145);
        while (scenario.Encounter.Time < 162.2f) Frame();
        Assert.That(scenario.Encounter.Hazards.Any(h => h.IsWildCharge), Is.False);
        var before = fake.Timeline.Rows.Count;
        while (scenario.Encounter.Time < 162.5f) Frame();
        var lanes = scenario.Encounter.Hazards.Where(h => h.IsWildCharge).OrderBy(h => h.ActionId).ToArray();
        Assert.That(lanes.Length, Is.EqualTo(2));
        foreach (var (lane, actor) in lanes.Zip(new[] { dark, light }))
        {
            Assert.That(lane.Resolve, Is.EqualTo(168.5f));
            Assert.That(lane.Length, Is.EqualTo(80)); Assert.That(lane.HalfWidth, Is.EqualTo(11));
            Assert.That(actor.Position, Is.EqualTo(new Vector3(lane.Origin.X, 0, lane.Origin.Y)));
            Assert.That(actor.MoveDestination, Is.Null); Assert.That(actor.Targetable, Is.True);
        }
        Assert.That(lanes[0].Origin.X, Is.EqualTo(-lanes[1].Origin.X));
        while (scenario.Encounter.Time < 163.8f) Frame();
        foreach (var (lane, actor) in lanes.Zip(new[] { dark, light }))
        {
            Assert.That(actor.Proxy!.IsCasting, Is.True);
            Assert.That(actor.Proxy.CastActionId, Is.EqualTo((uint)lane.ActionId));
            Assert.That(actor.Proxy.TotalCastTime, Is.EqualTo(5).Within(.01f));
            Assert.That(actor.Rotation, Is.Zero.Within(.01f));
            Assert.That(lane.NativeCastAlreadyPresented, Is.True);
        }
        if (jump)
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 37)); Frame();
            for (var frame = 0; frame < 160; frame++) Frame();
            Assert.That(dark.IsActive || light.IsActive, Is.False);
            Assert.That(fake.Timeline.Rows.Skip(before).Any(row => row["kind"] == "ability" && row["id"] is "27966" or "27967"), Is.False);
            return;
        }
        for (var slot = 0; slot < 8; slot++)
            game.World.Party.Get(slot)!.SetPosition(new Vector3(lanes[slot % 2].Origin.X, 0, slot < 2 ? -18 : -4));
        while (scenario.Encounter.Time < 169) Frame();
        foreach (var (lane, actor) in lanes.Zip(new[] { dark, light }))
        {
            var rows = fake.Timeline.Rows.Skip(before).Where(row => row["id"] == lane.ActionId.ToString(CultureInfo.InvariantCulture)).ToArray();
            var cast = rows.Single(row => row["kind"] == "cast");
            var release = rows.Single(row => row["kind"] == "ability");
            Assert.That(cast["actor"], Is.EqualTo(actor.EntityId.ToString("X8")));
            Assert.That(release["actor"], Is.EqualTo(cast["actor"]));
            var global = game.World.Coordinates.ToGlobal(new Vector3(lane.Origin.X, 0, lane.Origin.Y));
            Assert.That(float.Parse(release["x"], CultureInfo.InvariantCulture), Is.EqualTo(global.X).Within(.01f));
            Assert.That(float.Parse(release["z"], CultureInfo.InvariantCulture), Is.EqualTo(global.Z).Within(.01f));
            Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(lane.ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
    }
}
