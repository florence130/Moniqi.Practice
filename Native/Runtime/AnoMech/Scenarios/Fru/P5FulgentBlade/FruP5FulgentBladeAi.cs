using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Scenarios.Fru.P5FulgentBlade;

public sealed class FruP5FulgentBladeAi : IScenarioAi<FruP5FulgentBladeState>
{
    public string Name => "Standard";

    private const float FruSimUnitsToYalms = 5f / 11.855f;

    private FruP5FulgentBladeState state = null!;

    public void Run(FruP5FulgentBladeState stateParam, SimWorld world)
    {
        state = stateParam;
        var ai = new AiManager(world);
        world.Teaching.Explain(13.2f, 18.7f, "光尘之剑 · 连续直线", "八人一起躲避，随后分成两组。", _ => "等首条直线判定，穿过已炸区。");
        world.Teaching.Explain(31.9f, 4f, "死亡轮回 · 四四分摊", "按小队位置分成两组，各四人。", _ => "直线结束后随组四人分摊。", LightPartyStack);
        ai.Move(0f, () => ByRole(role => role == PartyRole.MainTank ? MainTankNorthOfBoss : null));
        ai.Move(13.2f, () => ByRole(_ => state.Origin), jitter: 0f, arrivalTime: 17.2f);
        for (var step = 0; step < 6; step++)
        {
            var dodge = step;
            // The first group is the last to snapshot each wave. Move inside the pocket only
            // after it passes. A hardcaster may use the slack before the next group's snapshot.
            var opens = FruP5FulgentBladeState.HitAt(0, dodge) + .08f;
            ai.Move(opens, () => ByRole(_ => Dodge(dodge)), jitter: 0f, arrivalTime: BeforeStripsRoll(dodge),
                castWindowEnd: member => FruPositioning.CanTimePartyCast(world, member)
                    ? FirstStripSnapshot(dodge + 1) : null);
        }
        ai.Move(31.9f, () => ByRole(LightPartyStack), arrivalTime: 34f);
    }

    private static float BeforeStripsRoll(int dodge) => FruP5FulgentBladeState.HitAt(0, dodge + 1) - 0.2f;

    private static float FirstStripSnapshot(int wave)
    {
        // Groups two and three open with a 6.70s bar; their first hit snapshots at bar end.
        // The later hits are instant, with each pair of incoming waves offset by 0.10s.
        if (wave == 2) return 15.6f + 6.7f;
        if (wave == 4) return 19.55f + 6.7f;
        var group = Math.Min(wave / 2, FruP5FulgentBladeState.GroupCount - 1);
        return FruP5FulgentBladeState.HitAt(group, wave - 2 * group);
    }

    private static readonly Vector3 MainTankNorthOfBoss = new(0f, 0f, -6f);

    private Vector3 Dodge(int step)
    {
        var offset = step switch
        {
            0 or 5 => new Vector3(-1.15f, 0f, -2.77f),
            1 or 4 => new Vector3(1.15f, 0f, 2.77f),
            2 => new Vector3(-2.77f, 0f, 1.15f),
            _ => new Vector3(2.77f, 0f, -1.15f),
        };
        return state.Place(state.Pocket + Vector3.Transform(offset * FruSimUnitsToYalms, Quaternion.CreateFromAxisAngle(Vector3.UnitY, state.Rotation)));
    }

    private Vector3? LightPartyStack(PartyRole role)
    {
        var outward = Vector3.Normalize(state.Origin);
        var bossLeft = new Vector3(outward.Z, 0f, -outward.X);
        var side = (int)role % 2 == 0 ? -1f : 1f;
        return outward * (14.6f * FruSimUnitsToYalms) + bossLeft * (side * 9.6f * FruSimUnitsToYalms);
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
