using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;

namespace AnoMech;

// The user's Start / Reset / Leave (main window, /ano), routed to the local Game or, for a
// multiplayer peer, to the host.
internal sealed class RunController
{
    private readonly Game game;
    private readonly MultiplayerManager multiplayer;

    // Solo Start only: a restart inside a loaded zone never settles, and the multiplayer host
    // holds its own.
    private readonly SettleWait startWait = new();

    public RunController(Game game, MultiplayerManager multiplayer)
    {
        this.game = game;
        this.multiplayer = multiplayer;
    }

    public string? StartWaitingOn => startWait.WaitingOn;

    public void Tick() => startWait.Tick();

    public string? StartRefusal(ScenarioSelection? selection, bool solo)
    {
        if (selection is not { Scenario: var scenario }) return "No scenario selected.";
        if (solo && !scenario.SupportsSolo) return $"{scenario.Name} does not support Solo mode.";
        // Starting here bypasses MultiplayerManager: a host would run the fight without a
        // StartMessage, a peer would start a second independent simulation.
        if (scenario.SupportsMultiplayer && multiplayer.IsConnected)
            return "In a multiplayer session -- only the host's Start button runs it.";
        if (startWait.WaitingOn is { } waiting) return $"Waiting for {waiting} to settle before starting...";
        // A settle only delays the start; Start waits it out.
        if (Natives.Zone.StartBlockedReason(out var settling) is { } blocked && settling == null)
            return $"Cannot start: {blocked}.";
        if (!solo && selection.Strat is null) return "No strat available for this region yet.";
        return null;
    }

    public void Start(ScenarioSelection? selection, bool solo)
    {
        if (TryStart(selection, solo) is { } refusal) Plugin.Log.Warning(refusal);
    }

    // Admission is synchronous. Map entry and the eventual scenario start can still fail later.
    internal string? TryStart(ScenarioSelection? selection, bool solo)
    {
        if (StartRefusal(selection, solo) is { } refusal) return refusal;
        Natives.Zone.EndSpeedBuffs();
        var blocked = Natives.Zone.StartBlockedReason(out var settling);
        if (blocked != null && settling == null) return $"Cannot start: {blocked}.";

        var request = LocalRequest(selection!, solo);
        void StartLocal() => game.EnterAndStart(request, SessionMode.Local);
        if (blocked == null) StartLocal();
        else
        {
            DiagnosticLog.Info($"[RunController] Start waiting for {settling} to settle.");
            startWait.Hold(settling!, StartLocal);
        }
        return null;
    }

    private static RunScenarioParams LocalRequest(ScenarioSelection selection, bool solo)
    {
        var party = new LocalPartyProvider
        {
            RoleOverride = selection.RoleOverride,
            Solo = solo,
            FixedDpsParty = selection.Scenario.Phase.Zone == Scenarios.Dragonsong.DragonsongZone.Instance &&
                PracticeJobOverride.Current is { Active: true, EffectiveLevel: 90 }
        };
        return new(selection.Scenario, party, solo ? null : selection.Strat, selection.Waymark, selection.Seed);
    }

    public void Reset()
    {
        startWait.Cancel();
        if (multiplayer.RequestReset()) return;
        if (multiplayer.InSession && game.ManualPulls) multiplayer.ReturnToRoomOpening();
        else game.Reset();
    }

    public void Leave()
    {
        startWait.Cancel();
        if (!game.World.Map.IsInInstance) return;
        if (!multiplayer.RequestLeaveInstance())
            game.Leave();
    }
}
