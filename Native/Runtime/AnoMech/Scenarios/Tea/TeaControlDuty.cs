using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Tea;

public sealed class TeaControlDuty(Game game) : IControlDuty
{
    public const string P1 = "Tea.P1.LivingLiquid";
    public const string P2 = "Tea.P2.BjCc";
    public const string P3Na = "Tea.P3.AlexanderPrime.NA";
    public const string P3Cn = "Tea.P3.AlexanderPrime.CN";
    public const string P4 = "Tea.P4.PerfectAlexander";


    public bool OwnsCurrentSession => game.Zone == TeaZone.Instance && game.Mode == SessionMode.Local;

    public string CurrentPhaseId => OwnsCurrentSession && (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is { } scenario
        ? Id(scenario) : "";

    public DutyInfo Describe() => new()
    {
        id = "tea",
        name = "绝亚历山大",
        available = true,
        validation = "Lv.80 / i475。鱼子酱路线从 P1 或 P2 连续练习至 P4，P3 另有 NAUR 与鱼子酱单段练习。",
        phases = Entries()
    };

    internal static PhaseInfo[] Entries() =>
        [
            Entry(P1, "P1 有生命活水 · CN 鱼子酱", "CN 鱼子酱"),
            Entry(P2, "P2 残暴正义号 / 巡航驱逐者 · CN 鱼子酱", "CN 鱼子酱"),
            Entry(P3Na, "P3 至尊亚历山大 · NAUR", "NAUR"),
            Entry(P3Cn, "P3 至尊亚历山大 · CN 鱼子酱", "CN 鱼子酱"),
            Entry(P4, "P4 完美亚历山大 · CN 鱼子酱", "CN 鱼子酱"),
        ];

    public void Enter(Action<ControlOutcome> completed) => Enter(P1, completed);

    public void Enter(string phaseId, Action<ControlOutcome> completed)
    {
        if (string.IsNullOrEmpty(phaseId)) phaseId = P1;
        if (CreateScenario(phaseId) is not { } scenario) { completed(new(false, "未开放的绝亚阶段入口。")); return; }
        if (OwnsCurrentSession && game.ZoneReady)
        {
            completed(new(true, "已进入绝亚历山大场地。"));
            return;
        }
        game.EnterPractice(scenario.PreparationPhase, error => completed(new(error == null, error ?? "已进入绝亚历山大场地。")),
            expectsPlayerJob: scenario is ICombatEncounter90 { Sync: not CombatJobSync.Standalone });
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        if (!OwnsCurrentSession || !game.ZoneReady)
        {
            completed(new(false, "请先进入绝亚历山大场地。"));
            return;
        }
        if (CreateScenario(phaseId) is not { } selected)
        {
            completed(new(false, "未开放的绝亚阶段入口。"));
            return;
        }
        var selectedAi = phaseId == P3Cn ? 1 : 0;
        RunScenarioParams Create() => new(CreateScenario(phaseId)!, new Party(NpcControlService.For(game).CreateLocalParty()),
            selectedAi, phaseId == P3Na ? 0 : TeaZone.CnWaymark, seed);
        game.SelectPractice(Create, error => completed(new(error == null, error ??
            (game.Opening == null ? $"已开始{selected.Name}。" : game.OpeningNotice))));
    }

    public void Restart(int seed, Action<ControlOutcome> completed) =>
        Start(CurrentPhaseId, seed, completed);

    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) =>
        Start(phaseId, seed, completed);

    internal CombatEquipment90 PracticeEquipment(uint job) => CombatGear475.For(job, PartyJobs(game, job));

    internal static bool Matches(CombatEquipment90? gear, uint job, IReadOnlyList<uint> party) =>
        gear is { Sync: CombatJobSync.Level80Item475V1 } && gear.Practice.JobId == job &&
        gear.ConfiguredPartyJobs?.SequenceEqual(party) == true;

    internal static uint[] PartyJobs(Game game, uint job)
    {
        var jobs = NpcControlService.For(game).CreateLocalParty().Roster(job)
            .Select(slot => slot switch
            {
                PlayerSlot => job,
                BotSlot bot => (uint)bot.Preset.ClassJob,
                _ => 0u,
            }).ToArray();
        if (jobs.Length != 8 || jobs.Any(id => id == 0))
            throw new InvalidOperationException("绝亚练习需要八人固定队伍。");
        return jobs;
    }

    private static PhaseInfo Entry(string id, string name, string? strategy = null) =>
        new() { id = id, name = name, strategy = strategy, available = true, validation = "Lv.80 / i475，共享战斗框架。" };

    private static string Id(IScenario scenario) => scenario switch
    {
        TeaRun run => run.OpeningId,
        TeaP3AlexanderPrimeScenario run => run.OpeningId,
        _ => scenario.GetType().Name,
    };

    internal static IScenario? CreateScenario(string id) => id switch
    {
        P1 => new TeaP1OpeningScenario { Numerical = true },
        P2 => new TeaP2OpeningScenario { Numerical = true },
        P3Na or P3Cn => new TeaP3AlexanderPrimeScenario(numerical: true) { OpeningId = id },
        P4 => new TeaP4OpeningScenario { Numerical = true },
        _ => null,
    };

    private sealed class Party(IPartyProvider selected) : IPartyProvider
    {
        public byte? ActionLevelCap => TeaConstants.Level;
        public int DancePartnerSeat => selected.DancePartnerSeat;
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => selected.Roster(playerJob);
    }
}
