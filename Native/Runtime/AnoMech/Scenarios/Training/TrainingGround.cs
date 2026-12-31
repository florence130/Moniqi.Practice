using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Training;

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

    protected static bool OwnsSource(SimWorld world, SimCharacter player, SimCharacter source) =>
        ReferenceEquals(source, player) ||
        source is SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } &&
        pet.OwnerEntityId == player.EntityId && world.Children.Contains(source);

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
