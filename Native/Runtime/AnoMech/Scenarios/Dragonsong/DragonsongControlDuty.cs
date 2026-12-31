using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Dragonsong;

// The bridge also exposes individual mechanic blocks for development. Both player pickers
// select the same phase openings from this catalog.
public sealed class DragonsongControlDuty : IControlDuty
{
    private const string Validation = "莫古力打法：从任一阶段开始都会连续打到P7，Boss只在被击杀或到达血量门槛时结束（玩家AI默认开启，可在开始前关闭）。";
    internal const string ResumeId = nameof(DragonsongRun) + ".ResumePractice";
    private readonly Game game;
    private readonly DragonsongPracticeSave progress;

    public DragonsongControlDuty(Game game) : this(game, Plugin.PluginInterface?.GetPluginConfigDirectory()) { }

    internal DragonsongControlDuty(Game game, string? directory)
    {
        this.game = game;
        progress = new(directory);
    }

    private string lastPhaseId = "";

    private static IReadOnlyList<IScenario> Scenarios
        => [.. DragonsongRegistration.Scenarios(), new DragonsongP5Run(), new DragonsongThordanCheckpoint(), new DragonsongRun()];

    private static string Id(IScenario scenario) => scenario.GetType().Name;

    public bool OwnsCurrentSession => game.Zone == DragonsongZone.Instance;
    // A phase started on its own runs as DragonsongRunFrom; it still reads as the phase that was chosen.
    public string CurrentPhaseId => (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is { } active && active.Phase.Zone == DragonsongZone.Instance
        ? active is DragonsongRunFrom ? lastPhaseId : Id(active) : "";

    public DutyInfo Describe()
    {
        var scenarios = Scenarios;
        return new()
        {
            id = "dragonsong", name = "龙诗绝境战（重构）", available = true, validation = Validation,
            phases = scenarios.Select(s => new PhaseInfo
            {
                id = Id(s), strategy = s.AiStrats.FirstOrDefault()?.Name,
                name = s.DisplayName(),
                available = true, validation = Validation
            }).Concat(ResumeEntry(scenarios)).ToArray()
        };
    }

    private static string SavedOpening(DragonsongBookmark saved, IReadOnlyList<IScenario> scenarios) =>
        saved.Phase == DragonsongZone.Thordan.Name ? nameof(DragonsongThordanCheckpoint) :
        Id(scenarios.First(s => s.Phase.Name == saved.Phase));

    private IEnumerable<PhaseInfo> ResumeEntry(IReadOnlyList<IScenario> scenarios)
    {
        if (progress.Saved is { } saved)
            yield return new PhaseInfo { id = ResumeId, resumePhaseId = SavedOpening(saved, scenarios),
                strategy = scenarios[0].AiStrats.FirstOrDefault()?.Name, name = $"继续龙诗练习 · {saved.Phase}", available = true,
                validation = $"从 {saved.Phase} 开场重新练习，使用存档种子 {saved.Seed} 和当前配队的初始资源。" };
    }

    public void Enter(Action<ControlOutcome> completed) => Enter(nameof(DragonsongRun), completed);

    public void Enter(string phaseId, Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already in Dragonsong")); return; }
        var scenarios = Scenarios;
        if (phaseId == ResumeId && progress.Saved is { } saved) phaseId = SavedOpening(saved, scenarios);
        var preview = scenarios.FirstOrDefault(s => Id(s) == phaseId);
        game.EnterPractice(preview?.PreparationPhase ?? DragonsongZone.Knights,
            error => completed(new(error == null, error ?? "Entered Dragonsong")),
            expectsPlayerJob: Plugin.Config?.DragonsongRealDamage == true);
    }

    DutyTargetFamily IControlDuty.TargetFamily => DutyTargetFamily.Dragonsong;

    void IControlDuty.Launch(DutyLaunch launch, Action<ControlOutcome> completed) =>
        Start(launch.Opening ?? lastPhaseId, launch.Seed, launch.Targets, completed, launch.RerollOnRetry);

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, null, completed);

    internal void Start(string phaseId, int seed, DragonsongTarget[]? targets, Action<ControlOutcome> completed, bool rerollOnRetry = false)
    {
        var scenarios = Scenarios;
        if (phaseId == ResumeId)
        {
            if (progress.Saved is not { } saved) { completed(new(false, "没有可恢复的龙诗阶段存档。")); return; }
            phaseId = SavedOpening(saved, scenarios);
            seed = saved.Seed;
        }
        if (scenarios.FirstOrDefault(s => Id(s) == phaseId) is not { } scenario) { completed(new(false, "Unknown Dragonsong phase")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter Dragonsong before starting")); return; }
        var selectedTargets = targets?.Select(pin => pin.Copy()).ToArray();
        // A retry keeps the chosen entry and pins. The opening owns the seed for this pull.
        RunScenarioParams Create()
        {
            var entry = Scenarios.First(s => Id(s) == phaseId);
            var run = entry as DragonsongRun ?? new DragonsongRunFrom(entry);
            run.ConfigureTargets(selectedTargets);
            run.EnableOpeningCountdown();
            run.PhaseReached += phase =>
            {
                if (game.ActiveScenario == run && !game.GodMode && game.Status == SessionStatus.Running &&
                    DragonsongFight.Of(game.World) != null) progress.Record(phase, game.World.Rng.Seed);
            };
            return new(run, NpcControlService.For(game).CreateLocalParty(selectedDsr90: true), 0, 0, seed);
        }
        game.SelectPractice(Create, error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? (game.Opening != null ? game.OpeningNotice : "Started " + scenario.DisplayName())));
        }, rerollOnRetry);
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    internal void Restart(int seed, DragonsongTarget[]? targets, Action<ControlOutcome> completed, bool rerollOnRetry = false) =>
        Start(lastPhaseId, seed, targets, completed, rerollOnRetry);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
