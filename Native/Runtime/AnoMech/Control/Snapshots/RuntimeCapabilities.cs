#nullable enable
using System;
using System.Collections.Generic;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

internal readonly record struct RoomControls
{
    internal bool InSession { get; init; }
    internal bool CanManage { get; init; }
    internal bool Host { get; init; }
    internal bool CanProtect { get; init; }
    internal bool CanSetAi { get; init; }
    internal bool CanTeach { get; init; }
    internal bool LiveSeatAi { get; init; }
    internal bool LobbyReady { get; init; }
    internal bool LobbySeatAi { get; init; }
    internal bool CanStop { get; init; }
    internal bool CanReopen { get; init; }
}

internal readonly record struct PracticeFeatures
{
    internal bool PlayingCards { get; init; }
    internal bool CountingDown { get; init; }
    internal bool HasOpening { get; init; }
    internal bool CanAdjustLimitBreak { get; init; }
    internal bool Raidboss { get; init; }
    internal bool AiSettings { get; init; }
}

internal static class RuntimeCapabilities
{
    internal static string[] Build(PracticeFeatures features, RoomControls room, Action<List<string>> addLocal)
    {
        var result = new List<string>(48);
        if (!room.InSession && !features.PlayingCards) addLocal(result);
        AddShared(result, features, room);
        if (room.CanManage) AddRoom(result, room);
        if (features.PlayingCards)
            result.RemoveAll(item => item.StartsWith("command.", StringComparison.Ordinal) || item.StartsWith("npc.", StringComparison.Ordinal));
        return result.ToArray();
    }

    private static void AddShared(List<string> items, PracticeFeatures features, RoomControls room)
    {
        if (features.CountingDown) items.Add(ControlContract.CountingDown);
        else if (features.HasOpening) items.Add(ControlContract.WaitingForPull);
        items.AddRange([ControlContract.BriefingFeature, ControlContract.LastRunFeature, ControlContract.LimitBreakControlFeature,
            ControlContract.DragonsongTargetsFeature, ControlContract.FruTargetsFeature, ControlContract.PartyAssistsFeature, "command.setBriefing"]);
        if (features.CanAdjustLimitBreak) items.Add("command.setLimitBreak");
        if (features.Raidboss) items.Add(ControlContract.RaidbossFeature);
        items.Add(ControlContract.CueFeature);
        items.Add(PracticeActPage.Feature);
        if (!features.AiSettings) return;
        items.AddRange([ControlContract.AiBonusesFeature, ControlContract.AiSettingsFeature,
            ControlContract.GlobalReductionFeature, "command.setAiPresentation"]);
        if (!room.InSession || room.CanManage && room.CanSetAi) items.Add("command.setAiBonuses");
    }

    private static void AddRoom(List<string> items, RoomControls room)
    {
        items.AddRange([ControlContract.RoomSelectionFeature, ControlContract.RoomAliasFeature,
            ControlContract.RoomLanFeature, ControlContract.RoomKeyFeature]);
        if (!room.InSession)
        {
            items.AddRange(["command.createRoom", "command.joinRoom"]);
            return;
        }

        items.AddRange(["command.leaveRoom", "command.setPracticeOptions"]);
        if (room.CanProtect) items.Add("command.setInvincible");
        if (room.CanSetAi)
        {
            items.AddRange(["command.setCasterMobileCast", "command.setAutomaticMarks"]);
            if (room.CanTeach) items.Add("command.setTeaching");
        }
        if (room.LiveSeatAi) items.Add("command.setPlayerAi");
        if (room.LobbyReady)
        {
            items.AddRange(["command.roomAlias", "command.roomJob", "command.roomSeat"]);
            if (room.Host) items.Add("command.roomSelect");
            if (room.LobbySeatAi && !room.LiveSeatAi) items.Add("command.setPlayerAi");
            if (room.Host) items.Add("command.roomStart");
        }
        if (room.CanStop) items.Add("command.roomStop");
        if (room.CanReopen) items.Add("command.roomSetup");
    }
}
