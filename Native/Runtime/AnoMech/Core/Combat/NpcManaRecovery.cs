using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record NpcManaChange(Guid ExecutionId, uint ActionId, uint StatusId, double At, uint Amount, bool NativeValidated = false);
public sealed record NpcManaRecoverySchedule(double AppliedAt, double ExpiresAt, double ReadyAt, double PhaseOrigin, IReadOnlyList<NpcManaChange> Changes);

public sealed class NpcManaRecovery
{
    public const uint ActionId = 7562, StatusId = 1204;
    public const string Evidence = "Sources/Combat/NPC-MANA-RECOVERY.md";
    private readonly HashSet<Guid> released = new();
    private readonly Queue<NpcManaChange> pending = new();
    public double ReadyAt { get; private set; }

    public bool TryConfirmRelease(Guid executionId, uint jobId, int level, double releasedAt,
        double phaseOrigin, out NpcManaRecoverySchedule? schedule)
    {
        schedule = null;
        if (executionId == Guid.Empty || released.Contains(executionId) || jobId is not (24 or 28) || level != 90 ||
            !double.IsFinite(releasedAt) || releasedAt < 0 || releasedAt < ReadyAt || !double.IsFinite(phaseOrigin)) return false;
        var applied = releasedAt + .623;
        var expires = applied + 21;
        var first = phaseOrigin + (Math.Floor((applied - phaseOrigin) / 3) + 1) * 3;
        if (first > applied + 3 || first <= applied) return false;
        var changes = new List<NpcManaChange>();
        for (var i = 0; i < 7; i++)
        {
            var at = first + i * 3;
            if (at > expires) break;
            changes.Add(new(executionId, ActionId, StatusId, at, 550));
        }
        released.Add(executionId);
        ReadyAt = releasedAt + 60;
        foreach (var change in changes) pending.Enqueue(change);
        schedule = new(applied, expires, ReadyAt, phaseOrigin, changes.AsReadOnly());
        return true;
    }

    public IReadOnlyList<NpcManaChange> DrainDue(double now)
    {
        var due = new List<NpcManaChange>();
        if (!double.IsFinite(now)) return due;
        while (pending.TryPeek(out var change) && change.At <= now) due.Add(pending.Dequeue());
        return due;
    }

    public void CancelPending() => pending.Clear();

    public void Reset() { ReadyAt = 0; released.Clear(); pending.Clear(); }
}


