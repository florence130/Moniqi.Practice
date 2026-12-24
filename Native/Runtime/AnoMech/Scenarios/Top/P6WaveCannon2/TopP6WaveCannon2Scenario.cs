using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using static AnoMech.Scenarios.Top.TopConstants;
using Actions = AnoMech.Scenarios.Top.TopActions;

namespace AnoMech.Scenarios.Top.P6WaveCannon2;

public sealed class TopP6WaveCannon2Scenario : IMultiplayerReplayable
{
    public string Name => "Exasquares/WC2";
    public IPhase Phase => TopZone.P6;
    public bool SupportsSolo => true;
    public bool SupportsMultiplayer => true;

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly TopP6WaveCannon2SettingsWindow settingsWindow = new();

    public IReadOnlyList<IScenarioAi> AiStrats => [new TopP6WaveCannon2Ai()];


    private TopP6WaveCannon2State state = null!;
    private SimWorld world = null!;
    private SimParty party = null!;
    private TopMechanicObjects objects = null!;

    // Exposed so MultiplayerManager can read the AI-relevant subset (InFirst) after a host
    // Start and broadcast it -- see UmadP3BlackHoleScenario.LastState for the pattern.
    public TopP6WaveCannon2State? LastState { get; private set; }

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        Initialize(worldParam);
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<TopP6WaveCannon2State>)AiStrats[idx]).Run(state, world);
        world.Events.Add(1, () => state.ProteanOrder.ForEach(c => c.AddStatus(StatusId.BrilliantDynamis)));
        world.Events.Add(0, () =>
        {
            if (objects.SpawnEnemy(new(BNpcBaseId.AlphaOmega, BNpcNameId.AlphaOmega, Level, Targetable: true,
                    EnemyList: EnemyListMode.Always, LayoutId: BNpcLayoutId.AlphaOmega,
                    Placement: new(Vector3.Zero, -MathF.PI))) is not { } boss) return;
            world.Events.Add(.5f, () => boss.AddStatus(StatusId.CodeMi));
            ScheduleBoss(boss, true, selectedAi == null ? null : 16.03f);
        });
        ScheduleArrows();
        if (selectedAi != null) ScheduleProteans(16.03f);
    }

    private void Initialize(SimWorld arena)
    {
        world = arena;
        party = arena.Party;
        objects = new(world);
        state = new(world.Rng, party, settingsWindow.Overrides);
        LastState = state;
    }

    // The first pair is separated by Dive and Unlimited. Only the standalone
    // opening creates Alpha Omega and supplies its own Dynamis statuses.
    internal TopP6WaveCannon2State Continue(SimWorld arena, SimEnemy boss, bool arrows, float? cannonAt)
    {
        Initialize(arena);
        ScheduleBoss(boss, arrows, cannonAt);
        if (arrows) ScheduleArrows();
        if (cannonAt is { } at) ScheduleProteans(at);
        return state;
    }

    public void OnRunEnd(SimWorld arena) => objects?.Retire();
    internal bool OwnsHelper(SimEnemy actor) => objects.Owns(actor);

    private void ScheduleBoss(SimEnemy boss, bool arrows, float? cannonAt)
    {
        if (arrows) world.Events.Add(1.90f, () => boss.Cast(Actions.CosmoArrow, Vector3.Zero));
        if (cannonAt is not { } at) return;
        world.Events.Add(at, () => boss.Cast(Actions.AlphaOmegaWaveCannon, Vector3.Zero));
        world.Events.Add(at + 11.37f, () =>
        {
            if (party.Get(state.WildChargeTarget) is { } target)
                boss.Cast(Actions.WaveCannonWildCharge, target);
        });
    }

    record Wave(float Line, float Dir);

    private static List<Wave> Init(bool[] early, float[] initial, List<Wave> current)
    {
        var isEarly = current.Count == 0;
        var l = Progress(current);
        for (int i = 0; i < initial.Length; i++)
        {
            if (early[i] != isEarly) continue;
            l.Add(new (initial[i] + 7.5f, 1));
            l.Add(new (initial[i] - 7.5f, -1));
        }
        l.RemoveAll(v => v.Line is > 20f or < -20f);
        return l;
    }

    private static List<Wave> Progress(List<Wave> current)
    {
       return current
           .Select(wave => wave with {Line = wave.Line + 5 * wave.Dir})
           .Where(wave => wave.Line is <= 20f and >= -20f)
           .ToList();
    }

    private void ScheduleArrows()
    {
        bool[] early =  [false, !state.InFirst, true];
        float[] initial = [state.InFirst ? -15 : 0, 15, state.InFirst ? 0 : -15];

        for (int i = 0; i < 12; i++)
        {
            SimEnemy? line = null;
            world.Events.Add(0f, () => line = objects.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId: BNpcBaseId.OmegaHelper, NameId: BNpcNameId.AlphaOmega, Level: 1, Targetable: false, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper, Placement: new Placement(new Vector3(0.200f, -0.000f, 19.320f), 3.140f))));

            var offset = initial[i/4];
            var e = early[i/4];
            var pos = i % 2 == 0 ? new Placement(new(-20f, 0, offset), MathF.PI/2) : new Placement(new(offset, 0, -20), 0);
            var inhale = i % 4 > 1;

            if (e)
            {
                world.Events.Add(1.82f, () => line?.SetPosition(pos));
                world.Events.Add(1.90f, () => CastCosmoArrow(line, inhale));
            }
            else
            {
                world.Events.Add(3.82f, () => line?.SetPosition(pos));
                world.Events.Add(3.91f, () => CastCosmoArrow(line, inhale));
            }

            var list = Init(early, initial, []);
            for (int k = 0; k < 7; k++)
            {
                var newI = 11-i;
                if (newI < list.Count * 2)
                {
                    offset = list[newI/2].Line;
                    var pos2 = newI % 2 == 0 ? new Placement(new(-20f, 0, offset), MathF.PI/2) : new Placement(new(offset, 0, -20), 0);
                    var delta = k * 2f;

                    world.Events.Add(11.82f + delta, () => line?.SetPosition(pos2));
                    world.Events.Add(11.91f + delta, () => line?.Cast(Actions.CosmoArrowLine));
                }
                list = k == 0 ? Init(early, initial, list) : Progress(list);
            }
        }
    }

    private static void CastCosmoArrow(SimEnemy? helper, bool inhale)
    {
        if (inhale) helper?.Cast(Actions.Inhale);
        else helper?.Cast(Actions.CosmoArrowOmen);
    }

    private void ScheduleProteans(float at)
    {
        for (int index = 0; index < 4; index++)
        {
            SimEnemy? beam = null;
            var i = index;
            world.Events.Add(0f, () => beam = objects.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId: BNpcBaseId.OmegaHelper, NameId: BNpcNameId.AlphaOmega, Level: 1, Targetable: false, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper, Placement: new Placement(new Vector3(0f, -0.000f, 0.000f), 1.570f))));
            world.Events.Add(at + 3.04f, () => CastProtean(beam, state.ProteanOrder.Get(i)));
            world.Events.Add(at + 5.04f, () => CastProtean(beam, state.ProteanOrder.Get(i + 4)));
        }
    }

    private static void CastProtean(SimEnemy? helper, SimCharacter? target)
    {
        if (target is not null) helper?.Cast(Actions.WaveCannonProtean, target);
    }

    public MpMessage? BuildReplayStateMessage()
        => LastState is { } s ? new TopP6WaveCannon2AiReplayStateMessage(s.InFirst) : null;

    public object? StartReplay(MpMessage message, int aiIndex, PartyRole myRole, SimWorld replayWorld)
    {
        if (message is not TopP6WaveCannon2AiReplayStateMessage msg) return null;
        var shadowState = TopP6WaveCannon2State.FromNetworkReplay(msg.InFirst);
        ((IScenarioAi<TopP6WaveCannon2State>)AiStrats[aiIndex]).Run(shadowState, replayWorld);
        return shadowState;
    }
}
