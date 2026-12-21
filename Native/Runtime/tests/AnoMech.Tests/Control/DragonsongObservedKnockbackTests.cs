using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private static IEnumerable<string> ResistanceJobs => CombatJobCatalog.Jobs.Select(job => job.Key);

    [TestCaseSource(nameof(ResistanceJobs))]
    public void BenchmarkPlayerAndNpcResolveFaithWithTheSameDefenseRules(string job)
    {
        Start(job);
        game.GodMode = false;
        Models().Remove(source);
        bridge.Dispose();
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        var identity = CombatJobCatalog.Find(source.ClassJob)!;
        fake.BattleCharas.Player.ClassJob = (byte)identity.JobId;
        Assert.That(owned.TryBind(game.Player!, out var playerToken), Is.True);
        Assert.That(NpcCombatPresets.TryGet(identity.JobId, out var preset), Is.True);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!
            .Invoke(runtime, [source, preset])!;
        using var player = runtime.CreatePlayerModel(playerToken!, identity, preset!, preset!.Profile,
            actual: null, mnk100: null, selectedDsr90: true);
        Assert.That(player.RoleResistanceEnabled && bridge.RoleResistanceEnabled, Is.True);
        Assert.That(player.EnemyAreaMitigationEnabled, Is.EqualTo(bridge.EnemyAreaMitigationEnabled));
        Assert.That(player.EncounterPartyDefenseProfile, Is.EqualTo(bridge.EncounterPartyDefenseProfile));
        Assert.That(player.TankStatusProfile, Is.EqualTo(bridge.TankStatusProfile));
        Assert.That(player.DsrHealerSupportProfile, Is.EqualTo(bridge.DsrHealerSupportProfile));

        var rule = CombatRoleResistance.For(job, 90)!;
        Assert.That(player.Press(rule.Resource, "player-resist", [playerToken!], healing: true,
            deferNative: true, nativeSequence: 1), Is.True);
        Assert.That(bridge.Press(rule.Resource, "npc-resist", [actor], healing: true, deferNative: true), Is.True);
        var faith = ObservedFaith(4);
        SimCharacter[] Pushed()
        {
            var snapshot = new EnemyActionContext(faith, boss, null, default, game.World.Party, 0);
            faith.Effects.Single().Apply(snapshot, [game.Player!, source, recipient]);
            return snapshot.Outcomes.Where(o => o.Push != null).Select(o => o.Target).ToArray();
        }
        Assert.That(Pushed(), Is.EquivalentTo(new SimCharacter[] { game.Player!, source, recipient }));
        Assert.That(player.CompleteInput("player-resist"), Is.True, player.Failure);
        Assert.That(bridge.CompleteInput("npc-resist"), Is.True, bridge.Failure);
        for (var frame = 0; frame < 20; frame++)
        {
            fake.Frame(.05f, game.Tick);
            player.Advance(.05, autoEnabled: false);
            bridge.Advance(.05, autoEnabled: false);
        }
        fake.Frame(0, game.World.Tick);
        Assert.That(Pushed(), Is.EquivalentTo(new[] { recipient }), () =>
            $"Player {player.Failure} {player.ConfirmedGrants().Count} grants, status {game.Player!.FindStatus(rule.StatusId)?.RemainingTime}. " +
            $"NPC {bridge.Failure} {bridge.ConfirmedGrants().Count} grants, status {source.FindStatus(rule.StatusId)?.RemainingTime}.");
        game.World.Events.Tick(6.1f);
        Assert.That(Pushed(), Is.EquivalentTo(new SimCharacter[] { game.Player!, source, recipient }));
    }

    private SimEnemy BeginObservedFaith(float seconds, bool register = false)
    {
        if (register) DragonsongFight.WatchKnockback(game.World, DragonsongConstants.BNpcBaseId.SerGrinnaux, DragonsongConstants.ActionId.FaithUnmoving);
        var caster = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90))!;
        fake.Frame(0, game.World.Tick);
        source.StopMoving();
        source.SetPosition(new Vector3(0, 0, 1));
        caster.SetPosition(Vector3.Zero);
        caster.Cast(ObservedFaith(seconds));
        return caster;
    }

    private static EnemyAction ObservedFaith(float seconds) => new(DragonsongConstants.ActionId.FaithUnmoving)
    {
        Cast = new() { CastSecondsOverride = seconds, FaceTarget = false },
        Effects = [EnemyActionEffects.Push(16, 20, resistance: KnockbackResistance.Resistible)],
    };

    private void HoldResistanceBot()
        => game.World.Party.Act(source, new EnemyAction(9) { Cast = new() { CastSecondsOverride = 20 } }, source);

    [Test]
    public void SourceOwnedSanctityDoesNotSpendResistanceFromTheScenarioClock()
    {
        Start("WAR", resistance: true);
        new DragonsongP2SanctityMeteorsMoguAi().Run(new(new Rng(7)), game.World);
        ResistanceStep(25);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
    }

    [TestCase("WAR", 1.4f, 0f)][TestCase("WAR", 4f, 0f)][TestCase("WAR", 9f, 24f)]
    [TestCase("WHM", .7f, 0f)][TestCase("WHM", 4f, 0f)][TestCase("WHM", 9f, 24f)]
    public void ObservedFaithUsesItsActualBarAndProtectsAgainstItsPush(string job, float seconds, float startAt)
    {
        Start(job, resistance: true);
        game.GodMode = false;
        ResistanceStep(startAt);
        BeginObservedFaith(seconds, register: true);
        if (seconds > 2.2f)
        {
            ResistanceStep(seconds - 2.1);
            Assert.That(resolver.Released, Is.Zero);
            ResistanceStep(2.1 + 2.1);
        }
        else ResistanceStep(seconds + 2.1);
        var rule = CombatRoleResistance.For(job, 90)!;
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.Position, Is.EqualTo(new Vector3(0, 0, 1)));
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(bridge.Actions().Single(a => a.ActionId == rule.ActionId).Ready, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == rule.ActionId), Is.EqualTo(1));
        Assert.That(game.World.Party.Player!.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(recipient.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase("cancel")][TestCase("replace")][TestCase("phase")][TestCase("context")][TestCase("despawn")]
    public void WaitingResistanceCannotSurviveItsObservedCast(string change)
    {
        Start("WAR", resistance: true);
        var caster = BeginObservedFaith(4, register: true);
        HoldResistanceBot();
        ResistanceStep(2.2);
        Assert.That(resolver.Released, Is.Zero);
        if (change == "phase") game.World.Numbers = DragonsongNumbers.For("P3", DragonsongFight.Of(game.World));
        else if (change == "context") game.World.SetDamageContext("next mechanic");
        else if (change == "despawn") caster.Despawn();
        else
        {
            caster.CancelCast(CastCancelReason.Interrupted);
            if (change == "replace") caster.Cast(new EnemyAction(9) { Cast = new() { CastSecondsOverride = 4 } });
        }
        game.World.Party.CancelAction(source, CastCancelReason.Interrupted);
        ResistanceStep(1);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ObservedResistanceRechecksTheAssignedSeatBeforeSpending(bool assigned, bool withdraw)
    {
        Start("WAR", resistance: true);
        game.GodMode = false;
        DragonsongFight.WatchKnockback(game.World, DragonsongConstants.BNpcBaseId.SerGrinnaux,
            DragonsongConstants.ActionId.FaithUnmoving, role => assigned && role == source.Role);
        BeginObservedFaith(4);
        HoldResistanceBot();
        ResistanceStep(2.2);
        if (withdraw) assigned = false;
        game.World.Party.CancelAction(source, CastCancelReason.Interrupted);
        ResistanceStep(3.9);
        Assert.That(resolver.Released, Is.EqualTo(assigned ? 1 : 0));
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.EqualTo(!assigned));
        Assert.That(source.Position.Z, Is.EqualTo(assigned ? 1 : 17).Within(.01));
    }

    [Test]
    public void SameActionRecastUsesTheNewBarInsteadOfTheCancelledRequest()
    {
        Start("WAR", resistance: true);
        game.GodMode = false;
        var caster = BeginObservedFaith(4, register: true);
        HoldResistanceBot();
        ResistanceStep(2.2);
        var first = caster.Casting.Revision;
        caster.CancelCast(CastCancelReason.Interrupted);
        caster.Cast(ObservedFaith(7));
        Assert.That(caster.Casting.Revision, Is.GreaterThan(first));
        game.World.Party.CancelAction(source, CastCancelReason.Interrupted);
        ResistanceStep(4.8);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
        ResistanceStep(4.3);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.Position, Is.EqualTo(new Vector3(0, 0, 1)));
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
    }

    [TestCase("WAR")][TestCase("WHM")]
    public void AFreeBotCanFinishItsPendingCastThenRespondToFaith(string job)
    {
        Start(job, resistance: true);
        game.GodMode = false;
        BeginObservedFaith(4, register: true);
        HoldResistanceBot();
        ResistanceStep(2.2);
        Assert.That(resolver.Released, Is.Zero);
        game.World.Party.CancelAction(source, CastCancelReason.Interrupted);
        ResistanceStep(3.9);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.Position, Is.EqualTo(new Vector3(0, 0, 1)));
    }

    [Test]
    public void InsufficientCallbackBudgetDoesNotSpendArmsLengthAndThePushStillApplies()
    {
        Start("WAR", resistance: true);
        game.GodMode = false;
        BeginObservedFaith(.7f, register: true);
        ResistanceStep(2.8);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
        Assert.That(source.Position.Z, Is.EqualTo(17).Within(.01));
    }

    [Test]
    public void ResistanceObservationReadsTheNativeBarLength()
    {
        Start("WAR", resistance: true);
        game.GodMode = false;
        var caster = BeginObservedFaith(4, register: true);
        caster.Casting.NativeCast(DragonsongConstants.ActionId.FaithUnmoving,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 10, false);
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.TotalCastTime = 4;
        ResistanceStep(6.1);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.Position, Is.EqualTo(new Vector3(0, 0, 1)));
    }

    [TestCase(false)][TestCase(true)]
    public void ResistanceObservationRejectsAnotherCasterOrAnotherAction(bool wrongCaster)
    {
        Start("WAR", resistance: true);
        DragonsongFight.WatchKnockback(game.World, DragonsongConstants.BNpcBaseId.SerGrinnaux, DragonsongConstants.ActionId.FaithUnmoving);
        if (wrongCaster) boss.Cast(ObservedFaith(4));
        else
        {
            var caster = BeginObservedFaith(4);
            caster.CancelCast(CastCancelReason.Interrupted);
            caster.Cast(new EnemyAction(9) { Cast = new() { CastSecondsOverride = 4 } });
        }
        ResistanceStep(6.1);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
    }

    [Test]
    public void CancelledFaithBeforeTheReactionWindowCannotSpendResistance()
    {
        Start("WAR", resistance: true);
        var caster = BeginObservedFaith(9, register: true);
        ResistanceStep(3);
        caster.CancelCast(CastCancelReason.Interrupted);
        ResistanceStep(8);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
    }

    [Test]
    public void FreedTooLateForTheCallbackKeepsItsResourceAndReceivesTheFullPush()
    {
        Start("WAR", resistance: true);
        game.GodMode = false;
        BeginObservedFaith(4, register: true);
        HoldResistanceBot();
        ResistanceStep(3.4);
        game.World.Party.CancelAction(source, CastCancelReason.Interrupted);
        ResistanceStep(2.7);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.True);
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.False);
        Assert.That(source.Position.Z, Is.EqualTo(17).Within(.01));
    }

    [Test]
    public void CancellingFaithCannotRefundAnAlreadyExecutedRoleAction()
    {
        Start("WAR", resistance: true);
        var caster = BeginObservedFaith(4, register: true);
        ResistanceStep(3.1);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        caster.CancelCast(CastCancelReason.Interrupted);
        ResistanceStep(.5);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(source.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(bridge.Actions().Single(a => a.ActionId == 7548).Ready, Is.False);
    }
}
