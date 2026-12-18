using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP3DrakeLifecycleTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongP3DiveFromGraceScenario scenario = null!;

    [SetUp]
    public void SetUp() => Start(false);

    private sealed class Prelude(float seconds) : IScenario
    {
        public string Name => "P3 lifecycle prelude";
        public IPhase Phase => DragonsongZone.Nidhogg;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) => world.Events.Add(seconds, () => { });
    }

    private void Start(bool continuous, float prelude = 0)
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        DebugBotControl.Enabled = true;
        scenario = new DragonsongP3DiveFromGraceScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        IScenario selected = continuous
            ? new DragonsongRun(prelude > 0 ? [new Prelude(prelude), scenario] : [scenario]) : scenario;
        game.StartScenario(new(selected, new LocalPartyProvider(), 0, 0, 2026));
        Step(.1f);
    }

    [TearDown]
    public void TearDown()
    {
        DebugBotControl.Enabled = false;
        game.Dispose();
    }

    private void Step(float seconds)
    {
        for (var left = seconds; left > .0001f; left -= 1f / 60)
            fake.Frame(MathF.Min(left, 1f / 60), game.Tick);
    }

    private void Until(float time) => Step(MathF.Max(0, time - game.Events.Elapsed));
    private static float Time(Dictionary<string, string> row) => float.Parse(row["t"], CultureInfo.InvariantCulture);
    private IEnumerable<Dictionary<string, string>> Leaps(uint actor)
        => fake.Timeline.Rows.Where(r => r["actor"] == actor.ToString("X8") && r["kind"] == "ac"
            && r["id"] == "0x197" && r["p"].Split(',')[0] == "0x1E39");
    private IEnumerable<Dictionary<string, string>> MirageDiveHideTimelines(uint actor)
        => fake.Timeline.Rows.Where(r => r["actor"] == actor.ToString("X8") && r["kind"] == "ac"
            && r["id"] == "0x197" && r["p"].Split(',')[0] == "0x11DD");
    private SimEnemy FirstRay() => game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake
        && e.Proxy is { IsCasting: true, CastActionId: ActionId.Geirskogul });

    [TestCase(false)][TestCase(true)]
    public void EachFirstWaveCloneLeavesOnceAfterItsOwnRayRelease(bool continuous)
    {
        if (continuous) { game.Dispose(); Start(true); }
        Until(40);
        var clones = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake && e.IsCasting).ToArray();
        Assert.That(clones, Has.Length.EqualTo(3));
        Until(46);
        foreach (var clone in clones)
        {
            var release = fake.Timeline.Rows.Single(r => r["actor"] == clone.EntityId.ToString("X8")
                && r["kind"] == "ability" && r["id"] == ActionId.Geirskogul.ToString());
            var leap = Leaps(clone.EntityId).Single();
            Assert.That(Time(leap) - Time(release), Is.EqualTo(1.5f).Within(.04f));
            Assert.That(MirageDiveHideTimelines(clone.EntityId), Is.Empty);
        }
    }

    [TestCase(false, 0f)][TestCase(true, 0f)][TestCase(true, 130f)]
    public void AllThreeWavesKeepTheirOwnDepartureAcrossReuseAndContinuousOffsets(bool continuous, float prelude)
    {
        game.Dispose();
        Start(continuous, prelude);
        Until(prelude + 70);
        var rays = fake.Timeline.Rows.Where(r => r["kind"] == "ability"
            && r["id"] == ActionId.Geirskogul.ToString()).ToArray();
        Assert.That(rays, Has.Length.EqualTo(8));
        Assert.That(rays.Select(r => r["actor"]).Distinct().Count(), Is.EqualTo(5));
        var departures = rays.Select(r => r["actor"]).Distinct()
            .SelectMany(actor => Leaps(uint.Parse(actor, NumberStyles.HexNumber, CultureInfo.InvariantCulture))).ToArray();
        Assert.That(departures, Has.Length.EqualTo(8));
        foreach (var ray in rays)
        {
            var own = departures.Where(r => r["actor"] == ray["actor"]
                && MathF.Abs(Time(r) - Time(ray) - 1.5f) < .04f).ToArray();
            Assert.That(own, Has.Length.EqualTo(1));
        }
    }

    [TestCase("cancel", 40f)][TestCase("recast", 40f)]
    [TestCase("cancel", 43.8f)][TestCase("recast", 43.8f)]
    public void CancelledOrReplacedRayCannotRetireItsClone(string change, float changeAt)
    {
        Until(40);
        var clone = FirstRay();
        var id = clone.EntityId;
        Until(changeAt);
        if (change == "cancel") clone.CancelCast(CastCancelReason.Interrupted);
        else clone.Cast(DragonsongActions.Geirskogul);
        Until(46);
        Assert.That(Leaps(id), Is.Empty);
    }

    [TestCase(false)][TestCase(true)]
    public void FailedNativeRayReleaseCannotTriggerTheDeparture(bool throws)
    {
        Until(40);
        var clone = FirstRay();
        var id = clone.EntityId;
        fake.BattleCharas.Find(id)!.ActionEffectReceipt = (effect, sequence) => effect.ActionId != ActionId.Geirskogul
            ? sequence : throws ? throw new InvalidOperationException("Explicit uncertain ray release") : 0u;
        Until(46);
        Assert.That(Leaps(id), Is.Empty);
    }

    [TestCase("instant")][TestCase("bar")][TestCase("revive")]
    [TestCase("context")][TestCase("despawn")][TestCase("end")]
    public void PendingDepartureCannotAffectAReusedOrRetiredAppearance(string change)
    {
        Until(40);
        var clone = FirstRay();
        var id = clone.EntityId;
        Until(44.2f);
        Assert.That(Leaps(id), Is.Empty);
        if (change == "instant")
        {
            var bar = clone.Casting.Revision;
            clone.Cast(DragonsongActions.DarkJumps[0], game.World.Party.Get(PartyRole.OffTank));
            Assert.That(clone.Casting.Revision, Is.EqualTo(bar));
        }
        else if (change == "bar")
        {
            var execution = clone.Casting.ActionExecutionId;
            var bar = clone.Casting.Revision;
            clone.Casting.NativeCast(ActionId.Geirskogul, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 4.2f, false);
            Assert.That(clone.Casting.ActionExecutionId, Is.EqualTo(execution));
            Assert.That(clone.Casting.Revision, Is.GreaterThan(bar));
        }
        else if (change == "revive")
        {
            var life = clone.LifeRevision;
            clone.Defeat(corpseFadeDelay: 30);
            clone.ClearRunState();
            Assert.That(clone.LifeRevision, Is.GreaterThan(life));
        }
        else if (change == "context") game.World.SetDamageContext("next P3 appearance");
        else if (change == "despawn") clone.Despawn();
        else game.Reset();
        Step(3);
        Assert.That(Leaps(id), Is.Empty);
    }

    [Test]
    public void FinalFourTowerClonesWarpOutAfterSoulTetherAnimationWithoutMirageDiveTimeline()
    {
        Until(84.2f);
        var clones = game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.NidhoggDrake).Take(4).ToArray();
        Assert.That(clones, Has.Length.EqualTo(4));
        Until(86.0f);
        foreach (var clone in clones)
            Assert.That(Leaps(clone.EntityId).Count(r => Time(r) > 80f), Is.Zero);
        Until(87.0f);
        foreach (var clone in clones)
        {
            var finalWarp = Leaps(clone.EntityId).Single(r => Time(r) > 80f);
            Assert.That(Time(finalWarp), Is.EqualTo(84.10f + 2.35f).Within(.06f));
            Assert.That(MirageDiveHideTimelines(clone.EntityId), Is.Empty);
        }
        Until(90.0f);
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.NidhoggDrake), Is.False);
    }
}
