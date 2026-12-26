#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    // This transport and its interpreter belong to one combat session. Prepared
    // sources stay outside the active roster until the normal Model call admits them.
    private readonly Dictionary<SimPartyNpc, CombatJobModelBridge> preparedNpcs = [];
    private (SimCharacter Actor, uint Job)[]? preparedRoster;
    private int preparedSeed;
    private int nextPreparationSeat;

    private static bool Unclaimed(SimPartyNpc bot) =>
        Plugin.Multiplayer is not { IsHost: true } room || !room.Session.ClaimedBy.ContainsKey(bot.Role);

    private bool SamePreparedRoster()
    {
        if (preparedRoster == null || preparedSeed != world.Rng.Seed) return false;
        for (var i = 0; i < preparedRoster.Length; i++)
        {
            var (actor, job) = preparedRoster[i];
            if (!ReferenceEquals(world.Party.Get(i), actor) ||
                actor.Proxy is not { Exists: true } proxy || proxy.ClassJob != job) return false;
        }
        return true;
    }

    internal void PrepareNextNpc(Func<SimPartyNpc, CombatJobModelBridge?> create)
    {
        if (nextPreparationSeat >= 8 || !Ready || !JobSync.IsSynchronized()) return;
        if (preparedRoster == null)
        {
            for (var i = 0; i < 8; i++)
                if (world.Party.Get(i) is not { Proxy: { Exists: true, ClassJob: > 0 } }) return;
            preparedRoster = new (SimCharacter, uint)[8];
            for (var i = 0; i < 8; i++)
            {
                var actor = world.Party.Get(i)!;
                preparedRoster[i] = (actor, actor.Proxy!.ClassJob);
            }
            preparedSeed = world.Rng.Seed;
        }
        if (!SamePreparedRoster()) return;
        while (nextPreparationSeat < 8)
        {
            if (world.Party.Get(nextPreparationSeat++) is not SimPartyNpc
                { IsActive: true, Dead: false, PacketSpawnPending: false, AiEnabled: true } bot ||
                !Unclaimed(bot) || bot.Proxy?.ClassJob != bot.ClassJob) continue;
            try
            {
                if (create(bot) is { } model) preparedNpcs.Add(bot, model);
            }
            catch (Exception error)
            {
                DiagnosticLog.Warn($"[PracticeFrame] NPC preparation skipped for {bot.Role}: {error.Message}");
            }
            return;
        }
    }

    internal CombatJobModelBridge? TakePreparedNpc(SimPartyNpc bot, CombatActorToken token, string? targetProfile)
    {
        if (!preparedNpcs.Remove(bot, out var model)) return null;
        if (model.SourceActor != token || model.EncounterTargetProfile != targetProfile ||
            !ReferenceEquals(world.Party.Get(bot.Role), bot) || bot.Proxy?.ClassJob != bot.ClassJob ||
            !Unclaimed(bot) || !SamePreparedRoster())
        {
            model.Dispose();
            return null;
        }
        try
        {
            model.BindPreparedNpc(world.Events.Elapsed);
            Control.EmbeddedJobEngine.Timing.ReusedNpc();
            return model;
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    internal void ClearPreparedNpcs()
    {
        foreach (var model in preparedNpcs.Values) model.Dispose();
        preparedNpcs.Clear();
        preparedRoster = null;
        nextPreparationSeat = 0;
    }
}
