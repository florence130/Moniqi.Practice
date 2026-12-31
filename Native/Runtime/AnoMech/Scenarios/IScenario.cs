using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Scenarios;

// Encounters with per-member action handling must receive the actor that used the skill.
internal interface IPartyActionListener
{
    void OnMemberAction(SimCharacter actor, PlayerAction action);
}

// The mechanic timeline for one encounter fragment. Shared identity lives on the owning
// IZone (via Phase.Zone) and IPhase; a scenario declares only what is its own.
public interface IScenario : IWorldEventListener
{
    string Name { get; }

    // Its phase — usually `=> TopZone.P5`.
    IPhase Phase { get; }

    // The waiting arena can differ from the first timeline phase. Encounters with
    // a scripted countdown keep ownership of their casts, target and pull clock.
    IPhase PreparationPhase => Phase;
    IReadOnlyList<EnemySpawnConfig> OpeningEnemies(SimWorld world) => [];
    bool IncludesPullCountdown => false;

    bool SupportsSolo => false;

    bool CanComplete => true;
    bool FreezeOnPartyDeath => true;
    // A local selection screen may hold the same clock as statuses and scheduled hits.
    // Instance exit and framework input still run while the choice is open.
    bool HoldCombatClock => false;

    // Core replication works for any scenario; this also needs the debug-bot AI replay plumbing
    // (IMultiplayerReplayable).
    bool SupportsMultiplayer => false;

    // Selectable strats. Run's selectedAi indexes this (null = solo); region buttons derive
    // from each strat's IScenarioAi.Group.
    IReadOnlyList<IScenarioAi> AiStrats { get; }

    // How far into the phase's track the real fight is when this scenario starts.
    float BgmSecondsAtStart => 0f;
    // A staged entrance can defer the track to the authoritative pull cue.
    ushort OpeningBgm => Phase.Bgm;
    void PrepareMusic(IBgm music) => music.Prepare(OpeningBgm, BgmSecondsAtStart);

    bool AcceptEntranceEnemy(SimEnemy enemy) => false;

    void Run(SimWorld world, int? selectedAi);
    void Tick(float delta, float elapsed) { }
    void OnPlayerAction(PlayerAction action) { }
    void OnRunEnd(SimWorld world) { }

    // The fight-wide rolls only: one setting the whole sim shares.
    void DrawSettings() { }

    // Mechanic roles a single player carries -- a Limit Cut number, an Accretion, a tether. Not
    // part of DrawSettings: these are per seat, and mixing them into the fight-wide panel is
    // what made them hard to read. Drawn in their own dialog instead.
    bool HasPerPlayerSettings => false;
    void DrawPerPlayerSettings() { }

    // Stays editable while a multiplayer fight is running, unlike DrawSettings (e.g. a bot
    // tank's mitigation plan).
    void DrawMultiplayerSettings() { }

    // The overrides object DrawSettings edits, for the lobby's read-only summary
    // (ScenarioSettingsSummary); null when there is nothing to configure.
    object? SettingsOverrides => null;

    // Per-player settings the fight can't produce together (see SettingsConflicts). A start is
    // refused while this is non-empty, rather than running something the host didn't ask for.
    IReadOnlyList<string> SettingsConflicts => [];

    // Deterministic instance-progress replay (native DirectorUpdate/AddEffect calls) with no
    // host-only dependency, so ScenarioSession.Start schedules it for a peer too.
    void RunInstanceEvents(SimWorld world) { }
}

public static class ScenarioExtensions
{
    // Menu label, e.g. "P5 Delta".
    public static string DisplayName(this IScenario scenario)
    {
        var phase = scenario.Phase;
        return string.IsNullOrEmpty(phase.Name) ? scenario.Name : $"{phase.Name} {scenario.Name}";
    }

    public static string FullName(this IScenario scenario)
        => $"{scenario.Phase.Zone.Name} — {scenario.DisplayName()}";
}
