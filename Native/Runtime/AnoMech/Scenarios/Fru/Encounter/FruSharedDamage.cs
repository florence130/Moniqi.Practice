using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Hit columns are calibrated at the indicated number of recipients. Divide at the actual snapshot.
internal sealed class FruSharedDamage(int referenceCount, ushort doubledBy = 0) : IEnemyActionEffect
{
    internal static readonly FruSharedDamage Eight = new(8);
    internal static readonly FruSharedDamage Solo = new(1);
    internal static readonly FruSharedDamage SecondSlap = new(1, 4162);
    public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        => Apply(ctx, hits, null);

    internal void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits, SimEnemy? damageOwner)
    {
        if (hits.Count == 0 || ctx.Numbers?.Hit(ctx.Action, ctx.Caster) is not { } hit) return;
        var kind = DamageKinds.FromAttackType(Natives.Data.Action(ctx.Action.ActionId)?.AttackType ?? 0);
        var debuffs = ctx.Numbers.EnemyDebuffs(ctx.Caster);
        if (damageOwner != null)
            debuffs = debuffs.Concat(damageOwner.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id is 1193 or 1195 or 1203));
        var activeDebuffs = debuffs.Distinct().ToArray();
        foreach (var target in hits)
        {
            float scale = ctx.Numbers.HpScale(target) * referenceCount / hits.Count;
            if (doubledBy != 0 && target.HasStatus(doubledBy)) scale *= 2;
            bool confirm = ctx.Numbers.ConfirmsIncomingDamage && ctx.World != null;
            uint taken = IncomingDamage.Taken(target, hit, kind, ctx.DamageRng, out var beforeDefense,
                activeDebuffs, scale, includeShields: !confirm, numbers: ctx.Numbers, deferHpFloor: ctx.ResolvesProtectionAtImpact);
            ctx.ShowDamage(target, taken, kind);
            if (confirm && !target.PracticeProtected) ctx.TakeConfirmedHealth(ctx.World!, target, taken, kind, beforeDefense);
            else ctx.TakeHealth(target, taken, kind);
        }
    }
}
