#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// Lifetime: one actor/model in one pull. The short native sequence is only a
// response address. A model's monotonic press key owns the actual application.
internal sealed class ManualActionSeat
{
    private readonly ManualActionQueue queue = new();
    private readonly Queue<ushort> order = new();
    private readonly Dictionary<ushort, PlayerAction> issued = [];
    internal bool HasPending => queue.HasPending;
    internal bool HasCommittedRelease(uint action, ulong target, bool selfOnly) => queue.HasCommittedRelease(action, target, selfOnly);
    internal bool Contains(ushort sequence) => queue.Contains(sequence);
    internal bool Matches(PlayerAction action) => queue.Matches(action);
    internal bool Reserved(ushort sequence) => issued.ContainsKey(sequence) || queue.Contains(sequence);

    internal bool Observe(PlayerAction action, out ushort expired)
    {
        expired = 0;
        var sequence = action.SourceSequence;
        if (sequence == 0 || queue.Contains(sequence)) return false;
        if (issued.TryGetValue(sequence, out var previous))
        {
            if (!SameRequest(previous, action)) Decline(action, "conflicting response address");
            return false;
        }
        if (order.Count >= 256) issued.Remove(expired = order.Dequeue());
        issued.Add(sequence, action);
        order.Enqueue(sequence);
        return true;
    }

    // Cast completion may omit the original point. A different point must never
    // redirect an issued action or consume a different pending cast.
    internal static bool SameRequest(PlayerAction issued, PlayerAction response) =>
        issued.SourceSequence == response.SourceSequence && issued.ActionType == response.ActionType &&
        issued.ActionId == response.ActionId && issued.TargetId == response.TargetId &&
        (response.GroundPosition == null || issued.GroundPosition == response.GroundPosition);

    internal bool MatchesIssued(PlayerAction action) =>
        issued.TryGetValue(action.SourceSequence, out var prior) && SameRequest(prior, action);

    // Both level contracts resolve the original button, range, ground and cast
    // requirements here. Only the encounter can admit a countdown target.
    internal ManualCombatInput? Prepare(SimWorld world, OwnedWorldCombatTransport transport,
        SimCharacter actor, CombatJobModelBridge model, PlayerAction action, ManualActionQueue.Retry? retry,
        Func<uint, CombatJobActionMetadata?> metadata, IEnumerable<SimCharacter> candidates,
        Func<CombatJobModelAction, IEnumerable<SimEnemy>> enemies, Func<CombatJobModelAction, SimEnemy?>? opener,
        Action<ManualActionQueue.Retry, PlayerAction?> resume, out string? failure)
    {
        failure = null;
        if (!actor.IsAlive() || actor.ActionsLocked || actor.ResurrectionActionLocked || model.Faulted)
            failure = "source unavailable";
        else if (model.SelectManualAction(action.ActionId, retry) is not { } skill)
            failure = retry == null ? "button unavailable" : "queued replacement no longer available";
        else if (action.ActionId is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics &&
            action.Step != PlayerActionStep.Resolved)
            failure = "unexpected cast for instant tactics";
        else if (!CombatCastMovement.HasRequiredBar(action, skill.CastSeconds))
            failure = "missing cast bar";
        else if ((action.ActionId is >= 45960 and <= 45962 ? model.NativeMetadata(action.ActionId) : metadata(skill.ActionId)) is not { } row)
            failure = "missing action metadata";
        else if (model.IsSelectedLeyLines(skill, row) &&
                 (action.TargetId != CombatDsrLeyLinesRules.GroundTarget || action.GroundPosition is not { } point ||
                  Natives.PlayerInput is not IPlayerGroundActionReadback read ||
                  !read.TryGetGroundAction(action.SourceSequence, skill.ActionId, out var issued) || issued != point))
            failure = "missing accepted field location";
        else
        {
            var precast = opener?.Invoke(skill);
            var requested = PlayerTargeting.FindSelected(precast == null ? candidates : candidates.Append(precast), action.TargetId);
            // Seraphism's replacement shares the base model action. Validate the issued button.
            var resolved = action.ActionId == CombatJobModelBridge.SeraphismTactics &&
                action.TargetId is not (0 or CombatPlannedNativeInput.GroundTarget) && !ReferenceEquals(actor, requested)
                ? null : ManualCombatInput.ResolveTarget(model, actor, skill, row, requested,
                PlayerTargeting.MissingSelection(action.TargetId), action.GroundPosition, precast, retry);
            if (resolved is not { } target)
                failure = "invalid target or ground position";
            else if (retry is { } held && !ReferenceEquals(held.Target, target.Actor))
                failure = "queued target replaced";
            else if (skill.Ready)
            {
                var input = ManualCombatInput.Prepare(transport, model, actor, target, skill, row, action.ActionId,
                    world.Party.AllMembers(), enemies(skill), precast != null, retry);
                if (input != null)
                {
                    if (retry is { } queued)
                    {
                        var waited = world.Events.CombatElapsed - queued.QueuedAt;
                        DiagnosticLog.Debug($"[PracticeQueue] sequence={action.SourceSequence} button={action.ActionId} action={skill.ActionId} step={action.Step} " +
                            $"readyMs={waited * 1000:F0} expectedMs={queued.InitialDelay * 1000:F0} overrunMs={(waited - queued.InitialDelay) * 1000:F0}");
                    }
                    return input;
                }
                failure = "no eligible effect recipients";
            }
            else if (!queue.Hold(world, action, actor, target.Actor, skill, retry, resume))
                failure = "queue window expired or request superseded";
        }
        if (failure != null) Decline(action, failure);
        return null;
    }

    internal static void Decline(PlayerAction action, string reason) =>
        DiagnosticLog.Info($"[PlayerInput] sequence={action.SourceSequence} button={action.ActionId} target={action.TargetId:X} step={action.Step} declined={reason}");

    internal bool TryCommit(PlayerAction action) => queue.TryCommit(action);
    internal void Cancel(PlayerAction action) => queue.Cancel(action);
    internal void EnterEncounter() => queue.EnterEncounter();
    internal void Clear()
    {
        queue.Clear();
        issued.Clear();
        order.Clear();
    }
}
