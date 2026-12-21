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
    private const string DevelopmentValidation = "开发验证中：准备倒数可选 5～30 秒，默认 15 秒，从 P1 连续开战。五阶段实跑、双首领收尾和最终击杀／狂暴待验收。";
    private const string DevelopmentId = nameof(FruEncounterScenario);
    private const string ResumeId = DevelopmentId + ".ResumePractice";
    private const string StageValidation = "阶段开发验证。固定队从本阶段开场，最终击杀只记为阶段练习完成。";
    private sealed record DevelopmentEntry(string Id, string Name, EdenPhase Phase, string Validation);
    private static readonly DevelopmentEntry[] Entries =
    [
        new(DevelopmentId, "整本连续练习 · P1–P5（开发验证）", EdenPhase.Fatebreaker, DevelopmentValidation),
        new(DevelopmentId + ".P2", "P2 开场·阶段验证", EdenPhase.Usurper, StageValidation),
        new(DevelopmentId + ".Ice", "P2.5 冰晶转场·阶段练习", EdenPhase.Ice, StageValidation),
        new(DevelopmentId + ".P3", "P3 开场·阶段验证", EdenPhase.Oracle, StageValidation),
        new(DevelopmentId + ".P4", "P4 开场·阶段验证", EdenPhase.Both, StageValidation),
        new(DevelopmentId + ".P5", "P5 开场·阶段验证", EdenPhase.Pandora, StageValidation)
    ];
    private readonly Game game;
    private readonly bool developmentEntry;

    private readonly Action? persistCheckpoint;
    private bool DevelopmentAvailable => developmentEntry || (persistCheckpoint != null && Plugin.Config?.EnableEdenDevelopmentPractice == true);
    public FruControlDuty(Game game) : this(game, Plugin.Config.EnableEdenDevelopmentPractice || Environment.GetEnvironmentVariable("MONIQI_FRU_DEVELOPMENT") == "1", () => Plugin.Config.Save()) { }
    internal FruControlDuty(Game game, bool developmentEntry, Action? persistCheckpoint = null)
    {
        this.game = game;
        this.developmentEntry = developmentEntry;
        this.persistCheckpoint = persistCheckpoint;
    }
    private string lastPhaseId = "";

    private static IReadOnlyList<IScenario> Scenarios
        => ScenarioCatalog.Create().Scenarios.Where(s => s.Phase.Zone == FruZone.Instance).ToArray();

    private static string Id(IScenario scenario) => scenario is FruEncounterScenario encounter
        ? Entries.Single(entry => entry.Phase == encounter.StartingPhase).Id : scenario.GetType().Name;

    public bool OwnsCurrentSession => game.Zone == FruZone.Instance;
    public string CurrentPhaseId => (game.ActiveScenario ?? game.Opening?.Parameters.Scenario) is { } active && active.Phase.Zone == FruZone.Instance ? Id(active) : "";

    public DutyInfo Describe() => new()
    {
        id = "fru", name = "伊甸绝境战", available = true, validation = "8 个专项练习可用。整本另列开发验证状态。",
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
        game.EnterPractice(FruZone.Opening, error => completed(new(error == null, error ?? "Entered Futures Rewritten")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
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
            if (scenario is FruEncounterScenario { StartingPhase: EdenPhase.Fatebreaker } continuous && persistCheckpoint != null)
                continuous.PhaseEntered += phase => { if (!game.GodMode) RecordProgress(phase, game.World.Rng.Seed); };
            var party = entry == null ? controls.CreateLocalParty() : controls.CreateEncounterParty();
            return new(scenario, party, 0, 0, seed);
        }
        game.SelectPractice(Create, error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? (game.Opening != null ? "已就位，请在游戏内点击倒计时。" : "Started " + phaseId)));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
