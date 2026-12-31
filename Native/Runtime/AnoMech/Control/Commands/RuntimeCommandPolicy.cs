#nullable enable
using System;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

internal enum CommandScope { Local, Shared, RoomConnection, RoomLobby, RoomSetup, RoomProtection, Denied }

internal static class RuntimeCommandPolicy
{
    // Keep room-only operations out of local handlers, including during a live pull.
    internal static CommandScope Scope(string action, bool inRoom, bool host, bool canSetRoomAi) => action switch
    {
        "createRoom" or "joinRoom" or "leaveRoom" => CommandScope.RoomConnection,
        "roomSetup" => CommandScope.RoomSetup,
        "roomAlias" or "roomJob" or "roomSeat" or "roomSelect" or "roomStart" or "roomStop" => CommandScope.RoomLobby,
        "setPlayerAi" when inRoom => CommandScope.RoomLobby,
        "setInvincible" when inRoom => CommandScope.RoomProtection,
        "setBriefing" or "setLimitBreak" or "setAiPresentation" or "setAiBonuses" or "setPracticeOptions" => CommandScope.Shared,
        "setTeaching" when !inRoom || host => CommandScope.Shared,
        "setCasterMobileCast" or "setAutomaticMarks" when !inRoom || canSetRoomAi => CommandScope.Shared,
        _ => inRoom ? CommandScope.Denied : CommandScope.Local,
    };

    internal static bool ChangesRoster(ControlCommand command) =>
        command.action is "setPartySetup" or "setPlayerRole" or "setPracticeJob" ||
        command.action == "setNpc" && command.npc?.operation is "preset" or "job";

    internal static void ValidateTargets(ControlCommand command, DutyTargetFamily family)
    {
        if (command.dragonsongTargets is { Length: > 0 } pins)
        {
            if (!Accepts(command, family, DutyTargetFamily.Dragonsong, "dragonsong"))
                throw new InvalidOperationException("龙诗点名只能用于开始龙诗练习。");
            if (!DragonsongTargeting.TryCreate(pins, out _, out var error)) throw new InvalidOperationException(error);
        }
        if (command.fruTargets is { Length: > 0 } edenPins)
        {
            if (!Accepts(command, family, DutyTargetFamily.Eden, "fru"))
                throw new InvalidOperationException("伊甸点名只能用于开始伊甸练习。");
            if (!FruTargeting.TryCreate(edenPins, out _, out var error)) throw new InvalidOperationException(error);
        }
    }

    private static bool Accepts(ControlCommand command, DutyTargetFamily actual, DutyTargetFamily expected, string id) =>
        command.action == "roomStart"
            ? command.roomOptions?.scenario?.StartsWith(id + ".", StringComparison.Ordinal) == true
            : command.action is "start" or "jump" or "restart" && command.dutyId == id && actual == expected;
}
