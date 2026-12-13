using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Training;

// Striking dummies for comparing the sim's job kits against retail recordings. It borrows FRU's
// round arena (a level-100 territory) but keeps the player unsynced, the way a retail dummy does.
public sealed class TrainingZone : IZone
{
    public static TrainingZone Instance { get; } = new();
    public static readonly Phase Ground = new(Instance, "", weather: null, bgm: 0);

    public string Name => "Training Ground";
    public uint TerritoryId => FruZone.Instance.TerritoryId;
    public Vector3 Origin => FruZone.Instance.Origin;
    public bool AppliesDutySync => false;
    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } = [new("None", [])];
    public DutyInitData DutyInitData => FruReplayData.DutyInitData;
}

public sealed class TrainingScenario(int count, byte level = 100, bool movement = false) : IScenario
{
    // Retail's striking dummy (BNpcBase 11744, BNpcName 541, recorded on a level-100 dummy).
    private const uint DummyBase = 11744;
    private const uint DummyName = 541;
    private const uint DummyHealth = 50_000_000;
    // Close enough that a melee circle or cone from the front reaches every dummy.
    private static readonly Vector3[] Layout =
        [new(0, 0, 0), new(-2, 0, 0), new(2, 0, 0), new(0, 0, -2), new(0, 0, 2)];

    private readonly List<SimEnemy> dummies = [];

    public static int[] Counts { get; } = [1, 3, 5];

    public string Name => movement ? "Movement Dummy" : $"{count} Dummies";
    public IPhase Phase => TrainingZone.Ground;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [];

    public void Run(SimWorld world, int? selectedAi)
    {
        dummies.Clear();
        foreach (var position in Layout.Take(count))
        {
            // Rotation 0 faces south, toward the entrance the player arrives from.
            var dummy = world.SpawnEnemy(new EnemySpawnConfig(DummyBase, NameId: DummyName, Level: level, Targetable: true,
                Placement: new Placement(position, 0), MaxHealth: DummyHealth));
            if (dummy == null) { world.Fail("Training dummy allocation failed", true); continue; }
            dummies.Add(dummy);
        }
        if (movement && world.Party.Player is { } player)
        {
            var origin = new Vector2(player.Position.X, player.Position.Z);
            var ai = new AiManager(world);
            foreach (var at in new[] { 16f, 76f, 136f })
            {
                ai.Move(at - 4, () => AiMove.Single(player.Role, origin + new Vector2(8, 0)),
                    jitter: 0, arrivalTime: at + 8f / 6.5f + .25f, precise: true);
                ai.Move(at + 2, () => AiMove.Single(player.Role, origin),
                    jitter: 0, arrivalTime: at + 6 + 8f / 6.5f + .25f, precise: true);
            }
        }
    }

    // A dummy never dies: it is topped up once it has lost half its health.
    public void Tick(float delta, float elapsed)
    {
        foreach (var dummy in dummies)
            if (dummy is { IsActive: true, Dead: false } && dummy.Health < dummy.MaxHealth / 2)
                dummy.ApplyHealing(dummy.MaxHealth - dummy.Health);
    }
}

public sealed class TrainingControlDuty(Game game) : IControlDuty
{
    private string lastPhaseId = Id(TrainingScenario.Counts[0]);

    public bool OwnsCurrentSession => game.Zone == TrainingZone.Instance;
    public string CurrentPhaseId => game.ActiveScenario is TrainingScenario ? lastPhaseId : "";

    public DutyInfo Describe() => new()
    {
        id = "training", name = "木人练习场", available = true, validation = Validation,
        phases = TrainingScenario.Counts.Select(count => new PhaseInfo
            { id = Id(count), name = $"{count} 个木人", available = true, validation = Validation })
            .Append(new PhaseInfo { id = "movement1", name = "移动木人", available = true, validation = Validation }).ToArray()
    };

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already on the training ground")); return; }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "Entered the training ground")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        var movement = phaseId == "movement1";
        if (!movement && !TrainingScenario.Counts.Any(c => Id(c) == phaseId)) { completed(new(false, "Unknown dummy count")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter the training ground before starting")); return; }
        var scenario = new TrainingScenario(movement ? 1 : TrainingScenario.Counts.First(c => Id(c) == phaseId), ClientCombatRuntime.NumericalTrainingLevel, movement);
        game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider { Solo = true }, null, 0, seed), error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? "Dummies are up"));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);

    private static string Id(int count) => "dummies" + count;
    private const string Validation = "默认等级不同步；准备阶段可在战斗数据页选择实际装备90／605数值模式，再开始木人记录。";
}
