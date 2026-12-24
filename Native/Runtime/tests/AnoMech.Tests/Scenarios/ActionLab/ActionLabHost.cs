using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.ActionLab;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

// Shared offline harness. The control adapter and the encounter run unchanged.
internal class ActionLabHost : IDisposable
{
    private readonly TestClient.RoomScope scope = new();
    private readonly IClientState previous = Plugin.ClientState;
    internal readonly FakeGame Fake = FakeGame.Install();
    internal readonly Game Game = new() { ManualPulls = true };
    internal readonly MultiplayerManager Room = new();
    internal readonly ClientCombatRuntime Runtime;
    internal readonly GameRuntimeControlAdapter Controls;
    internal readonly IControlDuty Duty;
    internal ActionLabScenario Run => (ActionLabScenario)Game.ActiveScenario!;
    internal SimPlayer Player => Game.Player!;
    internal PracticeDamageMeter Meter => Game.World.SimEvents.Meter;
    internal ActionLabHost(byte job = 22, byte level = 100)
    {
        Fake.BattleCharas.Player.ClassJob = job;
        Fake.BattleCharas.Player.Level = level;
        Fake.BattleCharas.Player.MaxHealth = Fake.BattleCharas.Player.Health = 150000;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { EnableMechanicResultMarks = false });
        DalamudServices.Install(nameof(Plugin.Game), Game);
        DalamudServices.Install(nameof(Plugin.Multiplayer), Room);
        DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, DalamudServices.NullService>());
        DalamudServices.Install(nameof(Plugin.ObjectTable), DispatchProxy.Create<IObjectTable, DalamudServices.NullService>());
        Runtime = new(Game);
        var registry = DutyRegistry.Local(Game);
        Duty = registry.Find(ActionLabDuty.Id)!;
        Controls = new(Game, registry, combat: Runtime);
    }
    public void Dispose()
    {
        try { Runtime.Dispose(); Game.Dispose(); Room.Dispose(); }
        finally { DalamudServices.Install(nameof(Plugin.ClientState), previous!); scope.Dispose(); }
    }
    internal void Frames(int count, float dt = .05f)
    {
        for (int i = 0; i < count; i++)
            Fake.Frame(dt, delta => { Game.Tick(delta); Controls.Tick(); });
    }
}
