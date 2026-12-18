using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

internal sealed partial class PacketReplay
{
    // Host and guest clocks can have different origins. Measure local waiting
    // time against the last ordered host batch, never wall time while paused.
    private const float ModelGraceSeconds = 1f;
    private float hostTime, observedAt;
    private float HostNow => hostTime + Math.Max(0, world.Events.Elapsed - observedAt);
    internal void ObserveHostTime(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < hostTime) return;
        hostTime = elapsed;
        observedAt = world.Events.Elapsed;
    }

    private bool ModelReady(GamePacket packet)
    {
        if (!packet.RequiresModel || packet is not (ControlPacket { Category: 0x197 or 0x24 } or CastPacket or EffectPacket))
            return true;
        var actor = ActorOf(packet);
        return !spawned.TryGetValue(actor, out var copy) || copy.Enemy is not { } enemy ||
            enemy.SpawnConfig.Visibility == SpawnVisibility.InvisibleHelper || Readiness(actor) != true ||
            copy.Character!.IsModelReady;
    }

    private void Speech(SpeechPacket cue)
    {
        if (cue.Kind == SpeechKind.BattleTalk)
        {
            natives.RealDirector.ShowBattleTalk(cue.Row, cue.Name, cue.Resident, cue.Duration, cue.Style);
            return;
        }
        if (Character(cue.Actor) is not { Exists: true } speaker) return;
        switch (cue.Kind)
        {
            case SpeechKind.Voice when !Plugin.Config.SuppressBgm: Natives.Bgm.PlayVoice(cue.Row); break;
            case SpeechKind.Yell: natives.RealDirector.ProcessNpcYell(speaker.EntityId, cue.Row, cue.Name); break;
            case SpeechKind.Balloon: natives.RealDirector.OpenYellBalloon(speaker.EntityId, cue.Row); break;
        }
    }

    // Explicit groups wait outside the per-actor stream. Only the arriving
    // model is a readiness dependency; departing actors can already be hidden.
    private readonly List<LinkedTimelinesPacket> linked = [];

    private void QueueTimelines(LinkedTimelinesPacket group)
    {
        if (linked.Count >= 32 || group.Tracks is not { Count: >= 2 and <= 8 } ||
            !float.IsFinite(group.Start) || !float.IsFinite(group.LatestStart) || group.Start < 0 ||
            group.LatestStart < group.Start || group.LatestStart - group.Start > 10 ||
            group.Tracks.Any(t => t == null || !spawned.TryGetValue(t.Actor, out var copy) || copy.Enemy == null ||
                t.Timeline == 0 || !SimAssets.IsKnown(SimAssetKind.Timeline, t.Timeline)) ||
            !group.Tracks.Any(t => t.Actor == group.RequiredModel) ||
            group.Tracks.Select(t => t.Actor).Distinct().Count() != group.Tracks.Count) return;
        linked.Add(group);
        DrainTimelines();
    }

    private void DrainTimelines()
    {
        for (var i = 0; i < linked.Count;)
        {
            var group = linked[i];
            if (HostNow > group.LatestStart || group.Tracks.Any(t => Readiness(t.Actor) == null))
            {
                linked.RemoveAt(i);
                DiagnosticLog.Warn("[Multiplayer] Linked timelines retired after spawn loss or a missed performance window.");
                continue;
            }
            if (HostNow < group.Start || group.Tracks.Any(t => Readiness(t.Actor) != true || waiting.ContainsKey(t.Actor)) ||
                Character(group.RequiredModel) is not { IsModelReady: true })
            {
                i++;
                continue;
            }
            linked.RemoveAt(i);
            foreach (var track in group.Tracks)
                Play(new ControlPacket(track.Actor, 0x197, [track.Timeline, 0, 0, 0, 0, 0, 0, 0]));
        }
    }

    // Keep only the newest endpoint. A late model can miss a move. Even a
    // loaded model must stay visibly short of the endpoint across two reads
    // after travel time before we correct it. Never repeat a move or hit.
    private readonly record struct LatePose(Vector3 Position, float Rotation, float Due, Vector3? Observed = null);
    private readonly Dictionary<uint, LatePose> latePoses = [];

    private float TravelSeconds(uint actor, Vector3 end, float speed) =>
        speed > 0 && float.IsFinite(speed) && Character(actor) is { } character
            ? Math.Min(30, Vector3.Distance(character.Position, end) / Math.Min(100, speed)) : 0;

    private void ObserveLatePose(uint actor, Vector3 end, float rotation, float travel)
    {
        latePoses.Remove(actor);
        if (spawned.TryGetValue(actor, out var copy) && copy.Enemy is { SpawnConfig.Visibility: not SpawnVisibility.InvisibleHelper } &&
            Character(actor) is { Exists: true })
            latePoses[actor] = new(end, rotation, world.Events.Elapsed + travel + .25f);
    }

    private void CorrectLatePoses()
    {
        if (latePoses.Count == 0) return;
        var now = world.Events.Elapsed;
        foreach (var (actor, pose) in latePoses)
        {
            if (now < pose.Due) continue;
            if (Character(actor) is not { Exists: true, IsModelReady: true } native)
            {
                if (now - pose.Due >= 5 || Readiness(actor) == null) latePoses.Remove(actor);
                continue;
            }
            var current = native.Position;
            if (Vector3.DistanceSquared(current, pose.Position) <= .25f * .25f)
            {
                latePoses.Remove(actor);
                continue;
            }
            if (pose.Observed == null)
            {
                latePoses[actor] = pose with { Due = now + .15f, Observed = current };
                continue;
            }
            latePoses.Remove(actor);
            if (Vector3.DistanceSquared(current, pose.Observed.Value) > .01f * .01f) continue;
            DiagnosticLog.Info($"[Multiplayer] Stalled NPC pose actor={actor:X} local={native.EntityId:X} from={current} to={pose.Position} facing={native.Rotation:F2}/{pose.Rotation:F2}.");
            native.SetPos(pose.Position, pose.Rotation);
        }
    }

    // Keep the index of every effect target and the rest of an actor's HP
    // snapshot. A retired dependency may not resolve to a later slot occupant.
    private static GamePacket? WithoutActor(GamePacket packet, uint actor)
    {
        uint Keep(uint id) => id == actor ? PacketActor.None : id;
        if (ActorOf(packet) == actor) return null;
        if (!Named(packet).Contains(actor)) return packet;
        return packet switch
        {
            CastPacket p => p with { Target = Keep(p.Target), Ballista = Keep(p.Ballista) },
            EffectPacket p => p with
            {
                AnimationTarget = Keep(p.AnimationTarget), Ballista = Keep(p.Ballista),
                Targets = p.Targets == null ? null : NetGuard.Cap(p.Targets, MaxEffectTargets)
                    .Select(t => t == null ? new EffectTargetPacket(PacketActor.None, null) : t with { Target = Keep(t.Target) }).ToList()
            },
            StatusListPacket p => p with { Slots = NetGuard.Cap(p.Slots, StatusSlots).Where(s => s != null)
                .Select(s => s with { Source = Keep(s.Source) }).ToList() },
            HatersPacket p => p with { Haters = NetGuard.Cap(p.Haters, MaxHaters)
                .Where(h => h != null && h.Actor != actor).ToList() },
            _ => null,
        };
    }

    private void RetirePresentation(uint actor)
    {
        latePoses.Remove(actor);
        linked.RemoveAll(group => group.Tracks.Any(t => t.Actor == actor));
        if (arena.Any(p => p is DirectorUpdatePacket { Category: 0x80000027 } line && line.Arg4 == actor))
        {
            var remaining = arena.Count;
            while (remaining-- > 0)
            {
                var packet = arena.Dequeue();
                if (packet is not DirectorUpdatePacket { Category: 0x80000027 } line || line.Arg4 != actor) arena.Enqueue(packet);
            }
        }
        if (waiting.Remove(actor, out var retired))
            foreach (var deferred in retired.Packets)
                if (deferred.Packet is EffectPacket effect) waitingEffects.Remove(effect.Sequence);
        // Never resolve an old queued target against a new occupant with the
        // same host ID. A live caster can continue with its other packets.
        foreach (var (packets, _) in waiting.Values)
        {
            var count = packets.Count;
            while (count-- > 0)
            {
                var item = packets.Dequeue();
                if (WithoutActor(item.Packet, actor) is { } remaining) packets.Enqueue(item with { Packet = remaining });
                else if (item.Packet is EffectPacket effect) waitingEffects.Remove(effect.Sequence);
            }
        }
    }

    private void ClearPresentation()
    {
        linked.Clear();
        latePoses.Clear();
        hostTime = observedAt = 0;
        arenaFrames = 0;
    }
}
