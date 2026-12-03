using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrFinalPhasePresentationTests
{
    [TestCase(56.5f, 28060, 3, 6.4f)]
    [TestCase(77.7f, 29452, 1, 6.2f)]
    [TestCase(77.7f, 29453, 1, 6.2f)]
    [TestCase(77.7f, 29454, 1, 6.2f)]
    [TestCase(102.1f, 28058, 1, 8.5f)]
    [TestCase(102.1f, 28114, 1, 12.5f)]
    [TestCase(102.1f, 28115, 1, 16.5f)]
    [TestCase(263.0f, 29455, 1, 10.2f)]
    [TestCase(263.0f, 29456, 1, 10.2f)]
    [TestCase(263.0f, 29457, 1, 10.2f)]
    public void FinalMechanicHelpersPresentTheirOwnFullCastWindow(float at, int actionId, int count, float minimumCast)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P7DragonKing, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        while (scenario.Encounter.Time < at) Frame();
        var hazards = scenario.Encounter.Hazards.Where(hazard => hazard.ActionId == actionId && !hazard.Resolved).ToArray();
        var casters = game.World.Children.OfType<SimEnemy>().Where(actor => actor.Proxy is { IsCasting: true } proxy &&
            proxy.CastActionId == actionId).ToArray();
        Assert.That(hazards, Has.Length.EqualTo(count));
        Assert.That(hazards.All(hazard => hazard.NativeCastAlreadyPresented), Is.True);
        Assert.That(casters, Has.Length.EqualTo(count));
        Assert.That(casters.All(actor => actor.BNpcBaseId == 0x233C && actor.Proxy!.TotalCastTime > minimumCast), Is.True);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == actionId.ToString()), Is.False);
        if (actionId == 28060)
            foreach (var hazard in hazards)
            {
                var actor = casters.Single(caster => Math.Abs(caster.Position.X - hazard.Origin.X) < .01f &&
                    Math.Abs(caster.Position.Z - hazard.Origin.Y) < .01f);
                Assert.That(MathF.Abs(MathF.IEEERemainder(actor.Rotation - hazard.Facing, MathF.Tau)), Is.LessThan(.001f));
            }
        var releaseAt = hazards.Max(hazard => hazard.Resolve);
        while (scenario.Encounter.Time < releaseAt + .5f) Frame();
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == actionId.ToString()), Is.EqualTo(count));
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 8)); Frame();
        Assert.That(casters.All(actor => !actor.IsActive), Is.True);
    }
}
