using System;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

public sealed partial class DragonsongP1KnightsScenario
{
    private Func<SimWorld, bool>? nextPreparation;
    private bool nextPrepareFormation;
    private bool nextPrecast;
    private bool nextMixedRoom;
    private EventScheduler.Scope? preparation;
    private DragonsongFight? preparationFight;
    internal bool CountdownEnabled { get; set; }
    internal float? StartedAt { get; private set; }
    internal bool PreparationPending { get; private set; }
    internal bool PreparationFailed { get; private set; }
    internal const float PreparationTimeout = 20f;

    internal void ConfigurePreparation(Func<SimWorld, bool>? ready, bool prepareFormation = false, bool precast = false, bool mixedRoom = false)
    {
        nextMixedRoom = mixedRoom;
        nextPrecast = precast;
        nextPreparation = ready;
        nextPrepareFormation = prepareFormation;
    }

    private void StartAfterPreparation(int? selectedAi)
    {
        var mixedRoom = nextMixedRoom;
        nextMixedRoom = false;
        var precast = nextPrecast;
        nextPrecast = false;
        var ready = nextPreparation;
        var prepareFormation = nextPrepareFormation;
        // Even an initially all-AI room can release a seat before the pull.
        var liveFormation = prepareFormation && (mixedRoom || world.SimEvents.Listener is Multiplayer.RoomDragonsongCombatRun);
        nextPreparation = null;
        nextPrepareFormation = false;
        CancelPreparation();
        StartedAt = null;
        PreparationFailed = false;
        float? earliestPull = CountdownEnabled ? DragonsongPullCountdown.Start(world) : null;
        var fixedCountdown = earliestPull.HasValue && (liveFormation || PullCountdown.PlayerInitiated(world));
        void Pull(bool actorsReady)
        {
            if (StartedAt.HasValue) return;
            PullCountdown.Pulled(world);
            PreparationPending = false;
            StartedAt = world.Events.Elapsed;
            if (earliestPull.HasValue) world.Announce("开战！");
            mechanics!.Run(() => Schedule(world, selectedAi, actorsReady));
        }
        void TimedPull(System.Action spawn)
        {
            if (earliestPull is { } due && due > world.Events.Elapsed)
            {
                PreparationPending = true;
                // Shield confirmation ends the readiness poll, but seats can still change until pull.
                void RefreshFormation()
                {
                    if (!PreparationPending || world.Events.Elapsed >= due) return;
                    DragonsongP1KnightsMoguAi.Prepare(world, mixedRoom: true);
                    world.Events.Add(.05f, RefreshFormation);
                }
                mechanics!.Run(() =>
                {
                    if (liveFormation) world.Events.Add(.05f, RefreshFormation);
                    DragonsongPullCountdown.WaitForPull(world, due, spawn, () => Pull(true));
                });
            }
            else if (ready == null) Pull(false);
            else
            {
                mechanics!.Run(spawn);
                Pull(true);
            }
        }
        if (ready == null)
        {
            TimedPull(SpawnActors);
            if (earliestPull.HasValue) PullCountdown.OnAttack(world, () =>
            {
                var owner = DragonsongFight.Of(world);
                if (owner == null) mechanics!.Run(SpawnActors);
                owner?.FinishOpeningPreparation();
                Pull(true);
            });
            return;
        }
        mechanics!.Run(() => SpawnKnights(false));
        var first = adelphel;
        var second = grinnaux;
        var activated = false;
        void ActivateKnights()
        {
            if (activated) return;
            activated = true;
            ActivateOpeningBoss(first);
            ActivateOpeningBoss(second);
            FinishSpawn();
        }
        var originalWorld = world;
        var context = world.DamageContext;
        var fight = DragonsongFight.Of(world);
        if (earliestPull.HasValue) PullCountdown.OnAttack(world, () =>
        {
            CancelPreparation();
            fight?.FinishOpeningPreparation();
            mechanics!.Run(ActivateKnights);
            Pull(true);
        });
        var phaseGeneration = fight?.PhaseGeneration;
        preparationFight = fight;
        preparation = world.Events.CreateScope();
        var scope = preparation;
        var deadline = MathF.Max(world.Events.Elapsed + PreparationTimeout, earliestPull ?? 0);
        var formationStarted = !prepareFormation;
        PreparationPending = true;
        if (fight != null)
        {
            fight.P1Preparing = true;
            fight.WaitingForOpeningFormation = prepareFormation;
        }
        void Poll()
        {
            if (!ReferenceEquals(preparation, scope) || scope.IsCancelled) return;
            var current = ReferenceEquals(world, originalWorld) && world.DamageContext == context &&
                ReferenceEquals(DragonsongFight.Of(world), fight) && fight?.PhaseGeneration == phaseGeneration;
            bool complete = false;
            try
            {
                if (current && prepareFormation && (formationStarted ? liveFormation :
                    world.Party.AllMembers().Count() == 8 && world.Party.AllMembers().All(member => member.IsAlive() && member.Proxy is { Exists: true })))
                {
                    DragonsongP1KnightsMoguAi.Prepare(world, liveFormation);
                    formationStarted = true;
                }
                var positioned = formationStarted && (!prepareFormation || DragonsongP1KnightsMoguAi.PreparationReady(world, liveFormation));
                if (current && fight != null) fight.WaitingForOpeningFormation = !positioned;
                complete = current && positioned && ready(world);
            }
            catch (Exception error)
            {
                DiagnosticLog.Warn("[P1Preparation] Original preparation failed: " + error.Message);
                if (current && fixedCountdown && error is InvalidOperationException)
                {
                    CancelPreparation();
                    TimedPull(ActivateKnights);
                    return;
                }
                current = false;
            }
            // Optional shields cannot own the pull deadline. The confirmed layers
            // still settle normally, even when only part of the party was in range.
            if (current && !complete && earliestPull is { } due && world.Events.Elapsed >= due && (fixedCountdown || mixedRoom))
            {
                DiagnosticLog.Warn("[P1Preparation] Countdown ended without a confirmed full party shield; starting with observed effects.");
                CancelPreparation();
                TimedPull(ActivateKnights);
                return;
            }
            if (current && complete && (fixedCountdown || world.Events.Elapsed < deadline))
            {
                CancelPreparation();
                if (precast && fight != null)
                {
                    PreparationPending = true;
                    mechanics!.Run(() =>
                    {
                        ActivateKnights();
                        fight.WaitForOpeningCast(world, () => Pull(true), earliestPull, fixedTime: fixedCountdown);
                    });
                }
                else TimedPull(ActivateKnights);
            }
            else if (!current || world.Events.Elapsed >= deadline)
            {
                CancelPreparation();
                first?.Despawn();
                second?.Despawn();
                PreparationFailed = true;
                world.Fail("P1: party preparation did not finish; the encounter was not pulled.", freeze: true);
            }
            else world.Events.Add(.05f, Poll);
        }
        scope.Run(() => world.Events.Add(0, Poll));
    }

    private void CancelPreparation()
    {
        preparation?.Dispose();
        preparation = null;
        PreparationPending = false;
        if (preparationFight is { } fight)
        {
            fight.P1Preparing = false;
            fight.WaitingForOpeningFormation = false;
        }
        preparationFight = null;
    }
}
