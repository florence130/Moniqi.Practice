using System;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Uwu;

internal sealed class UwuControlDuty(Game game) : IControlDuty
{
    private static IScenario[] Practices() => ScenarioCatalog.Create().Scenarios.Where(s => s.Phase.Zone == UwuZone.Instance).ToArray();
    private string lastPhase = nameof(UwuGarudaOpening);
    public bool OwnsCurrentSession => game.Zone == UwuZone.Instance;
    public string CurrentPhaseId => OwnsCurrentSession && game.ActiveScenario is { } active ? active.GetType().Name : "";
    public DutyInfo Describe() => new()
    {
        id = "uwu", name = "究极神兵绝境战", available = true, validation = "70 级 · 装等同步 375 · 专项练习",
        phases = Practices().Select(s => new PhaseInfo { id = s.GetType().Name, strategy = s.AiStrats.FirstOrDefault()?.Name, name = s switch
        {
            UwuGarudaOpening => "迦楼罗开场",
            UwuGarudaThermal => "迦楼罗觉醒 · 低气压与连线",
            UltimatePredation.UltimatePredationScenario => "究极追击",
            UltimateSuppression.UltimateSuppressionScenario => "究极压制",
            _ => s.DisplayName()
        }, available = true, validation = s switch
        {
            UwuGarudaOpening => "副坦接刺羽 · 集火柔羽 · 摩擦消层 · 姐妹连线觉醒",
            UwuGarudaThermal => "从刺羽致死开始 · 场中消层 · 双线接取",
            _ => "独立机制练习"
        } }).ToArray()
    };

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "已进入究极神兵绝境战")); return; }
        game.ZoneIn(UwuZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "已进入究极神兵绝境战")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        var practice = Practices().FirstOrDefault(s => s.GetType().Name == phaseId);
        if (practice == null || !OwnsCurrentSession) { completed(new(false, practice == null ? "未找到所选练习" : "请先进入究极神兵绝境战")); return; }
        int role = NpcControlService.For(game).PlayerRoleOverride;
        var roster = new UwuPracticeParty(role >= 0 ? (PartyRole)role : null);
        if (practice is UwuGarudaOpening) practice = new UwuGarudaOpening { PartyAttacks = true };
        game.StartScenario(new RunScenarioParams(practice, roster, 0, 0, seed), error =>
        {
            if (error == null) lastPhase = phaseId;
            completed(new(error == null, error ?? "已启动练习"));
        });
    }
    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhase, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
