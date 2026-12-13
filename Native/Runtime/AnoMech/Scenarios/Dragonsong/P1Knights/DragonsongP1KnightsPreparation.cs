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
    private EventScheduler.Scope? preparation;
    private DragonsongFight? preparationFight;
    internal bool CountdownEnabled { get; set; }
    internal float? StartedAt { get; private set; }
    internal bool PreparationPending { get; private set; }
    internal bool PreparationFailed { get; private set; }
    internal const float PreparationTimeout = 20f;

    internal void ConfigurePreparation(Func<SimWorld, bool>? ready, bool prepareFormation = false, bool precast = false)
    {
        nextPrecast = precast;
        nextPreparation = ready;
        nextPrepareFormation = prepareFormation;
    }

    private void StartAfterPreparation(int? selectedAi)
    {
        var precast = nextPrecast;
        nextPrecast = false;
        var ready = nextPreparation;
        var prepareFormation = nextPrepareFormation;
        nextPreparation = null;
        nextPrepareFormation = false;
        CancelPreparation();
        StartedAt = null;
        PreparationFailed = false;
        float? earliestPull = CountdownEnabled ? DragonsongPullCountdown.Start(world) : null;
        void Pull(bool actorsReady)
        {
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
                mechanics!.Run(() => DragonsongPullCountdown.WaitForPull(world, due, spawn, () => Pull(true)));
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
            return;
        }
        mechanics!.Run(() => SpawnKnights(false));
        var first = adelphel;
        var second = grinnaux;
        void ActivateKnights()
        {
            ActivateOpeningBoss(first);
            ActivateOpeningBoss(second);
            FinishSpawn();
        }
        var originalWorld = world;
        var context = world.DamageContext;
        var fight = DragonsongFight.Of(world);
        var phaseGeneration = fight?.PhaseGeneration;
        preparationFight = fight;
        preparation = world.Events.CreateScope();
        var scope = preparation;
        var deadline = world.Events.Elapsed + PreparationTimeout;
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
                if (current && !formationStarted && world.Party.AllMembers().Count() == 8 &&
                    world.Party.AllMembers().All(member => member.IsAlive() && member.Proxy is { Exists: true }))
                {
                    DragonsongP1KnightsMoguAi.Prepare(world);
                    formationStarted = true;
                }
                var positioned = formationStarted && (!prepareFormation || DragonsongP1KnightsMoguAi.PreparationReady(world));
                if (current && fight != null) fight.WaitingForOpeningFormation = !positioned;
                complete = current && positioned && ready(world);
            }
            catch (Exception error)
            {
                DiagnosticLog.Warn("[P1Preparation] Original preparation failed: " + error.Message);
                current = false;
            }
            if (current && complete && world.Events.Elapsed < deadline)
            {
                CancelPreparation();
                if (precast && fight != null)
                {
                    PreparationPending = true;
                    mechanics!.Run(() =>
                    {
                        ActivateKnights();
                        fight.WaitForOpeningCast(world, () => Pull(true), earliestPull);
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
