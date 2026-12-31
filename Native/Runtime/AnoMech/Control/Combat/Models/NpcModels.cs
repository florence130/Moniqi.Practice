#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal CombatJobModelBridge? GetOrCreateNpcModel(SimPartyNpc source, NpcCombatPreset preset) =>
        ResolveNpcModel(source, preset, prepareNpc: false);

    private CombatJobModelBridge? ResolveNpcModel(SimPartyNpc source, NpcCombatPreset preset, bool prepareNpc)
    {
        if (RoomCombatHost && Plugin.Multiplayer?.RemoteCombatSeat(source) == true) return null;
        var identity = CombatJobCatalog.Find(source.ClassJob);
        if (identity == null || source.Proxy == null || !transport!.TryBind(source, out var token)) return null;
        if (liveJobModels.TryGetValue(source, out var retained)) return prepareNpc ? null : retained;
        if (LocalEncounter90 != null && (EquipmentFor(source.ClassJob) is not { } selectedGear ||
            !prepareNpc && source.MaxHealth != selectedGear.Practice.MaxHealth)) return null;
        if (CurrentNpcPartyPreset(preset) is not { } composed) return null;

        var level = composed.Profile.Level;
        var synchronized = UsesSynchronized90(level, directHitsEnabled) || UsesSynchronizedEncounter(level, directHitsEnabled);
        if (prepareNpc && !synchronized) return null;
        var targetProfile = synchronized ? EncounterTargetProfileFor(level, directHitsEnabled) : null;
        var model = !prepareNpc && synchronized ? transport.TakePreparedNpc(source, token!, targetProfile) : null;
        model ??= CreateNpcModel(source, composed, identity, token!, synchronized, targetProfile, prepareNpc);
        if (prepareNpc) return model;

        Plugin.Multiplayer?.BindSeatChoices(source, model);
        liveJobModels.Add(source, model);
        try
        {
            if (model.EncounterTargetProfile != null) incomingModelWorldTimes[model] = game.World.Events.Elapsed;
            model.SetFriendlyParty(ModelParty());
            SubscribePartyResourceModel(model);
            return model;
        }
        catch
        {
            incomingModelWorldTimes.Remove(model);
            liveJobModels.Remove(source);
            model.Dispose();
            throw;
        }
    }

    // Prewarmed seats already own their dispatch, session and random streams.
    private CombatJobModelBridge CreateNpcModel(SimPartyNpc source, NpcCombatPreset preset, CombatJobIdentity identity,
        CombatActorToken token, bool synchronized, string? targetProfile, bool prepareNpc)
    {
        var engine = liveJobEngine ??= Plugin.PracticeEngines?.Take() ?? new();
        liveJobData ??= CombatJobNativeData.LoadEmbedded();
        var id = "npc-" + token.InstanceId.ToString("N");
        var actor = "npc:" + source.Role;
        var dispatch = Plugin.Multiplayer?.SeatDispatch(engine, source, id) ?? engine.Dispatch;
        if (!synchronized)
        {
            var host = new CombatModelHost(dispatch, transport!, action => NpcModelActionMetadata(source, action),
                Retain, () => engine.SessionRevision(id));
            return CreateStandaloneModel(host, id, token, identity, preset, preset.Profile, actor, localPlayer: false);
        }
        var synced = SynchronizedNpcJob(source, identity, preset);
        return synced.Create(dispatch, transport!, action => NpcModelActionMetadata(source, action), Retain, id, token,
            liveJobData, false, channel => CombatStream(actor, channel), () => engine.SessionRevision(id),
            targetProfile, targetProfile == null ? null : game.World.Events.Elapsed, prepareNpc: prepareNpc);
    }

    private CombatSyncedJob SynchronizedNpcJob(SimPartyNpc source, CombatJobIdentity identity, NpcCombatPreset preset)
    {
        if (EquipmentFor(source.ClassJob) is { } gear)
            return gear.Sync.IsLevel80()
                ? CombatSyncedJob.Equipped80(gear, preset.Action.Formula, player: false)
                : CombatSyncedJob.Equipped90(gear, preset.Action.Formula, player: false);

        var player = Plugin.Multiplayer?.IsPlayerRoomSeat(source) == true;
        return LocalEncounter90?.Sync.IsLevel80() == true
            ? CombatSyncedJob.Preset80(identity, CurrentPartyJobs(), player)
            : CombatSyncedJob.Preset90(preset, CurrentPartyJobs(), player);
    }
}
