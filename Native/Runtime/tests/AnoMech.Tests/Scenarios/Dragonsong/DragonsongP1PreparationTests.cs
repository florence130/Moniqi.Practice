using AnoMech.Core.Game;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed class DragonsongP1PreparationTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly IScenario Scenario;
        internal readonly DragonsongP1KnightsScenario Opening;
        internal bool Ready;
        internal int Checks;
        private readonly uint playerJob;
        private readonly bool previousBotControl = DebugBotControl.Enabled;
        internal Fixture(bool continuous, bool configured = true, bool formation = false, uint playerJob = 22)
        {
            this.playerJob = playerJob;
            Fake.BattleCharas.Player.ClassJob = (byte)playerJob;
            if (formation) DebugBotControl.Enabled = true;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Scenario = continuous ? new DragonsongRun() : new DragonsongP1KnightsScenario();
            Opening = (DragonsongP1KnightsScenario)(Scenario is DragonsongRun run ? run.Opening : Scenario);
            if (configured) Game.RunStarting += (_, local) =>
            {
                Assert.That(local, Is.True);
                Assert.That(Game.LastRun, Is.Not.Null);
                Opening.ConfigurePreparation(_ => { Checks++; return Ready; }, formation);
            };
            Game.ZoneIn(Scenario.Phase.Zone, SessionMode.Local);
            Start();
        }
        internal void Start() => Game.StartScenario(new(Scenario,
            new LocalPartyProvider { RoleOverride = playerJob == 28 ? PartyRole.ShieldHealer : PartyRole.MeleeDpsB }, 0, 0, 2026));
        internal void For(float seconds)
        {
            var until = Game.Events.Elapsed + seconds;
            while (Game.Events.Elapsed < until) Fake.Frame(.05f, Game.Tick);
        }
        internal DragonsongFight Fight => DragonsongFight.Of(Game.World)!;
        public void Dispose() { Game.Dispose(); DebugBotControl.Enabled = previousBotControl; }
    }

    [TestCase(false)] [TestCase(true)]
    public void PreparationTicksPartyWithoutStartingAnyBossOrMechanicClock(bool continuous)
    {
        using var f = new Fixture(continuous);
        f.For(6);
        Assert.That(f.Checks, Is.GreaterThan(20));
        Assert.That(f.Game.World.Party.AllMembers().Count(), Is.EqualTo(8));
        Assert.That(f.Game.World.Party.AllMembers().All(m => m.Proxy is { Exists: true }), Is.True);
        Assert.That(f.Fight.P1Preparing, Is.True);
        Assert.That(f.Fight.LogTime(f.Game.World), Is.Null);
        Assert.That(f.Opening.StartedAt, Is.Null);
        var knights = f.Game.World.Children.OfType<SimEnemy>().Where(e => e.SpawnConfig.IsHostile).ToArray();
        Assert.That(knights, Has.Length.EqualTo(2));
        Assert.That(knights.All(e => e.SpawnConfig.Visibility == SpawnVisibility.Visible && e.Proxy is { Exists: true }
            && !e.SpawnConfig.Engaged && !e.Targetable), Is.True);
        Assert.That(f.Scenario.CanComplete, Is.False);
        Assert.That(f.Game.Paused, Is.False);
        f.Ready = true;
        f.For(.1f);
        Assert.That(f.Opening.StartedAt, Is.GreaterThanOrEqualTo(6));
        Assert.That(f.Fight.P1Preparing, Is.False);
        f.Fight.SourceOwnsActions = f.Fight.SourceOwnsP1Support = true;
        Assert.That(f.Fight.LogTime(f.Game.World), Is.EqualTo(f.Game.Events.Elapsed - f.Opening.StartedAt!.Value).Within(.001));
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Where(e => e.Targetable), Is.EquivalentTo(knights));
        foreach (var knight in knights)
            Assert.That(f.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == knight.BNpcBaseId), Is.SameAs(knight));
        f.For(9.4f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 25300), Is.Zero);
        f.For(2);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 25300), Is.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void UnconfiguredEntryPreservesImmediateSchedule(bool continuous)
    {
        using var f = new Fixture(continuous, configured: false);
        f.For(.1f);
        Assert.That(f.Checks, Is.Zero);
        Assert.That(f.Opening.StartedAt, Is.Zero);
        Assert.That(f.Fight.P1Preparing, Is.False);
        Assert.That(f.Fight.LogTime(f.Game.World), Is.Not.Null);
    }

    [TestCase(false, 22u)] [TestCase(true, 22u)]
    [TestCase(false, 28u)] [TestCase(true, 28u)]
    public void PreparationWalksTheActualPlayerIntoTheOpeningFormationBeforePull(bool continuous, uint job)
    {
        using var f = new Fixture(continuous, formation: true, playerJob: job);
        f.For(.1f);
        var player = f.Game.World.Party.Player!;
        Assert.That(f.Fight.WaitingForOpeningFormation, Is.True);
        var before = player.Position;
        f.For(.2f);
        var distance = Vector3.Distance(before, player.Position);
        Assert.That(distance, Is.GreaterThan(0));
        Assert.That(distance, Is.LessThanOrEqualTo(6.5f * .26f), "Preparation uses real walking, not position assignment");
        Assert.That(f.Opening.StartedAt, Is.Null);
        f.Ready = true;
        f.For(4);
        Assert.That(f.Opening.StartedAt, Is.GreaterThan(.3f));
        var scholar = f.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        Assert.That(f.Game.World.Party.AllMembers().All(member =>
            Vector3.Distance(scholar.Position, member.Position) < 20), Is.True,
            "The original Succor radius must cover the actual formation for either SCH owner");
        Assert.That(f.Fight.P1Preparing, Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void APreparationTimeoutCannotStartTheFightOrCompleteThePhase(bool continuous)
    {
        using var f = new Fixture(continuous);
        f.For(DragonsongP1KnightsScenario.PreparationTimeout + .2f);
        Assert.That(f.Opening.PreparationFailed, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(e => e.SpawnConfig.IsHostile && e.IsActive), Is.False);
        Assert.That(f.Opening.PreparationPending, Is.False);
        Assert.That(f.Opening.StartedAt, Is.Null);
        Assert.That(f.Fight.LogTime(f.Game.World), Is.Null);
        Assert.That(f.Scenario.CanComplete, Is.False);
        f.Ready = true;
        f.For(.2f);
        Assert.That(f.Opening.StartedAt, Is.Null, "A timed-out preparation is never replayed");
        Assert.That(f.Game.LastRun!.Issues.Any(issue => issue.ToString()!.Contains("preparation")), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void ResetRetiresTheOldPreparationAndRestartUsesTheNewRun(bool continuous)
    {
        using var f = new Fixture(continuous);
        f.For(1);
        var checks = f.Checks;
        f.Game.Reset();
        f.Ready = true;
        f.For(.3f);
        Assert.That(f.Checks, Is.EqualTo(checks));
        Assert.That(f.Opening.StartedAt, Is.Null);
        f.Ready = false;
        f.Start();
        f.For(1);
        Assert.That(f.Checks, Is.GreaterThan(checks));
        Assert.That(f.Opening.StartedAt, Is.Null);
        var releasedAt = f.Game.Events.Elapsed;
        f.Ready = true;
        f.For(.1f);
        Assert.That(f.Opening.StartedAt, Is.InRange(releasedAt, releasedAt + .1f));
    }
}
