using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class SourceOwnedCastCompletionTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimPartyNpc caster = null!;
    private SimEnemy target = null!;
    private int completed;

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local); fake.Frame(.05f, game.Tick);
        game.StartScenario(new(probe, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7)); fake.Frame(.05f, game.Tick);
        caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
        target = probe.Boss; completed = 0;
    }
    [TearDown] public void Stop() => game.Dispose();
    private void Step(float seconds)
    {
        for (var remaining = seconds; remaining > .00001f; remaining -= .005f)
            fake.Frame(Math.Min(remaining, .005f), game.Tick);
    }
    private EnemyAction Action(bool sourceOwned = true, EnemyActionResponseDisposition disposition = EnemyActionResponseDisposition.Owned)
        => new(25859)
        {
            Cast = new() { CastSecondsOverride = .8f }, CompleteSourceCastAtBarEnd = sourceOwned,
            PrepareExternalResponse = context => context.RegisterExternalResponse(() => { completed++; return disposition; }),
        };

    [TestCase(false, false)] [TestCase(false, true)] [TestCase(true, false)] [TestCase(true, true)]
    public void ExplicitCompletionChangesOnlyWrapperOffsetAndNeverShortensOrClearsNativeBar(bool owned, bool holdNative)
    {
        var native = fake.BattleCharas.Find(caster.EntityId)!; native.HoldCastUntilResponse = holdNative;
        game.World.Party.Act(caster, Action(owned), target);
        Assert.That(native.IsCasting, Is.True); Assert.That(native.TotalCastTime, Is.EqualTo(.8f));
        Step(.79f); Assert.That(completed, Is.Zero); Assert.That(native.IsCasting, Is.True);
        Step(.02f); Assert.That(completed, Is.EqualTo(owned ? 1 : 0));
        Assert.That(native.IsCasting, Is.EqualTo(holdNative), "Wrapper completion has no authority to clear a native-held bar.");
        Step(.4f); Assert.That(completed, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == caster.EntityId), Is.False);
    }

    [Test]
    public void SourceWeaponskillCompletesAtItsFullBarWithoutADuplicateRelease()
    {
        var action = new EnemyAction(7487) { Cast = new() { CastSecondsOverride = 1.3f },
            CompleteSourceCastAtBarEnd = true,
            PrepareExternalResponse = context => context.RegisterExternalResponse(() => { completed++; return EnemyActionResponseDisposition.Owned; }) };
        game.World.Party.Act(caster, action, target);
        Assert.That(caster.Proxy!.TotalCastTime, Is.EqualTo(1.3f));
        Step(1.29f); Assert.That(completed, Is.Zero);
        Step(.02f); Assert.That(completed, Is.EqualTo(1));
        Step(.4f); Assert.That(completed, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == caster.EntityId), Is.False);
    }

    [TestCase(EnemyActionResponseDisposition.Owned)]
    [TestCase(EnemyActionResponseDisposition.Uncertain)]
    [TestCase(EnemyActionResponseDisposition.Fallback)]
    public void ExclusiveSourceCompletionCannotManufactureAFallbackNativeEffect(EnemyActionResponseDisposition result)
    {
        game.World.Party.Act(caster, Action(disposition: result), target); Step(1.2f);
        Assert.That(completed, Is.EqualTo(1)); Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == caster.EntityId), Is.False);
    }

    [Test]
    public void LegacyFallbackKeepsOriginalOffsetAndItsOneNativeRelease()
    {
        game.World.Party.Act(caster, Action(false, EnemyActionResponseDisposition.Fallback), target);
        Step(.81f); Assert.That(completed, Is.Zero);
        Step(.4f); Assert.That(completed, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == caster.EntityId), Is.EqualTo(1));
    }

    [Test]
    public void MissingRegisteredResponseCannotFabricateSourceSuccess()
    {
        game.World.Party.Act(caster, Action() with { PrepareExternalResponse = _ => { } }, target); Step(1.2f);
        Assert.That(completed, Is.Zero); Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == caster.EntityId), Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void CancelOrResetBeforeTheBarEndRetiresItsCallback(bool reset)
    {
        game.World.Party.Act(caster, Action(), target); Step(.2f);
        if (reset) game.Reset(); else game.World.Party.CancelAction(caster, CastCancelReason.Interrupted);
        Step(1.2f); Assert.That(completed, Is.Zero);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == caster.EntityId), Is.False);
    }

    [TestCase("instant")] [TestCase("sheet-ability")] [TestCase("no-owner")] [TestCase("offset")]
    public void IncompleteSourceContractsAreRejectedBeforePresentingACast(string invalid)
    {
        var action = Action();
        action = invalid switch
        {
            "instant" => action with { Cast = new() { CastSecondsOverride = 0 } },
            "sheet-ability" => new(16536) { Cast = action.Cast, CompleteSourceCastAtBarEnd = true, PrepareExternalResponse = action.PrepareExternalResponse },
            "no-owner" => action with { PrepareExternalResponse = null },
            _ => action with { Timing = new() { ResolveSnapshotOffset = .1f } },
        };
        Assert.Throws<InvalidOperationException>(() => game.World.Party.Act(caster, action, target));
        Assert.That(caster.Proxy!.IsCasting, Is.False); Assert.That(completed, Is.Zero);
    }
}
