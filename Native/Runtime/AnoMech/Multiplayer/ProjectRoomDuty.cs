using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using AnoMech.Scenarios.Training;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Uwu;

namespace AnoMech.Multiplayer;

internal interface IRoomCombatScenario : IScenario
{
    byte RequiredLevel { get; }
    bool AllowsJobOverride { get; }
}

internal interface IRoomScaledEncounter : IRoomCombatScenario, ICombatEncounter90
{
    byte IRoomCombatScenario.RequiredLevel => Sync.IsLevel80() ? (byte)80 : (byte)90;
    bool IRoomCombatScenario.AllowsJobOverride => true;
}

internal sealed class RoomTeaPrime() : TeaP3AlexanderPrimeScenario(numerical: true), IRoomScaledEncounter;

// The other three openings provide a practice floor only, as in local selection.
internal sealed class RoomTeaOpening(IScenario opening) : IRoomScaledEncounter
{
    public string Name => opening.Name;
    public IPhase Phase => opening.Phase;
    public bool CanComplete => opening.CanComplete;
    public IReadOnlyList<IScenarioAi> AiStrats => opening.AiStrats;
    public CombatJobSync Sync => CombatJobSync.Level80Item475V1;
    public CombatEquipment90 Equipment(uint job, IReadOnlyList<uint> party) => CombatGear475.For(job, party);
    public IReadOnlyList<SimEnemy> TargetsFor(SimCharacter source) => [];
    public void Run(SimWorld world, int? selectedAi) => opening.Run(world, selectedAi);
}

internal sealed class RoomTrainingScenario(int count, byte level, bool movement)
    : TrainingScenario(count, level, movement), IRoomCombatScenario
{
    public byte RequiredLevel => Level;
    public bool AllowsJobOverride => Level != 100;
}

internal sealed class RoomTraining80Scenario(int count, bool movement)
    : TrainingScenario(count, 80, movement), IRoomScaledEncounter
{
    public CombatJobSync Sync => CombatJobSync.Level80Item475V1;
    public CombatEquipment90 Equipment(uint job, IReadOnlyList<uint> party) => CombatGear475.For(job, party);
    public IReadOnlyList<SimEnemy> TargetsFor(SimCharacter source) => Dummies;
}

// Stable room IDs occupy their own range, independent of catalog order and translated titles.
internal sealed record ProjectRoomDuty(int WireId, string Id, string Title, Func<IScenario> Create, bool Listed = true)
{
    internal static readonly IReadOnlyList<ProjectRoomDuty> All = [
        // Primary full-duty co-op entries (DSR Lv.90 & FRU Lv.100)
        new(0x10003, "dragonsong.combat90", "龙诗绝境战 · P1–P7 全程实战 (Lv.90)", () => new RoomDragonsongCombatRun()),
        new(0x10021, "fru.full", "伊甸绝境战 · P1–P5 全程实战 (Lv.100)", () => new FruEncounterScenario()),

        // Dragonsong's Reprise (DSR, Lv.90 i605) — stage entries
        new(0x10031, "umad.full", "绝妖星乱舞 · P1–P5 全程实战 (Lv.100)", () => new Scenarios.Umad.UmadRun()),
        new(0x10032, "umad.p2", "绝妖星乱舞 · P2 神之凯夫卡起 (Lv.100)", () => new Scenarios.Umad.UmadRun(2)),
        new(0x10033, "umad.p3", "绝妖星乱舞 · P3 双神起 (Lv.100)", () => new Scenarios.Umad.UmadRun(3)),
        new(0x10034, "umad.p4", "绝妖星乱舞 · P4 凯夫卡的恶作剧起 (Lv.100)", () => new Scenarios.Umad.UmadRun(4)),
        new(0x10035, "umad.p5", "绝妖星乱舞 · P5 最终决战起 (Lv.100)", () => new Scenarios.Umad.UmadRun(5)),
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
        .. SharedOpenings(),

        // Legacy unlisted UWU room duty retained for unit tests & wire compatibility
        new(0x10002, "uwu.garuda-thermal", "究极神兵 · 迦楼罗觉醒", () => new UwuGarudaThermal(), Listed: false)
    ];
    internal static readonly IReadOnlyList<ProjectRoomDuty> ListedDuties = All.Where(duty => duty.Listed).ToArray();
    internal static ProjectRoomDuty? FromWire(int value) => All.FirstOrDefault(duty => duty.WireId == value);

    private static IEnumerable<ProjectRoomDuty> SharedOpenings()
    {
        // The first block of each continuous stage already has a wire ID above.
        // Other local starts must keep their exact block, including its entry HP.
        foreach (var opening in ScenarioCatalog.Create().Scenarios)
        {
            var name = opening.GetType().Name;
            if (opening.Phase.Zone == DragonsongZone.Instance)
            {
                var wire = name switch
                {
                    "DragonsongP1PureOfHeartScenario" => 1, "DragonsongP2StrengthOfTheWardScenario" => 2,
                    "DragonsongP2SanctityOfTheWardScenario" => 3, "DragonsongP2SanctityMeteorsScenario" => 4,
                    "DragonsongP2UltimateEndScenario" => 5, "DragonsongP5DeathOfTheHeavensScenario" => 6,
                    "DragonsongP6WrothFlamesScenario" => 7, "DragonsongP6TouchdownScenario" => 8,
                    _ => 0
                };
                if (wire != 0)
                    yield return new(0x10400 + wire, "dragonsong.block." + name, "龙诗 · " + opening.DisplayName(),
                        () => RoomDragonsongCombatRun.FromBlock(opening));
            }
            else if (opening.Phase.Zone == FruZone.Instance)
            {
                var wire = name switch
                {
                    "FruP2DiamondDustScenario" => 1, "FruP2LightRampantScenario" => 2,
                    "FruP3UltimateRelativityScenario" => 3, "FruP3ApocalypseScenario" => 4,
                    "FruP4DarklitDragonsongScenario" => 5, "FruP4CrystallizeTimeScenario" => 6,
                    "FruP5FulgentBladeScenario" => 7, "FruP5ParadiseRegainedScenario" => 8,
                    _ => 0
                };
                if (wire != 0)
                    yield return new(0x10500 + wire, "fru.drill." + name, "伊甸 · 专项 · " + opening.DisplayName(),
                        () => ScenarioCatalog.Create().Scenarios.Single(s => s.GetType() == opening.GetType()));
            }
        }
        yield return new(0x10409, "dragonsong.rescueToP5", "龙诗 · P4.5–P5 练习", RoomDragonsongCombatRun.RescueToP5);
        foreach (var entry in TopControlDuty.Entries(""))
        {
            var wire = entry.id switch
            {
                TopControlDuty.Opening => 1, TopControlDuty.StackChasesFire => 2, TopControlDuty.FireChasesStack => 3,
                TopControlDuty.PantokratorStack => 4, TopControlDuty.PantokratorFire => 5, TopControlDuty.Twins => 6,
                TopControlDuty.Intermission => 7, TopControlDuty.HelloWorld => 8, TopControlDuty.Monitors => 9,
                TopControlDuty.P4 => 10, TopControlDuty.P5 => 11, TopControlDuty.P6 => 12,
                "TopRun.P5.Delta" => 13, "TopRun.P5.Sigma" => 14, "TopRun.P5.Omega" => 15,
                _ => throw new InvalidOperationException($"Missing room ID for {entry.id}")
            };
            yield return new(0x10100 + wire, "top." + entry.id, "绝欧 · " + entry.name + " (Lv.90)",
                () => TopControlDuty.CreateRun(entry.id, TopRun.BeetleHealth, room: true)!);
        }
        foreach (var entry in TeaControlDuty.Entries())
        {
            var wire = entry.id switch
            {
                TeaControlDuty.P1 => 1, TeaControlDuty.P2 => 2, TeaControlDuty.P3Na => 3,
                TeaControlDuty.P3Cn => 4, TeaControlDuty.P4 => 5,
                _ => throw new InvalidOperationException($"Missing room ID for {entry.id}")
            };
            yield return new(0x10200 + wire, "tea." + entry.id, "绝亚 · " + entry.name + " (Lv.80)",
                () => entry.id is TeaControlDuty.P3Na or TeaControlDuty.P3Cn
                    ? new RoomTeaPrime { OpeningId = entry.id }
                    : new RoomTeaOpening(TeaControlDuty.CreateScenario(entry.id)!));
        }
        foreach (byte level in new byte[] { 100, 90, 80 })
        foreach (var layout in new[] { 1, 3, 5, 6, 7 })
        {
            var count = layout <= 5 ? layout : 1;
            var name = layout switch { 6 => "近距离木人", 7 => "移动木人", _ => $"{count} 个木人" };
            yield return new(0x10300 + level * 8 + layout, $"training.{level}.{layout}", $"木人 · {level} 级 · {name}",
                () => level == 80
                    ? new RoomTraining80Scenario(count, layout == 7) { UsesSelectedProfile = true, CloseRange = layout == 6 }
                    : new RoomTrainingScenario(count, level, layout == 7) { UsesSelectedProfile = true, CloseRange = layout == 6 });
        }
    }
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

    internal static RoomDragonsongCombatRun FromBlock(IScenario first) =>
        new($"{first.Phase.Name}–P7", DragonsongRunFrom.From(first), false);

    internal static RoomDragonsongCombatRun RescueToP5() =>
        new("P4.5–P5", ScenarioCatalog.Create().Scenarios.Where(s =>
            s.Phase == DragonsongZone.Rescue || s.Phase == DragonsongZone.ThordanReturns).ToArray(), false)
        { UseEntryHealth = false };
}

internal class RoomDragonsongRun : DragonsongRun
{
    internal RoomDragonsongRun() => EnableOpeningCountdown();

    protected RoomDragonsongRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening = false)
        : base(label, sequence, fullThordanOpening) => EnableOpeningCountdown();
}
