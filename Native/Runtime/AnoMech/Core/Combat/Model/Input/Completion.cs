#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal Func<string, bool>? InputContextCurrent { get; set; }

    public bool CompleteInput(string sequence)
    {
        Guard();
        if (!IsInputCurrent(sequence))
        {
            CancelInput(sequence);
            return false;
        }
        return pendingManual.TryGetValue(sequence, out var held) ? ReleaseManual(sequence, held) : CompletePendingInput(sequence);
    }

    private bool CompletePendingInput(string sequence)
    {
        if (cancelledInputs.Contains(sequence))
            return false;
        if (SeraphismInput100(sequence))
        {
            if (!pendingInputs.Contains(sequence))
                return nativeInputGlobals.ContainsKey(sequence);
            if (!CanReleaseSeraphism())
            {
                CancelInput(sequence);
                return false;
            }
        }
        if (!pendingInputs.Remove(sequence))
            return sequences.TryGetValue(sequence, out var input) && input.Accepted;
        if (!PrepareRelease(sequence) || !ReleaseDirectMarker(sequence))
            return false;
        if (enemyAreaInputs.Contains(sequence))
            return SyncReleasedState();
        if (!ReleaseConversion(sequence))
            return false;
        if (conditionalInputs.ContainsKey(sequence))
        {
            statusInputs.Remove(sequence);
            return SyncReleasedState();
        }
        if (!ReleaseGroundPop(sequence) || !DrainInputEvents(sequence))
            return false;
        if (utilityInputs.TryGetValue(sequence, out var utility) && utility.Action == 7571)
            statusInputs.Remove(sequence);
        if (statusInputs.Remove(sequence, out var status) && !releasedSequences.Contains(sequence))
        {
            if (QueuePercentBarrier(sequence, status.Action, status.Target))
                return SyncReleasedState();
            if (!ReleaseStatusInput(sequence, status.Action, status.Target))
                return false;
        }
        SynchronizeJobState();
        return true;
    }

    private bool SyncReleasedState()
    {
        SynchronizeJobState();
        return !Faulted;
    }

    // Only these Iaijutsu grant a return at cast confirmation independently of impact.
    internal bool GrantsKaeshiOnCompletion(uint action) => job == "SAM" && action is 7487 or 7488 or 36965 or 36966;

    private bool PrepareRelease(string sequence)
    {
        if (UsesCollective) BeginCollective(sequence);
        CaptureProtectionRecipients(sequence);
        CaptureRaisePosition(sequence);
        if (ManualTargeting && job == "MCH")
            BeginOrEndFlamethrower(sequence);
        if (SamuraiRecovery90)
            ObserveSamuraiAction(sequence);
        if (painterCastInputs.Remove(sequence))
        {
            ReadState(dispatch(new
            {
                op = "settlePainterCast",
                id,
                sequence
            }));
            if (Faulted)
                return false;
        }
        ConfirmDirectTargets(sequence);
        // A completed cast can unlock the next action before impact. Project generated resources only.
        var completed = directTargetSnapshots.TryGetValue(sequence, out var direct)
            // SAM's iaiConfirm grants the return on cast completion, before the damage application.
            ? (direct.Confirmed && direct.Targets.Count > 0) ||
              GrantsKaeshiOnCompletion(direct.Action)
            : ManualTargeting || JobRotationProfile == CombatJobActionPolicy.Pictomancer100 ||
              job is "VPR" or "RPR" or "BLM" or "SAM" || job == "PCT" && profile.Level == 90;
        if (completed)
            completedSourceInputs.Add(sequence);
        return true;
    }

    private bool ReleaseConversion(string sequence)
    {
        // A delayed acknowledgement can arrive after impact. Convert before draining queued healing.
        if (!petCommandInputs.ContainsKey(sequence) && !pepsisInputs.ContainsKey(sequence))
            return true;
        return !statusInputs.Remove(sequence, out var early) || ReleaseStatusInput(sequence, early.Action, early.Target);
    }

    private bool ReleaseGroundPop(string sequence)
    {
        if (!statusInputs.TryGetValue(sequence, out var derived) ||
            CombatGroundEffectRules.Embedded.Pop(job, derived.Action, profile.Level) == null)
            return true;
        statusInputs.Remove(sequence);
        return ReleaseStatusInput(sequence, derived.Action, derived.Target);
    }

    private bool DrainInputEvents(string sequence)
    {
        // Deliver can enqueue more events. Keep this release limited to the original matching batch.
        if (pendingEvents.Count == 0)
            return true;
        foreach (var emitted in pendingEvents.Where(item => Origin(item) == sequence).ToArray())
        {
            pendingEvents.Remove(emitted);
            Deliver(emitted);
            if (Faulted)
                return false;
        }
        FlushStellarResponse();
        return !Faulted;
    }
}
