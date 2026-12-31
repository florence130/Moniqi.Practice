using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

// Off by default, as when the user hasn't enabled the module.
internal sealed class FakeUserActions : IUserActions
{
    public bool Enabled { get; set; }
    public event Action<PlayerAction>? Acted;

    // The player's client playing a step of their own action.
    public void Act(PlayerAction action) => Acted?.Invoke(action);
    public void Enable() => Enabled = true;
    public void Disable() => Enabled = false;
    internal Action<AnoMech.Core.Combat.CombatJobModelBridge>? GaugePresented { get; set; }
    public void PresentJobGauge(AnoMech.Core.Combat.CombatJobModelBridge model) => GaugePresented?.Invoke(model);
    public int SessionStarts { get; private set; }
    public int ScenarioStarts { get; private set; }
    public int PrepareScenarioStarts { get; private set; }
    public int PreservedScenarioStarts { get; private set; }
    public int SessionEnds { get; private set; }
    public void OnSessionStart() => SessionStarts++;
    public void PrepareScenarioStart() => PrepareScenarioStarts++;
    public void OnScenarioStart(bool preservePreparationState = false)
    {
        if (preservePreparationState) PreservedScenarioStarts++;
        ScenarioStarts++;
    }
    internal Action? Ending { get; set; }
    public void OnSessionEnd()
    {
        SessionEnds++;
        Ending?.Invoke();
    }
    public void Tick(float deltaSeconds) { }

    internal Action? Disposing { get; set; }
    public void Dispose() => Disposing?.Invoke();
}
