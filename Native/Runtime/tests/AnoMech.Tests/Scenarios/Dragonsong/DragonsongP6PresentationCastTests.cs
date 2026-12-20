using System.Globalization;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP6PresentationCastTests
{
    private sealed class EmptyScenario : IScenario
    {
        public string Name => "P6 presentation lifecycle fixture";
        public IPhase Phase => DragonsongZone.Dragons;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) => world.Events.Add(100, () => { });
    }

    private sealed class Presentation : DragonsongP6ScenarioBase
    {
        public override string Name => "P6 presentation helper fixture";
        public override float Offset => 62;
        protected override void Stage() { }
        internal void Show(SimWorld owner, SimEnemy actor, uint actionId, float wait)
        {
            world = owner;
            CastOnceDrawn(actor, actionId, owner.Events.Elapsed + wait);
        }
    }

    // Keep the production Akh Morn action, geometry, sheet times and delayed HP application,
    // while isolating this lifecycle test from the party's separate mitigation/healing policy.
    private sealed class Numbers : IDutyNumbers
    {
        public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
            => action.ActionId == ActionId.AkhMornFirst ? new IncomingHit(1000, 1000, 1000, 1000) : null;
    }

    private sealed class Listener(Func<float> clock) : IWorldEventListener
    {
        internal readonly List<(float At, ActionResolved Event)> Resolved = [];
        internal readonly List<ActionReleased> Released = [];
        internal readonly List<(float At, DamageApplied Event)> Damage = [];
        public void OnActionResolved(ActionResolved action) => Resolved.Add((clock(), action));
        public void OnActionReleased(ActionReleased action) => Released.Add(action);
        public void OnDamageApplied(DamageApplied damage) => Damage.Add((clock(), damage));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly Presentation Presenter = new();
        internal readonly Listener Events;
        internal readonly SimEnemy Actor;
        internal readonly FakeCharacter Native;
        internal readonly uint ActorId;
        internal SimCharacter Target => Game.World.Party.Get(PartyRole.OffTank)!;
        internal float Now => Game.Events.Elapsed;

        internal Fixture(bool production = false)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Now));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Now;
            IScenario scenario = production ? new DragonsongP6WrothFlamesScenario() : new EmptyScenario();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Step(.01f);
            Game.World.Numbers = new Numbers();
            Actor = production
                ? Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.NidhoggP6)
                : Game.World.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggP6, Level: 90,
                    Placement: new Placement(new Vector3(18, 0, 0), 0f)))!;
            Step(.01f);
            ActorId = Actor.EntityId;
            Native = Fake.BattleCharas.Find(ActorId)!;
            Native.HoldCastUntilResponse = true;
            // Model the reported client hazard: any old response can close a newer native bar.
            // Packet recording still runs, so suppression is checked independently of this model.
            Native.ActionEffectReceipt = (_, sequence) => { Native.IsCasting = false; return sequence; };
            // Cauterize reaches the middle between the stack snapshot and its
            // HP impact. Stand on the same safe first stack as the production AI.
            var stack = scenario is DragonsongP6WrothFlamesScenario wroth
                ? DragonsongP6MoguAi.PlanAkhMorn(wroth.CurrentState, null, false).Path[0] : Vector3.Zero;
            foreach (var member in Game.World.Party.ActiveMembers()) member.SetPosition(stack);
            Step(.01f);
            Events = new(() => Now);
            Game.World.SimEvents.Listener = Events;
            Assert.That(Game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }

        internal void Frame(float seconds) => Fake.Frame(seconds, Game.Tick);
        internal void Step(float seconds) => Until(Now + seconds);
        internal void Until(float until)
        {
            for (var i = 0; Now + .0001f < until && i < 10000; i++) Frame(MathF.Min(.01f, until - Now));
            Assert.That(Game.Paused, Is.False);
            Assert.That(Now, Is.EqualTo(until).Within(.001f));
        }
        internal void Show(float wait = 1) => Presenter.Show(Game.World, Actor, ActionId.WrothFlames, wait);
        internal List<Dictionary<string, string>> Casts(uint actionId) => Fake.Timeline.Rows.Where(row =>
            row["kind"] == "cast" && row["actor"] == ActorId.ToString("X8") && row["id"] == actionId.ToString()).ToList();
        internal int Releases(uint actionId) => Fake.BattleCharas.ActionEffects.Count(e => e.Source == ActorId && e.Effect.ActionId == actionId);
        internal void AssertAkhMornBar()
        {
            Assert.That(Actor.Proxy!.IsCasting, Is.True);
            Assert.That(Actor.Proxy.CastActionId, Is.EqualTo(ActionId.AkhMornFirst));
            Assert.That(Actor.Casting.ActionId, Is.EqualTo(ActionId.AkhMornFirst));
            Assert.That(Actor.Casting.Progress, Is.GreaterThan(0).And.LessThan(1));
        }
        public void Dispose() => Game.Dispose();
    }

    private static float CastSeconds(uint id) => Natives.Data.Action(id)!.CastSeconds;

    private static void AssertAkhMornCompletesOnItsOwnClock(Fixture f, float started)
    {
        var bar = CastSeconds(ActionId.AkhMornFirst) - CastSpec.ActionEffectOffset;
        var snapshotAt = started + bar + DragonsongActions.AkhMorn.Timing.ResolveSnapshotOffset;
        var releaseAt = started + CastSeconds(ActionId.AkhMornFirst);
        var damageAt = snapshotAt + DragonsongActions.AkhMorn.Timing.DamageDelay;
        var before = f.Game.World.Party.ActiveMembers().ToDictionary(a => a.EntityId, a => a.Health);
        f.Until(snapshotAt - .03f);
        f.AssertAkhMornBar();
        Assert.That(f.Events.Resolved.Where(x => x.Event.Action.ActionId == ActionId.AkhMornFirst), Is.Empty);
        Assert.That(f.Events.Damage, Is.Empty);
        f.Until(snapshotAt + .025f);
        var resolved = f.Events.Resolved.Single(x => x.Event.Action.ActionId == ActionId.AkhMornFirst);
        Assert.That(resolved.At, Is.EqualTo(snapshotAt).Within(.02f));
        Assert.That(resolved.Event.Hits, Has.Count.EqualTo(8));
        Assert.That(f.Releases(ActionId.AkhMornFirst), Is.Zero);
        f.Until(releaseAt + .025f);
        Assert.That(f.Releases(ActionId.AkhMornFirst), Is.EqualTo(1));
        var release = f.Events.Released.Single(x => x.Action.ActionId == ActionId.AkhMornFirst);
        Assert.That(release.WorldTime, Is.EqualTo(releaseAt).Within(.02f));
        Assert.That(release.ExecutionId, Is.EqualTo(resolved.Event.ExecutionId));
        Assert.That(f.Native.IsCasting, Is.False);
        f.Until(damageAt - .03f);
        Assert.That(f.Events.Damage, Is.Empty);
        foreach (var member in f.Game.World.Party.ActiveMembers()) Assert.That(member.Health, Is.EqualTo(before[member.EntityId]));
        f.Until(damageAt + .035f);
        var hits = f.Events.Damage.Where(x => x.Event.ActionId == ActionId.AkhMornFirst).ToList();
        Assert.That(hits, Has.Count.EqualTo(8));
        Assert.That(hits.Select(x => x.Event.Target.EntityId).Distinct().Count(), Is.EqualTo(8));
        foreach (var hit in hits)
        {
            Assert.That(hit.At, Is.EqualTo(damageAt).Within(.03f));
            Assert.That(hit.Event.ExecutionId, Is.EqualTo(resolved.Event.ExecutionId));
            Assert.That(hit.Event.ActualDelta, Is.GreaterThan(0));
            Assert.That(hit.Event.HealthBefore, Is.EqualTo(before[hit.Event.Target.EntityId]));
            Assert.That(hit.Event.HealthAfter, Is.LessThan(hit.Event.HealthBefore));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AWaitingPresentationCannotReplaceANewerAkhMornBar(bool modelBecomesReady)
    {
        using var f = new Fixture();
        f.Native.IsModelReady = false;
        f.Show(wait: 1);
        f.Step(.1f);
        var started = f.Now;
        f.Actor.Cast(DragonsongActions.AkhMorn, f.Target);
        f.Native.IsModelReady = modelBecomesReady;
        f.Step(1.2f);
        Assert.That(f.Casts(ActionId.WrothFlames), Is.Empty);
        Assert.That(f.Releases(ActionId.WrothFlames), Is.Zero);
        f.AssertAkhMornBar();
        AssertAkhMornCompletesOnItsOwnClock(f, started);
    }

    [Test]
    public void AStartedPresentationCannotReleaseOverANewerAkhMornBar()
    {
        using var f = new Fixture();
        f.Native.IsModelReady = true;
        f.Show();
        Assert.That(f.Casts(ActionId.WrothFlames), Has.Count.EqualTo(1));
        f.Step(2.09f);
        var started = f.Now;
        f.Actor.Cast(DragonsongActions.AkhMorn, f.Target);
        f.Step(.6f);
        Assert.That(f.Releases(ActionId.WrothFlames), Is.Zero);
        f.AssertAkhMornBar();
        AssertAkhMornCompletesOnItsOwnClock(f, started);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ANonoverlappingPresentationKeepsItsCompleteCastAndRelease(bool readyAtStart)
    {
        using var f = new Fixture();
        f.Native.IsModelReady = readyAtStart;
        f.Show();
        if (!readyAtStart)
        {
            f.Step(.2f);
            Assert.That(f.Casts(ActionId.WrothFlames), Is.Empty);
            f.Native.IsModelReady = true;
            f.Step(.06f);
        }
        var cast = f.Casts(ActionId.WrothFlames).Single();
        var started = float.Parse(cast["t"], CultureInfo.InvariantCulture);
        Assert.That(f.Actor.Proxy!.IsCasting, Is.True);
        Assert.That(f.Actor.Proxy.CastActionId, Is.EqualTo(ActionId.WrothFlames));
        var releaseAt = started + CastSeconds(ActionId.WrothFlames);
        f.Until(releaseAt - .03f);
        Assert.That(f.Releases(ActionId.WrothFlames), Is.Zero);
        f.Until(releaseAt + .03f);
        Assert.That(f.Releases(ActionId.WrothFlames), Is.EqualTo(1));
        Assert.That(f.Events.Released.Single().WorldTime, Is.EqualTo(releaseAt).Within(.02f));
        Assert.That(f.Native.IsCasting, Is.False);
        var akhStarted = f.Now;
        f.Actor.Cast(DragonsongActions.AkhMorn, f.Target);
        AssertAkhMornCompletesOnItsOwnClock(f, akhStarted);
    }

    [TestCase("end", false)] [TestCase("end", true)]
    [TestCase("restart", false)] [TestCase("restart", true)]
    [TestCase("context", false)] [TestCase("context", true)]
    [TestCase("despawn", false)] [TestCase("despawn", true)]
    [TestCase("revive", false)] [TestCase("revive", true)]
    [TestCase("cancel", true)]
    public void RetiredPresentationCannotStartOrReleaseAfterItsOwnerEnds(string reason, bool alreadyStarted)
    {
        using var f = new Fixture();
        f.Native.IsModelReady = alreadyStarted;
        f.Show();
        f.Step(.1f);
        if (reason == "end") f.Presenter.OnRunEnd(f.Game.World);
        else if (reason == "restart") f.Presenter.Run(f.Game.World, null);
        else if (reason == "context") f.Game.World.SetDamageContext("replacement phase");
        else if (reason == "despawn") f.Actor.Despawn();
        else if (reason == "revive") { f.Actor.Defeat(corpseFadeDelay: 30); f.Actor.ClearRunState(); }
        else f.Actor.CancelCast(CastCancelReason.Interrupted);
        f.Native.IsModelReady = true;
        f.Step(4);
        Assert.That(f.Casts(ActionId.WrothFlames), Has.Count.EqualTo(alreadyStarted ? 1 : 0));
        Assert.That(f.Releases(ActionId.WrothFlames), Is.Zero);
        Assert.That(f.Events.Released.Where(x => x.Caster == f.Actor && x.Action.ActionId == ActionId.WrothFlames), Is.Empty);
    }

    [Test]
    public void AnUnreplacedPresentationKeepsTheOriginalModelDeadlineFallback()
    {
        using var f = new Fixture();
        f.Native.IsModelReady = false;
        var requested = f.Now;
        f.Show(wait: 1);
        f.Until(requested + .95f);
        Assert.That(f.Casts(ActionId.WrothFlames), Is.Empty);
        f.Until(requested + 1.08f);
        var cast = f.Casts(ActionId.WrothFlames).Single();
        var started = float.Parse(cast["t"], CultureInfo.InvariantCulture);
        Assert.That(started, Is.InRange(requested + 1, requested + 1.07f));
        f.Until(started + CastSeconds(ActionId.WrothFlames) + .03f);
        Assert.That(f.Releases(ActionId.WrothFlames), Is.EqualTo(1));
    }

    [Test]
    public void InstantShownActionsStillReleaseInline()
    {
        using var f = new Fixture();
        f.Native.IsModelReady = true;
        Assert.That(CastSeconds(ActionId.AkhMornRest), Is.Zero);
        f.Presenter.Show(f.Game.World, f.Actor, ActionId.AkhMornRest, 1);
        Assert.That(f.Casts(ActionId.AkhMornRest), Is.Empty);
        Assert.That(f.Releases(ActionId.AkhMornRest), Is.EqualTo(1));
    }

    [Test]
    public void ProductionWrothCallerKeepsAkhMornAfterADelayedOpeningFrame()
    {
        using var f = new Fixture(production: true);
        f.Native.IsModelReady = false;
        f.Frame(4.3f);
        f.Native.IsModelReady = true;
        f.Step(.06f);
        Assert.That(f.Casts(ActionId.WrothFlames), Has.Count.EqualTo(1));
        f.Until(6.95f);
        var cast = f.Casts(ActionId.AkhMornFirst).Single();
        var started = float.Parse(cast["t"], CultureInfo.InvariantCulture);
        Assert.That(started, Is.EqualTo(DragonsongP6State.AkhMornCastAt - 62).Within(.02f));
        Assert.That(f.Releases(ActionId.WrothFlames), Is.Zero);
        f.AssertAkhMornBar();
        AssertAkhMornCompletesOnItsOwnClock(f, started);
    }
}
