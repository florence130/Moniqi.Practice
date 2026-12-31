using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatDsrTemperanceTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private OwnedWorldCombatTransport owned = null!;
    private CombatJobModelBridge model = null!;
    private CombatJobNativeData data = null!;
    private SimPartyNpc caster = null!, recipient = null!;
    private CombatActorToken source = null!;
    private CombatActorToken[] party = [];
    private long generation;

    private void Create(bool selected = true, int level = 90)
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        foreach (var member in game.World.Party.AllMembers())
        { if (member is SimPartyNpc npc) npc.AiEnabled = false; member.SetPosition(Vector3.Zero); }
        caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
        recipient = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(m => m != caster);
        game.Events.Clear(); // Isolate the real source/status clocks from unrelated P1 mechanic callbacks.
        generation = 1; owned = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true);
        party = game.World.Party.AllMembers().Select(m => { Assert.That(owned.TryBind(m, out var t), Is.True); return t!; }).ToArray();
        source = party.Single(p => p.EntityId == caster.EntityId);
        NpcCombatPresets.TryGet(24, out var preset); data = CombatJobNativeData.LoadEmbedded(); engine = new();
        var attributes = new CombatHitAttributes(preset!.CriticalHit, preset.DirectHit, preset.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        model = new(engine.Dispatch, owned, data.Action, _ => { }, "temperance-test", "WHM", source,
            preset.Profile with { Level = level }, preset.Action.Formula,
            new { procMode = "Never", criticalHit = preset.CriticalHit, directHit = preset.DirectHit, determination = preset.Profile.Determination,
                skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed }, data,
            hitSettlement: selected ? new(CombatHitSettlement.Level90, attributes, () => new(.999m, .999m, 1)) : null,
            dsrHealerSupportProfile: selected ? CombatDsrHealerSupportRules.Profile90 : null);
        model.SetFriendlyParty(party);
    }
    [TearDown] public void Stop() { model?.Dispose(); engine?.Dispose(); game?.Dispose(); }
    private void Step(double seconds, bool advanceSource = true)
    {
        for (var elapsed = 0d; elapsed < seconds - 1e-7;)
        {
            var dt = Math.Min(.01, seconds - elapsed); elapsed += dt;
            fake.Frame((float)dt, d => { game.Events.Tick(d); game.World.Tick(d); });
            if (advanceSource) model.Advance(dt);
        }
    }
    private void Press(bool complete = true)
    {
        Assert.That(model.Press("TEMPERANCE", "temp", [source], true, true, [source]), Is.True, model.Failure);
        if (complete) Assert.That(model.CompleteInput("temp"), Is.True, model.Failure);
    }
    private SimStatus? Status(SimCharacter member, ushort id = 1873) => member.FindStatus(id, caster.GameObjectId);
    private bool Covers(double remaining = 10, uint[]? required = null)
        => model.HasDsrTemperanceCoverage("temp", game.Events.Elapsed + remaining, required ?? party.Select(p => p.EntityId).ToArray());
    private JsonElement Aura() => JsonSerializer.SerializeToElement(model.DsrTemperanceSnapshot).GetProperty("Auras").EnumerateArray().Single();
    private uint Quote(SimCharacter actor) => IncomingDamage.Taken(actor, DragonsongNumbers.Unmitigated("P6", 27974)!.Value,
        DamageKind.Magic, new Rng(77), true, includeShields: false);
    private int Commands => fake.BattleCharas.ActionEffects.Count(e => e.Source == caster.EntityId && e.Effect.ActionId == 16536);

    [Test]
    public void OriginalApplicationAndNativeReceiptPrecedeTheFirstEightRealStatuses()
    {
        Create(); var health = game.World.Party.AllMembers().Select(m => m.Health).ToArray(); var bare = Quote(recipient); var ownerBare = Quote(caster);
        Press(); Assert.That(Commands, Is.EqualTo(1)); Assert.That(Covers(), Is.False);
        Step(.61); Assert.That(Status(caster, 1872), Is.Null); Assert.That(Status(recipient), Is.Null);
        Step(.02); Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(Status(caster, 1872)!.RemainingTime, Is.EqualTo(19.99).Within(.02));
        foreach (var actor in game.World.Party.AllMembers())
        {
            Assert.That(Status(actor)!.RemainingTime, Is.EqualTo(4.99).Within(.02));
            var read = (ICombatStatusReadback)actor.Proxy!;
            Assert.That(read.ReadCombatStatuses()!.Count(r => r.StatusId == 1873 && r.SourceEntityId == caster.EntityId), Is.EqualTo(1));
        }
        Assert.That(Covers(), Is.True, "The current 5s leases may be maintained by the confirmed 20s source aura");
        Assert.That(Quote(recipient), Is.EqualTo(bare * .9).Within(2));
        Assert.That(Quote(caster), Is.EqualTo(ownerBare * .9).Within(2), "Provider1872 is neutral to incoming damage; only recipient1873 supplies one10% layer");
        Assert.That(game.World.Party.AllMembers().Select(m => m.Health), Is.EqualTo(health));
        Assert.That(model.ConfirmedGrants().Any(g => g.StatusId is 1872 or 1873), Is.False, "Generic single-status mirroring must not duplicate the aura");
        owned.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(Status(recipient), Is.Not.Null);
        Assert.That(Aura().GetProperty("Applied").GetDouble(), Is.EqualTo(.62).Within(.011));
        Assert.That(Aura().GetProperty("Expires").GetDouble(), Is.EqualTo(20.62).Within(.011));
        Assert.That(Aura().GetProperty("Receipt").GetUInt32(), Is.GreaterThan(0));
        TestContext.Out.WriteLine(JsonSerializer.Serialize(model.DsrTemperanceSnapshot));
    }

    [TestCase(.25)] [TestCase(1.25)]
    public void EveryCastUsesTheSameWorldGridRatherThanItsOwnThreeSecondPhase(double offset)
    {
        Create(); Step(offset); Press(); Step(.7);
        var first = Status(recipient)!; var initialRevision = first.Revision;
        var next = CombatDsrTemperanceRules.NextPulse(game.Events.Elapsed);
        Step(next - game.Events.Elapsed - .02);
        Assert.That(first.Revision, Is.EqualTo(initialRevision));
        Step(.04);
        Assert.That(first.Revision, Is.GreaterThan(initialRevision));
        Assert.That(Aura().GetProperty("LastPulse").GetDouble(), Is.EqualTo(next).Within(.001));
        Assert.That(Status(recipient)!.RemainingTime, Is.EqualTo(5 - (game.Events.Elapsed - next)).Within(.025));
        Assert.That(Commands, Is.EqualTo(1), "Aura pulses never replay the original skill command");
        Assert.That(JsonSerializer.Serialize(model.DsrTemperanceSnapshot), Does.Contain("Retail refresh phase UNVERIFIED"));
    }

    [Test]
    public void WorldPulsesPreserveTheFullOwnerDurationAndOnlyTheLastFiveSecondRecipientTail()
    {
        Create(); Press(); Step(19.5);
        Assert.That(Covers(.9), Is.True); Assert.That(Covers(1.2), Is.False);
        Assert.That(Aura().GetProperty("LastPulse").GetDouble(), Is.EqualTo(18));
        Step(1.2); Assert.That(Status(caster, 1872), Is.Null); Assert.That(Status(recipient), Is.Not.Null);
        Assert.That(Covers(0), Is.False, "A remaining recipient tail cannot prove that a source aura is still active");
        Step(2.4); Assert.That(Status(recipient), Is.Null);
        Step(3); Assert.That(Status(recipient), Is.Null); Assert.That(Commands, Is.EqualTo(1));
        Assert.That(model.Actions(16536u).Single().Ready, Is.False, "Original 120s cooldown is untouched");
    }

    [Test]
    public void LeavingRangeKeepsTheActualTailAndReentryRequiresANewWorldPulse()
    {
        Create(); Press(); Step(.7); var first = Status(recipient)!;
        recipient.SetPosition(new Vector3(100, 0, 0));
        Assert.That(Covers(), Is.False); Step(3);
        Assert.That(Status(recipient), Is.SameAs(first));
        Assert.That(first.Revision, Is.Zero); // No refresh at world3 while outside the radius.
        Step(2.1); Assert.That(Status(recipient), Is.Null);
        recipient.SetPosition(Vector3.Zero); Assert.That(Covers(), Is.False);
        Step(.3); Assert.That(Status(recipient), Is.Not.Null); Assert.That(Covers(), Is.True);
    }

    [Test]
    public void APartyMemberInitiallyOutsideRangeCanJoinOnlyAtTheNextModeledPulse()
    {
        Create(); recipient.SetPosition(new Vector3(100, 0, 0)); Press(); Step(.7);
        Assert.That(Status(recipient), Is.Null); recipient.SetPosition(Vector3.Zero);
        Step(2.2); Assert.That(Status(recipient), Is.Null); Step(.2);
        Assert.That(Status(recipient), Is.Not.Null); Assert.That(Covers(), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void SourcePredictionCannotProjectBeforeReceiptAndCancellationNeverProjects(bool cancel)
    {
        Create(); Press(false); Step(1);
        Assert.That(model.Resource("TEMPERANCE"), Is.EqualTo(1)); Assert.That(Commands, Is.Zero);
        Assert.That(Status(caster, 1872), Is.Null); Assert.That(Status(recipient), Is.Null); Assert.That(Covers(), Is.False);
        if (cancel) Assert.That(model.CancelInput("temp"), Is.True);
        Assert.That(model.CompleteInput("temp"), Is.EqualTo(!cancel), model.Failure); Step(.1);
        Assert.That(model.Faulted, Is.False, model.Failure);
        if (cancel) Assert.That(Status(caster, 1872), Is.Null);
        Assert.That(Status(recipient) != null, Is.EqualTo(!cancel)); Assert.That(Commands, Is.EqualTo(cancel ? 0 : 1));
        if (!cancel)
        {
            Assert.That(Aura().GetProperty("Applied").GetDouble(), Is.EqualTo(.62).Within(.011));
            Assert.That(Status(recipient)!.RemainingTime, Is.EqualTo(4.52).Within(.025), "A late confirmation never creates a new five-second first lease");
        }
        Assert.That(model.Actions(16536u).Single().Ready, Is.False);
    }

    [Test]
    public void ZeroNativeReceiptCannotPublishAnyAuraAndIsNotRetried()
    {
        Create(); Press(false); ((FakeBattleChara)caster.Proxy!).ActionEffectReceiptOverride = _ => 0;
        Assert.That(model.CompleteInput("temp"), Is.False); Assert.That(model.Faulted, Is.True);
        Step(4, false); Assert.That(Status(caster, 1872), Is.Null); Assert.That(Status(recipient), Is.Null); Assert.That(Commands, Is.Zero);
    }

    [Test]
    public void LateConfirmationCannotReplayAnAlreadyExpiredFirstLease()
    {
        Create(); Press(false); Step(6);
        Assert.That(model.CompleteInput("temp"), Is.True, model.Failure);
        Assert.That(Status(caster, 1872), Is.Not.Null); Assert.That(Status(recipient), Is.Null);
        Assert.That(Aura().GetProperty("Expires").GetDouble(), Is.EqualTo(20.62).Within(.012));
        Step(2.9); Assert.That(Status(recipient), Is.Null); Step(.2);
        Assert.That(Status(recipient), Is.Not.Null); Assert.That(Aura().GetProperty("LastPulse").GetDouble(), Is.EqualTo(9));
    }

    [Test]
    public void RepeatedOriginalGrantCannotResetEitherTimerOrChangeItsReceipt()
    {
        Create(); Press(); Step(1);
        var row = Aura(); var before = Status(recipient)!.RemainingTime;
        var grant = new CombatJobConfirmedGrant("temp", 16536, 1872, 1, 19.62,
            row.GetProperty("Revision").GetInt64(), "self", [source], "TEMPERANCE", 90, CombatDsrTemperanceRules.Profile90);
        var receipt = row.GetProperty("Receipt").GetUInt32();
        Assert.That(owned.BeginDsrTemperance(source, grant, receipt, party, () => true), Is.True);
        Assert.That(owned.BeginDsrTemperance(source, grant, receipt + 1, party, () => true), Is.False);
        Assert.That(Status(recipient)!.RemainingTime, Is.EqualTo(before));
        Assert.That(Aura().GetProperty("Expires").GetDouble(), Is.EqualTo(row.GetProperty("Expires").GetDouble()));
        Assert.That(Commands, Is.EqualTo(1));
    }

    [TestCase(true)] [TestCase(false)]
    public void RealOwnerOrRecipientDeathCannotRegrantTheRetiredLife(bool owner)
    {
        Create(); Press(); Step(.7); var actor = owner ? caster : recipient;
        var life = actor.LifeRevision; var before = actor.Health;
        Assert.That(before, Is.Positive);
        var token = party.Single(t => t.EntityId == actor.EntityId);
        Assert.That(owned.ApplyDamage(token, before, 27974), Is.EqualTo(before));
        Assert.That(actor.Proxy!.Health, Is.Zero); Assert.That(actor.Dead, Is.True); Assert.That(actor.LifeRevision, Is.GreaterThan(life));
        Assert.That(Status(recipient), Is.Null); Assert.That(Covers(), Is.False);
        if (!owner)
        {
            var death = actor.LifeRevision;
            var health = Math.Max(1u, actor.Proxy.MaxHealth / 5);
            var mana = actor.Proxy.MaxMana / 5;
            actor.AcceptOwnedResurrection(death, health, mana);
            Assert.That(actor.Dead, Is.False); Assert.That(actor.LifeRevision, Is.GreaterThan(death));
            Assert.That(actor.Proxy.Health, Is.EqualTo(health)); Assert.That(actor.Proxy.Mana, Is.EqualTo(mana)); Step(6);
            Assert.That(Status(recipient), Is.Null); Assert.That(Status(caster), Is.Not.Null);
        }
        else { Step(4, false); Assert.That(Status(caster, 1872), Is.Null); }
        Assert.That(Commands, Is.EqualTo(1));
    }

    [TestCase("dispose")] [TestCase("generation")]
    public void ModelOrOwnedWorldRetirementCancelsFutureRefreshes(string cause)
    {
        Create(); Press(); Step(.7);
        if (cause == "dispose") model.Dispose(); else generation++;
        Assert.That(Covers(), Is.False); Step(4, false);
        Assert.That(Status(recipient), Is.Null); Assert.That(Status(caster, 1872), Is.Null);
        if (cause == "generation") generation--;
    }

    [Test]
    public void ActualProviderRemovalStopsRenewalWithoutExtendingTheAlreadyObservedTail()
    {
        Create(); Press(); Step(.7); Status(caster, 1872)!.Despawn();
        Assert.That(Covers(), Is.False); Step(3); Assert.That(Status(recipient), Is.Not.Null);
        Step(2.1); Assert.That(Status(recipient), Is.Null);
        Assert.That(Aura().GetProperty("RenewalStopped").GetBoolean(), Is.True);
    }

    [TestCase("missing")] [TestCase("foreign")] [TestCase("duplicate-roster")] [TestCase("short-roster")]
    public void CoverageRequiresAllEightOwnedNativeStatusesAndTheExactFrozenRoster(string failure)
    {
        Create(); Press(); Step(.7); Assert.That(Covers(), Is.True);
        var required = party.Select(p => p.EntityId).ToArray();
        if (failure is "missing" or "foreign")
        {
            Status(recipient)!.Despawn();
            if (failure == "foreign") { recipient.AddStatus(1873, 5, 1, true, recipient.GameObjectId); recipient.Tick(0); }
        }
        if (failure == "duplicate-roster") required[0] = required[1];
        if (failure == "short-roster") required = required.Take(7).ToArray();
        Assert.That(Covers(required: required), Is.False);
    }

    [TestCase(80)] [TestCase(90)] [TestCase(100)]
    public void UnselectedLevelsRetainTheOriginalSourceResourceWithoutNewAuraProjection(int level)
    {
        Create(false, level); Press(); Step(4);
        Assert.That(model.Resource("TEMPERANCE"), Is.EqualTo(1)); Assert.That(model.DsrTemperanceSnapshot, Is.Null);
        Assert.That(Status(caster, 1872), Is.Null); Assert.That(Status(recipient), Is.Null); Assert.That(Covers(), Is.False);
        Assert.That(Commands, Is.EqualTo(1));
    }

    [Test]
    public void LevelSeventyRetainsTheOriginalUnlockBoundary()
    {
        Create(false, 70);
        Assert.That(model.Actions().Any(a => a.Key == "TEMPERANCE" && a.Ready), Is.False);
        Assert.That(model.DsrTemperanceSnapshot, Is.Null); Assert.That(Commands, Is.Zero);
    }

    [TestCase(1872, false)] [TestCase(1872, true)]
    [TestCase(1873, false)] [TestCase(1873, true)]
    public void ExternalSameIdentityRefreshOrReplacementCannotBeClaimedRenewedOrRemoved(int id, bool replace)
    {
        Create(); Press(); Step(.7);
        var actor = id == 1872 ? caster : recipient;
        var original = Status(actor, (ushort)id)!; var originalRevision = original.Revision;
        if (replace) original.Despawn();
        var foreign = actor.AddStatus((ushort)id, 30, 1, true, caster.GameObjectId)!;
        actor.Tick(0);
        if (replace) Assert.That(foreign, Is.Not.SameAs(original));
        else { Assert.That(foreign, Is.SameAs(original)); Assert.That(foreign.Revision, Is.GreaterThan(originalRevision)); }
        var foreignRevision = foreign.Revision;
        Assert.That(Covers(), Is.False, "Identical source/status ids are insufficient after an external revision");
        Step(2.4);
        Assert.That(foreign.IsActive, Is.True); Assert.That(foreign.Revision, Is.EqualTo(foreignRevision));
        Assert.That(foreign.RemainingTime, Is.EqualTo(27.6).Within(.03), "The world pulse must not shorten or renew another grant");
        Assert.That(Covers(), Is.False);
        model.Dispose();
        Assert.That(Status(actor, (ushort)id), Is.SameAs(foreign)); Assert.That(foreign.IsActive, Is.True);
        Assert.That(((ICombatStatusReadback)actor.Proxy!).ReadCombatStatuses()!.Count(r => r.StatusId == id && r.SourceEntityId == caster.EntityId), Is.EqualTo(1));
        Assert.That(Commands, Is.EqualTo(1));
    }

    [Test]
    public void OwnedWorldPulsesCaptureTheirNewStatusRevisionAndRemainRemovable()
    {
        Create(); Press(); Step(.7); var original = Status(recipient)!; var revision = original.Revision;
        Step(2.4); Assert.That(Status(recipient), Is.SameAs(original)); Assert.That(original.Revision, Is.GreaterThan(revision)); Assert.That(Covers(), Is.True);
        revision = original.Revision;
        Step(3); Assert.That(original.Revision, Is.GreaterThan(revision)); Assert.That(Covers(), Is.True);
        var recipientRow = Aura().GetProperty("Recipients").EnumerateArray().Single(r => r.GetProperty("EntityId").GetUInt32() == recipient.EntityId);
        Assert.That(recipientRow.GetProperty("StatusRevision").GetInt64(), Is.EqualTo(original.Revision));
        model.Dispose(); Assert.That(Status(recipient), Is.Null); Assert.That(Status(caster, 1872), Is.Null);
    }

    [TestCase(1872)] [TestCase(1873)]
    public void AnExistingSameSourceStateCannotBecomeOwnedByTheFirstAuraGrant(int id)
    {
        Create(); var actor = id == 1872 ? caster : recipient;
        var foreign = actor.AddStatus((ushort)id, 30, 1, true, caster.GameObjectId)!; actor.Tick(0);
        var revision = foreign.Revision;
        Press(); Step(3.1);
        Assert.That(foreign.Revision, Is.EqualTo(revision)); Assert.That(Covers(), Is.False);
        model.Dispose(); Assert.That(Status(actor, (ushort)id), Is.SameAs(foreign)); Assert.That(foreign.IsActive, Is.True);
    }

    [Test]
    public void DisposalBeforeTheNextPulsePreservesExternallyRevisedProviderAndRecipient()
    {
        Create(); Press(); Step(.7);
        var provider = caster.AddStatus(1872, 30, 1, true, caster.GameObjectId)!;
        var foreign = recipient.AddStatus(1873, 30, 1, true, caster.GameObjectId)!;
        caster.Tick(0); recipient.Tick(0);
        model.Dispose();
        Assert.That(Status(caster, 1872), Is.SameAs(provider)); Assert.That(provider.IsActive, Is.True);
        Assert.That(Status(recipient), Is.SameAs(foreign)); Assert.That(foreign.IsActive, Is.True);
    }

    [Test]
    public void AnExternalRecipientRevisionSurvivesOriginalAuraOwnerDeath()
    {
        Create(); Press(); Step(.7);
        var foreign = recipient.AddStatus(1873, 30, 1, true, caster.GameObjectId)!; recipient.Tick(0);
        Assert.That(caster.Die(27974), Is.True); Assert.That(caster.Dead, Is.True);
        Assert.That(Status(recipient), Is.SameAs(foreign)); Assert.That(foreign.IsActive, Is.True); Assert.That(Covers(), Is.False);
    }
}
