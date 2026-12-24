using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P6;

// The last P5 teleport stages three hidden actors. Only a successful Blind Faith
// starts the linked timelines. Their scope spans the last P5 hit and the P6 handoff.
internal sealed class TopP6Transition
{
    // Seconds from 31623. The 1598-frame camera must finish before its owner leaves.
    private const float StartAt = 2.15f;
    private const float MusicAt = 46.16f;
    private const float RetireAt = 55.65f;
    private const float CameraDuration = 1598f / 30f;
    private const float LatestStart = RetireAt - CameraDuration;
    // The target flag precedes the reference HP sample. Keep the latter as
    // the origin of the existing P6 casts, including Memory at +5.83.
    internal const float TargetableAt = 55.96f;
    internal const float MechanicsAt = 57.27f;
    private readonly SimWorld world;
    private readonly EventScheduler.Scope cues;
    private readonly SimEnemy? alpha, omegaF;
    private readonly List<(SimStatus Status, long Revision)> stuns = [];
    private SimEnemy? former;
    private float startedAt;
    private bool directorStarted;
    private bool wallDown;
    internal SimEnemy? Boss { get; }
    internal bool BossReady => Boss != null && Present(Boss);
    internal float OpensAt => startedAt + TargetableAt;
    internal float MechanicsStart => startedAt + MechanicsAt;

    internal TopP6Transition(SimWorld world)
    {
        this.world = world;
        cues = world.Events.CreateScope();
        world.Map.AddEffect(0x00080004, 0);
        wallDown = true;
        Boss = world.SpawnEnemy(TopP6.OpeningConfig(numerical: true) with
        {
            Engaged = false, EnemyList = EnemyListMode.Manual, Visibility = SpawnVisibility.HiddenUntilShown,
            Placement = new(Vector3.Zero, 0)
        });
        if (Boss != null) Boss.HealthFloor = uint.MaxValue;
        alpha = world.SpawnEnemy(new(BNpcBaseId.Alpha, BNpcNameId.Alpha, Level,
            EnemyList: EnemyListMode.Never, Engaged: false, Visibility: SpawnVisibility.HiddenUntilShown,
            Placement: new(new(0, 0, 1.4f), MathF.PI)));
        omegaF = world.SpawnEnemy(new(BNpcBaseId.OmegaFFusion, BNpcNameId.OmegaFDynamis, Level,
            EnemyList: EnemyListMode.Never, Engaged: false, Visibility: SpawnVisibility.HiddenUntilShown));
    }

    internal void OnBlindFaith(ActionReleased release)
    {
        // Row 79 pushes south for 50y. The practice fence stays lethal, so stop
        // just inside it instead of relying on the client's outer collision mesh.
        var push = Natives.Data.Knockback(KnockbackId.BlindFaith);
        const float radius = Geometry.ArenaRadius - .5f;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.FindStatus(StatusId.DownForTheCount) is not { } stun ||
                stun.ShownSource != release.Caster.GameObjectId) continue;
            stuns.Add((stun, stun.Revision));
            if (push is not { Direction: 3, Speed: > 0 }) continue;
            var position = member.Position;
            var south = MathF.Sqrt(MathF.Max(0, radius * radius - position.X * position.X));
            var distance = MathF.Min(push.Distance, south - position.Z);
            if (distance > 0) member.Push(0, distance, distance / push.Speed);
        }
    }

    internal void Start(SimEnemy previous)
    {
        former = previous;
        previous.SetTarget(null);
        previous.SetEnemyListMode(EnemyListMode.Never);
        startedAt = world.Events.Elapsed;
        cues.Run(() =>
        {
            world.Events.Add(StartAt, Play);
            world.Events.Add(2.77f, () =>
            {
                if (!Plugin.Config.SuppressBgm && world.Events.Elapsed < startedAt + MusicAt) world.PlayBgm(1);
            });
            // 31623 already carries m0514/hide/mon_sp001. Cover a missed hide
            // without interrupting that five-second release on a loaded model.
            world.Events.Add(5.1f, () =>
            {
                if (previous.Proxy is { Exists: true, IsDrawObjectVisible: true })
                    previous.PlayActionTimeline(ActionTimelineId.WarpStart);
            });
            Subtitle(14.79f, 0x8BEF, 50);
            // The weather switch is aligned to the authored crossfade at frame 1035.
            world.Events.Add(StartAt + 1035f / 30f, () => world.Map.SetPhaseWeather(TopZone.P6.Weather, false));
            Subtitle(37.32f, 0x8BF1, 60);
            world.Events.Add(MusicAt, () => { if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(BgmId.TopP6); });
            Subtitle(46.87f, 0x8BF3, 60);
            world.Events.Add(RetireAt, RetireActors);
            world.Events.Add(55.91f, EndCamera);
            world.Events.Add(TargetableAt, RestoreWall);
        });
    }

    private static bool Present(SimEnemy actor) =>
        actor is { IsActive: true, PacketSpawnPending: false, PacketSpawnFailed: false, Proxy.Exists: true }
        && actor.EntityId == actor.ExpectedPacketEntityId;

    private void Play()
    {
        var elapsed = world.Events.Elapsed - startedAt;
        if (elapsed > LatestStart || omegaF == null || alpha == null || Boss == null ||
            !Present(omegaF) || !Present(alpha) || !Present(Boss))
        {
            DiagnosticLog.Warn("[TOP] Blind Faith scene missed its actors or camera window. Keeping the combat clock.");
            return;
        }
        // Reserve a frame of slack for the last retry. A slow model must not
        // defer all three tracks past the camera's hard stop.
        if (elapsed < StartAt + .1f && (!omegaF.Proxy!.IsModelReady || !alpha.Proxy!.IsModelReady || !Boss.Proxy!.IsModelReady))
        {
            world.Events.Add(.05f, Play);
            return;
        }
        world.Map.DirectorUpdate(0x8000001A, 1, 1);
        directorStarted = true;
        world.LinkedTimelines(omegaF, startedAt + LatestStart, () =>
        {
            omegaF.PlayActionTimeline(TimelineId.OmegaFFusion);
            alpha.PlayActionTimeline(TimelineId.AlphaFusion);
            Boss.PlayActionTimeline(TimelineId.AlphaOmegaFusion);
        });
        // A submitted control alone cannot tell us whether the client ran the
        // track. Sample after the first camera cut and after the final reveal.
        void Observe()
        {
            if (world.Events.Elapsed >= startedAt + RetireAt) return;
            DiagnosticLog.Info($"[TOP] Blind Faith +{world.Events.Elapsed - startedAt:F2}s " +
                $"F={Playback(omegaF, TimelineId.OmegaFFusion)} Alpha={Playback(alpha, TimelineId.AlphaFusion)} " +
                $"boss={Playback(Boss, TimelineId.AlphaOmegaFusion)}");
        }
        world.Events.Add(2, Observe);
        world.Events.Add(37, Observe);
    }

    private static string Playback(SimEnemy actor, ushort timeline)
    {
        if (!Present(actor)) return "absent";
        var proxy = actor.Proxy!;
        var state = proxy is IActionTimelineReadback reader && reader.TryReadActionTimeline(timeline, out var playback)
            ? playback.Present ? $"{timeline}@{playback.Timestamp:F2}" : "inactive"
            : "unavailable";
        return $"{state}/ready={proxy.IsModelReady}/visible={proxy.IsDrawObjectVisible}";
    }

    private void Subtitle(float at, uint text, uint tenths)
    {
        world.Events.Add(at, () =>
        {
            if (directorStarted && world.Events.Elapsed < startedAt + at + tenths / 10f)
                world.Map.DirectorUpdate(0x80000023, text, tenths);
        });
    }

    private void EndCamera()
    {
        if (directorStarted)
        {
            world.Map.CancelPendingDirectorUpdates();
            world.Map.DirectorUpdate(0x8000001B, 1);
            directorStarted = false;
        }
        foreach (var (stun, revision) in stuns)
            if (stun.Revision == revision) stun.Despawn();
        stuns.Clear();
    }

    private void RestoreWall()
    {
        if (wallDown) world.Map.AddEffect(0x00020001, 0);
        wallDown = false;
    }

    private void RetireActors()
    {
        former?.Despawn();
        former = null;
        alpha?.Despawn();
        omegaF?.Despawn();
    }

    internal bool TryEngage()
    {
        Retire();
        if (Boss == null || !Present(Boss)) return false;
        Boss.HealthFloor = 0;
        Boss.SetVisibleInEnemyList(true);
        Boss.SetRotation(MathF.PI);
        if (Boss.Proxy is { IsDrawObjectVisible: false }) Boss.PlayActionTimeline(ActionTimelineId.WarpEnd);
        Boss.ActorControl.SetWeaponDrawn(true);
        Boss.ActorControl.SetInCombat(true);
        return true;
    }

    internal void Retire()
    {
        cues.Dispose();
        EndCamera();
        RetireActors();
        RestoreWall();
    }
}
