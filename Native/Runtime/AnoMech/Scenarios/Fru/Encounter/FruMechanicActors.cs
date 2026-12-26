using System;
using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// A mechanic borrows its boss. It owns only its helpers and their scheduled work.
internal sealed class FruMechanicActors(SimWorld world) : IDisposable
{
    private readonly EventScheduler.Scope scope = world.Events.CreateScope();
    private readonly List<SimEnemy> actors = [];

    internal void At(float delay, Action action) => scope.Run(() => world.Events.Add(delay, action));

    internal SimEnemy Spawn(EnemySpawnConfig config)
    {
        if (scope.IsCancelled) throw new ObjectDisposedException(nameof(FruMechanicActors));
        var actor = world.SpawnEnemy(config) ?? throw new InvalidOperationException($"FRU actor {config.BNpcBaseId} could not spawn.");
        actor.DeferCastsUntilSpawned = true;
        actors.Add(actor);
        return actor;
    }

    internal SimEnemy Entrance(EnemySpawnConfig config)
    {
        var actor = Spawn(config with
        {
            Targetable = false, Engaged = false, EnemyList = EnemyListMode.Manual, Visibility = SpawnVisibility.HiddenUntilShown
        });
        actor.HealthFloor = uint.MaxValue;
        return actor;
    }

    internal static void Reveal(SimEnemy actor)
    {
        if (actor.SpawnConfig.Visibility != SpawnVisibility.HiddenUntilShown) return;
        actor.WhenSpawned(() =>
        {
            if (actor.IsActive && actor.Proxy is { Exists: true, IsDrawObjectVisible: false })
                actor.PlayActionTimeline(ActionTimelineId.WarpEnd);
        });
    }

    internal static void Open(SimEnemy actor, bool engage)
    {
        Reveal(actor);
        actor.SetVisibleInEnemyList(true);
        actor.SetTargetable(true);
        if (!engage) return;
        actor.HealthFloor = 0;
        actor.WhenSpawned(() =>
        {
            actor.ActorControl.SetWeaponDrawn(true);
            actor.ActorControl.SetInCombat(true);
        });
    }

    // The last track owns the arriving model. A cold mesh may defer the visual group within
    // its window, never the neighboring map, damage, dialogue, aggro or music cues.
    internal void PlayTracks(float window, params (SimEnemy Actor, ushort Timeline)[] tracks)
    {
        var latest = world.Events.Elapsed + window;
        void Play()
        {
            foreach (var (actor, _) in tracks)
            {
                if (!actor.IsActive || actor.PacketSpawnFailed) return;
                if (actor is { PacketSpawnPending: false, Proxy: { Exists: true, IsModelReady: true } } &&
                    actor.EntityId == actor.ExpectedPacketEntityId) continue;
                if (world.Events.Elapsed + .05f <= latest) At(.05f, Play);
                else DiagnosticLog.Warn($"[FRU] Model {actor.BNpcBaseId} missed the entrance window for {tracks[^1].Timeline}.");
                return;
            }
            if (world.Events.Elapsed > latest) return;
            if (tracks.Length == 1) tracks[0].Actor.PlayActionTimeline(tracks[0].Timeline);
            else world.LinkedTimelines(tracks[^1].Actor, latest, () =>
            {
                foreach (var (actor, timeline) in tracks) actor.PlayActionTimeline(timeline);
            }, requireAllModels: true);
            At(1f, () =>
            {
                foreach (var (actor, timeline) in tracks)
                    if (actor.IsActive && actor.Proxy is IActionTimelineReadback reader &&
                        reader.TryReadActionTimeline(timeline, out var state))
                        DiagnosticLog.Info($"[FRU] Entrance {actor.BNpcBaseId}/{timeline} present={state.Present}, cursor={state.Timestamp:F2}.");
            });
        }
        Play();
    }

    internal void Release(SimEnemy actor) => actors.Remove(actor);

    internal void Adopt(SimEnemy actor) => actors.Add(actor);

    internal SimEnemy Helper(Placement placement, uint nameId) => Spawn(new(FruConstants.BNpcBaseId.Helper,
        NameId: nameId, Level: 1, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper, Placement: placement));

    public void Dispose()
    {
        scope.Dispose();
        foreach (var actor in actors) actor.Despawn();
        actors.Clear();
    }
}
