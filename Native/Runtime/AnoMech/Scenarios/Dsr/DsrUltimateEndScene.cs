using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrUltimateEndScene
{
    internal static readonly (uint Oid, float Bearing)[] Lineup =
    [
        (0x3159,27),(0x313A,54),(0x315A,81),(0x315D,108),(0x315F,135),(0x315B,162),
        (0x3158,198),(0x315C,225),(0x315E,252),(0x3139,279),(0x313B,306),(0x3130,333)
    ];
    private readonly List<SimEnemy> knights = new();
    private readonly HashSet<SimEnemy> appeared = new();
    private bool attempted;
    private SimEnemy? visualOwner;
    private uint visualOwnerEntityId;
    private bool reappearSubmitted, ultimateEndSubmitted;

    public object Capture() => new { BossVisuals = new { OwnerEntityId = visualOwnerEntityId, ReappearSubmitted = reappearSubmitted, UltimateEndSubmitted = ultimateEndSubmitted }, Actors = knights.Select(actor => new { actor.EntityId, actor.BNpcBaseId,
        NameId = DsrActorSources.NameId(actor.BNpcBaseId), Active = actor.IsActive, actor.Targetable, AppearanceSubmitted = appeared.Contains(actor),
        Position = new { actor.Position.X, actor.Position.Y, actor.Position.Z } }).ToArray() };

    public void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        if (encounter.Phase != Rules.Phase.P2Thordan) { Clear(); return; }
        var anchor = encounter.Timeline.FirstOrDefault(e => e.Component == "P2UltimateEnd");
        if (anchor == null) return;
        var boss = actors.GetValueOrDefault("BossP2");
        visualOwner ??= boss;
        var reappear = encounter.Timeline.Where(e => e.Kind == "Targetable" && e.Name == "Reappear" && e.At < anchor.At)
            .OrderBy(e => e.At).LastOrDefault();
        var ultimateAt = anchor.At - 8.43f;
        if (!reappearSubmitted && reappear != null && encounter.Time >= reappear.At && encounter.Time < ultimateAt)
            reappearSubmitted = PresentBossVisual(25532, boss);
        if (!ultimateEndSubmitted && encounter.Time >= ultimateAt && encounter.Time < anchor.At)
            ultimateEndSubmitted = PresentBossVisual(25533, boss);
        if (encounter.Time < anchor.At - 8.57f) return;
        if (encounter.Time >= anchor.At + 1.2f) { foreach (var knight in knights) knight.Despawn(); return; }
        if (!attempted)
        {
            attempted = true;
            if (actors.GetValueOrDefault("BossP2") is not { IsActive: true, Dead: false, Health: > 0, BNpcBaseId: 0x313C }) return;
            foreach (var (oid, bearing) in Lineup)
            {
                var angle = bearing * MathF.PI / 180;
                var position = new Vector3(19 * MathF.Sin(angle), 0, -19 * MathF.Cos(angle));
                var knight = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
                    Targetable: false, EnemyList: EnemyListMode.Never,
                    Placement: new(position, MathF.Atan2(-position.X, -position.Z))));
                if (knight == null) { world.Fail($"DSR Ultimate End knight allocation failed: {oid:X}", true); continue; }
                knights.Add(knight);
            }
        }
        foreach (var knight in knights)
            if (knight is { IsActive: true, Dead: false, Health: > 0, Proxy: { Exists: true, IsModelReady: true } } && appeared.Add(knight))
                knight.PlayActionTimeline(0x11D2);
    }

    private bool PresentBossVisual(uint action, SimEnemy? boss)
    {
        if (!ReferenceEquals(boss, visualOwner) || boss is not { IsActive: true, Dead: false, Health: > 0,
            BNpcBaseId: 0x313C, Proxy: { Exists: true, IsModelReady: true } }) return false;
        visualOwnerEntityId = boss.EntityId;
        boss.Cast(new EnemyAction(action)
        {
            Cast = new() { FaceTarget = false },
            Area = new() { AdjustTargets = (_, _) => [boss] },
            Effects = [new DsrVisualHitEffect(() => [boss])]
        }, boss);
        return true;
    }

    public void Clear()
    {
        foreach (var knight in knights) knight.Despawn();
        knights.Clear();
        appeared.Clear();
        attempted = false;
        visualOwner = null; visualOwnerEntityId = 0;
        reappearSubmitted = ultimateEndSubmitted = false;
    }
}
