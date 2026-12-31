using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using static AnoMech.Scenarios.Dsr.DsrArena;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrActorRoster
{
    private const string RescueActor = "Haurchefant";
    private readonly Dictionary<string, SimEnemy> actors = [];
    private readonly Dictionary<string, uint> observedHp = [];
    private readonly List<SimEnemy> emitters = [];
    private readonly Dictionary<(string Key, uint Oid), SimEnemy> explicitSources = [];

    internal IReadOnlyDictionary<string, SimEnemy> Actors => actors;

    internal void ObserveHealth(DsrEncounter encounter)
    {
        foreach (var (key, actor) in actors)
        {
            if (actor.Proxy is not { Exists: true, MaxHealth: > 0 } proxy) continue;
            if (key == RescueActor || !observedHp.TryGetValue(key, out var previous) || proxy.Health < previous)
                encounter.ObserveBossHealth(key, proxy.Health, proxy.MaxHealth);
            if (actor.Targetable || key == RescueActor) observedHp[key] = proxy.Health;
        }
    }

    internal void Sync(DsrEncounter encounter, SimWorld world, int nextCue)
    {
        foreach (var source in encounter.Actors)
        {
            if (encounter.Phase == Rules.Phase.P7DragonKing && source.Key == "BossP7" &&
                encounter.Time < DsrP7TransitionScene.DragonKingAt) continue;
            if (!actors.TryGetValue(source.Key, out var actor))
            {
                actor = Spawn(encounter, world, source);
                if (actor == null) continue;
                actors.Add(source.Key, actor);
            }
            actor.SetTargetable(source.Targetable);
            actor.SetTarget(source.TargetSlot is >= 0 and < 8 ? world.Party.Get(source.TargetSlot) : null, follow: false);
            if (source.Key == "SerGrinnaux" && encounter.SourceGrinnauxRelocating) continue;
            var position = Position(source.Position);
            if (HasPlacement(encounter, nextCue, source.Key))
                actor.SetPosition(new Placement(position, source.Facing));
            else if (Vector3.DistanceSquared(actor.Position, position) > .01f)
                actor.MoveTo(position);
        }
    }

    private static bool HasPlacement(DsrEncounter encounter, int index, string key)
    {
        for (; index < encounter.Cues.Count; index++)
            if (encounter.Cues[index] is { Kind: "ActorPlacement" } cue && cue.ActorKey == key) return true;
        return false;
    }

    private static SimEnemy? Spawn(DsrEncounter encounter, SimWorld world, Rules.Actor source)
    {
        if (Natives.Data.BNpcBase(source.OID) == null)
        {
            world.Fail($"DSR BNpcBase {source.OID} is unavailable", true);
            return null;
        }
        var max = DsrBossHealth.MaxHealth(encounter.Phase, source.Key);
        if (max != null && !encounter.CoverageGaps.Contains(DsrBossHealth.CoverageGap))
            encounter.CoverageGaps.Add(DsrBossHealth.CoverageGap);
        var friendly = source.Key == RescueActor;
        var actor = world.SpawnEnemy(new EnemySpawnConfig(source.OID, NameId: DsrActorSources.NameId(source.OID),
            Level: 90, Targetable: source.Targetable, EnemyList: friendly ? EnemyListMode.Never : EnemyListMode.Always,
            Placement: new Placement(Position(source.Position), source.Facing), IsHostile: !friendly,
            MaxHealth: max, InitialHealth: DsrBossHealth.InitialHealth(encounter.Phase, source.Key)));
        if (actor == null) world.Fail($"DSR actor allocation failed: {source.Key}", true);
        return actor;
    }

    internal void Retire(SimWorld world, string key)
    {
        if (!actors.Remove(key, out var retired)) return;
        emitters.Add(retired);
        world.Events.Add(.4f, retired.Despawn);
    }

    internal SimEnemy? Resolve(DsrEncounter encounter, SimWorld world, DsrSceneSet scenes, Cue cue, SimEnemy? actor)
    {
        var key = (cue.ActorKey ?? "", cue.SourceActorOID);
        if (cue.SourceActorOID != 0 && actor?.BNpcBaseId != cue.SourceActorOID)
        {
            actor = scenes.Eye.Source(cue.SourceActorOID) ?? scenes.Soul.Source(cue.SourceActorOID)
                ?? explicitSources.GetValueOrDefault(key);
            if (actor is { IsActive: false }) actor = null;
        }
        if (actor != null) return actor;
        var oid = cue.SourceActorOID != 0 ? cue.SourceActorOID : DsrActorSources.Oid(cue.ActorKey);
        if (oid == 0)
        {
            var gap = $"Missing native source: {cue.ActorKey} / {cue.ActionId}";
            if (!encounter.CoverageGaps.Contains(gap)) encounter.CoverageGaps.Add(gap);
            return null;
        }
        var helper = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
            Visibility: oid == 0x233C ? SpawnVisibility.InvisibleHelper : SpawnVisibility.Visible,
            EnemyList: EnemyListMode.Never, Placement: new Placement(Position(cue.Position), cue.HasFacing ? cue.Facing : 0)));
        if (helper == null)
        {
            world.Fail("DSR helper allocation failed", true);
            return null;
        }
        emitters.Add(helper);
        if (cue.SourceActorOID != 0) explicitSources[key] = helper;
        world.Events.Add(Math.Max(10, cue.Duration + 5), helper.Despawn);
        return helper;
    }

    internal void Reset(CleanupSteps cleanup, DsrRescuePresentation? continuingRescue)
    {
        if (continuingRescue != null)
        {
            foreach (var actor in actors.Values) Despawn(actor);
            foreach (var actor in emitters) Despawn(actor);
        }
        emitters.Clear();
        explicitSources.Clear();
        actors.Clear();
        observedHp.Clear();

        void Despawn(SimEnemy actor)
        {
            if (continuingRescue!.Owns(actor)) return;
            cleanup.Run(() => actor.CancelCast(CastCancelReason.Silent));
            cleanup.Run(actor.Despawn);
        }
    }
}
