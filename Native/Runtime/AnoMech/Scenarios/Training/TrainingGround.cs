using AnoMech.Core.Combat;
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
using AnoMech.Core.Native.Implementations;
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

public class TrainingScenario(int count, byte level = 100, bool movement = false) : IScenario
{
    // Retail's striking dummy (BNpcBase 11744, BNpcName 541, recorded on a level-100 dummy).
    private const uint DummyBase = 11744;
    private const uint DummyName = 541;
    private const uint DummyHealth = 50_000_000;
    // Close enough that a melee circle or cone from the front reaches every dummy.
    private static readonly Vector3[] Layout =
        [new(0, 0, 0), new(-2, 0, 0), new(2, 0, 0), new(0, 0, -2), new(0, 0, 2)];

    private readonly List<SimEnemy> dummies = [];
    protected IReadOnlyList<SimEnemy> Dummies => dummies;
    protected SimWorld? World { get; private set; }
    internal bool OwnsDummy(SimEnemy enemy) => dummies.Contains(enemy);

    public static int[] Counts { get; } = [1, 3, 5];

    public string Name => movement ? "Movement Dummy" : $"{count} Dummies";
    public IPhase Phase => TrainingZone.Ground;
    internal bool CloseRange { get; init; }
    internal bool UsesSelectedProfile { get; init; }
    internal byte Level => level;
    // Manual practice has no scripted finish. An empty event queue must not stop the job clock.
    public bool CanComplete => !UsesSelectedProfile && this is not Training100Scenario;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [];

    public void Run(SimWorld world, int? selectedAi)
    {
        World = world;
        dummies.Clear();
        foreach (var layoutPoint in Layout.Take(count))
        {
            var position = CloseRange && world.Party.Player is { } trainee
                ? trainee.Position - new Vector3(0, 0, 2.5f) : layoutPoint;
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

// Solo i475 uses the same equipment, input and settlement owners as a synchronized
// party. Only the trainee and that trainee's live summons can attack these dummies.
internal sealed class Training80Scenario(int count, bool movement) : TrainingScenario(count, 80, movement), ICombatEncounter90
{
    CombatJobSync ICombatEncounter90.Sync => UsesSelectedProfile ? CombatJobSync.Level80Item475V1 : CombatJobSync.Standalone;
    CombatEquipment90 ICombatEncounter90.Equipment(uint job, IReadOnlyList<uint> party) =>
        party.Count == 1 && party[0] == job ? CombatGear475.For(job, party) :
            throw new InvalidOperationException("The level 80 training profile requires a single trainee.");
    IReadOnlyList<SimEnemy> ICombatEncounter90.TargetsFor(SimCharacter source) =>
        UsesSelectedProfile && World is { Party.Player: { } player } world &&
        (ReferenceEquals(source, player) || source is SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } &&
            pet.OwnerEntityId == player.EntityId && world.Children.Contains(source)) ? Dummies : [];
}

// The unsynced manual player uses the shared 100/i735 action engine without raid inputs or HP sync.
internal sealed class Training100Scenario(int count, bool movement) : TrainingScenario(count, 100, movement), ICombatEncounter100
{
    internal static bool Supports(uint job, int level) => CombatGear100.Find(job, level) != null;
    public IReadOnlyList<SimEnemy> DamageTargets => Dummies;
    public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext) =>
        actionId != 0 && world.DamageContext == acceptedContext && Dummies.Contains(target) &&
        target is { IsActive: true, Dead: false, Targetable: true } && source.Proxy is { Exists: true } &&
        world.Party.Player is { } player && (ReferenceEquals(source, player) ||
            source is SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } &&
            pet.OwnerEntityId == player.EntityId && world.Children.Contains(source));
}

public sealed class TrainingControlDuty(Game game) : IControlDuty
{
    private const string Level90Prefix = "lv90.";
    private const string Level80Prefix = "lv80.";
    private string lastPhaseId = Id(TrainingScenario.Counts[0]);

    public bool OwnsCurrentSession => game.Zone == TrainingZone.Instance;
    public string CurrentPhaseId => game.ActiveScenario is TrainingScenario ? lastPhaseId : "";

    public DutyInfo Describe() => new()
    {
        id = "training", name = "木人练习场", available = true, validation = Validation,
        phases = Layouts(0).Concat(Layouts(90)).Concat(Layouts(80)).ToArray()
    };

    private static IEnumerable<PhaseInfo> Layouts(int level)
    {
        PhaseInfo Entry(string id, string name) => new()
        {
            id = (level == 90 ? Level90Prefix : level == 80 ? Level80Prefix : "") + id,
            name = level switch { 90 => $"90 级 · 装等 605 · {name}", 80 => $"80 级 · 装等 475 · {name}", _ => name },
            available = true, validation = Validation
        };
        foreach (var count in TrainingScenario.Counts) yield return Entry(Id(count), $"{count} 个木人");
        yield return Entry("close1", "近距离木人");
        yield return Entry("movement1", "移动木人");
    }

    internal static bool RequiresLevel90(string? phaseId) => phaseId?.StartsWith(Level90Prefix, StringComparison.Ordinal) == true;
    internal static int RequestedLevel(string? phaseId) => RequiresLevel90(phaseId) ? 90 :
        phaseId?.StartsWith(Level80Prefix, StringComparison.Ordinal) == true ? 80 : 0;

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady && game.Mode == SessionMode.Local) { completed(new(true, "Already on the training ground")); return; }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "Entered the training ground")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        var requested = RequestedLevel(phaseId);
        var layout = requested == 0 ? phaseId : phaseId[(phaseId.IndexOf('.') + 1)..];
        var movement = layout == "movement1";
        var close = layout == "close1";
        if (!movement && !close && !TrainingScenario.Counts.Any(c => Id(c) == layout)) { completed(new(false, "Unknown dummy count")); return; }
        if (!OwnsCurrentSession) { completed(new(false, "Enter the training ground before starting")); return; }
        var level = ClientCombatRuntime.NumericalTrainingLevel;
        if (requested != 0 && level != requested) { completed(new(false, $"请先确认 {requested} 级练习配装。")); return; }
        var count = movement || close ? 1 : TrainingScenario.Counts.First(c => Id(c) == layout);
        // One owned-model path for training: default Lv.100 reads the same i735 gear contract as
        // an explicitly selected profile; the level-90 preset path stays the same owned runtime.
        TrainingScenario scenario = level == 80
            ? new Training80Scenario(count, movement) { UsesSelectedProfile = true, CloseRange = close }
            : new TrainingScenario(count, level, movement) { UsesSelectedProfile = true, CloseRange = close };
        game.StartScenario(new RunScenarioParams(scenario, new LocalPartyProvider { Solo = true }, null, 0, seed), error =>
        {
            if (error == null) lastPhaseId = phaseId;
            completed(new(error == null, error ?? "Dummies are up"));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhaseId, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);

    private static string Id(int count) => "dummies" + count;
    private const string Validation = "默认使用当前职业的 100 级装等 735 配装或已选练习配装。80 级和 90 级入口分别使用装等 475 和 605。";
}
