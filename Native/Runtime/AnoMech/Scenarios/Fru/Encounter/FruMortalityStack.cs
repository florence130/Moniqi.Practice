using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Fru.Encounter;

// A short stack still shares the hit among those present. Only a second short
// stack is lethal from the mark itself. Decide that before reserving HP damage.
internal sealed class FruMortalityStack(int required, VulnSpec vulnerabilities) : IEnemyActionEffect
{
    internal const ushort Mark = 4372;
    private static readonly IEnemyActionEffect Grant = ApplyStatus(Mark, 180f, entryParam: 1);
    private readonly IEnemyActionEffect damage = Damage(vulnerabilities, split: Distribution.Stack(required,
        understacked: new Hit(vulnerabilities.VulnerableTo(Mark), Severity.Normal)));

    public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
    {
        damage.Apply(ctx, hits);
        if (hits.Count < required) Grant.Apply(ctx, hits);
    }
}
