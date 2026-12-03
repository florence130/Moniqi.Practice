using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrBreathTetherFeedbackTests
{
    [TestCase(1, 27958, 19.99f, 196)] [TestCase(1, 27958, 20, 194)] [TestCase(1, 27958, 20.01f, 194)]
    [TestCase(1, 27959, 19.99f, 196)] [TestCase(1, 27959, 20, 195)] [TestCase(1, 27959, 20.01f, 195)]
    [TestCase(2, 27958, 19.99f, 196)] [TestCase(2, 27958, 20, 194)] [TestCase(2, 27958, 20.01f, 194)]
    [TestCase(2, 27959, 19.99f, 196)] [TestCase(2, 27959, 20, 195)] [TestCase(2, 27959, 20.01f, 195)]
    public void NativeFeedbackUsesActualHolderDistanceAndTheExistingStrictPracticeBoundary(int wave, int action, float distance, int id)
    {
        using var f = new Fixture(wave);
        var (member, dragon) = f.Pair(action);
        member.SetPosition(dragon.Position + new Vector3(0, 7, distance));
        f.Frame();
        var tether = f.Tether(member);
        Assert.That(tether.B, Is.SameAs(dragon));
        Assert.That(tether.TetherId, Is.EqualTo(id));
        Assert.That(member.Proxy!.GetTetherId(0), Is.EqualTo(id));
        Assert.That(f.Active(), Has.Length.EqualTo(6));
    }

    [TestCase(1, 27958)] [TestCase(1, 27959)] [TestCase(2, 27958)] [TestCase(2, 27959)]
    public void NormalMovementReplacesTheNativeStateOnlyWhenCrossingTheBoundary(int wave, int action)
    {
        using var f = new Fixture(wave);
        var (member, dragon) = f.Pair(action, npcOnly: true);
        var direction = new Vector3(dragon.Position.X < 0 ? 1 : -1, 0, 0);
        member.SetPosition(dragon.Position + direction * 18);
        f.Frame();
        var near = f.Tether(member);
        Assert.That(near.TetherId, Is.EqualTo(196));
        for (var i = 0; i < 8; i++) { f.Frame(); Assert.That(f.Tether(member), Is.SameAs(near)); }
        member.MoveTo(dragon.Position + direction * 22, 6);
        var previous = member.Position;
        for (var i = 0; i < 35; i++)
        {
            f.Frame();
            Assert.That(Vector3.Distance(member.Position, previous), Is.LessThanOrEqualTo(.151f));
            previous = member.Position;
            var expected = Vector2.Distance(new(member.Position.X, member.Position.Z), new(dragon.Position.X, dragon.Position.Z)) < 20 ? 196 : action == 27958 ? 194 : 195;
            Assert.That(f.Tether(member).TetherId, Is.EqualTo(expected));
            Assert.That(member.Proxy!.GetTetherId(0), Is.EqualTo(expected));
        }
        var far = f.Tether(member);
        Assert.That(far, Is.Not.SameAs(near));
        Assert.That(near.IsActive, Is.False);
        for (var i = 0; i < 8; i++) { f.Frame(); Assert.That(f.Tether(member), Is.SameAs(far)); }
        member.MoveTo(dragon.Position + direction * 18, 6);
        for (var i = 0; i < 35; i++) f.Frame();
        Assert.That(far.IsActive, Is.False);
        Assert.That(f.Tether(member).TetherId, Is.EqualTo(196));
        Assert.That(f.Active(), Has.Length.EqualTo(6));
    }

    [TestCase("member-death")] [TestCase("dragon-death")] [TestCase("jump")] [TestCase("leave")]
    public void DistanceFeedbackCannotKeepOrRecreateADeadOrRetiredOwnedTether(string operation)
    {
        using var f = new Fixture(1);
        var (member, dragon) = f.Pair(27958);
        member.SetPosition(dragon.Position + new Vector3(0, 0, 18)); f.Frame();
        var tether = f.Tether(member);
        Assert.That(member.Proxy!.GetTetherId(0), Is.EqualTo(196));
        if (operation == "member-death") { f.Game.GodMode = false; member.ApplyDamage(member.Health, 7, "feedback holder exits"); }
        else if (operation == "dragon-death") dragon.ApplyDamage(dragon.Health, 7, "feedback dragon exits");
        else if (operation == "leave") f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 1));
        for (var i = 0; i < 8; i++) f.Frame();
        Assert.That(tether.IsActive, Is.False);
        Assert.That(f.Active().Any(t => ReferenceEquals(t.A, member) && ReferenceEquals(t.B, dragon)), Is.False);
        Assert.That(member.Proxy?.GetTetherId(0) ?? 0, Is.Zero);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario = new(DsrStart.P6Dragons, () => true);
        internal Fixture(int wave)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
            while (Scenario.Encounter.Time < (wave == 1 ? 29 : 149.5f)) Frame();
            Scenario.Encounter.SetPaused(true);
        }
        internal (SimCharacter Member, SimEnemy Dragon) Pair(int action, bool npcOnly = false)
        {
            var hazard = Scenario.Encounter.Hazards.First(h => !h.Resolved && h.ActionId == action &&
                (!npcOnly || Game.World.Party.Get(h.TargetSlot) is SimPartyNpc));
            var member = Game.World.Party.Get(hazard.TargetSlot)!;
            var dragon = Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == (action == 27958 ? 0x3144 : 0x3145));
            return (member, dragon);
        }
        internal SimTether[] Active() => Game.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId is 194 or 195 or 196).ToArray();
        internal SimTether Tether(SimCharacter member) => Active().Single(t => ReferenceEquals(t.A, member));
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
