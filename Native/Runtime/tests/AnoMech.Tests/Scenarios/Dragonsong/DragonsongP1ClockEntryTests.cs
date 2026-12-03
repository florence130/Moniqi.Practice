using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

// Entry regression: deliberately never invokes DragonsongFight.Clock from a fixture.
public sealed class DragonsongP1ClockEntryTests
{
    private sealed class EntryEvents(Func<float> elapsed) : IWorldEventListener
    {
        internal readonly List<(float At, ActionResolved Event)> Resolved = [];
        public void OnActionResolved(ActionResolved action) => Resolved.Add((elapsed(), action));
    }

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void ActualP1EntryInitializesItsClockAndOnlySelectedSupport(bool continuous, bool selected)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        IScenario scenario = continuous ? new DragonsongRun() : new DragonsongP1KnightsScenario();
        if (scenario is DragonsongRun run) Assert.That(run.Current, Is.TypeOf<DragonsongP1KnightsScenario>());
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsB }, 0, 0, 2026));
        fake.Frame(.05f, game.Tick);
        var fight = DragonsongFight.Of(game.World)!;
        Assert.That(fight, Is.Not.Null);
        Assert.That(fight.Phase, Is.EqualTo("P1"));
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP1Support = selected;
        var clock = JsonSerializer.SerializeToElement(fight.LogClockSnapshot);
        Assert.That(clock.GetProperty("RequestedAt").ValueKind, Is.EqualTo(JsonValueKind.Number), "The real P1 block must invoke Clock");
        Assert.That(clock.GetProperty("CallbackAt").ValueKind, Is.EqualTo(JsonValueKind.Number));
        var requested = clock.GetProperty("RequestedAt").GetSingle();
        var callback = clock.GetProperty("CallbackAt").GetSingle();
        Assert.That(clock.GetProperty("RequestedZero").GetSingle(), Is.EqualTo(requested));
        Assert.That(clock.GetProperty("CallbackZero").GetSingle(), Is.EqualTo(callback));
        Assert.That(fight.LogTime(game.World), Is.EqualTo(game.World.Events.Elapsed - (selected ? requested : callback)).Within(.0001));
        Assert.That(game.World.Party.Get(PartyRole.MeleeDpsB), Is.SameAs(game.World.Party.Player), "The explicit local role is retained");
        var healer = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
        var events = new EntryEvents(() => game.World.Events.Elapsed);
        game.World.SimEvents.Listener = events;
        while (game.World.Events.Elapsed - requested < 3.1f) fake.Frame(.01f, game.Tick);
        var due = fight.PlannedP1Support(game.World, healer, out var now);
        var entries = JsonSerializer.SerializeToElement(fight.P1SupportSnapshot).GetProperty("Entries");
        if (selected)
        {
            Assert.That(now, Is.EqualTo(game.World.Events.Elapsed - requested).Within(.0001));
            Assert.That(entries.GetArrayLength(), Is.EqualTo(DragonsongFight.P1PartySteps(game.World).Count()));
            Assert.That(due.Single(e => e.Step.Key == "p1-ref-assize1").Owner!.Actor, Is.SameAs(healer));
        }
        else
        {
            Assert.That(due, Is.Empty);
            Assert.That(entries.GetArrayLength(), Is.Zero, "Legacy clock observation cannot opt into the numerical support contract");
        }
        while (game.World.Events.Elapsed - requested < 10.4f) fake.Frame(.01f, game.Tick);
        var holy = events.Resolved.Single(e => e.Event.Action.ActionId == 25300);
        Assert.That(holy.At - requested, Is.EqualTo(9.85f).Within(.06), "Clock initialization cannot shift the original mechanic schedule");
        Assert.That(game.Paused, Is.False);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Continuous = continuous, Selected = selected, Clock = fight.LogClockSnapshot,
            HolySnapshotFromInvocation = holy.At - requested, Support = fight.P1SupportSnapshot }));
    }

    [TestCase(false)] [TestCase(true)]
    public void NonNumericalP1EntryKeepsItsOriginalScenarioAndLocalRole(bool continuous)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = false });
        DalamudServices.Install(nameof(Plugin.Game), game);
        IScenario scenario = continuous ? new DragonsongRun() : new DragonsongP1KnightsScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsB }, 0, 0, 2026));
        for (var i = 0; i < 220; i++) fake.Frame(.05f, game.Tick);
        Assert.That(DragonsongFight.Of(game.World), Is.Null);
        Assert.That(game.World.Party.Get(PartyRole.MeleeDpsB), Is.SameAs(game.World.Party.Player));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 25300), Is.EqualTo(1));
        Assert.That(game.Paused, Is.False);
    }
}
