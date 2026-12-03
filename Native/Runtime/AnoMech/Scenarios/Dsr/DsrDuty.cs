using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dsr;

public enum DsrStart { P1Knights, P1PureHeart, P2Thordan, P3Nidhogg, P4Eyes, P4Rescue, P5Thordan, P6Dragons, P7DragonKing }
public enum DsrProfileSet { Independent, PinnedDevelopment }
public sealed record DsrStartInfo(string Id, string Name, DsrStart Start, Rules.SanctityRouteProfile Profile = Rules.SanctityRouteProfile.LegacyPractice, Rules.WrathProfile WrathProfile = Rules.WrathProfile.LegacyPractice,Rules.SoulTetherProfile SoulProfile=Rules.SoulTetherProfile.LegacyPractice,Rules.WrothFlameProfile WrothProfile=Rules.WrothFlameProfile.LegacyPractice,DsrProfileSet ProfileSet=DsrProfileSet.Independent);

public static class DsrDuty
{
    public static IReadOnlyList<DsrStartInfo> Starts { get; } = Enum.GetValues<DsrStart>()
        .Select(start => new DsrStartInfo(start.ToString(), Rules.DsrEncounter.PhaseNames[(int)start], start))
        .Append(new("P2Thordan:PinnedAsuRoutes", "P2 骑神托尔丹 · 导入路线（独立版本）", DsrStart.P2Thordan, Rules.SanctityRouteProfile.PinnedAsuRoutes))
        .Append(new("P5Thordan:PinnedFirstTrio", "P5 假神托尔丹 · 首轮罪罚原始信号（独立版本）",DsrStart.P5Thordan,WrathProfile:Rules.WrathProfile.PinnedFirstTrio))
        .Append(new("P3Nidhogg:PinnedSoulTether","P3 尼德霍格 · 灵魂连线接线（独立版本）",DsrStart.P3Nidhogg,SoulProfile:Rules.SoulTetherProfile.PinnedSoulTether))
        .Append(new("P6Dragons:PinnedWrothFlames","P6 双龙 · 邪念之炎来源规则（独立版本）",DsrStart.P6Dragons,WrothProfile:Rules.WrothFlameProfile.PinnedWrothFlames))
        .Concat(Enum.GetValues<DsrStart>().Select(start=>new DsrStartInfo(start+":PinnedDevelopment",Rules.DsrEncounter.PhaseNames[(int)start]+" · 来源组合（未校准开发）",start,
            Rules.SanctityRouteProfile.PinnedAsuRoutes,Rules.WrathProfile.PinnedFirstTrio,Rules.SoulTetherProfile.PinnedSoulTether,Rules.WrothFlameProfile.PinnedWrothFlames,DsrProfileSet.PinnedDevelopment))).ToArray();
    public static DsrScenario Create(DsrStart start = DsrStart.P1Knights, Rules.SanctityRouteProfile profile = Rules.SanctityRouteProfile.LegacyPractice,Rules.WrathProfile wrathProfile=Rules.WrathProfile.LegacyPractice,Rules.SoulTetherProfile soulProfile=Rules.SoulTetherProfile.LegacyPractice,Rules.WrothFlameProfile wrothProfile=Rules.WrothFlameProfile.LegacyPractice,DsrProfileSet profileSet=DsrProfileSet.Independent) => new(start, sanctityProfile: profile,wrathProfile:wrathProfile,soulProfile:soulProfile,wrothProfile:wrothProfile,profileSet:profileSet);
    public static DsrScenario Create(DsrStartInfo preset)=>Create(preset.Start,preset.Profile,preset.WrathProfile,preset.SoulProfile,preset.WrothProfile,preset.ProfileSet);
    public static bool TryParsePreset(string id, out DsrStart start, out Rules.SanctityRouteProfile profile)
    {
        var found=TryParsePreset(id,out start,out profile,out var wrath);
        if(wrath==Rules.WrathProfile.LegacyPractice)return found;
        start=default;profile=default;return false;
    }
    public static bool TryParsePreset(string id,out DsrStart start,out Rules.SanctityRouteProfile profile,out Rules.WrathProfile wrathProfile)
    {
        var found=TryParsePreset(id,out start,out profile,out wrathProfile,out var soul);
        if(soul==Rules.SoulTetherProfile.LegacyPractice)return found;
        start=default;profile=default;wrathProfile=default;return false;
    }
    public static bool TryParsePreset(string id,out DsrStart start,out Rules.SanctityRouteProfile profile,out Rules.WrathProfile wrathProfile,out Rules.SoulTetherProfile soulProfile)
    {
        var found=TryParsePreset(id,out start,out profile,out wrathProfile,out soulProfile,out var wroth);
        if(wroth==Rules.WrothFlameProfile.LegacyPractice)return found;
        start=default;profile=default;wrathProfile=default;soulProfile=default;return false;
    }
    public static bool TryParsePreset(string id,out DsrStart start,out Rules.SanctityRouteProfile profile,out Rules.WrathProfile wrathProfile,out Rules.SoulTetherProfile soulProfile,out Rules.WrothFlameProfile wrothProfile)
    {
        var found=TryParsePreset(id,out start,out profile,out wrathProfile,out soulProfile,out wrothProfile,out var set);
        if(set==DsrProfileSet.Independent)return found;
        start=default;profile=default;wrathProfile=default;soulProfile=default;wrothProfile=default;return false;
    }
    public static bool TryParsePreset(string id,out DsrStart start,out Rules.SanctityRouteProfile profile,out Rules.WrathProfile wrathProfile,out Rules.SoulTetherProfile soulProfile,out Rules.WrothFlameProfile wrothProfile,out DsrProfileSet profileSet)
    {
        var preset=Starts.FirstOrDefault(p=>p.Id==id);
        start=preset?.Start??default;profile=preset?.Profile??default;wrathProfile=preset?.WrathProfile??default;soulProfile=preset?.SoulProfile??default;wrothProfile=preset?.WrothProfile??default;profileSet=preset?.ProfileSet??default;return preset!=null;
    }
    public static bool TryParseStart(string id, out DsrStart start) => Enum.TryParse(id, false, out start) && Enum.IsDefined(start);
    public const string DevelopmentValidation="实验入口·未校准开发集合：组合既有来源路线、灵魂接线、首轮罪罚与邪念之炎；连续战斗、FFLogs/攻略/通关录像对照及音画同步尚未验收。";
    public const bool NativeValidated = false;
    public const bool FullDutyReady = false;
    public const bool ExperimentalPresetsRunnable = true;
    public const string Validation = "实验预设可运行，未完成原生全流程验证；机制时间轴来自观察数据，伤害/治疗与救援门槛、连续机制 AI、阶段环境/天气/音乐尚未完整校准。";
}

public sealed class DsrZone : IZone
{
    public static DsrZone Instance { get; } = new();
    public string Name => "Dragonsong's Reprise";
    public uint TerritoryId => 968;
    public Vector3 Origin => new(100, 0, 100);
    public bool UsesScenarioDirectorInitialization => true;
    public bool FaceArenaOnFirstStart => true;
    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } = [new("None", [])];
    public DutyInitData DutyInitData { get; } = new(new EntranceBarrier(2007457, 8870882, 8870880, new(100, 2.384186E-07f, 118), 0), [], [], []);
}
