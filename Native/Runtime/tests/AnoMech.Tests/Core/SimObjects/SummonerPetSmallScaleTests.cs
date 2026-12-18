using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class SummonerPetSmallScaleTests
{
    [TestCase(10u, 6982u, 1930u, 0.10f)]
    [TestCase(46u, 16926u, 4038u, 0.13f)]
    [TestCase(30u, 13505u, 3122u, 0.25f)]
    [TestCase(14u, 10488u, 2620u, 0.33f)]
    [TestCase(31u, 13507u, 3124u, 0.33f)]
    [TestCase(32u, 13506u, 3123u, 0.33f)]
    public void SummonerDemiAndPrimalPetsUseRetailSmallModelScaleAcrossOwnedAndPeerSpawns(
        uint petRow, uint bNpcBaseId, uint modelCharaId, float expectedScale)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60f, game.Tick);

        var ownerId = fake.BattleCharas.Player.EntityId;
        var ownedPet = game.World.SpawnEnemy(new EnemySpawnConfig(
            bNpcBaseId,
            NameId: 6566,
            Level: 100,
            Targetable: false,
            EnemyList: EnemyListMode.Never,
            Placement: new Placement(Vector3.Zero, 0f),
            ModelCharaId: modelCharaId,
            IsHostile: false,
            MaxHealth: 100000,
            InitialHealth: 100000,
            PetOwnership: new CombatPetSpawnOwnership(ownerId, petRow)));
        Assert.That(ownedPet, Is.Not.Null);
        fake.Frame(1f / 60f, game.Tick);
        Assert.That(((IActorModelScale)ownedPet!.Proxy!).ModelScale, Is.EqualTo(expectedScale).Within(0.0001f));

        var peerMirrorPet = game.World.SpawnEnemy(new EnemySpawnConfig(
            bNpcBaseId,
            NameId: 6566,
            Level: 100,
            Targetable: false,
            EnemyList: EnemyListMode.Never,
            Placement: new Placement(new Vector3(2f, 0f, 0f), 0f),
            ModelCharaId: modelCharaId,
            IsHostile: false,
            MaxHealth: 100000,
            InitialHealth: 100000));
        Assert.That(peerMirrorPet, Is.Not.Null);
        fake.Frame(1f / 60f, game.Tick);
        Assert.That(((IActorModelScale)peerMirrorPet!.Proxy!).ModelScale, Is.EqualTo(expectedScale).Within(0.0001f));
    }

    [TestCase(23u, 13498u, 411u, false)]
    [TestCase(15u, 10487u, 2619u, false)]
    [TestCase(18u, 10490u, 2618u, false)]
    [TestCase(0u, 6982u, 1930u, true)]
    public void NonShrunkPetsAndHostileActorsKeepDefaultModelScale(
        uint petRow, uint bNpcBaseId, uint modelCharaId, bool isHostile)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60f, game.Tick);

        var ownerId = fake.BattleCharas.Player.EntityId;
        var actor = game.World.SpawnEnemy(new EnemySpawnConfig(
            bNpcBaseId,
            Level: 90,
            Targetable: isHostile,
            EnemyList: isHostile ? EnemyListMode.Always : EnemyListMode.Never,
            Placement: new Placement(Vector3.Zero, 0f),
            ModelCharaId: modelCharaId,
            IsHostile: isHostile,
            MaxHealth: 100000,
            InitialHealth: 100000,
            PetOwnership: petRow > 0 ? new CombatPetSpawnOwnership(ownerId, petRow) : null));
        Assert.That(actor, Is.Not.Null);
        fake.Frame(1f / 60f, game.Tick);
        Assert.That(((IActorModelScale)actor!.Proxy!).ModelScale, Is.EqualTo(1f).Within(0.0001f));
    }
}
