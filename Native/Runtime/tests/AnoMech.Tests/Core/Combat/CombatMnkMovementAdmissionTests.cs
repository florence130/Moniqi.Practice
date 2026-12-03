using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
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

    [TestCase(90, false)][TestCase(100, false)][TestCase(100, true)]
    public void SourceReferenceChargeExecutionIsUnchanged(int level, bool owned)
    {
        engine.Dispatch(new { op = "create", id = "source", job = "MNK", level, ownedMnkEarth = owned });
        Assert.That(engine.Dispatch(new { op = "press", id = "source", action = "THUNDERCLAP", sequence = "dash" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        Assert.That(CombatMnkMovementAdmission.Denial("MNK", level, owned, "THUNDERCLAP"), Is.Null);
    }
}
