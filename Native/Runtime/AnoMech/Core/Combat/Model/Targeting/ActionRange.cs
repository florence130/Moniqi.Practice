#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal IReadOnlyList<CombatActorToken> ReachableHostileTargets(CombatActorToken primary,
        IReadOnlyList<CombatActorToken> candidates, CombatJobActionMetadata metadata)
        => ReachableHostileTargets(primary, candidates, metadata, out _);

    internal IReadOnlyList<CombatActorToken> ReachableHostileTargets(CombatActorToken primary,
        IReadOnlyList<CombatActorToken> candidates, CombatJobActionMetadata metadata, out string reason)
    {
        reason = "The primary target or its caster is unavailable.";
        if (candidates.Count == 0 || candidates[0] != primary ||
            !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true })
            return [];
        bool Reachable(CombatActorToken token, out string rejection)
        {
            if (token.WorldId != source.WorldId || token.Generation != source.Generation)
                rejection = "Target belongs to another world or generation.";
            else if (!transport.TryRead(token, out var target, out rejection) || target == null)
                return false;
            else if (!target.Alive)
                rejection = "Target is dead.";
            else if (!target.Targetable)
                rejection = "Target is untargetable.";
            else if (target.Hostile == caster.Hostile)
                rejection = "Target is friendly.";
            else if (!WithinActionRange(caster, target, metadata, primary, true))
                rejection = "Target is outside action range.";
            else
            {
                rejection = string.Empty;
                return true;
            }
            return false;
        }
        if (!Reachable(primary, out reason))
            return [];
        return candidates.Count == 1 ? candidates : candidates.Take(1).Concat(candidates.Skip(1).Where(t => Reachable(t, out _))).ToArray();
    }

    private bool WithinActionRange(CombatActorState caster, CombatActorState target, CombatJobActionMetadata metadata,
        CombatActorToken primary, bool hostile)
    {
        if (!hostile || target.Token == primary)
            return InCastRange(caster, target, metadata);
        var policy = DirectTargets;
        if (policy.UseEffectGeometry &&
            Player.PlayerTargeting.EffectArea(metadata) is { Active: true } area)
            return transport.TryRead(primary, out var origin, out _) && origin is { Alive: true, Targetable: true } &&
                area.Hits(caster.Position, caster.Rotation, area.SelfCentred && !metadata.CanTargetHostile ? caster.Position : origin.Position,
                    target.Position, target.HitboxRadius, caster.HitboxRadius);
        if ((policy.ReleaseArea || profile.Level == 100 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true }) &&
            metadata.EffectRange > 0 && Natives.Data.Action(metadata.ActionId) is { } sheet)
            return transport.TryRead(primary, out var selected, out _) && selected is { Alive: true, Targetable: true } &&
                Player.PlayerTargeting.SecondaryHit(metadata.CastType, metadata.EffectRange, sheet.XAxisModifier, metadata.Range == 0,
                    caster.Position, caster.Rotation, selected.Position, target.Position, target.HitboxRadius);
        if (policy.PlannedArea &&
            metadata is { CastType: 2, CanTargetHostile: true, CanTargetSelf: false, EffectRange: > 0 })
            return transport.TryRead(primary, out var center, out _) && center is { Alive: true, Targetable: true } &&
                System.Numerics.Vector3.Distance(center.Position, target.Position) <= metadata.EffectRange + target.HitboxRadius;
        return InCastRange(caster, target, metadata);
    }

    private static bool InCastRange(CombatActorState caster, CombatActorState target, CombatJobActionMetadata metadata) =>
        System.Numerics.Vector3.Distance(caster.Position, target.Position) <=
        metadata.EffectiveRange + caster.HitboxRadius + target.HitboxRadius;
}
