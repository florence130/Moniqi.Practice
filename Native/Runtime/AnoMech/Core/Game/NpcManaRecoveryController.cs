using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Game;

public sealed record NpcManaRecoveryResult(Guid ExecutionId, uint EntityId, uint ActionId, uint StatusId,
    uint MpBefore, uint MpAfter, uint Expected, uint Applied, double At, string State, bool NativeValidated = false, double? PhaseOrigin = null, double? AppliedAt = null, double? ExpiresAt = null, double? ReadyAt = null);

public sealed class NpcManaRecoveryController(SimWorld world, Func<SimPartyNpc, bool> canAct) : IDisposable
{
    private sealed class ActorState(double phase)
    {
        public readonly NpcManaRecovery Recovery = new();
        public readonly double Phase = phase;
        public SimStatus? Status;
        public bool Pending;
        public bool AwaitingStatus;
        public bool RecoveryUnavailable;
        public Guid Execution;
        public double BusyUntil;
    }
    private readonly Dictionary<SimPartyNpc, ActorState> actors = new();
    private readonly List<NpcManaRecoveryResult> results = new();
    private bool disposed;
    public IReadOnlyList<NpcManaRecoveryResult> Results => results.AsReadOnly();
    public bool IsBusy(SimPartyNpc bot) => actors.TryGetValue(bot, out var state) &&
        (state.Pending || world.Events.Elapsed < state.BusyUntil);
    private bool Owned(SimPartyNpc bot) => !disposed && bot.IsActive && bot.Proxy is { Exists: true } &&
        world.Party.AllMembers().Any(member => ReferenceEquals(member, bot));
    private void Record(SimPartyNpc bot, Guid id, uint before, uint after, uint expected, uint applied, string state, NpcManaRecoverySchedule? schedule = null)
    {
        results.Add(new(id, bot.EntityId, 7562, 1204, before, after, expected, applied, world.Events.Elapsed, state, PhaseOrigin: schedule?.PhaseOrigin, AppliedAt: schedule?.AppliedAt, ExpiresAt: schedule?.ExpiresAt, ReadyAt: schedule?.ReadyAt));
        if (results.Count > 64) results.RemoveAt(0);
    }
    public void Tick()
    {
        if (disposed) return;
        foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>().ToArray())
        {
            if (!Owned(bot) || bot.ClassJob is not (24 or 28) || !NpcCombatPresets.TryGet(bot.ClassJob, out _)) continue;
            if (!actors.TryGetValue(bot, out var state)) actors[bot] = state = new(world.Rng.NextDouble() * 3);
            if (bot.Dead || (!state.AwaitingStatus && state.Status != null && !state.Status.IsActive))
            {
                state.Recovery.CancelPending(); state.Status?.Despawn(); state.Status = null;
            }
            foreach (var change in state.Recovery.DrainDue(world.Events.Elapsed))
            {
                var before = bot.Proxy!.Mana;
                if (bot.Dead || state.Status?.IsActive != true)
                { Record(bot, change.ExecutionId, before, before, change.Amount, 0, "cancelled-status-unavailable"); continue; }
                var applied = bot.RestoreMana(change.Amount); var after = bot.Proxy.Mana;
                Record(bot, change.ExecutionId, before, after, change.Amount, applied,
                    after >= before && after-before == applied ? "applied" : "readback-mismatch");
            }
            if (state.RecoveryUnavailable || !bot.AiEnabled || bot.Dead || bot.ActionsLocked || bot.Casting.IsBusy || world.Party.IsUsingLimitBreak(bot) || IsBusy(bot) ||
                bot.ActiveStatuses.Any(status => status.StatusId == 1204) || bot.Proxy!.Mana > 7000 || world.Events.Elapsed < state.Recovery.ReadyAt || !canAct(bot)) continue;
            var execution = Guid.NewGuid(); state.Execution = execution; state.Pending = true;
            world.Party.Act(bot, new EnemyAction(7562)
            {
                Cast = new() { CastSecondsOverride = 0 },
                PrepareExternalResponse = context => context.RegisterExternalResponse(() =>
                {
                    if (!Owned(bot) || !state.Pending || state.Execution != execution) return EnemyActionResponseDisposition.Owned;
                    state.Pending = false;
                    if (!bot.AiEnabled || bot.Dead || bot.ActionsLocked) return EnemyActionResponseDisposition.Owned;
                    var before = bot.Proxy!.Mana;
                    uint sequence;
                    try
                    {
                        sequence = bot.Casting.NativeActionEffect(7562, .6f, 7562, 0, ActionType.Action, 0,
                            animationTargetId: bot.GameObjectId, targets: [new(bot.GameObjectId,
                                [ActionEffectEntry.StatusGain(1204, 0), ActionEffectEntry.ActionMarker(7562)])]);
                    }
                    catch (Exception error)
                    {
                        state.RecoveryUnavailable = true; state.Recovery.CancelPending();
                        Record(bot,execution,before,before,0,0,"release-uncertain");
                        DiagnosticLog.Warn("[NpcManaRecovery] Native release is uncertain; further recovery actions disabled for this NPC: " + error);
                        return EnemyActionResponseDisposition.Uncertain;
                    }
                    if (sequence == 0)
                    {
                        state.RecoveryUnavailable = true; state.Recovery.CancelPending();
                        Record(bot,execution,before,before,0,0,"release-unconfirmed");
                        return EnemyActionResponseDisposition.Uncertain;
                    }
                    if (!state.Recovery.TryConfirmRelease(execution, bot.ClassJob, 90, world.Events.Elapsed, state.Phase, out var plan))
                    {
                        state.RecoveryUnavailable = true; state.Recovery.CancelPending();
                        Record(bot,execution,before,before,0,0,"release-uncertain-schedule");
                        return EnemyActionResponseDisposition.Uncertain;
                    }
                    state.BusyUntil = world.Events.Elapsed + .6; state.AwaitingStatus = true;
                    Record(bot,execution,before,before,0,0,"released",plan);
                    world.Events.Add((float)(plan!.AppliedAt-world.Events.Elapsed), () =>
                    {
                        if (!Owned(bot) || state.Execution != execution) return;
                        state.AwaitingStatus = false;
                        if (bot.Dead) { state.Recovery.CancelPending(); return; }
                        state.Status = bot.AddStatus(1204, 21, sourceObject: bot.GameObjectId, broadcastAddEvent: false);
                    });
                    return EnemyActionResponseDisposition.Owned;
                })
            }, bot);
        }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var state in actors.Values) { state.Recovery.CancelPending(); state.Status?.Despawn(); state.Pending = false; }
    }
}



