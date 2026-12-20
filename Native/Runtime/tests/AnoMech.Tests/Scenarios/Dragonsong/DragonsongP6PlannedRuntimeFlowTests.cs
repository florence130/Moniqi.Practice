using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongP6PlannedRuntimeFlowTests
{
    private sealed class FlowEvents(Func<float> clock) : IWorldEventListener
    {
        internal readonly List<(float At, ActionResolved Event)> Snapshots = [];
        internal readonly List<ActionReleased> Releases = [];
        public void OnActionResolved(ActionResolved action) => Snapshots.Add((clock(), action));
        public void OnActionReleased(ActionReleased action) => Releases.Add(action);
    }

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void OriginalWrothRuntimeCompletionKeepsLaterRecoveryAndItsRealAiPath(bool continuous, bool holdNativeBarUntilResponse)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var block = new DragonsongP6WrothFlamesScenario();
        IScenario scenario = continuous ? new DragonsongRun([block]) : block;
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 7));
        fake.Frame(.05f, game.Tick);
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP6Healing = true;
        var scholar = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 28);
        var dragon = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6);
        var native = fake.BattleCharas.Find(dragon.EntityId)!;
        native.IsModelReady = true;
        native.HoldCastUntilResponse = holdNativeBarUntilResponse;
        var events = new FlowEvents(() => fight.LogTime(game.World)!.Value);
        game.World.SimEvents.Listener = events;
        var originalPath = fight.CurrentP6SupportPath(game.World).ToArray();
        Assert.That(originalPath, Has.Length.EqualTo(4), "Selected production AI binds after phase/context entry");
        void Until(float phaseTime)
        {
            for (var i = 0; fight.LogTime(game.World) < phaseTime && i < 4000; i++)
            {
                fake.Frame(.01f, game.Tick);
                fight.PlannedP6Support(game.World, scholar, out _);
            }
            Assert.That(game.Paused, Is.False);
        }
        Until(68);
        Assert.That(native.CastActionId, Is.EqualTo(27974));
        Assert.That(native.IsCasting, Is.True);
        var revision = dragon.Casting.Revision;
        var execution = dragon.Casting.ActionExecutionId;
        Until(75.6f);
        Assert.That(dragon.Casting.Revision, Is.EqualTo(revision));
        Assert.That(dragon.Casting.ActionExecutionId, Is.EqualTo(execution));
        Assert.That(native.IsCasting, Is.EqualTo(holdNativeBarUntilResponse));
        Assert.That(events.Snapshots.Single(e => e.Event.Action.ActionId == 27974).At, Is.EqualTo(DragonsongFight.P6AkhMornSnapshots()[0]).Within(.03));
        Until(76.1f);
        Assert.That(native.IsCasting, Is.False);
        Assert.That(events.Releases.Count(e => e.Action.ActionId == 27974), Is.EqualTo(1));
        Assert.That(dragon.Casting.Revision, Is.EqualTo(revision));
        Assert.That(dragon.Casting.ActionExecutionId, Is.EqualTo(execution));
        Until(77.7f);
        Assert.That(fight.PlannedP6Support(game.World, scholar, out _).Any(e => e.Step.Key == "sch-consolation-2"), Is.True);
        Until(79.4f);
        Assert.That(fight.PlannedP6Support(game.World, scholar, out _).Any(e => e.Step.Key == "sch-indom"), Is.True);
        Assert.That(JsonSerializer.SerializeToElement(fight.P6SupportSnapshot).GetProperty("p6PlanCancelled").GetBoolean(), Is.False);
        Assert.That(fight.CurrentP6SupportPath(game.World), Is.EqualTo(originalPath));
        var snapshots = DragonsongFight.P6AkhMornSnapshots();
        var impacts = DragonsongFight.P6AkhMornImpacts();
        // All four impacts follow release by 1.043–1.046s in the three clears.
        // Only the first one snapshots at bar end, 300ms before release.
        Assert.That(impacts.Zip(snapshots, (impact, snapshot) => impact - snapshot),
            Is.EqualTo(new[] { 1.345f, 1.045f, 1.045f, 1.045f }).Within(.001));
        Assert.That(snapshots.Skip(1), Is.EqualTo(new[] { 77.5f, 79.06f, 80.62f }).Within(.001));
        Assert.That(impacts.Skip(1), Is.EqualTo(new[] { 78.545f, 80.105f, 81.665f }).Within(.001));
    }

    [TestCase(false)] [TestCase(true)]
    public void ExplicitPlayerEligibilityClaimsOnlyUnsubmittedStepsAndStopsPendingInput(bool submitted)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        fake.BattleCharas.Player.ClassJob = 24;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP6WrothFlamesScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.RegenHealer }, 0, 0, 7));
        fake.Frame(.05f, game.Tick);
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true; fight.SourceOwnsP6Healing = true;
        var player = game.World.Party.Player!;
        DragonsongFight.Clock(game.World, 72.3f); game.Events.Tick(0);
        Assert.That(fight.PlannedP6Support(game.World, player, out _), Is.Empty);
        fight.SetP6PlayerSupportOwner(game.World, player);
        var entry = fight.PlannedP6Support(game.World, player, out _).Single(e => e.Action == 25862);
        var ticket = submitted ? fight.ReserveP6Support(game.World, entry, 0) : null;
        fight.SetP6PlayerSupportOwner(game.World, null);
        Assert.That(fight.PlannedP6Support(game.World, player, out _), Is.Empty);
        if (submitted)
        {
            Assert.That(ticket!.Current(), Is.False);
            fight.ResolveP6Support(game.World, ticket, false, () => false, () => false);
            fight.SetP6PlayerSupportOwner(game.World, player);
            Assert.That(fight.PlannedP6Support(game.World, player, out _).Any(e => e.Action == 25862), Is.False,
                "A submitted step is never reassigned or replayed by toggling player AI");
        }
        else
        {
            fight.SetP6PlayerSupportOwner(game.World, player);
            Assert.That(fight.PlannedP6Support(game.World, player, out _).Single(e => e.Action == 25862).SubmittedAt, Is.Null);
        }
    }
}
