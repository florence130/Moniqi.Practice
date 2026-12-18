using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Multiplayer;

internal interface IRoomCombatScenario : IScenario
{
    byte RequiredLevel { get; }
    bool AllowsJobOverride { get; }
}

// Stable room IDs occupy their own range, independent of catalog order and translated titles.
internal sealed record ProjectRoomDuty(int WireId, string Id, string Title, Func<IScenario> Create, bool Listed = true)
{
    internal static readonly IReadOnlyList<ProjectRoomDuty> All = [
        // Primary full-duty co-op entries (DSR Lv.90 & FRU Lv.100)
        new(0x10003, "dragonsong.combat90", "龙诗绝境战 · P1–P7 全程实战 (Lv.90)", () => new RoomDragonsongCombatRun()),
        new(0x10021, "fru.full", "伊甸绝境战 · P1–P5 全程实战 (Lv.100)", () => new FruEncounterScenario()),

        // Dragonsong's Reprise (DSR, Lv.90 i605) — stage entries
        new(0x10012, "dragonsong.p2",  "龙诗绝境战 · P2 骑神托尔丹起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Thordan, fullThordanOpening: true)),
        new(0x10013, "dragonsong.p3",  "龙诗绝境战 · P3 尼德霍格起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Nidhogg)),
        new(0x10014, "dragonsong.p4",  "龙诗绝境战 · P4 双龙眼起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Eyes)),
        new(0x10015, "dragonsong.p45", "龙诗绝境战 · P4.5 救援奥尔什方起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Rescue)),
        new(0x10016, "dragonsong.p5",  "龙诗绝境战 · P5 伪典托尔丹起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.ThordanReturns)),
        new(0x10017, "dragonsong.p6",  "龙诗绝境战 · P6 邪龙与圣龙起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Dragons)),
        new(0x10018, "dragonsong.p7",  "龙诗绝境战 · P7 龙威骑神起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.DragonKing)),

        // Futures Rewritten (FRU, Lv.100 i735) — stage entries
        new(0x10022, "fru.p2",   "伊甸绝境战 · P2 希瓦·米特隆起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Usurper)),
        new(0x10023, "fru.p25",  "伊甸绝境战 · P2.5 永久冰晶起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Ice)),
        new(0x10024, "fru.p3",   "伊甸绝境战 · P3 暗之巫女起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Oracle)),
        new(0x10025, "fru.p4",   "伊甸绝境战 · P4 双首领起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Both)),
        new(0x10026, "fru.p5",   "伊甸绝境战 · P5 潘多拉起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Pandora)),

        // Pure mechanic-only DSR entry
        new(0x10000, "dragonsong.full", "龙诗绝境战 · P1–P7 纯机制练习", () => new RoomDragonsongRun()),

        // Legacy unlisted UWU room duty retained for unit tests & wire compatibility
        new(0x10002, "uwu.garuda-thermal", "究极神兵 · 迦楼罗觉醒", () => new UwuGarudaThermal(), Listed: false)
    ];
    internal static readonly IReadOnlyList<ProjectRoomDuty> ListedDuties = All.Where(duty => duty.Listed).ToArray();
    internal static ProjectRoomDuty? FromWire(int value) => All.FirstOrDefault(duty => duty.WireId == value);
}

internal sealed class RoomDragonsongCombatRun : RoomDragonsongRun, IRoomCombatScenario
{
    public byte RequiredLevel => 90;
    public bool AllowsJobOverride => true;

    internal RoomDragonsongCombatRun() { }

    private RoomDragonsongCombatRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening)
        : base(label, sequence, fullThordanOpening)
    {
        UseEntryHealth = !fullThordanOpening;
    }

    internal static RoomDragonsongCombatRun FromPhase(IPhase phase, bool fullThordanOpening = false) =>
        new($"{phase.Name}–P7", ScenarioCatalog.Create().Scenarios
            .Where(s => s.Phase.Zone == DragonsongZone.Instance)
            .SkipWhile(s => s.Phase != phase)
            .ToArray(), fullThordanOpening);
}

internal class RoomDragonsongRun : DragonsongRun
{
    internal RoomDragonsongRun() => EnableOpeningCountdown();

    protected RoomDragonsongRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening = false)
        : base(label, sequence, fullThordanOpening) => EnableOpeningCountdown();
}
