using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P5;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Top;

// Keep each route explicit. Restart always returns to the selected opening,
// including after an in-place phase change.
internal sealed class TopControlDuty(Game game, uint? openingHealth = null) : IControlDuty
{
    internal const string Opening = "TopRun.P1.ProgramLoop";
    internal const string StackChasesFire = "TopRun.P1.StackChasesFire";
    internal const string FireChasesStack = "TopRun.P1.FireChasesStack";
    internal const string PantokratorStack = "TopRun.P1.Pantokrator.StackChasesFire";
    internal const string PantokratorFire = "TopRun.P1.Pantokrator.FireChasesStack";
    internal const string Twins = "TopRun.P2.Firewall";
    internal const string Intermission = "TopRun.P3.Intermission";
    internal const string HelloWorld = "TopRun.P3.HelloWorld";
    internal const string Monitors = "TopRun.P3.Monitors";
    internal const string P4 = "TopRun.P4.WaveCannons";
    internal const string P5 = "TopRun.P5.Dynamis";
    internal const string P6 = "TopRun.P6.AlphaOmega";
    internal bool Numerical => openingHealth is > 0;
    private string Scope => Numerical
        ? "本地练习，90 级装等 635，无食物。选「P1 从头」可连续打到 P6。P3 固定小电视。P5 可整段或单练，倒计时前可在游戏内选原打法或莫灵喵＋莫古力无脑塔。P6 单练预置三层潜能量和三格极限槽。"
        : "本地机制练习。P1 至 P6 可分开练习，P5 可单练任意一运。P6 单练预置三层潜能量和三格极限槽。";
    private TopRun? Selected => (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) as TopRun;

    public bool OwnsCurrentSession => game.Zone == TopZone.Instance && game.Mode == SessionMode.Local &&
        (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is null or TopRun;

    public string CurrentPhaseId
    {
        get
        {
            if (!OwnsCurrentSession || Selected is not { } run) return "";
            if (run.Phase == TopZone.P6) return P6;
            if (run.Phase == TopZone.P5) return run.P5Practice?.Id ?? P5;
            if (run.Phase == TopZone.P4) return P4;
            if (run.Monitors != null) return Monitors;
            if (run.Intermission != null) return Intermission;
            if (run.Phase == TopZone.P3 && run.Boss != null) return HelloWorld;
            return run.InTwins ? Twins : OpeningId(run);
        }
    }

    private static string OpeningId(TopRun run)
    {
        if (run.P5Practice is { } practice) return practice.Id;
        return run.Checkpoint switch
        {
            TopCheckpoint.P6 => P6,
            TopCheckpoint.P5 => P5,
            TopCheckpoint.P4 => P4,
            TopCheckpoint.Monitors => Monitors,
            TopCheckpoint.HelloWorld => HelloWorld,
            TopCheckpoint.Intermission => Intermission,
            _ when run.StartsAtTwins => Twins,
            _ => OpeningRoute(run.Route, run.StartsAtPantokrator)
        };
    }

    private static string OpeningRoute(TopRoute? route, bool pantokrator) => (route, pantokrator) switch
    {
        (TopRoute.StackChasesFire, true) => PantokratorStack,
        (TopRoute.FireChasesStack, true) => PantokratorFire,
        (TopRoute.StackChasesFire, false) => StackChasesFire,
        (TopRoute.FireChasesStack, false) => FireChasesStack,
        _ => Opening
    };

    private sealed class RoomRun(TopRoute? route, bool pantokrator, bool twins, TopCheckpoint checkpoint)
        : TopRun(TopRun.BeetleHealth, route, pantokrator, twins, checkpoint), Multiplayer.IRoomScaledEncounter;

    private TopRun? CreateRun(string id) => CreateRun(id, openingHealth);
    internal static TopRun? CreateRun(string id, uint? openingHealth, bool room = false)
    {
        TopRun Start(TopRoute? route = null, bool pantokrator = false, bool twins = false, TopCheckpoint checkpoint = TopCheckpoint.Opening)
            => room ? new RoomRun(route, pantokrator, twins, checkpoint) : new TopRun(openingHealth, route, pantokrator, twins, checkpoint);
        return id switch
        {
            Opening => Start(),
            StackChasesFire => Start(TopRoute.StackChasesFire),
            FireChasesStack => Start(TopRoute.FireChasesStack),
            PantokratorStack => Start(TopRoute.StackChasesFire, pantokrator: true),
            PantokratorFire => Start(TopRoute.FireChasesStack, pantokrator: true),
            Twins => Start(twins: true),
            Intermission => Start(checkpoint: TopCheckpoint.Intermission),
            HelloWorld => Start(checkpoint: TopCheckpoint.HelloWorld),
            Monitors => Start(checkpoint: TopCheckpoint.Monitors),
            P4 => Start(checkpoint: TopCheckpoint.P4),
            P5 => Start(checkpoint: TopCheckpoint.P5),
            P6 => Start(checkpoint: TopCheckpoint.P6),
            _ when TopP5Practice.All.FirstOrDefault(p => p.Id == id) is { } practice => Start(checkpoint: practice.Checkpoint),
            _ => null
        };
    }

    public DutyInfo Describe() => new()
    {
        id = "top", name = "欧米茄绝境验证战", available = true, validation = Scope,
        phases = Entries(Scope)
    };

    internal static PhaseInfo[] Entries(string scope)
    {
        PhaseInfo Entry(string id, string name, string strategy = "莫古力") =>
            new() { id = id, name = name, strategy = strategy, available = true, validation = scope };
        return
        [
            Entry(Opening, "P1 循环程序 · 单练"),
            Entry(StackChasesFire, "P1 从头 · 分摊追火", "莫古力 · 分摊追火"),
            Entry(FireChasesStack, "P1 从头 · 火追分摊", "莫古力 · 火追分摊"),
            Entry(PantokratorStack, "P1 全能之主 · 分摊追火", "莫古力 · 分摊追火"),
            Entry(PantokratorFire, "P1 全能之主 · 火追分摊", "莫古力 · 火追分摊"),
            Entry(Twins, "P2 双体 · 防御程序至二运"),
            Entry(Intermission, "P3 转场 · 狙击式波动炮"),
            Entry(HelloWorld, "P3 你好，世界"),
            Entry(Monitors, "P3 探测式波动炮 · 固定小电视", "莫古力 · 固定小电视"),
            Entry(P4, "P4 八方向波动炮", "莫古力 · P4 八方向炮"),
            Entry(P5, "P5 德尔塔至盲信", "原打法（近禁 1、远禁 2，二三运 Standard）或莫灵喵＋莫古力无脑塔"),
            .. TopP5Practice.All.Select(p => Entry(p.Id, p.Name, "原打法（" + p.Strategy + "）或莫灵喵＋莫古力无脑塔")),
            Entry(P6, "P6 宇宙记忆至最终狂暴", "莫古力八方 · 流星 MT 与 D3 换位 · Standard 极限技")
        ];
    }

    public void Enter(Action<ControlOutcome> completed) => Enter(Opening, completed);

    internal static uint[] PartyJobs(Game game, uint job)
    {
        var seats = NpcControlService.For(game).CreateLocalParty().Roster(job);
        if (seats.Count != 8 || seats.Count(s => s is PlayerSlot) != 1)
            throw new InvalidOperationException("绝欧练习需要八人固定队伍。");
        return seats.Select(s => s switch
        {
            PlayerSlot => job,
            BotSlot bot => (uint)bot.Preset.ClassJob,
            _ => throw new InvalidOperationException("绝欧本地队伍尚未就绪。")
        }).ToArray();
    }

    public CombatEquipment90? PracticeEquipment(uint job) =>
        Numerical ? CombatGear635.For(job, PartyJobs(game, job)) : null;

    internal static bool Matches(CombatEquipment90? gear, uint job, IReadOnlyList<uint> party) =>
        gear is { Sync: CombatJobSync.Level90Item635V1 } && gear.Practice.JobId == job &&
        gear.ConfiguredPartyJobs?.SequenceEqual(party) == true;

    public void Enter(string phaseId, Action<ControlOutcome> completed)
    {
        if (string.IsNullOrEmpty(phaseId)) phaseId = Opening;
        if (CreateRun(phaseId) is not { } run) { completed(new(false, "未开放的绝欧练习起点。")); return; }
        if (OwnsCurrentSession && game.ZoneReady) { completed(new(true, "已进入绝欧场地。")); return; }
        game.EnterPractice(run.Phase, error => completed(new(error == null, error ?? "已进入绝欧场地。")),
            expectsPlayerJob: Numerical);
    }

    void IControlDuty.Launch(DutyLaunch launch, Action<ControlOutcome> completed) =>
        Start(launch.Opening, launch.Seed, completed, launch.RerollOnRetry);

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed, seed == 0);

    internal void Start(string? phaseId, int seed, Action<ControlOutcome> completed, bool rerollOnRetry)
    {
        phaseId ??= Selected is { } selected ? OpeningId(selected) : "";
        if (CreateRun(phaseId) is not { } run) { completed(new(false, "未开放的绝欧练习起点。")); return; }
        if (!OwnsCurrentSession || !game.ZoneReady) { completed(new(false, "请先进入绝欧场地。")); return; }
        var openingSeed = Game.ResolvePracticeSeed(seed);
        RunScenarioParams Create()
        {
            var next = CreateRun(phaseId)!;
            if (Numerical && Plugin.Config?.TopP5Mlm == true) next.PrepareP5Strategy(TopP5Strategy.Mlm);
            return new(next, new Party(NpcControlService.For(game).CreateLocalParty()), 0, 0, openingSeed);
        }
        game.SelectPractice(Create, error => completed(new(error == null, error ??
            (game.Opening == null ? $"已开始{run.Name}。" : game.OpeningNotice))), rerollOnRetry || seed == 0);
    }

    public void Restart(int seed, Action<ControlOutcome> completed) =>
        Start(Selected is { } run ? OpeningId(run) : "", seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);

    internal bool SelectP5Strategy(TopP5Strategy strategy)
    {
        if (!Numerical || !OwnsCurrentSession || !game.ZoneReady || game.ActiveScenario != null ||
            game.Opening?.Requested == true || strategy is not (TopP5Strategy.Standard or TopP5Strategy.Mlm)) return false;
        Selected?.PrepareP5Strategy(strategy);
        Plugin.Config.TopP5Mlm = strategy == TopP5Strategy.Mlm;
        return true;
    }

    private sealed class Party(IPartyProvider selected) : IPartyProvider
    {
        public byte? ActionLevelCap => TopConstants.Level;
        public int DancePartnerSeat => selected.DancePartnerSeat;
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => selected.Roster(playerJob);
    }
}
