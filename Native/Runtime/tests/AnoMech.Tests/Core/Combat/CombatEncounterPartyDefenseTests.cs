using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatEncounterPartyDefenseTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private OwnedWorldCombatTransport owned = null!;
    private EmbeddedJobEngine engine = null!;
    private CombatJobNativeData data = null!;
    private CombatJobModelBridge? model;
    private SimPartyNpc caster = null!, friend = null!, distant = null!;
    private CombatActorToken source = null!, target = null!, far = null!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        foreach (var bot in bots) { bot.AiEnabled = false; bot.SetPosition(Vector3.Zero); }
        caster = bots.First(bot => bot.ClassJob == 28);
        friend = bots.First(bot => bot.ClassJob == 21);
        distant = bots.First(bot => bot.ClassJob == 23);
        distant.SetPosition(new Vector3(50, 0, 0));
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        owned.TryBind(caster, out var token); source = token!;
        owned.TryBind(friend, out token); target = token!;
        owned.TryBind(distant, out token); far = token!;
        engine = new();
        data = CombatJobNativeData.LoadEmbedded();
    }

    private void Create(int level = 90, bool selected = true)
    {
        NpcCombatPresets.TryGet(28, out var preset);
        model = new(engine.Dispatch, owned, data.Action, _ => { }, "encounter-sch-defense", "SCH", source,
            preset!.Profile with { Level = level }, preset.Action.Formula, nativeData: data,
            encounterPartyDefenseProfile: selected ? CombatEncounterPartyDefense.Profile90 : null);
        model.SetFriendlyParty([source, target, far]);
    }

    private void Sync() => owned.SynchronizePartyEffects(source, model!.ConfirmedGrants(), data.Action);
    private void Press()
    {
        Assert.That(model!.Press("EXPEDIENT", "defense", [source], true, true), Is.True, model.Failure);
    }
    private void Confirm()
    {
        Assert.That(model!.CompleteInput("defense"), Is.True, model.Failure);
        model.Advance(.1);
        Sync();
    }

    [Test]
    public void ConfirmedScholar90DefenseReachesTheActualPartyWithinItsOriginalWindows()
    {
        Create(); Press(); Sync();
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Null);
        Confirm();
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Not.Null);
        Assert.That(caster.FindStatus(2711, caster.GameObjectId), Is.Not.Null);
        Assert.That(friend.FindStatus(2712, caster.GameObjectId)?.Stacks, Is.EqualTo(30));
        Assert.That(caster.FindStatus(2712, caster.GameObjectId)?.Stacks, Is.EqualTo(30));
        Assert.That(friend.FindStatus(2711, caster.GameObjectId)?.Stacks, Is.EqualTo(1));
        Assert.That(model!.ConfirmedGrants().Single(g => g.StatusId == 2712).Stacks, Is.EqualTo(1));
        Assert.That(distant.FindStatus(2711, caster.GameObjectId), Is.Null);
        model!.Advance(10); Sync();
        Assert.That(friend.FindStatus(2712, caster.GameObjectId), Is.Null);
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Not.Null);
        model.Advance(10); Sync();
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Null);
    }

    [Test]
    public void ARejectedRecipientCannotAcquireTheOldDefenseByMovingIntoRangeLater()
    {
        Create(); Press(); Confirm();
        distant.SetPosition(Vector3.Zero); Sync();
        Assert.That(distant.FindStatus(2711, caster.GameObjectId), Is.Null);
    }

    [Test]
    public void ACancelledSourceInputCannotProjectTheDefenseLater()
    {
        Create(); Press();
        Assert.That(model!.CancelInput("defense"), Is.True);
        model.CompleteInput("defense"); model.Advance(1); Sync();
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Null);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void TheSelectedContractCannotPromoteOtherLevels(int level)
        => Assert.Throws<InvalidOperationException>(() => Create(level));

    [TestCase(90)] [TestCase(100)]
    public void UnselectedSessionsRetainTheirOriginalUnmappedBehavior(int level)
    {
        Create(level, selected: false); Press(); Confirm();
        Assert.That(model!.ConfirmedGrants().Any(grant => grant.StatusId is 2711 or 2712), Is.False);
        Assert.That(friend.FindStatus(2711, caster.GameObjectId), Is.Null);
    }

    [Test]
    public void ASelectedGrantCannotBorrowAnotherLevelOrLoseItsContractIdentity()
    {
        Create(); Press(); Confirm();
        var grant = model!.ConfirmedGrants().Single(grant => grant.StatusId == 2711);
        Assert.Throws<InvalidOperationException>(() => owned.SynchronizePartyEffects(source, [grant with { SourceLevel = 100 }], data.Action));
        Assert.Throws<InvalidOperationException>(() => owned.SynchronizePartyEffects(source, [grant with { Profile = null }], data.Action));
    }

    [TearDown]
    public void Stop() { model?.Dispose(); engine.Dispose(); game.Dispose(); }
}
