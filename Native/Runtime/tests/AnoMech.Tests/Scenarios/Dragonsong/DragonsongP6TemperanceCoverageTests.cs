using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongP6TemperanceCoverageTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongFight fight = null!;
    private SimPartyNpc whm = null!;
    private DragonsongFight.P6SupportEntry entry = null!;
    private void Start(bool continuous = false, bool selected = true)
    {
        fake = FakeGame.Install(); game = new Game { GodMode = true };
        fake.BattleCharas.Player.ClassJob = 22;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var block = new DragonsongP6WrothFlamesScenario();
        game.ZoneIn(block.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(continuous ? new DragonsongRun([block]) : block,
            new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, 0, 0, 7));
        fake.Frame(.05f, game.Tick);
        fight = DragonsongFight.Of(game.World)!; fight.SourceOwnsActions = true; fight.SourceOwnsP6Healing = true;
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(Vector3.Zero);
        whm = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
        Clock(67);
        entry = fight.PlannedP6Support(game.World, whm, out _).Single(e => e.Step.Key == "whm-temperance");
        fight.SourceOwnsP6Healing = selected;
    }
    [TearDown] public void Stop() => game?.Dispose();
    private void Clock(float time) { DragonsongFight.Clock(game.World, time); game.Events.Tick(0); }
    private void Confirm()
    {
        var reservation = fight.ReserveP6Support(game.World, entry, 0);
        Assert.That(reservation, Is.Not.Null);
        fight.ResolveP6Support(game.World, reservation!, true, () => true, () => false);
        Assert.That(entry.State, Is.EqualTo(DragonsongFight.P6SupportState.CommandConfirmed));
    }

    [TestCase(false)] [TestCase(true)]
    public void AConfirmedCommandWithoutActualCoverageCannotSuppressTheBackup(bool continuous)
    {
        Start(continuous); Confirm(); Clock(70);
        Assert.That(fight.P6TemperanceMissing(game.World), Is.True);
        entry.MitigationCoverage = (_, _) => false;
        Assert.That(fight.P6TemperanceMissing(game.World), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void CoverageQueryUsesAllEightCurrentActorsAndTheLastDamageSnapshotRatherThanHpImpact(bool continuous)
    {
        Start(continuous); Confirm(); Clock(70);
        double? until = null; uint[]? required = null;
        entry.MitigationCoverage = (deadline, ids) => { until = deadline; required = ids.ToArray(); return true; };
        Assert.That(fight.P6TemperanceMissing(game.World), Is.False);
        Assert.That(required, Is.EquivalentTo(game.World.Party.AllMembers().Select(m => m.EntityId)));
        Assert.That(required, Has.Length.EqualTo(8));
        Assert.That(until, Is.EqualTo(game.Events.Elapsed + DragonsongFight.P6AkhMornSnapshots().Last() - 70).Within(.001));
        Assert.That(until, Is.LessThan(game.Events.Elapsed + DragonsongFight.P6AkhMornImpacts().Last() - 70));
    }

    [TestCase("source")] [TestCase("recipient")]
    public void EvenAPreviouslyPositiveCoverageProviderCannotSurviveAnActualPartyDeath(string cause)
    {
        Start(); Confirm(); Clock(70); entry.MitigationCoverage = (_, _) => true;
        Assert.That(fight.P6TemperanceMissing(game.World), Is.False);
        var actor = cause == "source" ? whm : game.World.Party.AllMembers().OfType<SimPartyNpc>().First(m => m != whm);
        game.GodMode = false; Assert.That(actor.Die(27974), Is.True); Assert.That(actor.Dead, Is.True);
        Assert.That(fight.P6TemperanceMissing(game.World), Is.True);
    }

    [Test]
    public void PendingInputCannotClaimAnUnrelatedCoverageProvider()
    {
        Start(); entry.MitigationCoverage = (_, _) => true;
        var reservation = fight.ReserveP6Support(game.World, entry, 0);
        Assert.That(reservation, Is.Not.Null); Clock(70);
        Assert.That(entry.State, Is.EqualTo(DragonsongFight.P6SupportState.Pending));
        Assert.That(fight.P6TemperanceMissing(game.World), Is.True);
    }

    [Test]
    public void TheBackupKeepsCheckingActualCoverageUntilItsOwnFinalWindow()
    {
        Start(); Confirm(); Clock(70);
        var scholar = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 28);
        var backup = fight.PlannedP6Support(game.World, scholar, out _).Single(e => e.Step.Key == "sch-expedient-backup");
        var native = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(native.TryBind(scholar, out var source), Is.True);
        NpcCombatPresets.TryGet(28, out var preset);
        using var engine = new EmbeddedJobEngine();
        using var model = new CombatJobModelBridge(engine.Dispatch, native, CombatJobNativeData.LoadEmbedded().Action, _ => { },
            "backup-coverage", "SCH", source!, preset!.Profile, preset.Action.Formula);
        entry.MitigationCoverage = (_, _) => true;
        Assert.That(fight.EvaluateP6Support(game.World, scholar, model, backup, 70, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Waiting));
        Assert.That(backup.State, Is.EqualTo(DragonsongFight.P6SupportState.Planned));
        Clock(71); entry.MitigationCoverage = (_, _) => false;
        Assert.That(fight.EvaluateP6Support(game.World, scholar, model, backup, 71, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Ready));
        Clock(73.95f); entry.MitigationCoverage = (_, _) => true;
        Assert.That(fight.EvaluateP6Support(game.World, scholar, model, backup, 73.95f, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Skip));
    }

    [TestCase("unselected")] [TestCase("unowned")] [TestCase("phase")]
    public void TheSelectedP6CoverageDecisionDoesNotRunOutsideItsOwnedPlan(string reason)
    {
        Start(); Confirm(); Clock(70);
        if (reason == "unselected") fight.SourceOwnsP6Healing = false;
        if (reason == "unowned") fight.SourceOwnsActions = false;
        if (reason == "phase") game.World.Numbers = DragonsongNumbers.For("P5", fight);
        var invoked = false; entry.MitigationCoverage = (_, _) => { invoked = true; return true; };
        Assert.That(fight.P6TemperanceMissing(game.World), Is.False); Assert.That(invoked, Is.False);
    }
}
