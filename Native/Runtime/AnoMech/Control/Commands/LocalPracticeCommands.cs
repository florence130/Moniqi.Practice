#nullable enable
using System;
using System.Linq;
using AnoMech.Cn;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Control;

internal sealed class LocalPracticeCommands(ExternalControl inbox, Game game, MultiplayerManager multiplayer,
    RunController runs, Func<string> observe)
{
    private DateTimeOffset nextPoll;

    internal void Tick(DateTimeOffset now, bool busy)
    {
        if (now < nextPoll) return;
        nextPoll = now.AddMilliseconds(100);
        if (inbox.Poll(now, busy) is not { } accepted) return;
        try
        {
            inbox.Begin(accepted);
            // Enter completes only after the asynchronous zone transition reports its result.
            if (accepted.Action == PracticeControlAction.Enter)
            {
                Enter(accepted);
                return;
            }
            inbox.Complete(accepted, true, Execute(accepted.Action));
        }
        catch (Exception error)
        {
            inbox.Complete(accepted, false, error.Message);
        }
    }

    private UcobP5ExaflaresScenario Exaflares() =>
        game.Catalog.Scenarios.OfType<UcobP5ExaflaresScenario>().Single();

    private void Enter(AcceptedControl request)
    {
        if (multiplayer.IsConnected)
            throw new InvalidOperationException("Local control cannot enter while multiplayer is connected.");
        game.ZoneIn(Exaflares().Phase.Zone, SessionMode.Local, refusal =>
            inbox.Complete(request, refusal == null, refusal ?? "Entered the Exaflares zone; scenario has not started."));
    }

    private string Execute(PracticeControlAction action)
    {
        switch (action)
        {
            case PracticeControlAction.Observe:
                return observe();
            case PracticeControlAction.Run:
                Run();
                break;
            case PracticeControlAction.Reset:
                runs.Reset();
                break;
            case PracticeControlAction.Leave:
                runs.Leave();
                break;
            default:
                throw new InvalidOperationException("Unsupported local command.");
        }
        return $"{action} request submitted to RunController. Observe to confirm current state.";
    }

    private void Run()
    {
        var scenario = Exaflares();
        if (game.Zone != scenario.Phase.Zone || game.Mode != SessionMode.Local)
            throw new InvalidOperationException("Enter the Exaflares zone first; run does not enter automatically.");
        var selection = new ScenarioSelection(scenario, 0, 0, 1, null);
        if (runs.TryStart(selection, solo: false) is { } refusal) throw new InvalidOperationException(refusal);
    }
}
