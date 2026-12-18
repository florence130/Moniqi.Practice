using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatMnkMovementAdmissionTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private OwnedWorldCombatTransport transport = null!;
    private SimPartyNpc owner = null!;
    private CombatActorToken source = null!;

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        owner = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        owner.SetPosition(Vector3.Zero); fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob = 20;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(transport.TryBind(owner, out var token), Is.True); source = token!; engine = new();
    }

    [TearDown] public void Stop() { engine.Dispose(); game.Dispose(); }

    [TestCase(70, false)][TestCase(80, true)][TestCase(90, false)]
    public void OwnedDashIsUnavailableBeforeAnyDispatchOrNativeMutation(int level, bool deferNative)
    {
        NpcCombatPresets.TryGet(20, out var preset); var data = CombatJobNativeData.LoadEmbedded();
        var dispatches = 0;
        using var bridge = new CombatJobModelBridge(input => { dispatches++; return engine.Dispatch(input); }, transport,
            data.Action, _ => Assert.Fail("A refused movement must not resolve."), "movement", "MNK", source,
            preset!.Profile with { Level = level }, preset.Action.Formula, nativeData: data);
        Assert.That(bridge.Actions().Single(a => a.Key == "THUNDERCLAP").Ready, Is.False);
        var state = bridge.Snapshot.GetRawText(); var before = dispatches;
        var effects = fake.BattleCharas.ActionEffects.Count; var position = owner.Position;
        Assert.That(bridge.Press("THUNDERCLAP", "retry", [source], true, deferNative), Is.False);
        Assert.That(bridge.Press("THUNDERCLAP", "retry", [], false, deferNative), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(bridge.UnsupportedActionReason, Does.Contain(CombatMnkMovementAdmission.Profile));
            Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(state));
            Assert.That(dispatches, Is.EqualTo(before));
            Assert.That(owner.Position, Is.EqualTo(position));
            Assert.That(fake.BattleCharas.ActionEffects.Count, Is.EqualTo(effects));
            Assert.That(bridge.Faulted, Is.False);
        });
        Assert.That(bridge.Press("SECOND_WIND", "retry", [source], true, true), Is.True);
        Assert.That(bridge.UnsupportedActionReason, Is.Null);
    }

    private CombatJobModelBridge Selected90()
    {
        NpcCombatPresets.TryGet(20, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        return new(engine.Dispatch, transport, data.Action, _ => Assert.Fail("Thunderclap must not deal damage or heal."),
            "selected-movement", "MNK", source, preset!.Profile with { Level = 90 }, preset.Action.Formula,
            nativeData: data, selectedDsrCaster: true, remotePlayer90: true);
    }

    private CombatActorToken BindTarget(bool friendly, out SimCharacter target)
    {
        target = friendly ? game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a != owner)
            : game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable);
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.HitboxRadius = .5f;
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.HitboxRadius = 1;
        target.SetPosition(new Vector3(12, 0, 0));
        Assert.That(transport.TryBind(target, out var token), Is.True);
        return token!;
    }

    private static int Charges(CombatJobModelBridge bridge) => bridge.Snapshot.GetProperty("cooldowns").EnumerateArray()
        .Single(cd => cd.GetProperty("key").GetString() == "cd_THUNDERCLAP").GetProperty("stacks").GetInt32();

    [TestCase(false)][TestCase(true)]
    public void Selected90MovesToTargetEdgeOncePerAcceptedSequence(bool friendly)
    {
        var token = BindTarget(friendly, out var target);
        using var bridge = Selected90();
        var health = target.Health;
        Assert.That(bridge.Actions(25762).Single().Ready, Is.True);
        Assert.That(Charges(bridge), Is.EqualTo(3));
        Assert.That(bridge.Press("THUNDERCLAP", "dash", [token], friendly, true), Is.True);
        Assert.That(owner.Position, Is.EqualTo(new Vector3(10.5f, 0, 0)));
        Assert.That(owner.ClientPosition, Is.EqualTo(owner.Position));
        Assert.That(owner.Rotation, Is.EqualTo(MathF.PI / 2).Within(.001f));
        Assert.That(bridge.CompleteInput("dash"), Is.True);
        Assert.That(target.Health, Is.EqualTo(health));
        target.SetPosition(new Vector3(0, 0, 8));
        Assert.That(bridge.Press("THUNDERCLAP", "dash", [token], friendly, true), Is.True);
        Assert.That(Charges(bridge), Is.EqualTo(2));
        Assert.That(owner.Position, Is.EqualTo(new Vector3(10.5f, 0, 0)));
    }

    [Test]
    public void Selected90RejectsInvalidTargetsBindAndForcedMotionWithoutSpending()
    {
        var token = BindTarget(false, out var target);
        using var bridge = Selected90();
        var before = bridge.Snapshot.GetRawText();
        bool Dash() => bridge.Press("THUNDERCLAP", "attempt", [token], deferNative: true);
        Assert.That(bridge.Press("THUNDERCLAP", "attempt", [source], true, true), Is.False);
        Assert.That(bridge.Press("THUNDERCLAP", "attempt", [token], true, true), Is.False);
        Assert.That(bridge.Press("THUNDERCLAP", "attempt", [token, source]), Is.False);
        Assert.That(bridge.Press("THUNDERCLAP", "attempt", [token], groundPosition: Vector3.Zero), Is.False);
        target.SetTargetable(false);
        Assert.That(Dash(), Is.False);
        target.SetTargetable(true);
        var native = fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;
        var health = native.Health;
        native.Health = 0;
        Assert.That(Dash(), Is.False);
        native.Health = health;
        target.SetPosition(new Vector3(22, 0, 0));
        Assert.That(Dash(), Is.False);
        target.SetPosition(Vector3.UnitX);
        Assert.That(Dash(), Is.False);
        target.SetPosition(new Vector3(12, 0, 0));
        var wall = game.World.Obstacles.Add(new CircleObstacle(new Vector2(5, 0), 1));
        Assert.That(Dash(), Is.False);
        game.World.Obstacles.Remove(wall);
        owner.AddStatus(2, 10);
        owner.Tick(0);
        Assert.That(owner.MovementLocked, Is.True);
        Assert.That(bridge.Actions(25762).Single().Ready, Is.False);
        Assert.That(Dash(), Is.False);
        owner.RemoveStatus(2);
        Assert.That(bridge.Actions(25762).Single().Ready, Is.True);
        owner.Push(0f, 5, 1);
        Assert.That(owner.IsForcedMoving, Is.True);
        Assert.That(Dash(), Is.False);
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(owner.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(bridge.Faulted, Is.False);
    }

    [TestCase(90)][TestCase(100)]
    public void LocalPlayerMovesOnTheNativeModelOnlyAfterAcceptance(int level)
    {
        var player = game.World.Party.Player!;
        fake.BattleCharas.Player.ClassJob = 20;
        player.SetPosition(Vector3.Zero);
        Assert.That(transport.TryBind(player, out var local), Is.True);
        var token = BindTarget(true, out _);
        NpcCombatPresets.TryGet(20, out var preset);
        var data = CombatJobNativeData.LoadEmbedded();
        var profile = preset!.Profile;
        if (level == 100)
        {
            Assert.That(CombatMnk100Profile.TryBuild(CombatMnk100ProfileTests.Stats with { EntityId = local!.EntityId },
                "2026.10.06.0000.0000", [], out var context, out var reason), Is.True, reason);
            profile = context!.Profile;
        }
        using var bridge = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => Assert.Fail(),
            "local-movement", "MNK", local!, profile, DirectFormula.PhysicalDamage, nativeData: data, localPlayer: true,
            selectedDsrCaster: level == 90, jobRotationProfile: level == 100 ? CombatJobActionPolicy.Monk100 : null);
        Assert.That(bridge.Press("THUNDERCLAP", "self", [local!], true, true, nativeSequence: 1), Is.False);
        Assert.That(player.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(bridge.Press("THUNDERCLAP", "party", [token], true, true, nativeSequence: 2), Is.True);
        Assert.That(player.Position, Is.EqualTo(new Vector3(10.5f, 0, 0)));
        Assert.That(player.ClientPosition, Is.EqualTo(player.Position));
        Assert.That(bridge.CompleteInput("party"), Is.True);
        Assert.That(Charges(bridge), Is.EqualTo(2));
    }

    [Test]
    public void LandingChecksBothOriginsAndTheTravelledPartOfTheArena()
    {
        var field = new ObstacleField();
        Placement? Land(float x, Vector3? displayed = null) => CombatNavigationActions.ThunderclapLanding(
            Vector3.Zero, .5f, new Vector3(x, 0, 0), 1, field, p => p.X > 20, displayed);
        Assert.That(Land(21.5f)?.Position, Is.EqualTo(new Vector3(20, 0, 0)));
        Assert.That(Land(21.51f), Is.Null);
        Assert.That(Land(float.NaN), Is.Null);
        Assert.That(CombatNavigationActions.ThunderclapLanding(Vector3.Zero, .5f, new Vector3(12, 0, 0),
            1, field, p => p.X is > 4 and < 6), Is.Null);
        field.Add(new CircleObstacle(new Vector2(5, 2), .75f));
        Assert.That(Land(11.5f), Is.Not.Null);
        Assert.That(Land(11.5f, new Vector3(0, 0, 4)), Is.Null);
    }

    [TestCase(90, false)][TestCase(100, false)][TestCase(100, true)]
    public void SourceReferenceChargeExecutionIsUnchanged(int level, bool owned)
    {
        engine.Dispatch(new { op = "create", id = "source", job = "MNK", level, ownedMnkEarth = owned });
        Assert.That(engine.Dispatch(new { op = "press", id = "source", action = "THUNDERCLAP", sequence = "dash" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        Assert.That(CombatMnkMovementAdmission.Denial("MNK", level, owned, "THUNDERCLAP"), Is.Null);
    }
}
