using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P6;

internal sealed partial class TopP6
{
    internal const uint MeteorHealth = 482_324;
    internal const uint CometHealth = 228_360;
    internal const float MeteorSpawn = 178.864f;
    internal const float FlareAt = 191.24f;
    internal const float FlareHit = 199.35f;
    internal const float Detonation = MeteorCheck + 1.3f;
    private readonly List<SimEnemy> meteors = [];
    private readonly List<(float At, PartyRole[] Targets)> meteorWaves = [];
    internal IReadOnlyList<SimEnemy> Meteors => meteors;
    internal PartyRole[] Flares { get; private set; } = [];
    internal bool? MeteorsCleared { get; private set; }

    private void ScheduleMeteors()
    {
        var seats = Enum.GetValues<PartyRole>();
        world.Events.Add(MeteorAt, () => boss.Cast(ActionId.CosmoMeteor));
        world.Events.Add(176.16f, () => Puddles(4, TopActions.MeteorPuddle));
        world.Events.Add(MeteorSpawn, SpawnMeteors);
        foreach (var at in new[] { 181.31f, 187.32f })
        {
            var order = world.Rng.Shuffle(seats).ToArray();
            meteorWaves.Add((at, order[..4]));
            meteorWaves.Add((at + 1.02f, order[4..]));
        }
        foreach (var wave in meteorWaves)
            world.Events.Add(wave.At, () => Spread(wave.Targets));
        var targets = world.Rng.Shuffle(seats).ToArray();
        Flares = targets[..3];
        world.Events.Add(FlareAt, () =>
        {
            foreach (var role in Flares)
                world.Party.Get(role)?.AttachLockonVfx(LockonId.MeteorFlare);
        });
        world.Events.Add(FlareHit, () => ResolveFlares(targets[3]));
        world.Events.Add(MeteorCheck, () => boss.Cast(ActionId.CosmoMeteorEnd));
        world.Events.Add(Detonation, () =>
        {
            var remaining = meteors.FirstOrDefault(m => m.IsAlive() && m.Health > 0);
            MeteorsCleared = meteors.Count == 8 && remaining == null;
            if (remaining != null) remaining.Cast(TopActions.MeteorExplosion);
            else if (MeteorsCleared == false) world.Fail("宇宙流星缺少判定对象。", freeze: true);
        });
        world.Events.Add(Detonation + 2, () =>
        {
            foreach (var add in meteors) add.Despawn();
            meteors.Clear();
        });
    }

    private void SpawnMeteors()
    {
        void Add(bool large, Vector3 pos)
        {
            var spawn = new EnemySpawnConfig(large ? BNpcBaseId.CosmoMeteor : BNpcBaseId.CosmoComet,
                large ? BNpcNameId.CosmoMeteor : BNpcNameId.CosmoComet, Level,
                Targetable: true, Placement: new(pos, large ? 0 : MathF.Atan2(-pos.X, -pos.Z)),
                MaxHealth: large ? MeteorHealth : CometHealth);
            if (objects.SpawnEnemy(spawn) is { } add) meteors.Add(add);
        }
        Add(true, new(0, 0, 10));
        Add(true, new(0, 0, -10));
        for (var i = 0; i < 6; ++i)
        {
            var angle = i * MathF.PI / 3;
            Add(false, new(13 * MathF.Cos(angle), 0, 13 * MathF.Sin(angle)));
        }
    }

    private void Spread(PartyRole[] targets)
    {
        foreach (var role in targets)
            if (world.Party.Get(role) is { } target && target.IsAlive())
                helpers[4 + (int)role].Cast(TopActions.MeteorSpread, target);
    }

    private void ResolveFlares(PartyRole stack)
    {
        if (world.Party.Get(stack) is not { } center || !center.IsAlive())
        {
            world.Fail("宇宙流星分摊目标缺失。", freeze: true);
            return;
        }
        helpers[0].Cast(TopActions.MeteorStack, center);
        // No per-distance damage curve is available. Check isolation using
        // the observed three edge positions and a separate five-player stack.
        for (var i = 0; i < Flares.Length; ++i)
        {
            var target = world.Party.Get(Flares[i]);
            if (target == null || !target.IsAlive()) { world.Fail("宇宙流星标记目标缺失。", freeze: true); return; }
            helpers[1 + i].Cast(TopActions.MeteorFlare, target);
            if (world.Party.ActiveMembers().Any(m => m != target &&
                Vector3.DistanceSquared(m.Position, target.Position) < 15 * 15))
                world.Fail("宇宙流星的距离衰减标记靠得过近。", freeze: true);
        }
    }
}
