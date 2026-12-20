using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal bool SourceOwnsP6Healing { get; set; }
    private readonly Dictionary<Guid, (int Generation, Core.Game.DamageEventContext Context)> observedP6AkhMorns = [];

    internal (float At, IncomingHit Hit)? P6InterludeRecovery(SimWorld world)
    {
        if (!SourceOwnsP6Healing || !SourceOwnsActions || phase != "P6" || !ReferenceEquals(Of(world), this)) return null;
        var now = world.Events.Elapsed;
        var final = AlternativeEndRecovery is { } end && end.At > now ? AlternativeEndRecovery : null;
        if (Progression is not { IsCurrent: true, Defeated: true, Failed: false } twins) return final;

        // Both raidwides move with the last dragon's defeat. Waiting for the
        // reference pull's healing slots can leave the party at Touchdown HP.
        var eyes = twins.DefeatedAt + DragonsongP6TouchdownScenario.InterludeAfterLastKill;
        var resentment = eyes + DragonsongActions.Resentment.Timing.DamageDelay;
        if (resentment > now && DragonsongNumbers.Unmitigated(phase, DragonsongConstants.ActionId.Resentment) is { } burst)
            return (resentment, burst);
        var shockwave = eyes + (DragonsongP6State.ShockwaveAt - DragonsongP6State.EyesMoveAt)
            + DragonsongActions.ShockwaveP7.Timing.DamageDelay;
        if (shockwave > now && DragonsongNumbers.Unmitigated(phase, DragonsongConstants.ActionId.ShockwaveP7) is { } shock)
            return (shockwave, shock);
        return final;
    }

    internal bool TryObserveP6AkhMorn(SimWorld world, float within, out SimEnemy? caster, out float remaining)
    {
        caster = null;
        remaining = float.NaN;
        if (!SourceOwnsP6Healing || !SourceOwnsActions || phase != "P6" || !ReferenceEquals(Of(world), this) || within <= 0) return false;
        var originals = world.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6 && e.IsAlive()).Take(2).ToArray();
        if (originals.Length != 1) return false;
        var dragon = originals[0];
        var cast = dragon.Casting;
        if (dragon.PacketSpawnPending || dragon.PacketSpawnFailed || cast.ActionId != 27974 || cast.ActionExecutionId == null ||
            dragon.Proxy is not { Exists: true, IsCasting: true, TotalCastTime: > 0 } proxy ||
            proxy.EntityId != dragon.EntityId || proxy.CastActionId != cast.ActionId ||
            !float.IsFinite(proxy.TotalCastTime) || !float.IsFinite(proxy.CurrentCastTime) || proxy.CurrentCastTime < 0) return false;
        remaining = proxy.TotalCastTime - proxy.CurrentCastTime;
        if (!float.IsFinite(remaining) || remaining <= 0 || remaining > within) return false;
        var execution = cast.ActionExecutionId.Value;
        if (!observedP6AkhMorns.TryGetValue(execution, out var identity))
            observedP6AkhMorns.Add(execution, identity = (PhaseGeneration, world.DamageContext));
        if (identity.Generation != PhaseGeneration || identity.Context != world.DamageContext) return false;
        caster = dragon;
        return true;
    }

    internal Func<bool> RetainP6AkhMorn(SimWorld world, SimEnemy caster)
    {
        var snapshot = Core.Game.ActionActorSnapshot.Capture(caster);
        var revision = caster.Casting.Revision;
        var execution = caster.Casting.ActionExecutionId;
        var generation = PhaseGeneration;
        var context = world.DamageContext;
        return () => snapshot is { IsCurrent: true } && PhaseGeneration == generation && world.DamageContext == context &&
            caster.Casting.Revision == revision && caster.Casting.ActionExecutionId == execution &&
            TryObserveP6AkhMorn(world, float.PositiveInfinity, out var observed, out _) && ReferenceEquals(observed, caster);
    }

}
