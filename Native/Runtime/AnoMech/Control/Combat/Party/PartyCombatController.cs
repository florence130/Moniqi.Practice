#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

// A single driver owns prepared actions, cast bars and the per-frame budget. Encounter
// specializations supply targets and assignments without touching job or resource state.
public abstract partial class PartyCombatController
{
    private protected readonly IPartyCombatResolver resolver;
    private readonly PartyDecisionBudget budget;
    private readonly Dictionary<SimPartyNpc, float> readyAt = [];
    private readonly Dictionary<SimPartyNpc, Pending> pending = [];
    private readonly Dictionary<SimPartyNpc, (long Revision, uint Action)> completedSourceCasts = [];
    private FrameStorage? reusableFrame;

    private protected PartyCombatController(IPartyCombatResolver resolver, int ordinaryDecisionBudget)
    {
        this.resolver = resolver;
        budget = new(ordinaryDecisionBudget);
    }

    private sealed class FrameStorage
    {
        internal readonly HashSet<SimPartyNpc> Pressed = [];
        internal readonly SimPartyNpc[] Members = new SimPartyNpc[SimParty.Capacity];
    }

    private protected readonly record struct DecisionRules(bool SourceCadence, bool PrioritizeWeaves,
        bool Preparing, bool AssignedLimitBreaks, bool CheckInterrupts);
    private readonly record struct DecisionFrame(SimWorld World, float Now, HashSet<SimPartyNpc> Pressed, DecisionRules Rules);

    private protected abstract SimEnemy? SelectTarget(SimWorld world, SimPartyNpc source);
    private protected abstract RaiseScope? CurrentRaiseScope(SimWorld world);
    private protected virtual DecisionRules PrepareFrame(SimWorld world) => new(true, true, false, true, false);
    private protected virtual void PressAssignments(SimWorld world, HashSet<SimPartyNpc> pressed) { }
    private protected virtual bool HoldsOffense(SimWorld world) => false;
    private protected virtual bool UrgentSupport(SimWorld world, SimPartyNpc source, bool preparing) => false;
    private protected virtual double NextPlanOpen(SimWorld world, SimPartyNpc source) => double.MaxValue;
    private protected virtual bool TryInterrupt(SimWorld world, SimPartyNpc source, NpcCombatPreset preset) => false;
    private protected virtual PartyCastTiming Timing(SimWorld world, NpcCombatPreset preset, PartyCastPlan plan) =>
        PartyCastTiming.ForEncounter(plan);
    private protected virtual void CastStarted(SimWorld world, SimPartyNpc source, PartyCastPlan plan) { }
    private protected virtual void CastCancelled(SimWorld world, SimPartyNpc source, PartyCastPlan plan, float started, Vector3 origin) { }

    private protected bool FreeForAssignment(SimPartyNpc bot) => !pending.ContainsKey(bot) && swiftRaise?.Spell.Caster != bot;
    private protected bool ReadyForLimitBreak(SimPartyNpc bot, float now) =>
        !pending.ContainsKey(bot) && readyAt.GetValueOrDefault(bot) <= now && resolver.CanQueryOrdinaryActions(bot);
    private protected bool InterruptPending(Guid execution) => pending.Values.Any(cast => cast.Interrupt?.Execution == execution);

    public void Update(SimWorld world, bool ordinaryDecisions = true)
    {
        var now = world.Events.Elapsed;
        CancelUnavailable(world);
        var rules = PrepareFrame(world);
        if (swiftRaise != null && (CurrentRaiseScope(world) is not { CanPrepare: true } || !swiftRaise.Current(world)))
            swiftRaise = null;

        // A synchronous action response can re-enter the driver. Give a nested frame its own storage.
        var storage = reusableFrame ?? new FrameStorage();
        reusableFrame = null;
        try
        {
            PressAssignments(world, storage.Pressed);
            var members = storage.Members.AsSpan(0, world.Party.CopyNpcs(storage.Members));
            CloseOverdueBars(world, members, now);
            var frame = new DecisionFrame(world, now, storage.Pressed, rules);
            PressPriorityActions(frame, members);
            DecideOrdinaryActions(frame, members, ordinaryDecisions);
            ReportStats(world, now);
            ReportIdle(world, members, now, storage.Pressed);
        }
        finally
        {
            storage.Pressed.Clear();
            Array.Clear(storage.Members);
            reusableFrame = storage;
        }
    }
}

internal sealed class EncounterPartyCombat(IPartyCombatResolver owner, ICombatEncounter90 encounter, int ordinaryDecisionBudget)
    : PartyCombatController(owner, ordinaryDecisionBudget)
{
    private protected override SimEnemy? SelectTarget(SimWorld world, SimPartyNpc source) => encounter.PreferredTarget(source);

    private protected override RaiseScope? CurrentRaiseScope(SimWorld world) =>
        resolver is ClientCombatRuntime runtime && ReferenceEquals(runtime.RaiseEncounter90, encounter)
            ? new(encounter, 0, world.DamageContext, true) : null;
}
