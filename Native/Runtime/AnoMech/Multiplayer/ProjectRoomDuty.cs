using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Multiplayer;

// Stable room IDs occupy their own range, independent of catalog order and translated titles.
internal sealed record ProjectRoomDuty(int WireId, string Id, string Title, Func<IScenario> Create)
{
    internal static readonly IReadOnlyList<ProjectRoomDuty> All = [
        new(0x10003, "dragonsong.combat90", "龙诗绝境战 · P1–P7 职业与输出", () => new RoomDragonsongCombatRun()),
        new(0x10000, "dragonsong.full", "龙诗绝境战 · P1–P7 连续机制练习", () => new RoomDragonsongRun()),
        new(0x10002, "uwu.garuda-thermal", "究极神兵 · 迦楼罗觉醒", () => new UwuGarudaThermal())
    ];
    internal static ProjectRoomDuty? FromWire(int value) => All.FirstOrDefault(duty => duty.WireId == value);
}

internal sealed class RoomDragonsongCombatRun : RoomDragonsongRun { }

internal class RoomDragonsongRun : DragonsongRun
{
    internal RoomDragonsongRun() => EnableOpeningCountdown();
}
