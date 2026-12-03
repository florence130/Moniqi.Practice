using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P45Rescue;

public sealed partial class DragonsongP45RescueScenario
{
    protected override EnemyAction PureOfHeartAction => !healthGated ? Actions.PureOfHeart : Actions.PureOfHeart with
    {
        CaptureActorState = true,
        Area = Actions.PureOfHeart.Area with { AdjustTargets = IncludeRescueAlly },
        Effects = [new FilteredEffect(Actions.PureOfHeart.Effects.ToArray(), (_, hits) => hits.Where(h => h is ISimPartyMember)),
            new RescueDamage(world, () => DragonsongFight.Of(world)?.RescueRecipient, CombatDsrRescueRules.Embedded.PureOfHeartTargetNominal)]
    };

    private EnemyAction ShockwaveAction => !healthGated ? Actions.Shockwave : Actions.Shockwave with
    {
        CaptureActorState = true,
        Area = Actions.Shockwave.Area with { AdjustTargets = IncludeRescueAlly },
        Effects = [new RescueDamage(world, () => DragonsongFight.Of(world)?.RescueRecipient, CombatDsrRescueRules.Embedded.ShockwaveTargetNominal)],
        Timing = new() { DamageDelay = .43f }
    };

    private IReadOnlyList<SimCharacter> IncludeRescueAlly(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        => DragonsongFight.Of(world)?.RescueRecipient is { IsCurrent: true } ally ? hits.Append(ally.Actor).Distinct().ToArray() : hits;

    private sealed class RescueDamage(SimWorld world, System.Func<ActionActorSnapshot?> recipient, uint nominal) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (recipient() is not { IsCurrent: true } ally || !hits.Contains(ally.Actor)) return;
            // Target-side reference for this fixed NPC, not a pre-defense base or player HP fraction.
            var amount = IncomingDamage.Taken(ally.Actor, new(nominal, nominal, nominal, nominal), DamageKind.Magic,
                ctx.DamageRng, false, ctx.Numbers?.EnemyDebuffs(ctx.Caster), includeShields: false);
            ctx.TakeConfirmedHealth(world, ally.Actor, amount, DamageKind.Magic);
        }
    }
}
