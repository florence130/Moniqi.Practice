using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.P5FulgentBlade;

internal sealed class FruAkhMorn(ActionActorSnapshot pandora, IEnemyActionEffect originalDamage) : IEnemyActionEffect
{
    private static readonly IEnemyActionEffect StackCheck = Damage(VulnerableTo(StatusId.MagicVulnerabilityUp),
        Severity.Harmless, Distribution.Stack(4));

    internal static EnemyAction FromPandora(EnemyAction action, ActionActorSnapshot? pandora) => pandora == null ? action
        : action with { Effects = [new FruAkhMorn(pandora, action.Effects[0]), .. action.Effects.Skip(1)] };

    public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
    {
        if (!pandora.IsCurrent || pandora.Actor is not SimEnemy owner || ctx.Numbers?.Hit(ctx.Action, ctx.Caster) == null)
        {
            originalDamage.Apply(ctx, hits);
            return;
        }

        // Each helper snapshots its own circle. Successful shares use the per-person damage column
        // and Pandora's outgoing modifiers at this instant, while the helper owns the HP receipt.
        StackCheck.Apply(ctx, hits);
        foreach (var target in hits)
            if (!ctx.IsKilled(target)) FruSharedDamage.Solo.Apply(ctx, [target], owner);
    }
}
