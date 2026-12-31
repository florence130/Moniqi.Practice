using System;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Dsr;

public sealed class DsrControlDuty(Game game, Func<bool>? entryReady = null, Func<bool>? presetsReady = null,
    IPartyCombatResolver? npcCombatResolver = null) : IControlDuty
{
    private readonly Func<bool> entryReady = entryReady ?? (() => false);
    private readonly Func<bool> presetsReady = presetsReady ?? (() => DsrDuty.ExperimentalPresetsRunnable);
    private string lastPresetId = DsrStart.P1Knights.ToString();
    public bool OwnsCurrentSession => game.Zone == DsrZone.Instance;
    public string CurrentPhaseId => game.ActiveScenario is DsrScenario scenario ? scenario.CurrentRouteId : "";
    public DutyInfo Describe() => new()
    {
        id = "dsr", name = "龙诗绝境战", available = entryReady(), validation = DsrDuty.Validation,
        phases = DsrDuty.Starts.Select(start => new PhaseInfo
        { id = start.Id, strategy = DsrMechanicAi.StrategyName, name = start.Name, available = entryReady() && presetsReady(), validation = start.ProfileSet==DsrProfileSet.PinnedDevelopment?DsrDuty.DevelopmentValidation:DsrDuty.Validation }).ToArray()
    };
    public void Enter(Action<ControlOutcome> completed)
    {
        if (!entryReady()) { Refuse(completed); return; }
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already in DSR")); return; }
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "Entered DSR")));
    }
    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        if (!entryReady()) { Refuse(completed); return; }
        if (!presetsReady()) { Refuse(completed); return; }
        if (!DsrDuty.TryParsePreset(phaseId, out var start, out var profile,out var wrathProfile,out var soulProfile,out var wrothProfile,out var profileSet)) { completed(new(false, "Unknown DSR phase")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter DSR before starting")); return; }
        var scenario = new DsrScenario(start, () => game.GodMode, npcCombatResolver, sanctityProfile: profile,wrathProfile:wrathProfile,soulProfile:soulProfile,wrothProfile:wrothProfile,profileSet:profileSet);
        game.StartScenario(new RunScenarioParams(scenario, NpcControlService.For(game).CreateLocalParty(), 0, 0, seed), error =>
        {
            if (error == null) lastPresetId = phaseId;
            completed(new(error == null, error ?? "Started DSR preset"));
        });
    }
    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPresetId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
    private static void Refuse(Action<ControlOutcome> completed) => completed(new(false, DsrDuty.Validation));
}
