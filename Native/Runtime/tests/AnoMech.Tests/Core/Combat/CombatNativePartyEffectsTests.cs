using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatNativePartyEffectsTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private OwnedWorldCombatTransport transport = null!;
    private EmbeddedJobEngine engine = null!;
    private CombatJobNativeData data = null!;
    private SimPartyNpc caster = null!, recipient = null!, distant = null!;
    private CombatActorToken source = null!, target = null!, far = null!;
    private readonly List<CombatJobModelBridge> models = [];

    [SetUp] public void Start()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        foreach (var bot in bots) { bot.AiEnabled = false; bot.SetPosition(Vector3.Zero); }
        caster = bots.Single(bot => bot.ClassJob == 28); recipient = bots.Single(bot => bot.ClassJob == 22); distant = bots.Single(bot => bot.ClassJob == 23);
        distant.SetPosition(new Vector3(100, 0, 0));
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.TryBind(caster, out var a); source = a!; transport.TryBind(recipient, out var b); target = b!; transport.TryBind(distant, out var c); far = c!;
        engine = new(); data = CombatJobNativeData.LoadEmbedded();
        transport.ConfigurePartyEffectStatuses(engine.Dispatch(new { op = "buffCatalog" }).GetProperty("buffs").EnumerateArray().Select(b => b.GetProperty("statusId").GetUInt32()).ToHashSet());
    }
    [TearDown] public void End()
    { foreach (var model in models) model.Dispose(); models.Clear(); engine.Dispose(); game.Dispose(); }
    private bool HasEffect(SimCharacter actor, uint id) => actor.FindStatus((ushort)id, caster.GameObjectId) != null;

    private CombatJobModelBridge Astrologian()
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob = 33;
        NpcCombatPresets.TryGet(33, out var preset);
        var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "ast", "AST", source, preset!.Profile, preset.Action.Formula, nativeData: data);
        model.SetFriendlyParty([source, target, far]); models.Add(model); return model;
    }

    private static void Confirm(CombatJobModelBridge model, string action, string sequence, CombatActorToken recipient)
    {
        Assert.That(model.Press(action, sequence, [recipient], true, true, [recipient]), Is.True, action);
        Assert.That(model.CompleteInput(sequence), Is.True, model.Failure); model.Advance(1);
    }

    [Test] public void RealSourceDivinationWaitsForNativeReleaseAndFreezesOnlyInRangePartyRecipients()
    {
        var model = Astrologian();
        Assert.That(model.Press("DIVINATION", "divination", [source], true, true, [source]), Is.True);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(recipient, 1878), Is.False); Assert.That(HasEffect(caster, 1878), Is.False);
        Assert.That(model.CompleteInput("divination"), Is.True); model.Advance(1);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(recipient, 1878), Is.True); Assert.That(HasEffect(caster, 1878), Is.True);
        Assert.That(HasEffect(distant, 1878), Is.False);
        distant.SetPosition(Vector3.Zero);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(distant, 1878), Is.False, "Moving into a one-time buff later must not invent another application.");
        transport.ClearPartyEffects(source);
        Assert.That(HasEffect(recipient, 1878), Is.False); Assert.That(HasEffect(caster, 1878), Is.False);
    }

    [Test] public void AstrologianCardSelectionPlaysBothOriginalCardsOnTheirLivingInRangeDamageJobs()
    {
        var model = Astrologian();
        var party = new SimCharacter[] { distant, caster, recipient };
        SimCharacter? Choose(uint id) => ClientCombatRuntime.SelectAstrologianCardTarget(id, caster, party, data.Action(id));
        Assert.That(Choose(37023), Is.SameAs(recipient));
        Confirm(model, "THE_BALANCE", "melee-card", target);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(recipient, 3887), Is.True);
        Assert.That(HasEffect(caster, 3887), Is.False);
        Assert.That(model.Resource("ARCANA_1"), Is.Zero);
        Confirm(model, "UMBRAL_DRAW", "draw", source);
        Assert.That(model.Actions(37026).Any(row => row.Key == "THE_SPEAR" && row.Ready), Is.True);
        Assert.That(Choose(37026), Is.SameAs(caster));
        distant.SetPosition(caster.Position);
        Assert.That(Choose(37026), Is.SameAs(distant));
        Confirm(model, "THE_SPEAR", "ranged-card", far);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(distant, 3889), Is.True);
        Assert.That(HasEffect(caster, 3889), Is.False);
        Assert.That(HasEffect(recipient, 3889), Is.False);
        Assert.That(model.Resource("ARCANA_1"), Is.Zero);
    }

    [Test] public void RealSourceSingleTargetCardDoesNotAlsoBuffTheAstrologian()
    {
        var model = Astrologian();
        Confirm(model, "THE_BALANCE", "balance", target);
        var grants = model.ConfirmedGrants(); Assert.That(grants.Any(g => g.StatusId == 3887 && g.Scope == "selected"), Is.True);
        transport.SynchronizePartyEffects(source, grants, data.Action);
        Assert.That(HasEffect(recipient, 3887), Is.True); Assert.That(HasEffect(caster, 3887), Is.False);
        Assert.That(HasEffect(distant, 3887), Is.False);
    }

    [Test] public void RealSourceEmboldenPreservesItsDifferentSelfAndPartyNativeStatuses()
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob = 35;
        NpcCombatPresets.TryGet(35, out var preset);
        var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "rdm", "RDM", source, preset!.Profile, preset.Action.Formula, nativeData: data);
        models.Add(model); model.SetFriendlyParty([source, target]);
        Confirm(model, "EMBOLDEN", "embolden", source);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(caster, 1239), Is.True); Assert.That(HasEffect(caster, 1297), Is.False);
        Assert.That(HasEffect(recipient, 1297), Is.True); Assert.That(HasEffect(recipient, 1239), Is.False);
        transport.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(HasEffect(caster, 1239), Is.True, "A repeated snapshot must retain the actual self status identity.");
    }

    [Test] public void AStandardFinishSelfGrantDoesNotUseTheDistinctReceivedPartnerStatus()
    {
        var grant = new CombatJobConfirmedGrant("standard", 16192, 2105, 1, 60, 1, "self", [source], "STANDARD_FINISH");
        transport.SynchronizePartyEffects(source, [grant], data.Action);
        Assert.That(HasEffect(caster, 1821), Is.True); Assert.That(HasEffect(caster, 2105), Is.False);
        Assert.That(HasEffect(recipient, 2105), Is.False);
    }

    [Test] public void PartnerBuffRequiresTheCurrentNativeLinkAndDoesNotBecomeAPartyWideEffect()
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob = 38;
        var grant = new CombatJobConfirmedGrant("unbound", 16011, 1825, 1, 20, 1, "partner", [target, far], "DEVILMENT");
        transport.SynchronizePartyEffects(source, [grant], data.Action);
        Assert.That(HasEffect(recipient, 1825), Is.False);
        transport.SynchronizeDancePartner(source, target);
        var confirmed = grant with { Sequence = "bound", Revision = 2 };
        transport.SynchronizePartyEffects(source, [confirmed], data.Action);
        Assert.That(HasEffect(recipient, 1825), Is.True); Assert.That(HasEffect(distant, 1825), Is.False);
        distant.SetPosition(new Vector3(5, 0, 0)); transport.SynchronizeDancePartner(source, far);
        transport.SynchronizePartyEffects(source, [confirmed], data.Action);
        Assert.That(HasEffect(recipient, 1825), Is.False, "Changing the link must invalidate an earlier cached recipient.");
        Assert.That(HasEffect(distant, 1825), Is.False, "An old input cannot move its effect to the new partner.");
        transport.ClearDancePartner(source);
        Assert.That(HasEffect(distant, 1824), Is.False); Assert.That(HasEffect(caster, 1823), Is.False);
    }

    [Test] public void ConfirmedNativeBuffFeedsAnotherSourceSessionAndChangesItsFirstNativeDamage()
    {
        var tank = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        transport.TryBind(tank, out var warrior);
        var boss = game.World.Children.OfType<SimEnemy>().First(enemy => enemy.Targetable && enemy.SpawnConfig.IsHostile);
        boss.SetPosition(new Vector3(1, 0, 0)); transport.TryBind(boss, out var enemyToken);
        var proxy = fake.BattleCharas.ActorAt(boss.Proxy!.Slot)!; proxy.MaxHealth = proxy.Health = 10000000;
        NpcCombatPresets.TryGet(21, out var preset);
        var receipts = new List<CombatResolutionResult>();
        CombatJobModelBridge Warrior(string id)
        {
            CombatJobActionMetadata? Metadata(uint action) => data.Action(action) is { } row ? row with { Range = 100, AttackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1 } : null;
            var model = new CombatJobModelBridge(engine.Dispatch, transport, Metadata, receipts.Add, id, "WAR", warrior!, preset!.Profile, preset.Action.Formula, nativeData: data);
            models.Add(model); return model;
        }
        uint Hit(CombatJobModelBridge model, string sequence)
        {
            receipts.Clear(); Assert.That(model.Press("HEAVY_SWING", sequence, [enemyToken!]), Is.True);
            model.Advance(5); Assert.That(model.Faulted, Is.False, model.Failure);
            return receipts.Single(result => result.ActionId == 31 && result.State == "applied").NominalAmount;
        }
        var plain = Hit(Warrior("plain-war"), "plain");
        var astrologian = Astrologian(); astrologian.SetFriendlyParty([source, warrior!]);
        Confirm(astrologian, "DIVINATION", "party-buff", source);
        transport.SynchronizePartyEffects(source, astrologian.ConfirmedGrants(), data.Action);
        var status = tank.FindStatus(1878, caster.GameObjectId)!; Assert.That(status, Is.Not.Null);
        var coordinator = new CombatPartyBuffCoordinator(source.WorldId, source.Generation, new HashSet<uint> { 1878 }, new HashSet<uint>());
        coordinator.Observe(game.World.Events.Elapsed, [new(source, warrior!, 1878, status.Stacks, status.RemainingTime, status.Revision, false)]);
        var buffed = Warrior("buffed-war"); buffed.SetPartyEffects(coordinator.ForRecipient(warrior!, 0));
        Assert.That(Hit(buffed, "buffed"), Is.EqualTo(Math.Floor(plain * 1.06)).Within(1));
    }

    [Test] public void RefreshDoesNotDespawnTheNewStatusThroughTheOldGrantIdentity()
    {
        var first = new CombatJobConfirmedGrant("first", 16552, 1878, 1, 20, 1, "party", [source, target], "DIVINATION");
        transport.SynchronizePartyEffects(source, [first], data.Action);
        var old = recipient.FindStatus(1878, caster.GameObjectId)!;
        transport.SynchronizePartyEffects(source, [first with { Sequence = "refresh", Revision = 2 }], data.Action);
        Assert.That(old.IsActive, Is.False);
        var current = recipient.FindStatus(1878, caster.GameObjectId);
        Assert.That(current, Is.Not.Null); Assert.That(current!.IsActive, Is.True);
        transport.SynchronizePartyEffects(source, [], data.Action);
        Assert.That(current.IsActive, Is.False);
    }

    [Test] public void RemovedBuffIsNotRecreatedByTheSameConfirmedSourceSnapshot()
    {
        var grant = new CombatJobConfirmedGrant("first", 16552, 1878, 1, 20, 1, "party", [source, target], "DIVINATION");
        transport.SynchronizePartyEffects(source, [grant], data.Action);
        recipient.FindStatus(1878, caster.GameObjectId)!.Despawn();
        transport.SynchronizePartyEffects(source, [grant], data.Action);
        Assert.That(HasEffect(recipient, 1878), Is.False);
    }

    [TestCase(114, 2217, 40)] [TestCase(16196, 1822, 20)]
    public void SecondaryPartyBuffReachesBeyondTheNativePrimaryRadiusButNotOutsideItsOwnRange(int actionId, int statusId, int distance)
    {
        recipient.SetPosition(new Vector3(distance, 0, 0)); distant.SetPosition(new Vector3(distance + 20, 0, 0));
        var grant = new CombatJobConfirmedGrant("secondary", (uint)actionId, (uint)statusId, 1, 20, 1, "party", [target, far], "secondary");
        transport.SynchronizePartyEffects(source, [grant], data.Action);
        Assert.That(HasEffect(recipient, (ushort)statusId), Is.True);
        Assert.That(HasEffect(distant, (ushort)statusId), Is.False);
    }
}

