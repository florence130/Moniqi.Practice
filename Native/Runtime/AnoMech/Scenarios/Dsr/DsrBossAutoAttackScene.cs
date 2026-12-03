using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrBossAutoAttackScene
{
    internal const string CoverageGap = "P2 auto-attack animation nodes use rebased reference intervals; retail damage, cleave recipients and server timestamps remain uncalibrated.";
    internal readonly record struct Node(float At, string ActorKey, uint ActionId);
    private readonly record struct Attempt(float At, float ObservedAt, uint Source, uint Target, bool Released, string Reason);
    private static readonly EnemyAction thordanAttack = new(25531)
    {
        Cast = new() { FaceTarget = false },
        Area = new() { CastTypeOverride = CastType.SingleTarget }
    };
    private DsrEncounter? owner;
    private Rules.Phase phase;
    private Node[] nodes = [];
    private readonly List<Attempt> attempts = [];
    private int next;
    private float previousTime;

    internal static Node[] Plan(DsrEncounter encounter)
    {
        if (!encounter.SourcePureHeart || encounter.Phase != Rules.Phase.P2Thordan) return [];
        var mercy = encounter.Timeline.FirstOrDefault(entry => entry.Kind == "CastStart" && entry.ActionId == 25544);
        var heel = encounter.Timeline.FirstOrDefault(entry => entry.Kind == "CastStart" && entry.ActionId == 25543);
        var result = new List<Node>();
        if (mercy != null)
        {
            result.Add(new(mercy.At - 5.17f, "BossP2", 25531));
            result.Add(new(mercy.At - 2.05f, "BossP2", 25531));
        }
        if (heel != null) result.Add(new(heel.At - 2.04f, "BossP2", 25531));
        return result.Where(node => node.At >= 0).OrderBy(node => node.At).ToArray();
    }

    internal void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        if (!ReferenceEquals(owner, encounter) || phase != encounter.Phase || encounter.Time < previousTime)
        {
            Clear(); owner = encounter; phase = encounter.Phase; nodes = Plan(encounter);
        }
        previousTime = encounter.Time;
        if (nodes.Length == 0 || encounter.Paused || encounter.Failed || encounter.Surrendered) return;
        if (!encounter.CoverageGaps.Contains(CoverageGap)) encounter.CoverageGaps.Add(CoverageGap);
        while (next < nodes.Length && nodes[next].At <= encounter.Time)
        {
            var node = nodes[next++];
            var source = actors.GetValueOrDefault(node.ActorKey);
            var rule = encounter.FindActor(node.ActorKey);
            var slot = rule?.TargetSlot ?? -1;
            var target = slot is >= 0 and < 8 ? world.Party.Get(slot) : null;
            var reason = encounter.Time - node.At > .25f ? "missed-original-node" :
                source is not { IsActive: true, Dead: false, Health: > 0, Targetable: true, Proxy: { Exists: true, IsModelReady: true } } ||
                    rule is not { Targetable: true, HP: > 0 } ? "source-unavailable" :
                target is not { IsActive: true, Dead: false, Health: > 0, Proxy: { Exists: true } } || !encounter.Party[slot].Alive ? "target-unavailable" :
                source.IsCasting || encounter.CurrentCast(node.ActorKey) != null ? "mechanic-cast-owns-source" : "";
            var released = false;
            if (reason.Length == 0)
            {
                source!.SetRotation(source.Placement().Face(target!.Position).Rotation);
                released = source.TryResolveAndReleaseNow(thordanAttack, target);
                if (!released) reason = "native-source-busy";
            }
            attempts.Add(new(node.At, encounter.Time, source?.EntityId ?? 0, target?.EntityId ?? 0, released, reason));
        }
    }

    internal object Capture() => new { Scope = CoverageGap, Nodes = nodes, Attempts = attempts.ToArray() };

    internal void Clear()
    {
        owner = null; nodes = []; attempts.Clear(); next = 0; previousTime = 0;
    }
}
