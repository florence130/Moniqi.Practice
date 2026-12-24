using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong.P45Rescue;

public sealed partial class DragonsongP45RescueScenario
{
    private bool initialSpearObserved;
    private SimStatus? impalement;

    internal readonly record struct RescueForecast(SimEnemy Ally, float PureIn)
    {
        internal bool Critical => Ally.Health <= .30m * Ally.MaxHealth;
        internal bool UnderFire => Ally.HasStatus(2977);
        // The final three Shockwaves can land around the Pure of Heart snapshot.
        // This is only a decision margin. All four hits still settle independently.
        internal bool Exposed => UnderFire && Ally.Health <=
            (CombatDsrRescueRules.Embedded.PureOfHeartTargetNominal + 3 * CombatDsrRescueRules.Embedded.ShockwaveTargetNominal) *
            (1m + (decimal)IncomingDamage.Variance);
        internal bool Emergency => Critical || PureIn <= 4 && Exposed;
        internal bool ReserveBenediction => UnderFire && PureIn <= 5;
    }

    internal RescueForecast? ForecastRescue()
    {
        if (!healthGated || failed || rescued || DragonsongFight.Of(world)?.RescueRecipient is not
                { IsCurrent: true, Actor: SimEnemy { Targetable: true, Health: > 0, MaxHealth: > 0 } ally } ||
            !ally.IsAlive() || ally.HasStatus(2978)) return null;
        var remaining = float.PositiveInfinity;
        if (charibert is { Casting.ActionId: DragonsongConstants.ActionId.PureOfHeart,
                Proxy: { Exists: true, IsCasting: true, TotalCastTime: > 0, CastActionId: DragonsongConstants.ActionId.PureOfHeart } cast } &&
            charibert.IsAlive() && cast.EntityId == charibert.EntityId &&
            cast.TotalCastTime - cast.CurrentCastTime is > 0 and var time) remaining = time;
        return new(ally, remaining);
    }

    private void ObserveInitialSpear(ActionReleased release)
    {
        if (!healthGated || initialSpearObserved || release.Sequence == 0 || !ReferenceEquals(release.Caster, zephirin)
            || release.Action.ActionId != DragonsongConstants.ActionId.SpearOfTheFury
            || zephirin?.Casting.ActionExecutionId != release.ExecutionId
            || DragonsongFight.Of(world) is not { RescueRecipient: { IsCurrent: true } ally } fight
            || ActionActorSnapshot.Capture(release.Caster) is not { } source) return;
        initialSpearObserved = true;
        var context = world.DamageContext;
        world.Events.Add(.755f, () =>
        {
            if (!source.IsCurrent || !ally.IsCurrent || world.DamageContext != context) return;
            ally.Actor.FlushPendingStatuses();
            if (ally.Proxy is not ICombatStatusReadback read || read.ReadCombatStatuses() is not { } native)
            {
                world.ReportUnconfirmedHit(release.Action.ActionId, ally.Actor, "Spear protection could not be read");
                return;
            }
            var protectedByLb = ally.Actor.ActiveStatuses.Any(status => status.StatusId is 196 or 863 or 864 or 1931
                && native.Any(row => row.StatusId == status.StatusId && row.RemainingTime > 0
                    && row.SourceEntityId == (status.ShownSource ?? status.SourceObject).ObjectId));
            impalement = ally.Actor.AddStatus(2193, 0, 294, true);
            if (ally.Actor.AddStatus(protectedByLb ? (ushort)2977 : (ushort)2978, 60f, 1, true) is not { } recovery)
            {
                world.ReportUnconfirmedHit(release.Action.ActionId, ally.Actor, "Spear recovery-down could not be confirmed");
                return;
            }
            fight.RescueRecovery = new(world, source, ally, recovery);
        });
    }
}
