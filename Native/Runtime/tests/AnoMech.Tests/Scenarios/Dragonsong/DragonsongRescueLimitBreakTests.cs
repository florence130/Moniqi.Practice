using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongRescueLimitBreakTests
{
    private sealed record TankParty(byte Job) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var roster = new LocalPartyProvider().Roster(playerJob).ToArray();
            roster[0] = new BotSlot(PartyPresets.Standard[0] with { ClassJob = Job });
            roster[1] = new BotSlot(PartyPresets.Standard[1] with { ClassJob = Job == 19 ? (byte)21 : (byte)19 });
            return roster;
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run;
        internal Fixture(byte job = 21, int? ai = 0, IScenario[]? blocks = null, bool numerical = true, bool standalone = false, int spawnFrames = 0)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numerical });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Run = new DragonsongRun(blocks ?? [new DragonsongP45RescueScenario()]);
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
            IScenario scenario = standalone ? new DragonsongP45RescueScenario() : Run;
            Game.StartScenario(new(scenario, new TankParty(job), ai, 0, 2026));
            Step(.05f);
        }
        internal void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= .01f) Fake.Frame(MathF.Min(.01f, left), Game.Tick);
        }
        internal SimEnemy Ally => (SimEnemy)DragonsongFight.Of(Game.World)!.RescueRecipient!.Actor;
        public void Dispose() => Game.Dispose();
    }

    [TestCase(2, false)] [TestCase(12, false)] [TestCase(2, true)] [TestCase(12, true)]
    public void DelayedNativeSpawnStillBindsTheOriginalAllyBeforeLimitBreak(int frames, bool standalone)
    {
        using var f = new Fixture(standalone: standalone, spawnFrames: frames);
        var original = f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Haurchefant);
        f.Step(14.6f);
        Assert.That(f.Ally, Is.SameAs(original));
        Assert.That(f.Game.World.Numbers!.LimitBreakAlly, Is.SameAs(original));
        Assert.That(f.Ally.ActiveStatuses.Any(s => s.StatusId == 863), Is.True);
        Assert.That(f.Ally.ActiveStatuses.Any(s => s.StatusId == 2977), Is.True);
        Assert.That(f.Game.World.Party.LimitBreak.FilledBars, Is.Zero);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == 4240), Is.EqualTo(1));
        f.Game.GodMode = false;
        f.Step(1.4f);
        Assert.That(f.Ally.Health, Is.InRange(102435u, 102565u));
    }

    [TestCase("retired")] [TestCase("new-life")] [TestCase("timeout")]
    public void ADelayedReplacementOrFailedSpawnCannotBecomeTheRescueAlly(string operation)
    {
        using var f = new Fixture(spawnFrames: operation == "timeout" ? 100 : 12);
        var original = f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Haurchefant);
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        if (operation == "retired")
        {
            original.Despawn();
            f.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Haurchefant, IsHostile: false));
        }
        else if (operation == "new-life") { original.Defeat(); original.ClearRunState(); }
        f.Step(14f);
        Assert.That(DragonsongFight.Of(f.Game.World)!.RescueRecipient, Is.Null);
        Assert.That(f.Game.World.Numbers!.LimitBreakAlly, Is.Null);
        Assert.That(failures, Has.Some.StartsWith("Haurchefant's original spawn"));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId is 199 or 4240), Is.False);
    }

    [TestCase(19, 199, 196)] [TestCase(21, 4240, 863)]
    [TestCase(32, 4241, 864)] [TestCase(37, 17105, 1931)]
    public void PracticeRescueUsesItsOriginalAllyAndSpendsOnlyOnce(int job, int action, int status)
    {
        using var f = new Fixture((byte)job);
        var ally = f.Ally;
        Assert.That(ally.MaxHealth, Is.EqualTo(103800));
        Assert.That(ally.Targetable, Is.False);
        Assert.That(f.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        f.Step(12.55f);
        Assert.That(ally.Targetable, Is.False);
        Assert.That(ally.ActiveStatuses.Any(s => s.StatusId == status), Is.True);
        var packets = f.Fake.BattleCharas.ActionEffects.Where(p => p.Effect.ActionId == action).ToArray();
        Assert.That(packets, Has.Length.EqualTo(1));
        Assert.That(packets[0].Effect.Targets!.Any(t => t.Id == ally.GameObjectId), Is.True);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
        f.Step(2f);
        Assert.That(ally.Targetable, Is.True);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(110));
        f.Step(8f);
        Assert.That(ally.ActiveStatuses.Any(s => s.StatusId == status), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == action), Is.EqualTo(1));
    }

    [TestCase(19, 199, 196)] [TestCase(21, 4240, 863)]
    [TestCase(32, 4241, 864)] [TestCase(37, 17105, 1931)]
    public void StandaloneConsoleRescueUsesTheSameGaugeProtectionAndRecoveryContract(int job, int action, int status)
    {
        using var f = new Fixture((byte)job, standalone: true);
        Assert.That(f.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        f.Step(14.6f);
        Assert.That(f.Ally.ActiveStatuses.Any(s => s.StatusId == status), Is.True);
        Assert.That(f.Ally.ActiveStatuses.Any(s => s.StatusId == 2977), Is.True);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(110));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == action), Is.EqualTo(1));
        f.Step(3f);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(220));
    }

    [TestCase("no-ai")] [TestCase("disabled")] [TestCase("zero-receipt")]
    [TestCase("retired")] [TestCase("new-life")]
    public void RescueDoesNotFabricateProtectionWhenAdmissionOrNativeReleaseFails(string operation)
    {
        using var f = new Fixture(ai: operation == "no-ai" ? null : 0);
        var ally = f.Ally;
        foreach (var tank in new[] { PartyRole.MainTank, PartyRole.OffTank }.Select(r => (SimPartyNpc)f.Game.World.Party.Get(r)!))
        {
            if (operation == "disabled") tank.AiEnabled = false;
            if (operation == "zero-receipt") ((FakeBattleChara)tank.Proxy!).ActionEffectReceiptOverride =
                effect => effect.ActionId is 199 or 4240 ? 0u : null;
        }
        if (operation == "retired")
        {
            ally.Despawn();
            f.Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Haurchefant, IsHostile: false));
        }
        if (operation == "new-life") { ally.Defeat(); ally.ClearRunState(); }
        f.Step(14f);
        Assert.That(f.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        Assert.That(ally.ActiveStatuses.Any(s => s.StatusId is 196 or 863), Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId is 199 or 4240), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RescueUsesAnOffTankThatCanCoverTheAlly(bool mainTankBusy)
    {
        using var f = new Fixture();
        f.Step(10.5f);
        var tank = (SimPartyNpc)f.Game.World.Party.Get(PartyRole.MainTank)!;
        if (mainTankBusy) f.Game.World.Party.Act(tank, new EnemyAction(7) { Cast = new() { CastSecondsOverride = 5f } }, tank);
        else { tank.StopMoving(); tank.SetPosition(f.Ally.Position + new System.Numerics.Vector3(60, 0, 0)); }
        f.Step(3f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == 199), Is.EqualTo(1));
        Assert.That(f.Ally.ActiveStatuses.Any(s => s.StatusId == 196), Is.True);
    }

    [TestCase("dead")] [TestCase("retired")] [TestCase("new-life")]
    public void KillingTheSpearCannotRescueAnAbsentOrReplacementAlly(string operation)
    {
        using var f = new Fixture();
        f.Step(42f);
        var ally = f.Ally;
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        if (operation == "retired") ally.Despawn();
        else if (operation == "new-life") { ally.Defeat(); ally.ClearRunState(); }
        else
        {
            f.Game.GodMode = false;
            Assert.That(ally.ApplyDamage(ally.Health, 7, source: f.Game.Player), Is.EqualTo(103800));
            f.Game.GodMode = true;
        }
        f.Step(.1f);
        var spear = f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpearOfTheFury);
        spear.ApplyDamage(spear.Health, 7, source: f.Game.Player);
        f.Step(14f);
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId == ActionId.HaurchefantRelief), Is.False);
        if (operation == "dead") Assert.That(failures, Has.Some.StartsWith("Haurchefant was defeated"));
    }

    private sealed class Boundary(IPhase phase, float duration = 1f, Action<SimWorld>? start = null) : IScenario
    {
        public string Name => "LB boundary";
        public IPhase Phase => phase;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) { start?.Invoke(world); world.Events.Add(duration, () => { }); }
    }

    [TestCase(true, 14960)]
    [TestCase(false, 24200)]
    public void PracticeEntryAccumulatesEnoughGaugeForTheOriginalRescueImpact(bool fromNidhogg, int startingUnits)
    {
        var eyes = new Boundary(DragonsongZone.Eyes, 87f);
        var rescue = new DragonsongP45RescueScenario();
        IScenario[] blocks = fromNidhogg ? [new Boundary(DragonsongZone.Nidhogg, 129f), eyes, rescue] : [eyes, rescue];
        using var f = new Fixture(blocks: blocks);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(startingUnits));
        if (fromNidhogg)
        {
            f.Step(130f);
            Assert.That(f.Run.Current, Is.SameAs(eyes));
            Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.GreaterThan(24200));
        }
        f.Step(fromNidhogg ? 86.5f : 87.5f);
        Assert.That(f.Run.Current, Is.SameAs(rescue));
        Assert.That(f.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
        f.Step(15f);
        Assert.That(f.Ally.ActiveStatuses.Any(status => status.StatusId == 2977), Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == 4240), Is.EqualTo(1));
    }

    [Test]
    public void ContinuousEntryPreservesAnInsufficientGaugeInsteadOfApplyingThePracticeBaseline()
    {
        using var f = new Fixture(blocks: [new Boundary(DragonsongZone.Eyes, start: w => w.Party.LimitBreak.Set(.3f)), new DragonsongP45RescueScenario()]);
        f.Step(16f);
        Assert.That(f.Run.Current, Is.TypeOf<DragonsongP45RescueScenario>());
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.InRange(3000, 4000));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId is 199 or 4240), Is.False);
    }

    [TestCase(1f, false)] [TestCase(4f, false)] [TestCase(1f, true)]
    public void OpeningCheckpointResetsAfterTheActualPureOfHeartRelease(float castAt, bool nativeFailure)
    {
        using var f = new Fixture(blocks: [new Boundary(DragonsongZone.PureOfHeart, 12f, w =>
        {
            w.Party.LimitBreak.Set(1.5f);
            var caster = w.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerCharibert))!;
            ((FakeBattleChara)caster.Proxy!).ActionEffectReceiptOverride = e =>
                e.ActionId == ActionId.PureOfHeart && nativeFailure ? 0u : null;
            w.Events.Add(castAt, () => caster.Cast(new EnemyAction(ActionId.PureOfHeart)
                { Cast = new() { CastSecondsOverride = .5f } }));
        }), new Boundary(DragonsongZone.Thordan, 12f)]);
        Assert.That(f.Game.World.Party.LimitBreak.AvailableBars, Is.EqualTo(2));
        f.Step(castAt + 3.65f);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.GreaterThanOrEqualTo(15000));
        Assert.That(f.Game.World.Party.LimitBreak.AvailableBars, Is.EqualTo(2));
        f.Step(.4f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.PureOfHeart), "The reset precedes P2 entry.");
        Assert.That(f.Game.World.Party.LimitBreak.AvailableBars, Is.EqualTo(nativeFailure ? 2 : 3));
        if (nativeFailure) Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.GreaterThanOrEqualTo(15000));
        else Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.InRange(0, 220));
    }

    [Test]
    public void NonNumericalRunRetainsItsLegacyGaugeBehavior()
    {
        using var f = new Fixture(numerical: false);
        f.Step(15f);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.Zero);
        Assert.That(f.Game.World.Party.LimitBreak.PassiveGenerationEnabled, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId is 199 or 4240), Is.False);
    }

    [Test]
    public void OriginalOpeningResetsBeforeLeavingItsIntermission()
    {
        using var f = new Fixture(blocks: [new AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartScenario(),
            new Boundary(DragonsongZone.Thordan, 12f)]);
        f.Game.World.Party.LimitBreak.Set(1.5f);
        f.Step(41f);
        Assert.That(f.Game.World.Party.LimitBreak.AvailableBars, Is.EqualTo(2));
        f.Step(2.2f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.PureOfHeart));
        Assert.That(f.Game.World.Party.LimitBreak.AvailableBars, Is.EqualTo(3));
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.InRange(0, 220));
    }
}
