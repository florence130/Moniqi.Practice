using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Training;

public sealed class TrainingControlDuty(Game game) : IControlDuty
{
    private string lastPhaseId = TrainingLayout.Id(TrainingScenario.Counts[0]);

    public bool OwnsCurrentSession => game.Zone == TrainingZone.Instance;
    public string CurrentPhaseId => game.ActiveScenario is TrainingScenario ? lastPhaseId : "";

    public DutyInfo Describe() => new()
    {
        id = "training", name = "木人练习场", available = true, validation = Validation,
        phases = Layouts(0).Concat(Layouts(90)).Concat(Layouts(80)).ToArray()
    };

    private static IEnumerable<PhaseInfo> Layouts(int level)
    {
        foreach (var layout in TrainingLayout.All(level, TrainingScenario.Counts))
            yield return new()
            {
                id = layout.LocalId,
                name = level switch { 90 => $"90 级 · 装等 605 · {layout.Name}", 80 => $"80 级 · 装等 475 · {layout.Name}", _ => layout.Name },
                available = true, validation = Validation
            };
    }

    internal static bool RequiresLevel90(string? phaseId) => RequestedLevel(phaseId) == 90;
    internal static int RequestedLevel(string? phaseId) => TrainingLayout.RequestedLevel(phaseId);

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already on the training ground")); return; }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "Entered the training ground")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        if (TrainingLayout.Parse(phaseId, TrainingScenario.Counts) is not { } layout)
        { completed(new(false, "Unknown dummy count")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter the training ground before starting")); return; }
        var level = ClientCombatRuntime.NumericalTrainingLevel;
        if (layout.Level != 0 && level != layout.Level) { completed(new(false, $"请先确认 {layout.Level} 级练习配装。")); return; }
        var scenario = layout.CreateScenario(level);
        game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider { Solo = true }, null, 0, seed), error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? "Dummies are up"));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);

    private const string Validation = "默认使用当前职业的 100 级装等 735 配装或已选练习配装。80 级和 90 级入口分别使用装等 475 和 605。";
}
