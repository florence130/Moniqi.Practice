using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrShieldBashTetherTests
{
    [Test]
    public void OriginalAdelphelWarnsTheExistingTankFromCastStartUntilTheUnchangedActualHit()
    {
        using var f = new Fixture();
        var source = f.Adelphel;
        var mainTank = f.Game.World.Party.Get(0)!;
        f.AdvanceTo(17.35f);
        Assert.That(f.Tethers(), Is.Empty);
        f.AdvanceTo(17.5f);
        var tether = f.Tethers().Single();
        Assert.That(tether.IsActive, Is.True);
        Assert.That(tether.A, Is.SameAs(source));
        Assert.That(tether.B, Is.SameAs(mainTank));
        Assert.That(source.Proxy!.GetTetherId(0), Is.EqualTo(84));
        Assert.That(mainTank.Proxy!.GetTetherId(0), Is.Zero, "The original boss hosts the beam, not the party endpoint.");
        Assert.That(f.Fake.Timeline.Rows.Single(row => row["kind"] == "ac" && row["id"] == "0x23" && row["actor"] == source.EntityId.ToString("X8"))["p"],
            Is.EqualTo(SimTimeline.Params(0, 84, mainTank.GameObjectId.ObjectId, 15)));
        f.AdvanceTo(22.2f);
        Assert.That(f.Tethers().Single(), Is.SameAs(tether));
        var bash = f.Scenario.Encounter.Hazards.Single(hazard => hazard.ActionId == 25297);
        Assert.That(bash.TargetSlot, Is.Zero);
        Assert.That(bash.Resolve, Is.EqualTo(22.4f));
        Assert.That(bash.Length, Is.EqualTo(80));
        Assert.That(bash.HalfWidth, Is.EqualTo(4));
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "ac" && row["id"] == "0x23" && row["actor"] == source.EntityId.ToString("X8")), Is.EqualTo(1));
        f.AdvanceTo(23);
        Assert.That(tether.IsActive, Is.False);
        Assert.That(source.Proxy.GetTetherId(0), Is.Zero);
        var release = f.Fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25297");
        Assert.That(release["actor"], Is.EqualTo(source.EntityId.ToString("X8")));
        Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Is.EquivalentTo(bash.ResolvedHitSlots.Select(slot => f.Game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        Assert.That(release["damage_type"], Is.Empty);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x3139), Is.EqualTo(1));
    }

    [TestCase("source-before")] [TestCase("source-after")] [TestCase("target-before")] [TestCase("target-after")]
    public void ADeadOriginalEndpointCannotSpawnOrKeepTheWarning(string operation)
    {
        using var f = new Fixture();
        var source = f.Adelphel;
        f.AdvanceTo(operation.EndsWith("before") ? 17.2f : 17.5f);
        if (operation.StartsWith("source")) source.ApplyDamage(source.Health, 7, "original tether source exits");
        else
        {
            f.Game.GodMode = false;
            var member = f.Game.World.Party.Get(0)!;
            member.ApplyDamage(member.Health, 7, "original fixed recipient exits");
        }
        f.AdvanceTo(18);
        Assert.That(f.Tethers().Any(tether => tether.IsActive), Is.False);
        Assert.That(source.Proxy!.GetTetherId(0), Is.Zero);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x3139), Is.EqualTo(1));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("transition")]
    public void OwnedTetherCannotSurviveOrReplayAfterItsRunBoundary(string operation)
    {
        using var f = new Fixture();
        f.AdvanceTo(17.5f);
        var tether = f.Tethers().Single();
        var source = f.Adelphel;
        if (operation == "leave") f.Game.Leave();
        else if (operation == "transition")
        {
            source.ApplyDamage(source.Health, 7, "first knight exits");
            var other = f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313A);
            other.ApplyDamage(other.Health, 7, "second knight exits");
        }
        else f.Game.StartScenario(new(new DsrScenario(operation == "restart" ? DsrStart.P1Knights : DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19));
        for (var i = 0; i < 20; i++) f.Frame();
        Assert.That(tether.IsActive, Is.False);
        Assert.That(f.Tethers().Any(t => t.IsActive), Is.False);
        Assert.That(source.Proxy?.GetTetherId(0) ?? 0, Is.Zero);
        if (operation == "transition") Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P1PureHeart)));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario = new(DsrStart.P1Knights, () => true);
        internal SimEnemy Adelphel => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3139);
        internal Fixture()
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        }
        internal SimTether[] Tethers() => Game.World.Children.OfType<SimTether>().Where(tether => tether.TetherId == 84).ToArray();
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        internal void AdvanceTo(float time) { for (var i = 0; i < 2000 && Scenario.Encounter.Time < time; i++) Frame(); }
        public void Dispose() => Game.Dispose();
    }
}
