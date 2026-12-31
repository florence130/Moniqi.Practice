#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private RoomControls ReadRoomControls(MultiplayerManager? room, bool ready)
    {
        if (room == null) return default;
        var access = new RoomControls { InSession = room.InSession, CanManage = CanManageRooms };
        if (!access.CanManage || !access.InSession) return access;
        var lobby = ConnectedLobby(room);
        return access with
        {
            Host = room.IsHost,
            CanProtect = room.CanProtectMySeat,
            CanSetAi = room.CanSetRoomAiBonuses,
            CanTeach = ready && game.Mode == SessionMode.Host,
            LiveSeatAi = room.CanChangeLiveSeatAi,
            LobbyReady = lobby,
            LobbySeatAi = lobby && (room.IsHost || !room.IsVersionMismatched(room.Session.HostId)) &&
                MultiplayerManager.SupportsSeatAi(room.TryResolveScenario()),
            CanStop = stopRoom != null && room.CanReturnToOpening,
            CanReopen = room.CanReopenSetup,
        };
    }

    private AiBonusSettings? ReadAiSettings(MultiplayerManager? room)
    {
        var settings = room?.InSession == true ? room.Session.AiBonuses?.Copy()
            : CanSetLocalAiBonuses ? Plugin.Config.ReadAiBonuses() : null;
        if (settings == null) return null;
        settings.model = Plugin.Config.AiModel;
        settings.muteVoices = Plugin.Config.MuteAiVoices;
        return settings;
    }

    private void AddLocalControls(List<string> items, bool ready, bool entryAllowed, bool zoneAvailable,
        DutyInfo[] catalog, SimCharacter[] actors, NpcControlService npcs, bool hasGearsets)
    {
        var local = ready && game.Mode == SessionMode.Local;
        items.AddRange(["command.leave", "command.setInvincible", "command.setCasterMobileCast", "command.setAutomaticMarks", "command.setPracticeOptions", "command.setSpeed"]);
        if (!Busy && local && (game.ActiveScenario != null || game.Opening != null)) items.Add("command.reset");
        if (local) items.Add("command.setTeaching");
        if (!Busy && game.CanSetRetrySeed) items.Add("command.setRetrySeed");
        if (local && Plugin.Presentation != null) items.Add("command.setPresentation");
        if (combat?.PlayerAiEnabled == true || !Busy && ready && combat?.CanEnablePlayerAi == true) items.Add("command.setPlayerAi");
        if (Plugin.ClientState.IsLoggedIn && game.Zone == null && ZoneControl.Current?.IsContained != true)
        {
            if (calibration != null) items.AddRange(["command.armCalibration", "command.stopCalibration"]);
            if (combat != null) items.Add("command.refreshCombatProfile");
        }
        if (!Busy) AddProbeControls(items, local);
        if (entryAllowed && catalog.Any(d => d.available)) items.Add("command.enter");
        if (zoneAvailable && catalog.Any(d => d.available && d.phases.Any(p => p.available)))
            items.AddRange(["command.start", "command.restart", "command.jump"]);
        if (ready) AddNpcControls(items, actors, npcs, local);
        if (hasGearsets) items.Add("command.equipPracticeGearset");
    }

    private void AddProbeControls(List<string> items, bool local)
    {
        if (combat?.CanConfigureNextRunNpcAi == true) items.Add("command.configureNextRunNpcAi");
        if (combat?.CanConfigureNextRunDirectHits == true) items.Add("command.configureNextRunDirectHits");
        if (local && game.ActiveScenario == null && combat is { IsDsrAttributeWorld: true, HasActualDsrCapture: true } && !practiceJob.Active)
            items.AddRange(["command.setActualDsrAttributes", "command.setActualDsrPartyAttributes"]);
        if (combat?.CanArmEncounterIncomingReference == true) items.Add("command.armEncounterIncomingReference");
        var healing = combat?.CanValidateNpcHealing == true;
        if (healing) items.Add("command.validateNpcHealing");
        if (combat?.CanValidateNpcDefense == true) items.Add("command.validateNpcDefense");
        if (healing) items.Add("command.validateHealerBarrier");
        if (CanValidatePracticeAction) items.Add("command.validatePracticeAction");
        if (CanValidatePracticeJobInput) items.Add("command.validatePracticeJobInput");
        if (CanValidateBarrageBuff) items.Add("command.validatePracticeBarrageBuff");
        if (CanValidateBarrageShot) items.Add("command.validatePracticeBarrageShot");
        if (CanValidatePracticeJobSupport) items.AddRange(["command.validatePracticeJobSupport", "command.validatePracticeJobGround"]);
        if (CanValidatePracticeCure) items.Add("command.validatePracticeCure");
        if (CanValidatePracticeAdloquium) items.Add("command.validatePracticeAdlo");
        if (game.Zone == null && combat != null) items.Add("command.validateAllJobs");
    }

    private void AddNpcControls(List<string> items, SimCharacter[] actors, NpcControlService npcs, bool local)
    {
        var ownRoster = game.Zone == Scenarios.ActionLab.ActionLabZone.Instance;
        var move = !ownRoster && actors.Any(a => a is SimNpc and not SimNetworkPuppet);
        if (move) items.AddRange(["command.setNpc", "npc.move", "npc.rotate"]);
        if (actors.Any(a => a is SimPartyNpc)) items.Add("npc.ai");
        if (ownRoster || !local || game.ActiveScenario != null || game.Opening?.Requested == true) return;
        if (!Busy)
        {
            if (npcs.SupportsPartySetup) items.Add("command.setPartySetup");
            items.AddRange(["command.setPlayerRole", "command.setPracticeJob"]);
        }
        if (!move) items.Add("command.setNpc");
        items.Add(npcs.FixedDpsPractice ? "party.fixedDpsSeats" : "npc.preset");
    }
}
