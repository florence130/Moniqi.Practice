using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dsr.DsrArena;

namespace AnoMech.Scenarios.Dsr;

internal abstract class DsrP5HeavensScene
{
    private const uint HelperOid = 0x233C;
    private readonly Dictionary<Hazard, SimEnemy?> sources = [];
    private readonly HashSet<Hazard> unready = [];
    private readonly HashSet<uint> appeared = [];
    private bool attempted;

    protected readonly Dictionary<uint, SimEnemy> Bodies = [];
    protected readonly HashSet<int> Bars = [];
    protected bool Retired { get; private set; }
    protected float? SpawnAt { get; private set; }
    protected float? AppearAt { get; private set; }
    protected float? RetireAt { get; private set; }

    protected abstract bool ReadTiming(DsrEncounter encounter, float start);
    protected abstract void Spawn(DsrEncounter encounter, SimWorld world);
    protected abstract void UpdateActors(float now);
    protected abstract bool InScope(Hazard hazard);
    protected abstract SimEnemy? SourceFor(Hazard hazard);
    protected abstract bool UsesGroundTarget(Cue cue);
    protected abstract void DespawnActors();
    protected abstract void ResetScene();

    internal void Update(DsrEncounter encounter, SimWorld world)
    {
        if (encounter.Phase != Rules.Phase.P5Thordan)
        {
            if (SpawnAt.HasValue || attempted || Retired) Clear();
            return;
        }
        var death = encounter.Timeline.FirstOrDefault(e => e.ActionId == 27538 && e.Kind == "CastStart");
        if (death == null || !ReadTiming(encounter, death.At)) return;
        var now = encounter.Time;
        if (now >= RetireAt)
        {
            Retire();
            return;
        }
        if (!attempted && now >= SpawnAt)
        {
            attempted = true;
            Spawn(encounter, world);
        }
        UpdateActors(now);
        foreach (var hazard in encounter.Hazards)
            if (InScope(hazard)) Bind(hazard);
    }

    protected void SetLifetime(float start, float spawn, float appear)
    {
        SpawnAt = spawn;
        AppearAt = appear;
        RetireAt = start + 46;
    }

    protected void SpawnBody(SimWorld world, uint oid, Vector3 point, float facing, string error)
    {
        var actor = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
            Targetable: false, EnemyList: EnemyListMode.Never, Placement: new Placement(point, facing)));
        if (actor == null) world.Fail(error, true);
        else Bodies.Add(oid, actor);
    }

    protected static SimEnemy? SpawnHelper(SimWorld world, uint name, Vector3 position, string error)
    {
        var actor = world.SpawnEnemy(new EnemySpawnConfig(HelperOid, NameId: name, Level: 90, Targetable: false,
            Visibility: SpawnVisibility.InvisibleHelper, EnemyList: EnemyListMode.Never, Engaged: false,
            Placement: new Placement(position, 0), MaxHealth: 1, InitialHealth: 1));
        if (actor == null) world.Fail(error, true);
        return actor;
    }

    protected SimEnemy? ReadyBody(uint oid, float now, int action, bool interruptCast, ushort timeline = 7747)
    {
        var actor = Bodies.GetValueOrDefault(oid);
        if (!Available(actor))
        {
            CancelNative(actor, action);
            if (interruptCast) actor?.CancelCast(CastCancelReason.Interrupted);
            return null;
        }
        if (now >= AppearAt && actor.Proxy!.IsModelReady && appeared.Add(oid))
            actor.PlayActionTimeline(timeline);
        return appeared.Contains(oid) ? actor : null;
    }

    protected static bool Available([NotNullWhen(true)] SimEnemy? actor) =>
        actor is { IsActive: true, Dead: false, Health: > 0, Proxy.Exists: true };

    protected void StartBar(SimEnemy actor, int action, float resolve, float now, float? rotation = null)
    {
        if (Bars.Contains(action)) return;
        var seconds = Natives.Data.Action((uint)action)?.CastSeconds ?? 0;
        if (seconds <= 0 || now < resolve - seconds || resolve - now <= CastSpec.ActionEffectOffset) return;
        SubmitBar(actor, action, resolve - now - CastSpec.ActionEffectOffset, rotation);
    }

    protected void SubmitBar(SimEnemy actor, int action, float remaining, float? rotation = null)
    {
        actor.Casting.NativeCast((uint)action, ActionType.Action, 0, remaining, false,
            rotation: rotation, position: actor.Position, targetId: actor.GameObjectId);
        Bars.Add(action);
    }

    protected static void CastVisual(SimEnemy actor, uint action, float remaining) =>
        actor.Cast(new EnemyAction(action)
        {
            Cast = new() { FaceTarget = false, CastSecondsOverride = remaining },
            Area = new() { AdjustTargets = (_, _) => [actor] },
            Effects = [new DsrVisualHitEffect(() => [actor])]
        }, actor);

    private SimEnemy? Bind(Hazard hazard)
    {
        if (sources.TryGetValue(hazard, out var actor)) return actor;
        actor = SourceFor(hazard);
        sources.Add(hazard, actor);
        actor?.SetPosition(new Placement(Position(hazard.Origin), hazard.Facing));
        return actor;
    }

    // A missing original actor still owns the cue. A fallback emitter would replay a lost resolve.
    internal bool TrySource(Cue cue, out SimEnemy? actor)
    {
        actor = null;
        if (cue.Kind != "Resolve" || cue.AssociatedHazard is not { } hazard ||
            hazard.ActionId != cue.ActionId || !InScope(hazard)) return false;
        var source = Bind(hazard);
        if (Retired || !Available(source) || source.BNpcBaseId != HelperOid && !appeared.Contains(source.BNpcBaseId))
        {
            unready.Add(hazard);
            return true;
        }
        actor = source;
        actor.SetPosition(new Placement(Position(cue.Position), cue.HasFacing ? cue.Facing : hazard.Facing));
        return true;
    }

    internal bool TryDestination(Cue cue, out Vector3 position)
    {
        position = default;
        if (!UsesGroundTarget(cue) || cue.AssociatedHazard is not { } hazard || !sources.ContainsKey(hazard)) return false;
        position = Position(cue.Position);
        return true;
    }

    protected object[] CaptureActors() => Bodies.Select(pair => new
    {
        Oid = pair.Key, pair.Value.EntityId, Active = pair.Value.IsActive, AppearanceSubmitted = appeared.Contains(pair.Key),
        Position = new { pair.Value.Position.X, pair.Value.Position.Z }
    }).ToArray();

    protected object[] CaptureSources() => sources.Select(pair => new
    {
        pair.Key.ActionId, pair.Key.Resolve, EntityId = pair.Value?.EntityId ?? 0,
        UnreadyAtOriginalResolve = unready.Contains(pair.Key)
    }).ToArray();

    protected static bool ResolvesAt(Hazard hazard, float? time) => time.HasValue && Math.Abs(hazard.Resolve - time.Value) < .001f;

    protected static void CancelNative(SimEnemy? actor, int action)
    {
        if (actor?.Proxy is { Exists: true, IsCasting: true } native && native.CastActionId == action)
            actor.Casting.Cancel(CastCancelReason.Silent);
    }

    private void Retire()
    {
        if (Retired) return;
        DespawnActors();
        Retired = true;
    }

    internal void Clear()
    {
        Retire();
        Bodies.Clear();
        appeared.Clear();
        sources.Clear();
        unready.Clear();
        Bars.Clear();
        SpawnAt = AppearAt = RetireAt = null;
        attempted = Retired = false;
        ResetScene();
    }
}
