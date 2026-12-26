using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

internal sealed partial class PacketReplay
{
    // Before clock sync only the receipt time is known. After sync a resent
    // batch may already be seconds old when it reaches the native model queue.
    private float hostTime, observedAt;
    private float HostNow => hostTime + Math.Max(0, world.Events.Elapsed - observedAt);
    internal float ObserveHostTime(float elapsed, float? presentationTime)
    {
        if (!float.IsFinite(elapsed) || elapsed < hostTime) return 0;
        hostTime = elapsed;
        var age = presentationTime is { } now && float.IsFinite(now) ? Math.Max(0, now - elapsed) : 0;
        observedAt = world.Events.Elapsed - age;
        return age;
    }

    // Entity creation is an ordering barrier. Streaming the mesh is not: HP,
    // targeting, tethers and packets with real effect entries must stay live.
    // Keep only presentation work here, scoped to this particular spawn.
    private readonly Dictionary<uint, List<Deferred>> modelCues = [];
    private const float TransientSeconds = 5;
    private const int MaxCuesPerActor = 32;

    private static bool VisualOnly(EffectPacket effect) =>
        effect.Targets == null || effect.Targets.Count <= MaxEffectTargets && effect.Targets.All(t =>
            t != null && (t.Effects == null || t.Effects.Count <= MaxEntriesPerTarget &&
                t.Effects.All(e => e.Type == ActionEffectEntry.ActionMarkerType)));

    private static bool VisibilityCue(GamePacket packet) => packet is ControlPacket { Category: 0x24 } or
        ControlPacket { Category: 0x197, Args: [ActionTimelineId.WarpEnd or ActionTimelineId.WarpEnd2 or
            ActionTimelineId.WarpStart or ActionTimelineId.WarpStart2, ..] };

    private void Deliver(Deferred item)
    {
        try { DeliverToActor(item); }
        catch (Exception error)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: error preparing {item.Packet.GetType().Name}: {error}");
        }
    }

    private void ReleasePendingMarker(uint sequence)
    {
        foreach (var (actor, pending) in modelCues)
        {
            var index = pending.FindIndex(c => c.Packet is EffectPacket effect && effect.Sequence == sequence);
            if (index < 0) continue;
            var marker = pending[index];
            pending.RemoveAt(index);
            if (pending.Count == 0) modelCues.Remove(actor);
            Play(marker.Packet);
            return;
        }
    }

    private void DeliverToActor(Deferred item)
    {
        var packet = item.Packet;
        var actor = ActorOf(packet);
        if (packet is StatusListPacket)
        {
            Play(packet, Math.Max(0, world.Events.Elapsed - item.At));
            return;
        }
        if (!spawned.TryGetValue(actor, out var copy) || copy.Enemy == null ||
            copy.Enemy.SpawnConfig.Visibility == SpawnVisibility.InvisibleHelper || Readiness(actor) != true)
        {
            if (packet is CastPacket && PacketActor.IsSpawned(actor)) PlayCue(item, followed: false);
            else Play(packet);
            return;
        }
        if (modelCues.TryGetValue(actor, out var pending))
        {
            // A release ends its own bar even if the mesh never showed it.
            if (packet is ControlPacket { Category: 0x0E or 0x27 or 0x3C }) pending.Clear();
            if (packet is ControlPacket { Category: 0x0F } or CastPacket) pending.RemoveAll(c => c.Packet is CastPacket);
            if (packet is EffectPacket release)
                pending.RemoveAll(c => c.Packet is CastPacket cast && cast.ActionId == release.ActionId);
            if (packet is MovePacket or SetPosPacket or NpcKnockbackPacket)
                pending.RemoveAll(c => c.Packet is MovePacket or NpcKnockbackPacket);
            if (packet is ModelScalePacket) pending.RemoveAll(c => c.Packet is ModelScalePacket);
            if (VisibilityCue(packet))
                pending.RemoveAll(c => VisibilityCue(c.Packet) && (packet is ControlPacket { Category: 0x197 } ||
                    c.Packet is ControlPacket { Category: 0x24 }));
            DrainModelCues(actor);
        }
        if (packet is not (ControlPacket { Category: 0x197 or 0x24 } or CastPacket or
                EffectPacket or MovePacket or NpcKnockbackPacket or ModelScalePacket) || packet is EffectPacket effect && !VisualOnly(effect))
        {
            Play(packet);
            return;
        }
        if (!packet.RequiresModel || copy.Character!.IsModelReady)
        {
            PlayCue(item, followed: false);
            return;
        }
        // Update the simulation even if the native model can't animate the step yet.
        if (packet is MovePacket or NpcKnockbackPacket)
        {
            if (!TryMotion(packet, out var position, out var rotation)) return;
            latePoses.Remove(actor);
            Follow(actor, position, rotation);
        }
        if (!modelCues.TryGetValue(actor, out pending)) modelCues.Add(actor, pending = []);
        if (pending.Count == MaxCuesPerActor)
        {
            // Do not lose the latest pose or visibility behind a burst of VFX.
            var transient = pending.FindIndex(c => !VisibilityCue(c.Packet) &&
                c.Packet is not (MovePacket or NpcKnockbackPacket or CastPacket));
            if (transient < 0) return;
            pending.RemoveAt(transient);
        }
        pending.Add(item);
    }

    private void DrainModelCues(uint actor)
    {
        if (!modelCues.TryGetValue(actor, out var pending)) return;
        var now = world.Events.Elapsed;
        var character = Character(actor);
        if (pending.Count > 0 && character is { IsModelReady: false })
        {
            // Visibility is a state, not a transient animation. An unready P7
            // actor still needs its warp-end when the model finally arrives.
            pending.RemoveAll(c => c.Packet is CastPacket cast ? now - c.At >= cast.CastTime :
                !VisibilityCue(c.Packet) && c.Packet is not (MovePacket or NpcKnockbackPacket or ModelScalePacket) && now - c.At >= TransientSeconds);
            if (pending.Count > 0) return;
        }
        modelCues.Remove(actor);
        if (character == null) return;
        foreach (var item in pending) PlayCue(item, followed: true);
    }

    // The named target and the caster's model can arrive in either order.
    // Both waits use the same original receipt time, so neither restarts a bar.
    private void PlayCue(Deferred item, bool followed)
    {
        var age = Math.Max(0, world.Events.Elapsed - item.At);
        switch (item.Packet)
        {
            case CastPacket cast when age > 0:
                if (cast.CastTime > age) Play(cast with
                {
                    CastTime = cast.CastTime - age, OmenDelay = Math.Max(0, cast.OmenDelay - age)
                });
                break;
            case MovePacket or NpcKnockbackPacket when followed || age > 0:
                if (!followed && TryMotion(item.Packet, out var end, out var rotation))
                    Follow(ActorOf(item.Packet), end, rotation);
                Play(item.Packet, age);
                break;
            default:
                if (VisibilityCue(item.Packet) || item.Packet is ModelScalePacket || age < TransientSeconds) Play(item.Packet);
                break;
        }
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
            case SpeechKind.Voice when !Plugin.Config.SuppressBgm:
                if (!PacketActor.IsSeat(cue.Actor, out var role) || !world.Party.MutedBot(world.Party.Get(role)))
                    Natives.Bgm.PlayVoice(cue.Row);
                break;
            case SpeechKind.Yell: natives.RealDirector.ProcessNpcYell(speaker.EntityId, cue.Row, cue.Name); break;
            case SpeechKind.Balloon: natives.RealDirector.OpenYellBalloon(speaker.EntityId, cue.Row); break;
        }
    }

    // Eden's paired actions share one start, even when the other model arrives late.
    // TOP only depends on the arriving model because the departing actors may already be hidden.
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
            if (HostNow < group.Start || group.Tracks.Any(t => Readiness(t.Actor) != true || waiting.ContainsKey(t.Actor) ||
                (group.RequireAllModels || t.Actor == group.RequiredModel) &&
                (modelCues.ContainsKey(t.Actor) || Character(t.Actor) is not { IsModelReady: true })))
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

    private static bool TryMotion(GamePacket packet, out Vector3 position, out float rotation)
    {
        var (x, y, z, facing) = packet switch
        {
            MovePacket p => (p.X, p.Y, p.Z, p.Rotation),
            NpcKnockbackPacket p => (p.X, p.Y, p.Z, p.Rotation),
            _ => throw new ArgumentException("Expected an NPC motion packet.")
        };
        rotation = NetGuard.Rotation(facing);
        return NetGuard.TryPosition(x, y, z, out position);
    }

    private void PresentMotion(GamePacket packet, float? held)
    {
        var actor = ActorOf(packet);
        if (!TryMotion(packet, out var position, out var rotation)) return;
        var duration = packet is MovePacket move ? TravelSeconds(actor, position, move.Speed)
            : NetGuard.Clamp(((NpcKnockbackPacket)packet).DurationSeconds, 0f, 10f);
        var remaining = Math.Max(0, duration - held.GetValueOrDefault());
        ObserveLatePose(actor, position, rotation, remaining);
        var native = Character(actor);
        // ModelSync sends an in-place turn as a zero-speed ActorMove. It has
        // no travel to expire while the model loads. Keep the turn packet.
        var turn = packet is MovePacket { Speed: 0, Flags: ActorMoveFlags.None } && native?.Position == position;
        if (held != null && remaining == 0 && !turn) native?.SetPos(position, rotation);
        else if (packet is MovePacket step && native != null)
        {
            // Preserve the authored speed. The native move starts at the current
            // position, so skip the distance already travelled while loading.
            if (held > 0 && duration > 0)
                native.SetPos(Vector3.Lerp(native.Position, position, held.Value / duration), rotation);
            native.Move(position, rotation, step.Flags, NetGuard.Clamp(step.Speed, 0f, 100f));
        }
        else native?.NpcKnockback(position, rotation, remaining);
        if (held == null) Follow(actor, position, rotation);
    }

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
        modelCues.Remove(actor);
        foreach (var pending in modelCues.Values)
            for (var i = pending.Count - 1; i >= 0; --i)
            {
                var item = pending[i];
                if (WithoutActor(item.Packet, actor) is { } remaining) pending[i] = item with { Packet = remaining };
                else pending.RemoveAt(i);
            }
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
        modelCues.Clear();
        latePoses.Clear();
        hostTime = observedAt = 0;
        arenaFrames = 0;
    }
}
