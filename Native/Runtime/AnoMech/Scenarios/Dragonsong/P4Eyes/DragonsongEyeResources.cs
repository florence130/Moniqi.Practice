using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

internal sealed record EyeFeedbackReceipt(Guid ExecutionId, uint ActionId, uint TargetEntityId,
    uint EyeEntityId, uint Requested, uint Applied, string State, bool NativeValidated = false);

internal sealed class DragonsongEyeResources(SimWorld world, Func<SimEnemy?> leftEye, Func<SimEnemy?> rightEye)
{
    private sealed record Pending(uint ActionId, ActionActorSnapshot Caster, long CastRevision,
        ActionActorSnapshot Eye, IReadOnlyList<ActionActorSnapshot> Red, IReadOnlyList<ActionActorSnapshot> Blue);

    private readonly DragonsongFight? fight = DragonsongFight.Of(world);
    private readonly int generation = DragonsongFight.Of(world)?.PhaseGeneration ?? -1;
    private readonly DamageEventContext context = world.DamageContext;
    private readonly Dictionary<Guid, Pending> pending = [];
    private readonly HashSet<Guid> seen = [];
    private readonly List<EyeFeedbackReceipt> receipts = [];
    private bool retired;
    private DamageApplied? feedbackDefeat;

    internal IReadOnlyList<EyeFeedbackReceipt> Receipts => receipts;
    private bool Current => !retired && world.Map.IsInInstance && fight is { Phase: "P4" }
        && ReferenceEquals(world.Numbers, fight) && fight.PhaseGeneration == generation && world.DamageContext == context;
    private bool Owned(ActionActorSnapshot actor) => actor.IsCurrent
        && (world.Children.Any(a => ReferenceEquals(a, actor.Actor))
            || world.Party.AllMembers().Any(a => ReferenceEquals(a, actor.Actor)));

    internal void Resolve(ActionResolved resolved)
    {
        if (!Current || resolved.Action.ActionId is not (26815 or 26817 or 26820 or 26813)
            || resolved.ExecutionId is not { } execution || seen.Contains(execution)
            || resolved.CasterSnapshot is not { } caster || !ReferenceEquals(caster.Actor, resolved.Caster)
            || !Owned(caster) || resolved.CasterRevision is not { } revision
            || resolved.Caster.Casting.Revision != revision
            || resolved.TargetSnapshots is null
            || leftEye() is not { BNpcBaseId: BNpcBaseId.LeftEye } eye
            || ActionActorSnapshot.Capture(eye) is not { } eyeSnapshot || !Owned(eyeSnapshot)) return;
        seen.Add(execution);
        var targets = resolved.TargetSnapshots.Where(s => resolved.Hits.Any(h => ReferenceEquals(h, s.Actor))
            && world.Party.AllMembers().Any(m => ReferenceEquals(m, s.Actor))).DistinctBy(s => s.Actor).ToArray();
        pending.Add(execution, new(resolved.Action.ActionId, caster, revision, eyeSnapshot,
            targets.Where(s => s.Statuses.Contains(StatusId.Clawbound) && !s.Statuses.Contains(StatusId.Fangbound)).ToArray(),
            targets.Where(s => s.Statuses.Contains(StatusId.Fangbound) && !s.Statuses.Contains(StatusId.Clawbound)).ToArray()));
    }

    internal void Release(ActionReleased released)
    {
        if (!pending.Remove(released.ExecutionId, out var hit)) return;
        if (!Current || released.Sequence == 0 || hit.ActionId != released.Action.ActionId
            || !ReferenceEquals(hit.Caster.Actor, released.Caster) || !Owned(hit.Caster)
            || released.Caster.Casting.Revision != hit.CastRevision
            || !Owned(hit.Eye) || !ReferenceEquals(leftEye(), hit.Eye.Actor)) return;
        var eye = (SimEnemy)hit.Eye.Actor;
        var percent = hit.ActionId switch { 26815 or 26817 => 4u, 26820 => 5u, _ => 0u };
        foreach (var target in hit.Red.Where(Owned))
        {
            if (percent == 0)
            {
                receipts.Add(new(released.ExecutionId, hit.ActionId, target.EntityId, eye.EntityId, 0, 0, "unresolved-red-quantum"));
                continue;
            }
            var amount = (uint)((ulong)eye.MaxHealth * percent / 100);
            var before = eye.Health;
            var applied = eye.ApplyDamage(amount, hit.ActionId, "Fixed red-eye mechanic feedback", released.Caster, released.ExecutionId);
            var after = eye.Health;
            if (after == 0 && before > 0 && applied == before)
                feedbackDefeat = new(released.ExecutionId, hit.ActionId,
                    new(hit.Caster.Actor, hit.Caster.EntityId, hit.Caster.GameObjectId),
                    new(eye, hit.Eye.EntityId, hit.Eye.GameObjectId), before, after, applied, [], context);
            receipts.Add(new(released.ExecutionId, hit.ActionId, target.EntityId, eye.EntityId, amount, applied,
                after > before || before - after != applied ? "readback-mismatch" : applied == amount ? "applied" : "clamped"));
        }
        foreach (var target in hit.Blue.Where(Owned))
            receipts.Add(new(released.ExecutionId, hit.ActionId, target.EntityId, rightEye()?.EntityId ?? 0, 0, 0, "unresolved-blue-quantum"));
    }

    internal bool ConsumeDefeat(DamageApplied damage)
    {
        if (!Current || feedbackDefeat is not { } expected || damage.Context != context
            || damage.ExecutionId != expected.ExecutionId || damage.ActionId != expected.ActionId
            || damage.Source != expected.Source || damage.Target != expected.Target
            || damage.HealthBefore != expected.HealthBefore || damage.HealthAfter != 0 || damage.ActualDelta != expected.ActualDelta) return false;
        feedbackDefeat = null;
        return true;
    }

    internal void Retire()
    {
        retired = true;
        feedbackDefeat = null;
        pending.Clear();
    }
}
