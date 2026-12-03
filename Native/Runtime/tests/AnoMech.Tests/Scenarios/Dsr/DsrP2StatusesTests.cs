using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP2StatusesTests
{
    [Test]
    public void SourceHeavenlyHeelGivesOriginalHitTankOneFifteenSecondNativeStatusAtRelease()
    {
        using var f = new Fixture();
        f.Advance(75.9f);
        var original = f.Target;
        var other = f.Game.World.Party.Get(1)!;
        f.Scenario.ObserveSuccessfulAction(other, f.Boss, 7533);
        Assert.That(original.FindStatus(3130), Is.Null);
        f.Advance(79.7f);
        var status = original.FindStatus(3130);
        Assert.That(status, Is.Not.Null);
        Assert.That(status!.Hidden, Is.True);
        Assert.That(other.FindStatus(3130), Is.Null);
        f.Advance(80);
        Assert.That(status.Hidden, Is.False);
        Assert.That(status.ShownSource, Is.EqualTo(f.Boss.GameObjectId));
        Assert.That(status.RemainingTime, Is.InRange(14.7f, 15.1f));
        Assert.That(f.Fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "25543"), Is.EqualTo(1));
        f.Advance(95.1f);
        Assert.That(original.FindStatus(3130), Is.Null);
    }

    [Test]
    public void IndependentProfileKeepsItsExistingHeavenlyHeelBehavior()
    {
        using var f = new Fixture(DsrProfileSet.Independent);
        f.Advance(80);
        Assert.That(f.Target.FindStatus(3130), Is.Null);
    }

    [TestCase(EnemyActionResponseDisposition.Fallback)]
    [TestCase(EnemyActionResponseDisposition.Owned)]
    [TestCase(EnemyActionResponseDisposition.Uncertain)]
    public void ExternalIncomingOwnerNeverCombinesWithDefaultStatusDelivery(EnemyActionResponseDisposition response)
    {
        var resolver = new Resolver(response);
        using var f = new Fixture(resolver: resolver);
        f.Advance(80);
        Assert.That(resolver.Preparations, Is.EqualTo(1));
        Assert.That(resolver.Releases, Is.EqualTo(1));
        Assert.That(f.Target.FindStatus(3130), Is.Null);
        Assert.That(f.Scenario.Encounter.CoverageGaps, Contains.Item(DsrP2Statuses.ExternalOwnerCoverageGap));
    }

    [Test]
    public void HiddenGrantIsRetiredOnRunEndBeforeItsPendingReveal()
    {
        using var f = new Fixture();
        f.Advance(79.7f);
        var status = f.Target.FindStatus(3130)!;
        Assert.That(status.Hidden, Is.True);
        f.Game.Leave();
        f.Frame();
        Assert.That(status.IsActive, Is.False);
        status.Reveal();
        Assert.That(status.IsActive, Is.False);
    }

    [Test]
    public void OnlyTheSurvivingOriginalTargetActuallyCaughtByTheActionCanGainTheStatus()
    {
        using var f = new Fixture();
        var statuses = new DsrP2Statuses();
        var cue = new Cue { Kind = "CastStart", ActionId = 25543 };
        var missed = f.Context([f.Game.World.Party.Get(1)!]);
        statuses.Prepare(DsrProfileSet.PinnedDevelopment, f.Scenario.Encounter, cue, missed);
        Assert.That(f.Target.FindStatus(3130), Is.Null);
        var killed = f.Context([f.Target]);
        killed.Kill(f.Target);
        statuses.Prepare(DsrProfileSet.PinnedDevelopment, f.Scenario.Encounter, cue, killed);
        Assert.That(f.Target.FindStatus(3130), Is.Null);
        var duplicate = f.Context([f.Target]);
        statuses.Prepare(DsrProfileSet.PinnedDevelopment, f.Scenario.Encounter, new Cue { Kind = "Resolve", ActionId = 25543 }, duplicate);
        Assert.That(f.Target.FindStatus(3130), Is.Null);
    }

    [Test]
    public void ClearDoesNotRemoveAStatusRevisedByAnotherOwner()
    {
        using var f = new Fixture();
        var statuses = new DsrP2Statuses();
        statuses.Prepare(DsrProfileSet.PinnedDevelopment, f.Scenario.Encounter,
            new Cue { Kind = "CastStart", ActionId = 25543 }, f.Context([f.Target]));
        var status = f.Target.FindStatus(3130)!;
        status.Reapply(20, 0);
        statuses.Clear();
        Assert.That(status.IsActive, Is.True);
        Assert.That(status.RemainingTime, Is.EqualTo(20));
    }

    [Test]
    public void PresentationDoesNotRegrantTheSourceOwnedStatusFromItsRuleMirror()
    {
        var encounter = new DsrEncounter(sourcePureHeart: true);
        encounter.SelectPhase(Phase.P2Thordan);
        encounter.ObserveStatus(0, 3130, 1, 15);
        Assert.That(DsrPresentation.Plan(encounter, 0).Statuses, Does.Not.Contain((ushort)3130));
        encounter = new DsrEncounter();
        encounter.SelectPhase(Phase.P2Thordan);
        encounter.ObserveStatus(0, 3130, 1, 15);
        Assert.That(DsrPresentation.Plan(encounter, 0).Statuses, Contains.Item((ushort)3130));
    }

    private sealed class Resolver(EnemyActionResponseDisposition response) : IDsrNpcCombatResolver, IDsrEncounterIncomingResolver
    {
        internal int Preparations, Releases;
        public void ConfigurePartyAtStart(SimWorld world)
        {
            foreach (var npc in world.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid execution) => false;
        public void PrepareEncounterIncoming(DsrScenario scenario, Cue cue, EnemyActionContext context)
        {
            if (cue.ActionId != 25543 || cue.Kind != "CastStart") return;
            Preparations++;
            Assert.That(context.Outcomes.All(outcome => outcome.StatusGains.Count == 0), Is.True);
            context.RegisterExternalResponse(() => { Releases++; return response; });
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal SimCharacter Target => Game.World.Party.Get(0)!;
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313C);
        internal Fixture(DsrProfileSet profile = DsrProfileSet.PinnedDevelopment, Resolver? resolver = null)
        {
            Fake.BattleCharas.Player.ClassJob = 21;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(DsrStart.P2Thordan, () => true, resolver, profileSet: profile);
            Fake.Timeline.Clock = () => Scenario.Encounter?.Time ?? 0;
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        }
        internal EnemyActionContext Context(IReadOnlyList<SimCharacter> hits)
            => new(new EnemyAction(25543), Boss, Target, default, Game.World.Party, .3f) { Hits = hits };
        internal void Advance(float at)
        {
            var budget = 5000;
            while (Scenario.Encounter.Time < at) { Assert.That(budget--, Is.Positive); Frame(); }
        }
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
