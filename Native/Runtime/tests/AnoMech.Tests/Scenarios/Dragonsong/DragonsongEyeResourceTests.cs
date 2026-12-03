using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongEyeResourceTests
{
    private bool previousDebugControl;
    private bool previousForceSeats;
    [SetUp]
    public void SaveControls() { previousDebugControl = DebugBotControl.Enabled; previousForceSeats = PerRole.ForceSeats; }
    [TearDown]
    public void RestoreControls() { DebugBotControl.Enabled = previousDebugControl; PerRole.ForceSeats = previousForceSeats; }
    private sealed class Probe : IScenario
    {
        public string Name => "Eye resource boundaries";
        public IPhase Phase => DragonsongZone.Eyes;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) => world.Events.Add(100, () => { });
    }

    private sealed class Mark(Action<SimCharacter>? mutate = null) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext context, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var hit in hits) { context.MarkHit(hit); mutate?.Invoke(hit); }
        }
    }

    private sealed class Listener(DragonsongEyeResources ledger) : IWorldEventListener
    {
        internal ActionResolved? Last;
        public void OnActionResolved(ActionResolved resolved) { Last = resolved; ledger.Resolve(resolved); }
        public void OnActionReleased(ActionReleased released) => ledger.Release(released);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal SimWorld World => Game.World;
        internal readonly SimEnemy Eye;
        internal readonly SimEnemy Blue;
        internal readonly SimEnemy Source;
        internal readonly DragonsongEyeResources Ledger;
        internal readonly Listener Events;
        internal SimCharacter Target => World.Party.Get(PartyRole.OffTank)!;

        internal Fixture(bool numbers = true)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            var scenario = new Probe();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Step(.1f);
            Eye = World.SpawnEnemy(new(BNpcBaseId.LeftEye, MaxHealth: 3979000, InitialHealth: 3979000))!;
            Blue = World.SpawnEnemy(new(BNpcBaseId.RightEye, MaxHealth: 4860608, InitialHealth: 2430304))!;
            Source = World.SpawnEnemy(new(BNpcBaseId.NidhoggDrake))!;
            Step(.1f);
            Ledger = new(World, () => Eye, () => Blue);
            Events = new(Ledger);
            World.SimEvents.Listener = Events;
            Target.AddStatus(StatusId.Clawbound);
        }

        internal void Step(float seconds)
        {
            for (var remaining = seconds; remaining > .0001f; remaining -= .01f)
                Fake.Frame(MathF.Min(remaining, .01f), Game.Tick);
        }

        internal ActionResolved Snapshot(uint id = 26817, IReadOnlyList<SimCharacter>? hits = null)
        {
            var action = new EnemyAction(id);
            var execution = Guid.NewGuid();
            Source.Casting.BeginActionExecution(execution);
            hits ??= [Target];
            return new(action, Source, default, hits, [], [], 0, execution,
                hits.Select(ActionActorSnapshot.Capture).OfType<ActionActorSnapshot>().ToArray(),
                ActionActorSnapshot.Capture(Source), Source.Casting.Revision);
        }

        internal void Release(ActionResolved snapshot, uint sequence = 1) => Ledger.Release(new(snapshot.Action,
            snapshot.Caster, snapshot.ExecutionId!.Value, sequence, World.Events.Elapsed));
        public void Dispose() => Game.Dispose();
    }

    [TestCase(26815u, 159160u)]
    [TestCase(26817u, 159160u)]
    [TestCase(26820u, 198950u)]
    public void ActualNativeReleaseUsesSnapshotColorAndFixedMechanicAmount(uint id, uint expected)
    {
        using var f = new Fixture();
        var action = new EnemyAction(id)
        {
            CaptureActorState = true,
            Cast = new() { CastSecondsOverride = 0 },
            Area = new() { CastTypeOverride = CastType.SingleTarget },
            Effects = [new Mark(target => { target.RemoveStatus(StatusId.Clawbound); target.AddStatus(StatusId.Fangbound); })],
        };
        var before = f.Eye.Health;
        f.Source.Cast(action, f.Target);
        Assert.That(f.Eye.Health, Is.EqualTo(before), "Queued event alone cannot authorize HP mutation.");
        f.Step(.4f);
        Assert.Multiple(() =>
        {
            Assert.That(before - f.Eye.Health, Is.EqualTo(expected));
            Assert.That(f.Target.Health, Is.EqualTo(f.Target.MaxHealth), "Feedback is independent of player HP loss.");
            Assert.That(f.Events.Last!.TargetSnapshots!.Single().Statuses, Does.Contain(StatusId.Clawbound));
            Assert.That(f.Target.HasStatus(StatusId.Fangbound), Is.True);
            Assert.That(f.Ledger.Receipts.Single().Applied, Is.EqualTo(expected));
            Assert.That(f.Ledger.Receipts.Single().NativeValidated, Is.False);
            Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == id), Is.EqualTo(1));
        });
        f.Ledger.Resolve(f.Events.Last!); f.Release(f.Events.Last!);
        Assert.That(before - f.Eye.Health, Is.EqualTo(expected));
    }

    [Test]
    public void TwoCompletedInstantExecutionsInOneFrameEachCountExactlyOnce()
    {
        using var f = new Fixture();
        var action = new EnemyAction(26817) { CaptureActorState = true, Area = new() { CastTypeOverride = CastType.SingleTarget }, Effects = [new Mark()] };
        f.Source.Cast(action, f.Target); f.Source.Cast(action, f.Target);
        f.Step(.1f);
        Assert.That(f.Eye.MaxHealth - f.Eye.Health, Is.EqualTo(2 * 159160));
        Assert.That(f.Ledger.Receipts.Select(r => r.ExecutionId).Distinct().Count(), Is.EqualTo(2));
    }

    [Test]
    public void ZeroActualNativeReceiptDoesNotMutateEyeHealth()
    {
        using var f = new Fixture();
        f.Fake.BattleCharas.ActorAt(f.Source.Proxy!.Slot)!.ActionEffectReceipt = (_, _) => 0;
        f.Source.Cast(new EnemyAction(26817) { CaptureActorState = true, Area = new() { CastTypeOverride = CastType.SingleTarget }, Effects = [new Mark()] }, f.Target);
        f.Step(.1f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 26817), Is.True);
        Assert.That(f.Eye.Health, Is.EqualTo(f.Eye.MaxHealth));
        Assert.That(f.Ledger.Receipts, Is.Empty);
    }

    [TestCase("cancel")]
    [TestCase("caster-death")]
    [TestCase("caster-revive")]
    [TestCase("target-death")]
    [TestCase("target-revive")]
    [TestCase("eye-death")]
    [TestCase("eye-revive")]
    [TestCase("eye-despawn")]
    [TestCase("context")]
    [TestCase("phase")]
    [TestCase("retire")]
    public void ReplacementLivesAndRetiredExecutionsCannotSettle(string change)
    {
        using var f = new Fixture();
        var snapshot = f.Snapshot(); f.Ledger.Resolve(snapshot);
        if (change == "cancel") f.Source.Casting.Cancel(CastCancelReason.Silent);
        else if (change.StartsWith("caster")) { f.Source.Defeat(); if (change.EndsWith("revive")) f.Source.ClearRunState(); }
        else if (change.StartsWith("target")) { f.Game.GodMode = false; f.Target.Die(7, "retirement"); if (change.EndsWith("revive")) f.Target.ClearRunState(); }
        else if (change == "eye-despawn") f.Eye.Despawn();
        else if (change.StartsWith("eye")) { f.Eye.Defeat(); if (change.EndsWith("revive")) f.Eye.ClearRunState(); }
        else if (change == "context") f.World.SetDamageContext("replacement");
        else if (change == "phase") DragonsongNumbers.For("P5", DragonsongFight.Of(f.World));
        else f.Ledger.Retire();
        var before = f.Eye.Health; f.Release(snapshot);
        Assert.That(f.Eye.Health, Is.EqualTo(before));
        Assert.That(f.Ledger.Receipts, Is.Empty);
    }

    [Test]
    public void DuplicateTargetsAndReplayedExecutionCannotMultiplyFeedback()
    {
        using var f = new Fixture();
        var snapshot = f.Snapshot(hits: [f.Target, f.Target]);
        f.Ledger.Resolve(snapshot); f.Ledger.Resolve(snapshot); f.Release(snapshot);
        f.Ledger.Resolve(snapshot); f.Release(snapshot);
        Assert.That(f.Eye.MaxHealth - f.Eye.Health, Is.EqualTo(159160));
        Assert.That(f.Ledger.Receipts, Has.Count.EqualTo(1));
    }

    [TestCase("zero")]
    [TestCase("execution")]
    [TestCase("action")]
    [TestCase("caster")]
    [TestCase("missing-snapshot")]
    [TestCase("unlisted-target")]
    public void UnmatchedOrIncompleteReleaseCannotAuthorizeResourceChanges(string mismatch)
    {
        using var f = new Fixture(); var snapshot = f.Snapshot();
        if (mismatch == "missing-snapshot") snapshot = snapshot with { TargetSnapshots = null };
        if (mismatch == "unlisted-target") snapshot = snapshot with { Hits = [] };
        f.Ledger.Resolve(snapshot);
        var release = new ActionReleased(snapshot.Action, snapshot.Caster, snapshot.ExecutionId!.Value, 1, f.World.Events.Elapsed);
        release = mismatch switch
        {
            "zero" => release with { Sequence = 0 },
            "execution" => release with { ExecutionId = Guid.NewGuid() },
            "action" => release with { Action = new EnemyAction(26820) },
            "caster" => release with { Caster = f.Eye },
            _ => release,
        };
        f.Ledger.Release(release);
        Assert.That(f.Eye.Health, Is.EqualTo(f.Eye.MaxHealth));
        Assert.That(f.Ledger.Receipts, Is.Empty);
    }

    [Test]
    public void ActualReadbackRetainsHealthFloorClampingWithoutRetry()
    {
        using var f = new Fixture();
        f.Eye.ApplyDamage(f.Eye.Health - 500, 7);
        var snapshot = f.Snapshot(); f.Ledger.Resolve(snapshot); f.Release(snapshot); f.Release(snapshot);
        Assert.That(f.Eye.Health, Is.EqualTo(1));
        var receipt = f.Ledger.Receipts.Single();
        Assert.That((receipt.Requested, receipt.Applied, receipt.State), Is.EqualTo((159160u, 499u, "clamped")));
    }

    [TestCase("blue")]
    [TestCase("ambiguous")]
    [TestCase("no-color")]
    [TestCase("steep")]
    [TestCase("auto")]
    public void UnsupportedOrAmbiguousFeedbackIsNeverInvented(string color)
    {
        using var f = new Fixture();
        if (color is "blue" or "no-color") f.Target.RemoveStatus(StatusId.Clawbound);
        if (color is "blue" or "ambiguous") f.Target.AddStatus(StatusId.Fangbound);
        var snapshot = f.Snapshot(color == "steep" ? 26813u : color == "auto" ? 7u : 26817u);
        f.Ledger.Resolve(snapshot); f.Release(snapshot);
        Assert.That(f.Eye.Health, Is.EqualTo(f.Eye.MaxHealth));
        Assert.That(f.Blue.Health, Is.EqualTo(2430304));
        if (color is "blue" or "steep") Assert.That(f.Ledger.Receipts.Single().State, Does.StartWith("unresolved-"));
        else Assert.That(f.Ledger.Receipts, Is.Empty);
    }

    [Test]
    public void UnselectedPracticeDoesNotEnableNumericFeedback()
    {
        using var f = new Fixture(numbers: false);
        var snapshot = f.Snapshot(); f.Ledger.Resolve(snapshot); f.Release(snapshot);
        Assert.That(f.Eye.Health, Is.EqualTo(f.Eye.MaxHealth));
    }

    [Test]
    public void EntireEyesScenarioTransfersAllSixteenMechanicHitsAndKeepsColorsThroughSteep()
    {
        DebugBotControl.Enabled = true;
        PerRole.ForceSeats = true;
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP4EyesScenario(); var run = new DragonsongRun([scenario]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        while (game.Events.Elapsed < 69) fake.Frame(.05f, game.Tick);
        var left = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.LeftEye);
        Assert.That(left.Health, Is.EqualTo(1114120));
        Assert.That(scenario.Resources!.Receipts.Count(r => r.State == "applied"), Is.EqualTo(16));
        Assert.That(game.World.Party.ActiveMembers().Count(m => m.HasStatus(StatusId.Clawbound) || m.HasStatus(StatusId.Fangbound)), Is.EqualTo(8));
        while (game.Events.Elapsed < 71.2f) fake.Frame(.05f, game.Tick);
        Assert.That(scenario.Resources.Receipts.Count(r => r.State == "unresolved-red-quantum"), Is.EqualTo(4));
        Assert.That(scenario.Resources.Receipts.Count(r => r.State == "unresolved-blue-quantum"), Is.EqualTo(4));
        game.Reset(); fake.Frame(.05f, game.Tick);
        Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(StatusId.Clawbound) || m.HasStatus(StatusId.Fangbound)), Is.False);
    }

    [TestCase(false, 0)]
    [TestCase(true, 0)]
    [TestCase(true, 12)]
    public void ActualEyesSpawnWithCorrectHealthAndPhaseOwnership(bool numeric, int delay)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.BattleCharas.PacketSpawnFrames = (delay, delay);
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numeric });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP4EyesScenario(); var run = new DragonsongRun([scenario]);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
        for (var i = 0; i < 40; i++) fake.Frame(.05f, game.Tick);
        var eyes = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId is BNpcBaseId.LeftEye or BNpcBaseId.RightEye).ToArray();
        Assert.That(eyes, Has.Length.EqualTo(2));
        var left = eyes.Single(e => e.BNpcBaseId == BNpcBaseId.LeftEye);
        var right = eyes.Single(e => e.BNpcBaseId == BNpcBaseId.RightEye);
        Assert.That(left.Health, Is.EqualTo(left.MaxHealth));
        Assert.That(right.Health, Is.EqualTo(numeric ? 2430304 : right.MaxHealth));
        Assert.That(DragonsongPhaseActors.Owns(game.World, left), Is.EqualTo(numeric));
        Assert.That(DragonsongPhaseActors.Owns(game.World, right), Is.EqualTo(numeric));
        if (numeric)
        {
            right.ApplyDamage(12345, 7);
            var health = right.Health;
            Assert.That(DragonsongPhaseActors.Spawn(game.World, right.SpawnConfig), Is.SameAs(right));
            Assert.That(right.Health, Is.EqualTo(health));
        }
    }
}
