using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Dragonsong;

// The rebuilt duty in the Unity console: one phase per catalogued Dragonsong scenario, each run
// with the Mogu strategy and the local NPC party.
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
        => [.. ScenarioCatalog.Create().Scenarios.Where(s => s.Phase.Zone == DragonsongZone.Instance), new DragonsongP5Run(), new DragonsongThordanCheckpoint(), new DragonsongRun()];

    private static string Id(IScenario scenario) => scenario.GetType().Name;

    public bool OwnsCurrentSession => game.Zone == DragonsongZone.Instance;
    // A phase started on its own runs as DragonsongRunFrom; it still reads as the phase that was chosen.
    public string CurrentPhaseId => game.ActiveScenario is { } active && active.Phase.Zone == DragonsongZone.Instance
        ? active is DragonsongRunFrom ? lastPhaseId : Id(active) : "";

    public DutyInfo Describe() => new()
    {
        id = "dragonsong", name = "龙诗绝境战（重构）", available = true, validation = Validation,
        phases = Scenarios.Select(s => new PhaseInfo
        {
            id = Id(s),
            name = s is DragonsongRun && game.ActiveScenario is DragonsongRun active && active.GetType() == s.GetType() ? active.DisplayName() : s.DisplayName(),
            available = true, validation = Validation
        }).Concat(ResumeEntry()).ToArray()
    };

    private IEnumerable<PhaseInfo> ResumeEntry()
    {
        if (progress.Saved is { } saved)
            yield return new PhaseInfo { id = ResumeId, name = $"继续龙诗练习 · {saved.Phase}", available = true,
                validation = $"从 {saved.Phase} 开场重新练习，使用存档种子 {saved.Seed} 和当前配队的初始资源。" };
    }

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already in Dragonsong")); return; }
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "Entered Dragonsong")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        var scenarios = Scenarios;
        if (phaseId == ResumeId)
        {
            if (progress.Saved is not { } saved) { completed(new(false, "没有可恢复的龙诗阶段存档。")); return; }
            phaseId = saved.Phase == DragonsongZone.Thordan.Name ? nameof(DragonsongThordanCheckpoint)
                : Id(scenarios.First(s => s.Phase.Name == saved.Phase));
            seed = saved.Seed;
        }
        if (scenarios.FirstOrDefault(s => Id(s) == phaseId) is not { } scenario) { completed(new(false, "Unknown Dragonsong phase")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter Dragonsong before starting")); return; }
        // One phase alone would end its boss on the block's clock; run on from it, HP-gated.
        var run = scenario as DragonsongRun ?? new DragonsongRunFrom(scenario);
        run.EnableOpeningCountdown();
        run.PhaseReached += phase =>
        {
            if (game.ActiveScenario == run && !game.GodMode && game.Status == SessionStatus.Running &&
                DragonsongFight.Of(game.World) != null) progress.Record(phase, seed);
        };
        game.StartScenario(new RunScenarioParams(run, NpcControlService.For(game).CreateLocalParty(), 0, 0, seed), error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? "Started " + run.DisplayName()));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
