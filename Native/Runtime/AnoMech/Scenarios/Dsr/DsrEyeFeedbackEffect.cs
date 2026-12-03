using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dsr;

internal sealed record DsrEyeFeedbackResult(uint ActionId, uint TargetEntityId, uint EyeEntityId, uint MaxHealth,
    uint HealthBefore, uint HealthAfter, uint Requested, uint Applied, string State, string Reason, bool NativeValidated = false);

internal sealed class DsrEyeFeedbackEffect(SimWorld world, DamageEventContext expectedContext, Func<SimEnemy?> leftEye,
    Action<DsrEyeFeedbackResult>? report = null) : IEnemyActionEffect
{
    public const bool NativeValidated = false;
    public const string Evidence = "Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight10-p4-feedback-audit.md";
    public const string CoverageGap = "Red-eye binary feedback is an observed candidate; blue-eye recovery quantum remains unsupported.";
    private bool resolved;

    public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
    {
        if (resolved) return;
        resolved = true;
        void Reject(string reason) => report?.Invoke(new(ctx.Action.ActionId, 0, 0, 0, 0, 0, 0, 0, "rejected", reason));
        var percent = ctx.Action.ActionId switch { 26815 or 26817 => 4u, 26820 => 5u, _ => 0u };
        if (percent == 0 || expectedContext.Phase != "P4Eyes" || world.DamageContext != expectedContext ||
            !world.Map.IsInInstance || !ReferenceEquals(ctx.Party, world.Party) || !ctx.Caster.IsActive ||
            !world.Children.Any(actor => ReferenceEquals(actor, ctx.Caster))) { Reject("Unsupported action, stale context or unowned source"); return; }
        var caught = hits.Distinct().Where(target => target.IsActive && ctx.Hits.Contains(target) &&
            world.Party.AllMembers().Any(member => ReferenceEquals(member, target)) &&
            target.Proxy is { Exists: true } && target.HasStatus(2775) && !target.HasStatus(2776))
            .Select(target => new DamageActorIdentity(target, target.EntityId, target.GameObjectId.Id)).ToArray();
        void Submit(int pendingFrames)
        {
            if (world.DamageContext != expectedContext || !world.Map.IsInInstance || !ctx.Caster.IsActive ||
                !world.Children.Any(actor => ReferenceEquals(actor, ctx.Caster))) { Reject("Queued feedback lost its context or source before submission"); return; }
            if (ctx.Caster is SimNpc { PacketSpawnPending: true } && pendingFrames > 0)
            {
                world.Events.Add(.05f, () => Submit(pendingFrames - 1));
                return;
            }
            if (ctx.Caster is SimNpc npc && (npc.PacketSpawnPending || npc.PacketSpawnFailed) ||
                ctx.Caster.Proxy is not { Exists: true }) { Reject("Feedback source did not finish owned native initialization"); return; }
            var eye = leftEye();
            if (eye is not { IsActive: true, BNpcBaseId: 0x3141, Proxy.Exists: true, MaxHealth: > 0, Health: > 0 } ||
                !world.Children.Any(actor => ReferenceEquals(actor, eye))) { Reject("Owned active left eye unavailable"); return; }
            var amount = (uint)((ulong)eye.MaxHealth * percent / 100);
            foreach (var identity in caught)
            {
                var target = identity.Actor;
                if (!target.IsActive || target.Proxy is not { Exists: true } proxy ||
                    proxy.EntityId != identity.EntityId || proxy.GameObjectId.Id != identity.GameObjectId ||
                    !world.Party.AllMembers().Any(member => ReferenceEquals(member, target))) continue;
                var before = eye.Health;
                var applied = eye.ApplyDamage(amount, ctx.Action.ActionId, "Observed red-eye binary feedback candidate", source: ctx.Caster);
                var after = eye.Health;
                var matches = after <= before && before - after == applied;
                report?.Invoke(new(ctx.Action.ActionId, identity.EntityId, eye.EntityId, eye.MaxHealth,
                    before, after, amount, matches ? applied : 0,
                    !matches ? "readback-mismatch" : applied == amount ? "applied" : applied > 0 ? "partial" : "not-applied",
                    "Fixed binary mechanic resource change; separate from ordinary damage; no retry"));
            }
        }
        Submit(40);
    }
}
