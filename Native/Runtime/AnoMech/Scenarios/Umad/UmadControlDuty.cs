using System;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Umad;

internal sealed class UmadControlDuty(Game game) : IControlDuty
{
    internal const int Waymark = 2;
    internal const string Title = "绝妖星乱舞";
    private string last = "UmadRun";
    public bool OwnsCurrentSession => game.Zone == UmadZone.Instance;
    public string CurrentPhaseId => (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is UmadRun run
        ? PracticeEntry.Umad[run.StartingStage - 1].Id : "";

    public DutyInfo Describe() => new()
    {
        id = "umad", name = Title, available = true, validation = "从所选阶段连续练习至 P5，团灭后回到所选起点。",
        phases = PracticeEntry.Umad.Select(entry => new PhaseInfo
        {
            id = entry.Id, name = entry.Label, available = true, strategy = "国服野队 · 阪鈴",
            validation = "使用入场时的 100 级职业。" + PracticeEntry.UmadProfile
        }).ToArray()
    };

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local)
        {
            completed(new(true, "已在绝妖星乱舞场地。"));
            return;
        }
        game.EnterPractice(UmadZone.P1, error => completed(new(error == null, error ?? "已进入绝妖星乱舞。")), expectsPlayerJob: true);
    }

    void IControlDuty.Launch(DutyLaunch launch, Action<ControlOutcome> completed) =>
        Start(launch.Opening, launch.Seed, completed, launch.RerollOnRetry);

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed, false);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
    public void Restart(int seed, Action<ControlOutcome> completed) => Start(last, seed, completed);

    internal void Start(string? id, int seed, Action<ControlOutcome> completed, bool reroll)
    {
        id ??= last;
        var stage = Array.FindIndex(PracticeEntry.Umad, entry => entry.Id == id) + 1;
        if (stage == 0 || !OwnsCurrentSession || game.Mode != SessionMode.Local)
        {
            completed(new(false, "请先进入绝妖星乱舞并选择有效阶段。"));
            return;
        }
        game.SelectPractice(() => new(new UmadRun(stage), NpcControlService.For(game).CreateEncounterParty(), 0, Waymark, seed), error =>
        {
            if (error == null) last = id;
            completed(new(error == null, error ?? game.OpeningNotice));
        }, reroll);
    }
}
