using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class AiCastMovementTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimPartyNpc caster = null!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(probe, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7));
        for (var i = 0; i < 10; i++) fake.Frame(.05f, game.Tick);
        caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 25);
        caster.SetPosition(Vector3.Zero);
    }

    [TearDown] public void Stop() => game.Dispose();

    private void Step(float duration, float frame)
    {
        for (var left = duration; left > .00001f; left -= frame)
            fake.Frame(Math.Min(left, frame), game.Tick);
    }

    [TestCase(.02f)] [TestCase(.1f)]
    public void BoundedCastPauseRetainsDestinationAndResumesForSlidecast(float frame)
    {
        caster.MovePreciselyTo(new Vector3(13, 0, 0), 6.5f);
        caster.CastMoveDeadline = game.Events.Elapsed + 4;
        caster.CastMoveSpeed = 6.5f;
        Assert.That(caster.TryPauseNavigationForCast(game.Events.Elapsed, 1.5f), Is.True);
        Step(.8f, frame);
        Assert.That(caster.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(caster.MoveDestination, Is.Not.Null);
        Step(.6f, frame);
        Assert.That(caster.Position.X, Is.GreaterThan(1));
        Step(2.5f, frame);
        Assert.That(Vector3.Distance(caster.Position, new Vector3(13, 0, 0)), Is.LessThan(.06f));
    }

    [Test]
    public void ExpedienceChangesPlayerSteeringOnlyDuringItsOwnWindow()
    {
        var player = game.Player!;
        var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            player.MovePreciselyTo(player.Position + new Vector3(15, 0, 0), AiManager.RunSpeed);
            player.AddStatus(2711, 20, sourceObject: scholar.GameObjectId);
            Step(.1f, .02f);
            Assert.That(fake.PlayerInput.SteerSpeed, Is.EqualTo(AiManager.RunSpeed));
            player.AddStatus(2712, .3f, 30, sourceObject: scholar.GameObjectId);
            Step(.1f, .02f);
            Assert.That(fake.PlayerInput.SteerSpeed, Is.EqualTo(AiManager.SprintSpeed));
            Step(.3f, .02f);
            Assert.That(fake.PlayerInput.SteerSpeed, Is.EqualTo(AiManager.RunSpeed));
            Assert.That(player.FindStatus(2711, scholar.GameObjectId), Is.Not.Null);
            Assert.That(player.HasStatusFromAnySource(50), Is.False);
        }
        finally { player.StopMoving(); DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void ExpedienceAffectsAnExistingRunOnlyWhileTheMovementStatusIsActive()
    {
        var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
        caster.MovePreciselyTo(new Vector3(16, 0, 0), AiManager.RunSpeed);
        caster.AddStatus(2711, 20, sourceObject: scholar.GameObjectId);
        Step(.4f, .02f);
        Assert.That(caster.Position.X, Is.EqualTo(.4f * AiManager.RunSpeed).Within(.03f));
        caster.AddStatus(2712, 10, sourceObject: scholar.GameObjectId);
        var start = caster.Position.X;
        Step(.4f, .02f);
        Assert.That(caster.Position.X - start, Is.EqualTo(.4f * AiManager.SprintSpeed).Within(.03f));
        caster.RemoveStatus(2712, scholar.GameObjectId);
        start = caster.Position.X;
        Step(.4f, .02f);
        Assert.That(caster.Position.X - start, Is.EqualTo(.4f * AiManager.RunSpeed).Within(.03f));
        Assert.That(caster.HasStatus(50), Is.False);
    }

    [Test]
    public void StationaryCastUsesOnlyTheTimeBeforeActualDeparture()
    {
        var now = game.Events.Elapsed;
        Assert.That(caster.CastFitsBeforeDeparture(now, 2), Is.True);
        caster.PlannedDepartureAt = now + 1.5f;
        Assert.That(caster.CastFitsBeforeDeparture(now, 2), Is.True);
        Assert.That(caster.CastFitsBeforeDeparture(now, 2.1f), Is.False);
        Assert.That(caster.CastFitsBeforeDeparture(now + 1.5f, .5f), Is.True);
    }

    [Test]
    public void CastPauseRefusesToMissMechanicDeadlineAndDoesNotFreezeForcedMovement()
    {
        caster.MovePreciselyTo(new Vector3(13, 0, 0), 6.5f);
        caster.CastMoveDeadline = game.Events.Elapsed + 2.5f;
        caster.CastMoveSpeed = 6.5f;
        Assert.That(caster.TryPauseNavigationForCast(game.Events.Elapsed, 1.5f), Is.False);
        caster.CastMoveDeadline = game.Events.Elapsed + 4;
        Assert.That(caster.TryPauseNavigationForCast(game.Events.Elapsed, 1.5f), Is.True);
        caster.Push(0, 6, 1);
        Step(.4f, .02f);
        Assert.That(caster.Position.Length(), Is.GreaterThan(1));
        Assert.That(caster.TryPauseNavigationForCast(game.Events.Elapsed, 1.5f), Is.False);
    }

    [Test]
    public void ImmediateForecastIgnoresASpotAlreadyInsideArrivalToleranceIncludingJitter()
    {
        var ai = new AiManager(game.World);
        ai.Move(1, () => AiMove.Single(caster.Role, new Vector2(.1f, 0)), jitter: .2f);
        ai.Move(3, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)), jitter: .2f);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(3).Within(.001));
        Assert.That(caster.Position, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void ImmediateForecastUsesTheCurrentClockAndOnlyTheMovingSeat()
    {
        var ai = new AiManager(game.World);
        ai.Move(2, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)), jitter: 0, precise: true);
        ai.Move(5, () => AiMove.Single(caster.Role, new Vector2(0, 0)), jitter: 0, precise: true);
        var other = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(m => m != caster);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(2).Within(.001));
        Assert.That(ai.NextImmediateMoveIn(other), Is.EqualTo(float.MaxValue));
        Step(1, .02f);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(1).Within(.01));
        Assert.That(caster.Position, Is.EqualTo(Vector3.Zero), "Forecast must not start movement early.");
        Step(1.2f, .02f);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(2.8f).Within(.02));
        Assert.That(caster.Position.X, Is.GreaterThan(.5f));
    }

    [Test]
    public void ForecastUsesTheCurrentEncounterAndDropsItsCasterPolicyOnExit()
    {
        var ai = new AiManager(game.World);
        game.World.Numbers = null;
        ai.Move(1f, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)), jitter: 0, casterArrivalTime: 4f);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(1f).Within(.001f));
        game.World.Numbers = new DragonsongFight("P5", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(ai.NextScheduledMoveIn(caster), Is.EqualTo(1f).Within(.001f));
        game.World.Numbers = null;
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(1f).Within(.001f));
        Step(1.1f, .02f);
        Assert.That(caster.CastMoveDeadline, Is.Null);
        Assert.That(caster.Position.X, Is.Positive);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClearingOrCancellingAStageReleasesBothPendingCuesAndDelayedWalks(bool clear)
    {
        var ai = new AiManager(game.World);
        using var scope = game.Events.CreateScope();
        scope.Run(() =>
        {
            ai.Move(.1f, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)), jitter: 0, arrivalTime: 4f);
            ai.Move(5f, () => AiMove.Single(caster.Role, new Vector2(10f, 0)), jitter: 0);
        });
        Step(.2f, .02f);
        Assert.That(caster.PlannedDepartureAt, Is.Not.Null);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(4.8f).Within(.01f));
        if (clear) game.Events.Clear();
        else scope.CancelPending();
        Assert.That(caster.PlannedDepartureAt, Is.Null);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(ai.NextScheduledMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(caster.CastFitsBeforeDeparture(game.Events.Elapsed, 10f), Is.True);
    }

    [Test]
    public void AReplacedCasterNeitherForecastsNorExecutesItsFormerSeatsDelayedWalk()
    {
        var ai = new AiManager(game.World);
        var role = caster.Role;
        ai.Move(.1f, () => AiMove.Single(role, new Vector2(6.5f, 0)), jitter: 0, arrivalTime: 4f);
        ai.Move(5f, () => AiMove.Single(role, new Vector2(10f, 0)), jitter: 0);
        Step(.2f, .02f);
        Assert.That(caster.PlannedDepartureAt, Is.Not.Null);
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        roster[(int)role] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == 35).Member);
        game.World.SeatParty(roster);
        var replacement = game.World.Party.Get(role)!;
        Assert.That(replacement, Is.Not.SameAs(caster));
        replacement.SetPosition(Vector3.Zero);
        Assert.That(ai.NextScheduledMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(ai.NextScheduledMoveIn(replacement), Is.EqualTo(4.8f).Within(.01f));
        Step(3f, .02f);
        Assert.That(caster.MoveDestination, Is.Null);
        Assert.That(replacement.Position, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void ImmediateForecastDoesNotMistakeAnArrivalReservationForDeparture()
    {
        var immediate = false;
        var ai = new AiManager(game.World);
        ai.Move(2, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, arrivalTime: 6, useArrivalTime: _ => !immediate);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(float.MaxValue));
        immediate = true;
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(2).Within(.001));
        immediate = false;
        Step(2.2f, .02f);
        Assert.That(ai.NextImmediateMoveIn(caster), Is.EqualTo(float.MaxValue));
        Assert.That(caster.PlannedDepartureAt, Is.Not.Null);
        Assert.That(caster.Position, Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void ScheduledForecastIncludesDepartureAfterTheArrivalReservationHasExecuted()
    {
        var ai=new AiManager(game.World);
        ai.Move(2,()=>AiMove.Single(caster.Role,new Vector2(6.5f,0)),jitter:0,arrivalTime:6);
        Assert.That(ai.NextScheduledMoveIn(caster),Is.EqualTo(2).Within(.001));
        Step(2.2f,.02f);
        Assert.That(caster.PlannedDepartureAt,Is.Not.Null);
        Assert.That(ai.NextScheduledMoveIn(caster),Is.EqualTo(caster.PlannedDepartureAt!.Value-game.World.Events.Elapsed).Within(.001));
        Assert.That(ai.NextScheduledMoveIn(caster),Is.LessThan(3));
        Assert.That(caster.Position,Is.EqualTo(Vector3.Zero));
        Step(3,.02f);
        Assert.That(caster.PlannedDepartureAt,Is.Null);
        Assert.That(ai.NextScheduledMoveIn(caster),Is.EqualTo(float.MaxValue));
    }

    [TestCase(true)] [TestCase(false)]
    public void ArrivalContractIsSelectedAtExecutionAndLeavesUnownedMovementImmediate(bool selected)
    {
        var owns = false;
        var began = game.Events.Elapsed;
        new AiManager(game.World).Move(.2f, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, arrivalTime: 3, precise: true, useArrivalTime: _ => owns);
        owns = selected; // Source ownership is established after scenario setup, before this move executes.
        Step(.4f, .02f);
        if (selected)
        {
            Assert.That(caster.Position, Is.EqualTo(Vector3.Zero));
            Assert.That(caster.PlannedDepartureAt, Is.EqualTo(began + 1.75f).Within(.04f));
        }
        else
        {
            Assert.That(caster.Position.X, Is.GreaterThan(.5f));
            Assert.That(caster.PlannedDepartureAt, Is.Null);
        }
        Step(2.6f, .02f);
        Assert.That(Vector3.Distance(caster.Position, new Vector3(6.5f, 0, 0)), Is.LessThan(.06f));
    }

    [Test]
    public void ArrivalDeadlineCanPreserveTheCasterScheduleWhileMeleeKeepsAttacking()
    {
        var melee = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(m => m.ClassJob == 19);
        melee.SetPosition(Vector3.Zero);
        new AiManager(game.World).Move(0, () => AiMove.Create(Enum.GetValues<PartyRole>()
            .Select(role => role == caster.Role || role == melee.Role ? (Vector2?)new Vector2(6.5f, 0) : null).ToArray()).NaturalOrder(),
            jitter: 0, arrivalTime: 3, precise: true, useArrivalTime: member => member == melee);
        Step(.4f, .02f);
        Assert.That(caster.Position.X, Is.GreaterThan(1));
        Assert.That(caster.PlannedDepartureAt, Is.Null);
        Assert.That(melee.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(melee.PlannedDepartureAt, Is.Not.Null);
        Step(2.6f, .02f);
        Assert.That(Vector3.Distance(caster.Position, new Vector3(6.5f, 0, 0)), Is.LessThan(.06f));
        Assert.That(Vector3.Distance(melee.Position, new Vector3(6.5f, 0, 0)), Is.LessThan(.06f));
    }

    [TestCase(.02f)] [TestCase(.1f)]
    public void CastAtLatestDepartureCannotDelayMechanicArrival(float frame)
    {
        new AiManager(game.World).Move(0, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, arrivalTime: 2, precise: true);
        game.Events.Add(.65f, () => caster.Casting.NativeCast(3577, ActionType.Action, 0, 1.2f, false));
        Step(2, frame);
        Assert.That(Vector3.Distance(caster.Position, new Vector3(6.5f, 0, 0)), Is.LessThan(.06f),
            "A cast may be cancelled, but its completion cannot postpone a mechanic's arrival deadline.");
    }

    [Test]
    public void ImmediateMoveBeginsInsideSlidecastWithoutWaitingForTheBarToEnd()
    {
        caster.Casting.NativeCast(3577, ActionType.Action, 0, .4f, false);
        new AiManager(game.World).Move(0, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, precise: true);
        Step(.1f, .02f);
        Assert.That(caster.Position.X, Is.GreaterThan(.3f));
        Assert.That(caster.Casting.IsCasting, Is.True, "Movement scheduling does not acknowledge or clear the native cast.");
    }

    [TestCase(PartyRole.RegenHealer, 25859u, true)]
    [TestCase(PartyRole.ShieldHealer, 25865u, true)]
    [TestCase(PartyRole.RegenHealer, 25859u, false)]
    [TestCase(PartyRole.ShieldHealer, 25865u, false)]
    public void AHealerAlreadyCastingAtTheMoveCueObeysMobileCast(PartyRole role, uint spell, bool mobile)
    {
        Plugin.Config.CasterAiMobileCast = mobile;
        var healer = (SimPartyNpc)game.World.Party.Get(role)!;
        healer.SetPosition(Vector3.Zero);
        healer.Casting.NativeCast(spell, ActionType.Action, 0, 1.5f, false);
        new AiManager(game.World).Move(0, () => AiMove.Single(role, new Vector2(6.5f, 0)),
            _ => 4, jitter: 0, arrivalTime: 4, precise: true);
        Step(.45f, .02f);
        Assert.That(healer.Casting.IsCasting, Is.True);
        Assert.That(healer.Position.X > 1, Is.EqualTo(mobile));
        Assert.That(healer.CastMovePauseRemaining > 0, Is.EqualTo(!mobile));
        Step(2, .02f);
        Assert.That(healer.Position.X, Is.EqualTo(6.5f).Within(.06f));
    }

    [TestCase(4f, true)]
    [TestCase(1.2f, false)]
    public void SelectedBlackMageUsesSlidecastOnlyWithTimeToReachThePosition(float deadline, bool wait)
    {
        game.World.Numbers = new DragonsongFight("P5", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        caster.Casting.NativeCast(3577, ActionType.Action, 0, 1.5f, false);
        new AiManager(game.World).Move(0, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, precise: true, casterArrivalTime: deadline);
        Step(.6f, .02f);
        Assert.That(caster.Position.X < .01f, Is.EqualTo(wait));
        Step(.65f, .02f);
        Assert.That(caster.Position.X, Is.GreaterThan(.5f));
        Assert.That(caster.Casting.IsCasting, Is.True);
        Step(1.5f, .02f);
        Assert.That(caster.Position.X, Is.EqualTo(6.5f).Within(.06f));
    }

    [TestCase("P5", 4f, true, true)]
    [TestCase("P5", 1f, true, false)]
    [TestCase("P5", 4f, false, false)]
    [TestCase("P6", 4f, true, false)]
    public void CastingSamuraiUsesTheP5FormationDeadline(string phase, float deadline, bool casting, bool canWait)
    {
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        roster[(int)PartyRole.MeleeDpsB] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == 34).Member);
        game.World.SeatParty(roster);
        Step(.05f, .05f);
        var samurai = (SimPartyNpc)game.World.Party.Get(PartyRole.MeleeDpsB)!;
        samurai.SetPosition(Vector3.Zero);
        game.World.Numbers = new DragonsongFight(phase, [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        if (casting) samurai.Casting.NativeCast(7489, ActionType.Action, 0, 1.3f, false);
        new AiManager(game.World).Move(0, () => AiMove.Single(samurai.Role, new Vector2(3.9f, 0)),
            jitter: 0, precise: true, casterArrivalTime: deadline);
        Step(.65f, .02f);
        Assert.That(samurai.Position.X < .01f, Is.EqualTo(canWait));
        Step(.42f, .02f);
        Assert.That(samurai.Position.X, Is.GreaterThan(.5f));
        Step(.6f, .02f);
        Assert.That(samurai.Position.X, Is.EqualTo(3.9f).Within(.06f));
    }

    [Test]
    public void SprintExpiresDuringTravelAndCannotBeRenewedByAnotherOrderOrPhase()
    {
        var fight = new DragonsongFight("P5", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        game.World.Numbers = fight;
        float Sprint() => AiManager.TravelSpeed(game.World, caster, 12, true);
        Assert.That(Sprint(), Is.EqualTo(AiManager.SprintSpeed));
        Step(9, .05f);
        Assert.That(Sprint(), Is.EqualTo(AiManager.SprintSpeed));
        Assert.That(caster.FindStatus(50)!.RemainingTime, Is.LessThan(1.1f));
        caster.MoveTo(new Vector3(100, 0, 0), AiManager.SprintSpeed);
        Step(1.1f, .02f);
        var atExpiry = caster.Position.X;
        Step(.5f, .02f);
        Assert.That(caster.Position.X - atExpiry, Is.EqualTo(3.25f).Within(.05f));
        fight.EnterPhase("P6", [], []);
        Assert.That(Sprint(), Is.EqualTo(AiManager.RunSpeed));
        Step(49, .1f);
        Assert.That(Sprint(), Is.EqualTo(AiManager.RunSpeed));
        Step(.55f, .05f);
        Assert.That(Sprint(), Is.EqualTo(AiManager.SprintSpeed));
        caster.ClearRunState();
        Assert.That(caster.LimitSprintSpeed, Is.False);
        Assert.That(caster.HasStatus(50), Is.False);
    }

    [TestCase("P6", true, true, .576f)]
    [TestCase("P6", true, false, 4.081f)]
    [TestCase("P6", false, true, 4.081f)]
    [TestCase("P5", true, true, 4.081f)]
    public void P6SteeredDeadlineUsesNativeTravelTimeOnlyForTheOwnedLocalSeat(string phase, bool selected, bool driven, float expected)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = driven;
            game.World.Numbers = new DragonsongFight(phase, [], []) { SourceOwnsActions = true, SourceOwnsP6Healing = selected };
            var player = game.World.Party.Player!;
            player.SetPosition(Vector3.Zero);
            var began = game.Events.Elapsed;
            new AiManager(game.World).Move(0, () => AiMove.Single(game.World.Party.PlayerRole, new Vector2(23.2f, 0)),
                jitter: 0, arrivalTime: 7.9f);
            Step(.1f, .02f);
            Assert.That(player.PlannedDepartureAt - began, Is.EqualTo(expected).Within(.04f));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(true, true, 0.94f)]
    [TestCase(false, true, 2.41f)]
    [TestCase(true, false, 2.41f)]
    public void SteeredPlayerArrivalAllowsTimeForTheWholeBaitApproach(bool selected, bool driven, float departure)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = driven;
            var player = game.World.Party.Player!;
            player.PlanSteeredArrival = selected;
            player.SetPosition(Vector3.Zero);
            var began = game.Events.Elapsed;
            new AiManager(game.World).Move(0, () => AiMove.Single(player.Role, new Vector2(8.7f, 0)),
                jitter: 0, arrivalTime: 4f);
            Step(.1f, .02f);
            Assert.That(player.PlannedDepartureAt - began, Is.EqualTo(departure).Within(.04f));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void ScheduledDepartureRemainsVisibleUntilTheMoveStarts()
    {
        var began = game.Events.Elapsed;
        new AiManager(game.World).Move(0, () => AiMove.Single(caster.Role, new Vector2(6.5f, 0)),
            jitter: 0, arrivalTime: 3, precise: true);
        Step(.2f, .02f);
        Assert.That(caster.PlannedDepartureAt, Is.EqualTo(began + 1.75f).Within(.03f));
        Assert.That(caster.Position, Is.EqualTo(Vector3.Zero));
        Step(2.8f, .02f);
        Assert.That(caster.PlannedDepartureAt, Is.Null);
        Assert.That(Vector3.Distance(caster.Position, new Vector3(6.5f, 0, 0)), Is.LessThan(.06f));
    }

    [Test]
    public void CasterMobileCastToggleControlsAllLevelsWithoutAffectingNonCastersOrForcedMovement()
    {
        var previousBot = DebugBotControl.Enabled;
        var previousMobile = Plugin.Config.CasterAiMobileCast;
        try
        {
            var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(35).ToArray();
            roster[(int)PartyRole.CasterDps] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == 42).Member);
            game.World.SeatParty(roster);
            Step(.2f, .05f);

            fake.BattleCharas.Player.ClassJob = 35;
            fake.BattleCharas.Player.Level = 90;
            var player = game.World.Party.Player!;
            var pctNpc = (SimPartyNpc)game.World.Party.Get(PartyRole.CasterDps)!;
            var healerNpc = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;

            Plugin.Config.CasterAiMobileCast = true;
            DebugBotControl.Enabled = true;
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(pctNpc), Is.True);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(player), Is.True);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(healerNpc), Is.True);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(game.World.Party.Get(PartyRole.ShieldHealer)!), Is.True);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(game.World.Party.Get(PartyRole.MainTank)!), Is.False);
            foreach (var healer in new byte[] { 24, 28, 33, 40 })
            {
                fake.BattleCharas.Player.ClassJob = healer;
                Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(player), Is.True);
            }

            fake.BattleCharas.Player.Level = 100;
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(player), Is.True);

            DebugBotControl.Enabled = false;
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(player), Is.False, "Manual player input keeps normal cast-movement interruption.");
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(pctNpc), Is.True);

            DebugBotControl.Enabled = true;
            Plugin.Config.CasterAiMobileCast = false;
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(healerNpc), Is.False);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(pctNpc), Is.False);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(player), Is.False);

            Plugin.Config.CasterAiMobileCast = true;
            pctNpc.Push(0, 5, 1f);
            Assert.That(AnoMech.Core.Combat.CombatCastMovement.CanWalkDuringCast(pctNpc), Is.False, "Knockback/forced movement still interrupts casts.");
        }
        finally
        {
            DebugBotControl.Enabled = previousBot;
            Plugin.Config.CasterAiMobileCast = previousMobile;
        }
    }

    [Test]
    public void DragonsongP6TargetKeepsMeleeBoundCasterOnNearbyDragonDuringHraesvelgrLeadWindow()
    {
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        roster[(int)PartyRole.CasterDps] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == 35).Member);
        game.World.SeatParty(roster);
        Step(.1f, .05f);

        var rdm = (SimPartyNpc)game.World.Party.Get(PartyRole.CasterDps)!;
        rdm.SetPosition(Vector3.Zero);

        foreach (var existing in game.World.Children.OfType<SimEnemy>()) existing.SetTargetable(false);
        game.World.Numbers = DragonsongNumbers.For("P6");
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP6Healing = true;
        var nidhogg = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90,
            Targetable: true, Placement: new Placement(new Vector3(10f, 0, 0), 0f)))!;
        var hraesvelgr = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.HraesvelgrP6, Level: 90,
            Targetable: true, Placement: new Placement(new Vector3(-30f, 0, 0), 0f)))!;
        Step(.1f, .05f);
        Assert.That(nidhogg.MaxHealth, Is.GreaterThan(100_000));
        nidhogg.SetPosition(new Vector3(nidhogg.HitboxRadius + rdm.HitboxRadius + 2.0f, 0, 0));
        hraesvelgr.SetPosition(new Vector3(-(hraesvelgr.HitboxRadius + rdm.HitboxRadius + 15.0f), 0, 0));
        DragonsongFight.Clock(game.World, 40f);
        Step(.1f, .05f);

        var maxHp = nidhogg.MaxHealth;
        nidhogg.ApplyDamage((uint)(maxHp * 0.10), 7, source: game.Player);
        hraesvelgr.ApplyDamage((uint)(maxHp * 0.15), 7, source: game.Player);

        var spellTarget = DragonsongPartyCombat.Target(game.World, rdm, requiresMeleeReach: false);
        var swordTarget = DragonsongPartyCombat.Target(game.World, rdm, requiresMeleeReach: true);

        Assert.That(spellTarget, Is.SameAs(hraesvelgr), "25y spells/finishers honor the P6 Hraesvelgr lead window.");
        Assert.That(swordTarget, Is.SameAs(nidhogg), "Active 3y RDM sword steps stay on the nearby dragon instead of failing range on Hraesvelgr.");
    }
}
