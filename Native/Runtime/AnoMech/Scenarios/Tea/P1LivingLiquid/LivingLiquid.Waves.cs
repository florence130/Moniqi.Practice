using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    private void ScheduleTornadoes(float start)
    {
        At(start, () => TornadoWave(true));
        At(start + 5.05f, () => TornadoWave(false));
    }

    private readonly List<(Vector2 From, Vector2 Axis)> telegraphs = [];

    private void TornadoWave(bool visible)
    {
        telegraphs.Clear();
        foreach (var tornado in tornadoes)
        {
            var origin = Flat(tornado);
            if (Alive.MinBy(m => Vector2.DistanceSquared(origin, Flat(m))) is not { } bait) continue;
            if (visible) telegraphs.Add((origin, Vector2.Normalize(Flat(bait) - origin)));
            FaceCone(visible ? TeaSkill.RageCast : TeaSkill.RageWave, origin, Flat(bait), 30, 4.5f,
                visible ? Severity.Lethal : null);
        }
    }

    private void ScheduleWaves(float start)
    {
        At(start, () => Proteans(true));
        At(start + 5.1f, () =>
        {
            Proteans(false);
            foreach (var actor in ByDistance().TakeLast(4)) Ground(TeaSkill.Sluice, Flat(actor), 4.5f);
        });
        At(start + 8.15f, () => Proteans(false));
    }

    private IOrderedEnumerable<SimCharacter> ByDistance() => Alive.OrderBy(m => Vector3.DistanceSquared(m.Position, liquid.Position));

    private Vector2 waveAxis;

    private void Proteans(bool visible)
    {
        var center = Flat(liquid);
        if (visible)
        {
            if (Tank(liquid) is { } main) liquid.Face(main);
            waveAxis = new(MathF.Sin(liquid.Rotation), MathF.Cos(liquid.Rotation));
        }
        FaceCone(visible ? TeaSkill.LiquidWaveCast : TeaSkill.LiquidWave, center, center + waveAxis, 30, 4.5f, Severity.Lethal);
        foreach (var member in ByDistance().Take(4))
        {
            var skill = visible ? TeaSkill.BaitCast : TeaSkill.BaitWave;
            var action = TeaHits.Cone(skill, 30) with
            {
                Effects = visible ? [Damage(Severity.Lethal)] :
                    [Damage(VulnerableTo(StatusId.MagicVulnerabilityUp)), ApplyStatus(StatusId.MagicVulnerabilityUp, 4)]
            };
            Helper(center, 4.5f, Heading(center, Flat(member)))?.Cast(action);
        }
    }
}
