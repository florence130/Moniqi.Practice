#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat.Player;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // The native button targets self. The source emits one periodic template, without a selected enemy.
    private sealed record FlameChannel(string Sequence, Vector3 Position, float Rotation, byte Radius, double Started)
    {
        internal readonly HashSet<double> Ticks = [];
    }
    private FlameChannel? flamethrower;

    // A queued application can arrive after the player has already moved.
    private double cancelFlameUntil = double.NegativeInfinity;
    private void EndFlamethrower()
    {
        if (flamethrower is not { } channel) return;
        cancelFlameUntil = Math.Max(channel.Started + 1, snapshot.GetProperty("time").GetDouble());
        flamethrower = null;
    }

    private void BeginOrEndFlamethrower(string sequence)
    {
        EndFlamethrower();
        if (inputActions.GetValueOrDefault(sequence) == "FLAMETHROWER" && NativeMetadata(7418) is { EffectRange: > 0 } row &&
            transport.TryRead(source, out var actor, out _) && actor is { Alive: true })
        {
            cancelFlameUntil = double.NegativeInfinity;
            flamethrower = new(sequence, actor.Position, actor.Rotation, row.EffectRange, snapshot.GetProperty("time").GetDouble());
        }
    }

    private bool ChannelStillActive()
    {
        if (flamethrower is { } channel && !cancelledInputs.Contains(channel.Sequence) &&
            InputContextCurrent?.Invoke(channel.Sequence) != false && transport.TryRead(source, out var actor, out _) &&
            actor is { Alive: true } && actor.Position == channel.Position && actor.Rotation == channel.Rotation &&
            snapshot.GetProperty("time").GetDouble() - channel.Started <= 11) return true;
        EndFlamethrower();
        return false;
    }

    private IEnumerable<(JsonElement Entry, CombatActorToken? Victim)> FlamethrowerApplications(JsonElement entries, JsonElement potency)
    {
        if (!ChannelStillActive() || flamethrower is not { } channel || !confirmedInputs.Contains(channel.Sequence) ||
            OriginOf(potency) is { } origin && origin != channel.Sequence || entries.GetArrayLength() == 0 ||
            !channel.Ticks.Add(potency.GetProperty("applicationTime").GetDouble())) yield break;
        var cone = new PlayerTargeting.Area(3, channel.Radius, 0, true, 7418);
        foreach (var token in FieldEnemiesAt(channel.Position, channel.Radius))
            if (transport.TryRead(token, out var enemy, out _) && enemy != null &&
                cone.Hits(channel.Position, channel.Rotation, channel.Position, enemy.Position, enemy.HitboxRadius, 0))
                yield return (entries[0], token);
    }
}
