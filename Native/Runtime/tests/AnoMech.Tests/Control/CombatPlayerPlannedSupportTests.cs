using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatPlayerPlannedSupportTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private OwnedWorldCombatTransport owned = null!;
    private CombatJobModelBridge model = null!;
    private CombatJobNativeData data = null!;
    private SimPlayer player = null!;
    private CombatActorToken source = null!, enemy = null!;
    private readonly Dictionary<ushort, CombatPlannedSourceInput> sourceInputs = [];
    private ushort sequence = 100;
    private bool selected = true;

    private void Create(string job)
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        player = game.World.Party.Player!;
        var jobId = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        fake.BattleCharas.Player.ClassJob = (byte)jobId; fake.BattleCharas.Player.Level = 90;
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(owned.TryBind(player, out var token), Is.True); source = token!;
        var boss = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable);
        boss.SetPosition(player.Position); owned.TryBind(boss, out token); enemy = token!;
        NpcCombatPresets.TryGet(jobId, out var preset); data = CombatJobNativeData.LoadEmbedded(); engine = new();
        var attributes = new CombatHitAttributes(preset!.CriticalHit, preset.DirectHit, preset.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        // The selected WHM90 cancellation contract is also wired by root into the real factories.
        // It requires the original numerical attribute context, not SCH's unrelated defense profile.
        var hit = job == "WHM" ? new CombatHitSettlementContext(CombatHitSettlement.Level90, attributes, () => new(.999m, .999m, 1)) : null;
        model = new(engine.Dispatch, owned, data.Action, _ => { }, "planned-local", job, source, preset!.Profile,
            preset.Action.Formula, new { procMode = "Never", skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed,
                determination = preset.Profile.Determination, criticalHit = preset.CriticalHit, directHit = preset.DirectHit }, data, localPlayer: true,
            hitSettlement: hit, dsrHealerSupportProfile: job == "WHM" ? CombatDsrHealerSupportRules.Profile90 : null,
            encounterPartyDefenseProfile: CombatEncounterPartyDefense.ProfileFor(jobId, 90));
        model.SetFriendlyParty([source]);
        selected = true; sequence = 100; sourceInputs.Clear();
    }

    [TearDown] public void Stop()
    {
        model?.Dispose(); engine?.Dispose(); game?.Dispose(); sourceInputs.Clear();
        model = null!; engine = null!; game = null!;
    }

    private static double Gcd(JsonElement state)
    {
        var gcd = state.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_GCD");
        return gcd.GetProperty("stacks").GetInt32() > 0 ? 0 : gcd.GetProperty("nextStack").GetDouble();
    }

    private CombatPlannedNativeInput Submit(string key, bool friendly = true, Vector3? point = null, bool nativeReady = true)
    {
        var action = model.Actions().Single(a => a.Key == key);
        var recipient = friendly ? source : enemy;
        var target = point == null ? recipient.GameObjectId : CombatPlannedNativeInput.GroundTarget;
        var life = ActionActorSnapshot.Capture(player)!;
        var run = game.LastRun;
        var context = game.World.DamageContext;
        bool Current() => selected && life.IsCurrent && ReferenceEquals(game.LastRun, run) &&
            run is { Ended: false } && game.World.DamageContext == context;
        return CombatPlannedNativeInput.Submit(action.ActionId, target, point, Current,
            () => nativeReady && model.SourceCanAct && action.Ready, () => sequence,
            () =>
            {
                sequence++;
                var sourceSequence = "native-" + sequence;
                sourceInputs.Add(sequence, new(action.ActionId, target, sourceSequence, point));
                Assert.That(model.Press(key, sourceSequence, [recipient], friendly, true, [source], sequence, point), Is.True, model.Failure);
                return true;
            }, n => sourceInputs.GetValueOrDefault(n), model.HasConfirmedPlannedInput, () => model.Faulted)!;
    }

    private void Complete(CombatPlannedNativeInput input, bool cancelled = false)
    {
        input.Refresh(); Assert.That(input.SourceSequence, Is.Not.Null);
        Assert.That(model.CompleteInput(input.SourceSequence!), Is.EqualTo(!cancelled), model.Failure);
    }

    private void Step(double seconds, Action? observe = null)
    {
        for (var time = 0d; time < seconds - 1e-6; time += .01)
        {
            var dt = Math.Min(.01, seconds - time);
            fake.Frame((float)dt, game.World.Tick); model.Advance(dt);
            observe?.Invoke();
        }
    }

    private (double NextGcd, string[] Effects) Trace(string job, string first, string support, string next, bool weave)
    {
        Create(job);
        var opening = Submit(first, false); Complete(opening);
        Step(.8);
        if (weave)
        {
            var action = model.Actions().Single(a => a.Key == support);
            Assert.That(CombatPlannedNativeInput.IsOriginalInstantAbility(action), Is.True);
            var before = Gcd(model.Snapshot);
            Assert.That(ClientCombatRuntime.CanWeaveP6Support(before, 67, 67, 70), Is.True);
            var input = Submit(support);
            Assert.That(input.NativeRequestAccepted, Is.True); Assert.That(input.CommandConfirmed, Is.False);
            Assert.That(Gcd(model.Snapshot), Is.EqualTo(before).Within(.000001));
            Complete(input);
            Assert.That(input.CommandConfirmed, Is.True);
            var release = fake.BattleCharas.ActionEffects.Single(e => e.Source == player.EntityId && e.Effect.ActionId == action.ActionId);
            Assert.That(release.Effect.SourceSequence, Is.EqualTo(input.Sequence));
            Assert.That(Gcd(model.Snapshot), Is.EqualTo(before).Within(.000001));
        }
        var elapsed = .8;
        while (elapsed < 4 && !(Gcd(model.Snapshot) == 0 && model.SourceCanAct))
        { Step(.01); elapsed += .01; }
        var second = Submit(next, false); Complete(second); Step(4);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var actions = new[] { opening.Action, second.Action };
        var effects = fake.BattleCharas.ActionEffects.Where(e => e.Source == player.EntityId && actions.Contains(e.Effect.ActionId))
            .Select(e => e.Effect.ActionId + ":" + JsonSerializer.Serialize(e.Effect.Targets)).ToArray();
        Assert.That(effects, Is.Not.Empty);
        Stop();
        return (elapsed, effects);
    }

    [TestCase("WHM", "DIA", "TEMPERANCE", "GLARE_III")]
    [TestCase("SCH", "BIOLYSIS", "EXPEDIENT", "BROIL_IV")]
    public void LocalSourceOgcdPreservesOriginalOffensiveGcdAndDamage(string job, string first, string support, string next)
    {
        var baseline = Trace(job, first, support, next, false);
        var planned = Trace(job, first, support, next, true);
        Assert.That(planned.NextGcd, Is.EqualTo(baseline.NextGcd).Within(.011));
        Assert.That(planned.Effects, Is.EqualTo(baseline.Effects));
    }

    [Test]
    public void NativeGroundRequestUsesHookPointAndOriginalGroundEffectReceipt()
    {
        Create("WHM"); var point = fake.BattleCharas.Player.Position + new Vector3(10, 0, 0);
        var action = model.Actions(25862).Single();
        Assert.That(CombatPlannedNativeInput.IsOriginalInstantAbility(action), Is.True);
        Assert.That(CombatGroundEffectRules.Embedded.Placement("WHM", action.ActionId, 90), Is.Not.Null);
        var input = Submit(action.Key, point: point);
        Assert.That(input.Target, Is.EqualTo(CombatPlannedNativeInput.GroundTarget));
        Assert.That(input.CommandConfirmed, Is.False);
        Complete(input); Step(2);
        Assert.That(input.CommandConfirmed, Is.True, model.Failure);
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Source == player.EntityId && e.Effect.ActionId == 25862);
        Assert.That(effect.Effect.Position, Is.EqualTo(point)); Assert.That(effect.Effect.SourceSequence, Is.EqualTo(input.Sequence));
        Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(fake.BattleCharas.Player.MaxHealth), "Placement confirmation is not a fabricated heal.");
    }

    [Test]
    public void RejectedOriginalReceiptNeverMarksAcceptedRequestAsConfirmed()
    {
        Create("WHM"); var input = Submit("TEMPERANCE");
        Assert.That(input.NativeRequestAccepted, Is.True); Assert.That(input.CommandConfirmed, Is.False);
        var cooldownKey = model.Actions(16536).Single().CooldownKey;
        ((FakeBattleChara)player.Proxy!).ActionEffectReceiptOverride = _ => 0;
        input.Refresh(); Assert.That(model.CompleteInput(input.SourceSequence!), Is.False);
        Assert.That(input.CommandConfirmed, Is.False); Assert.That(input.Failed, Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 16536), Is.False);
        Assert.That(model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == cooldownKey)
            .GetProperty("nextStack").GetDouble(), Is.GreaterThan(0), "Rejected settlement cannot refund the original used cooldown.");
    }

    [TestCase("WHM", "TEMPERANCE", 1873, false)] [TestCase("WHM", "TEMPERANCE", 1873, true)]
    [TestCase("SCH", "EXPEDIENT", 2711, false)] [TestCase("SCH", "EXPEDIENT", 2711, true)]
    [TestCase("DNC", "SHIELD_SAMBA", 1826, false)] [TestCase("DNC", "SHIELD_SAMBA", 1826, true)]
    [TestCase("BRD", "TROUBADOUR", 1934, false)] [TestCase("BRD", "TROUBADOUR", 1934, true)]
    [TestCase("MCH", "TACTICIAN", 1951, false)] [TestCase("MCH", "TACTICIAN", 1951, true)]
    [TestCase("RDM", "MAGICK_BARRIER", 2707, false)] [TestCase("RDM", "MAGICK_BARRIER", 2707, true)]
    public void SelectedLocalSupportContractReachesTheRealNearbyPartyOnlyAfterItsOriginalReceipt(string job, string action, int status, bool cancel)
    {
        Create(job);
        var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        foreach (var bot in bots) { bot.AiEnabled = false; bot.SetPosition(player.Position + new Vector3(5, 0, 0)); }
        var nearby = bots[0]; var distant = bots[1];
        distant.SetPosition(player.Position + new Vector3(100, 0, 0));
        model.SetFriendlyParty(game.World.Party.AllMembers().Select(member =>
        { Assert.That(owned.TryBind(member, out var token), Is.True); return token!; }).ToArray());
        var input = Submit(action); input.Refresh();
        owned.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(nearby.FindStatus((ushort)status, player.GameObjectId), Is.Null);
        if (cancel) Assert.That(model.CancelInput(input.SourceSequence!), Is.True);
        Complete(input, cancel);
        Step(.8);
        owned.SynchronizePartyEffects(source, model.ConfirmedGrants(), data.Action);
        Assert.That(input.CommandConfirmed, Is.EqualTo(!cancel));
        Assert.That(nearby.FindStatus((ushort)status, player.GameObjectId) != null, Is.EqualTo(!cancel),
            "A confirmed command alone does not establish party mitigation");
        Assert.That(distant.FindStatus((ushort)status, player.GameObjectId), Is.Null);
        Assert.That(model.Actions(input.Action).Single().Ready, Is.False, "Original cooldown remains spent even when a predicted input is cancelled");
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId && e.Effect.ActionId == input.Action), Is.EqualTo(cancel ? 0 : 1));
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Job = job, Cancelled = cancel, input.State, input.Sequence,
            Nearby = nearby.EntityId, Distant = distant.EntityId, Grants = model.ConfirmedGrants() }));
    }

    [TestCase("cancel")] [TestCase("life")] [TestCase("disable")] [TestCase("run")]
    public void PendingRealSourceInputCannotConfirmAfterOwnerRetirement(string cause)
    {
        Create("WHM"); var input = Submit("TEMPERANCE"); input.Refresh();
        switch (cause)
        {
            case "cancel": Assert.That(model.CancelInput(input.SourceSequence!), Is.True); break;
            case "life":
                var life = player.LifeRevision;
                Assert.That(player.Die(27945, "Test retires the original planned-input owner"), Is.True);
                Assert.That(player.Dead, Is.True);
                Assert.That(player.LifeRevision, Is.GreaterThan(life));
                break;
            case "disable": selected = false; break;
            case "run": game.Reset(); fake.Frame(.01f, game.Tick); break;
        }
        Assert.That(input.CommandConfirmed, Is.False);
        if (cause == "cancel")
        {
            model.CompleteInput(input.SourceSequence!); Step(1);
            Assert.That(input.CommandConfirmed, Is.False);
            Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 16536), Is.False);
        }
        else Assert.That(input.Failed, Is.True);
    }

    [Test]
    public void PreparationIsOnlyOriginalPetSpellAndCannotMisclassifyInstantOffensiveGcd()
    {
        Create("SCH");
        var summon = model.Actions(17215).Single();
        Assert.That(CombatPlannedNativeInput.IsPlannedAction(summon, "SCH", true), Is.True);
        Assert.That(CombatPlannedNativeInput.IsPlannedAction(summon, "SCH", false), Is.False);
        Assert.That(CombatPlannedNativeInput.IsPlannedAction(model.Actions().Single(a => a.Key == "BIOLYSIS"), "SCH", true), Is.False);
        Assert.That(CombatPlannedNativeInput.IsOriginalInstantAbility(model.Actions().Single(a => a.Key == "BIOLYSIS")), Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void ActualLocalEosPreparationNeedsOriginalSourceConfirmationAndCancellationNeverCreatesAPet(bool cancel)
    {
        Create("SCH"); var action = model.Actions(17215).Single();
        var mana = model.Resource("MANA");
        var balances = new List<(double At, decimal Mana)> { (model.Snapshot.GetProperty("time").GetDouble(), mana) };
        void ObserveMana()
        {
            var current = model.Resource("MANA");
            if (balances[^1].Mana != current) balances.Add((model.Snapshot.GetProperty("time").GetDouble(), current));
        }
        var input = Submit(action.Key); input.Refresh();
        ObserveMana();
        Assert.That(Gcd(model.Snapshot), Is.GreaterThan(0), "Preparation is explicitly a GCD, not a lossless support weave.");
        Step(action.CastSeconds / 2, ObserveMana);
        Assert.That(model.Summons, Is.Empty); Assert.That(input.CommandConfirmed, Is.False);
        if (cancel) Assert.That(model.CancelInput(input.SourceSequence!), Is.True);
        ObserveMana();
        Step(action.CastSeconds + .2, ObserveMana);
        Assert.That(model.Summons, Is.Empty, "A predicted source grant is not an accepted native pet.");
        Complete(input, cancel);
        if (cancel) Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 17215), Is.False);
        ObserveMana();
        Step(.5, ObserveMana);
        Assert.That(input.CommandConfirmed, Is.EqualTo(!cancel));
        Assert.That(model.Summons.Count, Is.EqualTo(cancel ? 0 : 1));
        var costs = balances.Zip(balances.Skip(1), (before, after) => before.Mana - after.Mana).Where(delta => delta > 0).ToArray();
        Assert.That(costs, Is.EqualTo(cancel ? Array.Empty<decimal>() : new[] { (decimal)action.ManaCost }),
            "Observe the original spell-confirm debit separately from the original 1.2s first MP regeneration tick");
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Cancelled = cancel, action.CastSeconds, action.ManaCost,
            Mana = balances.Select(b => new { b.At, b.Mana }).ToArray(), input.State, PetCount = model.Summons.Count }));
        if (!cancel)
        {
            Assert.That(model.Summons.Single().PetRow, Is.EqualTo(6));
            Assert.That(model.Summons.Single().State, Is.EqualTo("ready"));
            Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 17215).Effect.SourceSequence, Is.EqualTo(input.Sequence));
        }
    }
}
