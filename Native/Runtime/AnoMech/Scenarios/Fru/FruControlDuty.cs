using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Fru.Encounter;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Fru;

public sealed class FruControlDuty : IControlDuty
{
    private const string MechanicValidation = "从所选机制开始，仅练习这一段。";
    private const string DevelopmentValidation = "从 P1 连续练习至 P5，团灭后回到所选起点。";
    private const string DevelopmentId = nameof(FruEncounterScenario);
    private const string ResumeId = DevelopmentId + ".ResumePractice";
    private const string StageValidation = "从所选阶段开场练习，最终击杀只记为阶段练习完成。";
    private sealed record DevelopmentEntry(string Id, string Name, EdenPhase Phase, string Validation);
    private static readonly DevelopmentEntry[] Entries =
    [
        new(DevelopmentId, "P1 绝命战士", EdenPhase.Fatebreaker, DevelopmentValidation),
        new(DevelopmentId + ".P2", "P2 希瓦·米特隆", EdenPhase.Usurper, StageValidation),
        new(DevelopmentId + ".Ice", "P2.5 冰晶转场·阶段练习", EdenPhase.Ice, StageValidation),
        new(DevelopmentId + ".P3", "P3 暗之巫女", EdenPhase.Oracle, StageValidation),
        new(DevelopmentId + ".P4", "P4 双首领", EdenPhase.Both, StageValidation),
        new(DevelopmentId + ".P5", "P5 潘多拉", EdenPhase.Pandora, StageValidation)
    ];
    private readonly Game game;
    private readonly bool developmentEntry;

    private readonly Action? persistCheckpoint;
    private bool DevelopmentAvailable => developmentEntry || (persistCheckpoint != null && Plugin.Config?.EnableEdenDevelopmentPractice == true);
    internal bool FullPracticeAvailable => DevelopmentAvailable;
    public FruControlDuty(Game game) : this(game, true, () => Plugin.Config.Save()) { }
    internal FruControlDuty(Game game, bool developmentEntry, Action? persistCheckpoint = null)
    {
        this.game = game;
        this.developmentEntry = developmentEntry;
        this.persistCheckpoint = persistCheckpoint;
    }
    private string lastPhaseId = "";

    private static IReadOnlyList<IScenario> Scenarios
        => FruRegistration.Scenarios().ToArray();

    private static string Id(IScenario scenario) => scenario is FruEncounterScenario encounter
        ? Entries.Single(entry => entry.Phase == encounter.StartingPhase).Id : scenario.GetType().Name;

    public bool OwnsCurrentSession => game.Zone == FruZone.Instance;
    public string CurrentPhaseId => (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is { } active && active.Phase.Zone == FruZone.Instance ? Id(active) : "";

    public DutyInfo Describe() => new()
    {
        id = "fru", name = "伊甸绝境战", available = true, validation = "选择阶段开场，可按席位指定点名。",
        phases = Scenarios.Select(s => new PhaseInfo
        {
            id = Id(s), strategy = s.AiStrats.FirstOrDefault()?.Name, name = "专项 · " + s.DisplayName(), available = true, validation = MechanicValidation
        }).Concat(Entries.Select(entry => new PhaseInfo
        {
            id = entry.Id, strategy = FruEncounterScenario.StrategyName, name = entry.Name, available = DevelopmentAvailable, validation = entry.Validation
        })).Concat(SavedPractice()).OrderByDescending(p => p.available && p.id == DevelopmentId).ToArray()
    };

    private DevelopmentEntry? SavedEntry() => Entries.Skip(1).FirstOrDefault(entry => entry.Id == Plugin.Config.EdenPracticeCheckpoint);

    private IEnumerable<PhaseInfo> SavedPractice()
    {
        if (DevelopmentAvailable && SavedEntry() is { } saved)
            yield return new PhaseInfo { id = ResumeId, resumePhaseId = saved.Id, strategy = FruEncounterScenario.StrategyName, name = "继续上次进度 · " + saved.Name,
                available = true, validation = $"从已到达的阶段开场重新练习，使用存档种子 {Plugin.Config.EdenPracticeCheckpointSeed}。" };
    }

    private void RecordProgress(EdenPhase phase, int seed)
    {
        if (persistCheckpoint == null || Entries.Skip(1).FirstOrDefault(entry => entry.Phase == phase) is not { } reached) return;
        var config = Plugin.Config;
        var previous = SavedEntry();
        if (previous != null && (previous.Phase > phase || previous == reached && config.EdenPracticeCheckpointSeed == seed)) return;
        var priorId = config.EdenPracticeCheckpoint;
        var priorSeed = config.EdenPracticeCheckpointSeed;
        config.EdenPracticeCheckpoint = reached.Id;
        config.EdenPracticeCheckpointSeed = seed;
        try { persistCheckpoint(); }
        catch (Exception error)
        {
            config.EdenPracticeCheckpoint = priorId;
            config.EdenPracticeCheckpointSeed = priorSeed;
            Core.DiagnosticLog.Warn($"Could not save Eden phase progress: {error.Message}");
        }
    }

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already in Futures Rewritten")); return; }
        game.EnterPractice(FruZone.Opening, error => completed(new(error == null, error ?? "Entered Futures Rewritten")),
            expectsPlayerJob: true);
    }

    DutyTargetFamily IControlDuty.TargetFamily => DutyTargetFamily.Eden;

    void IControlDuty.Launch(DutyLaunch launch, Action<ControlOutcome> completed) =>
        Start(launch.Opening, launch.Seed, launch.Targets, completed, launch.RerollOnRetry);

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, null, completed, false);

    internal void Start(string? phaseId, int seed, DragonsongTarget[]? pins, Action<ControlOutcome> completed, bool rerollOnRetry)
    {
        phaseId ??= lastPhaseId;
        if (phaseId == ResumeId)
        {
            if (!DevelopmentAvailable || SavedEntry() is not { } saved)
            {
                completed(new(false, "没有可恢复的绝伊甸阶段存档。"));
                return;
            }
            phaseId = saved.Id;
            seed = Plugin.Config.EdenPracticeCheckpointSeed;
        }
        var entry = Entries.FirstOrDefault(candidate => candidate.Id == phaseId);
        if (entry != null && !DevelopmentAvailable) { completed(new(false, entry.Validation)); return; }
        if (entry == null && !Scenarios.Any(s => Id(s) == phaseId)) { completed(new(false, "Unknown Futures Rewritten entry")); return; }
        if (entry == null && pins is { Length: > 0 }) { completed(new(false, "伊甸自定义点名仅适用于阶段开场。")); return; }
        if (!FruTargeting.TryCreate(pins, out _, out var problem)) { completed(new(false, problem)); return; }
        var selected = pins?.Select(p => p.Copy()).ToArray();
        if (!OwnsCurrentSession) { completed(new(false, "Enter Futures Rewritten before starting")); return; }
        var controls = NpcControlService.For(game);
        RunScenarioParams Create()
        {
            IScenario scenario = entry switch
            {
                null => Scenarios.First(s => Id(s) == phaseId),
                { Phase: EdenPhase.Fatebreaker } => new FruEncounterScenario(),
                _ => FruEncounterScenario.FromStage(entry.Phase)
            };
            if (scenario is FruEncounterScenario full) full.ConfigureTargets(selected);
            if (scenario is FruEncounterScenario { StartingPhase: EdenPhase.Fatebreaker } continuous && persistCheckpoint != null)
                continuous.PhaseEntered += phase => { if (!game.GodMode) RecordProgress(phase, game.World.Rng.Seed); };
            var party = entry == null ? controls.CreateLocalParty() : controls.CreateEncounterParty();
            return new(scenario, party, 0, 0, seed);
        }
        game.SelectPractice(Create, error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? (game.Opening != null ? game.OpeningNotice : "Started " + phaseId)));
        }, rerollOnRetry);
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
