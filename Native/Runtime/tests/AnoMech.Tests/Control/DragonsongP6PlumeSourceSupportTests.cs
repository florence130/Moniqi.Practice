using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void StartPlumeSource(string job, bool continuous)
    {
        var block = new DragonsongP6TouchdownScenario();
        var seat = job switch { "WHM" => PartyRole.RegenHealer, "PLD" => PartyRole.OffTank, _ => PartyRole.MainTank };
        Start(job, scenarioOverride: continuous ? new DragonsongRun([block]) : block,
            sourceRole: seat, playerJob: job == "WHM" ? (byte)21 : null);
        owned.EncounterTargetEffectPolicy = target => game.ActiveScenario is DragonsongRun
            ? P6Fight.EncounterTargetEffects(target) : [];
        P6Fight.SourceOwnsActions = true; P6Fight.SourceOwnsP6Healing = true;
        // Use production source attributes and the exact selected numerical effect profiles.
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
    }
    private void PrimePlumeTankWeave(string job)
    {
        source.SetPosition(boss.Position + new Vector3(2, 0, 0));
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        var key = job == "PLD" ? "FAST_BLADE" : "HEAVY_SWING";
        Assert.That(bridge.Press(key, "plume-offense", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("plume-offense"), Is.True);
        AdvanceP6Pet(.8);
    }

    [TestCase("WAR", 42f, 7531u)]
    [TestCase("PLD", 42f, 7531u)]
    [TestCase("WAR", 47f, 40u)]
    [TestCase("WAR", 49.3f, 25751u)]
    public void FirstPlumeUsesTheOriginalTankWeave(string job, float time, uint action)
    {
        StartPlumeSource(job, true);
        PrimePlumeTankWeave(job);
        SetP6Clock(time);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(BeginP6Support(plan!), Is.True);
        Assert.That(ReleaseP6Support(plan!), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(bridge.Actions(action).Single().Ready, Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void PlumePldWithSpentOriginalOathUsesBulwarkAndNeverFabricatesFifty(bool continuous)
    {
        StartPlumeSource("PLD", continuous);
        var initialOath = bridge.Resource("OATH_GAUGE");
        for (var i = 0; bridge.Resource("OATH_GAUGE") >= 50 && i < 2; i++)
        {
            Assert.That(bridge.Press("HOLY_SHELTRON", "plume-real-oath-" + i, [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput("plume-real-oath-" + i), Is.True);
            AdvanceP6Pet(5.1);
        }
        Assert.That(bridge.Resource("OATH_GAUGE"), Is.LessThan(50), "Only real original inputs spent Oath");
        PrimePlumeTankWeave("PLD"); SetP6Clock(115);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(22));
        Assert.That(plan!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(plan), Is.True); Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(source.FindStatus(77, source.GameObjectId), Is.Not.Null);
        var remainingOath = bridge.Resource("OATH_GAUGE");
        SetP6Clock(117.5f);
        var holy = P6Fight.PlannedP6Support(game.World, source, out var now).Single(e => e.Action == 25746);
        Assert.That(P6Fight.EvaluateP6Support(game.World, source, bridge, holy, now, out var reason), Is.EqualTo(DragonsongFight.P6SupportReadiness.Waiting), reason);
        Assert.That(bridge.Resource("OATH_GAUGE"), Is.EqualTo(remainingOath));
        Assert.That(bridge.Actions(17).Single().Ready, Is.True, "Sentinel remains for the second Wyrmsbreath");
        Assert.That(bridge.Actions(7531).Single().Ready, Is.True);
        Assert.That(bridge.Actions(30).Single().Ready, Is.True, "Hallowed Ground remains for dual Cauterize");
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { initialOath, remainingOath, Plan = P6Fight.P6SupportSnapshot }));
    }

    [TestCase(false)] [TestCase(true)]
    public void PlumeWarUsesItsOriginalSharedCooldownAndLeavesBreathAndImmunityAvailable(bool continuous)
    {
        StartPlumeSource("WAR", continuous);
        PrimePlumeTankWeave("WAR"); SetP6Clock(117.5f);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(25751));
        Assert.That(BeginP6Support(plan!), Is.True); Assert.That(ReleaseP6Support(plan!), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(source.FindStatus(2678, source.GameObjectId), Is.Not.Null);
        Assert.That(source.FindStatus(2679, source.GameObjectId), Is.Not.Null, "Requires the separately reviewed selected90 status mapping");
        Assert.That(bridge.Actions(25751).Single().Ready, Is.False);
        Assert.That(bridge.Actions(16464).Single().Ready, Is.False, "Nascent Flash shares the actual Bloodwhetting cooldown");
        Assert.That(bridge.Actions(44).Single().Ready, Is.True);
        Assert.That(bridge.Actions(7531).Single().Ready, Is.True);
        Assert.That(bridge.Actions(43).Single().Ready, Is.True);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(25751));
    }

    [TestCase(false)] [TestCase(true)]
    public void PlannedEarlyPldBenisonCarriesItsRealRecipientThroughOriginalSourceInput(bool continuous)
    {
        StartPlumeSource("WHM", continuous);
        PrimeP6Weave(); SetP6Clock(109);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(7432));
        Assert.That(plan!.Target, Is.SameAs(recipient));
        Assert.That(BeginP6Support(plan), Is.True); Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1);
        Assert.That(recipient.FindStatus(1218, source.GameObjectId), Is.Not.Null,
            "Requires separately staged selected90 Benison settlement, not the legacy percentage shield");
        Assert.That(source.FindStatus(1218, source.GameObjectId), Is.Null);
        var ledgers = JsonSerializer.SerializeToElement(owned.CaptureExactShields()).EnumerateArray().ToArray();
        var actual = ledgers.Single(s => s.GetProperty("StatusId").GetUInt16() == 1218 && s.GetProperty("TargetEntityId").GetUInt32() == recipient.EntityId);
        Assert.That(actual.GetProperty("RemainingHp").GetUInt32(), Is.Positive);
        Assert.That(actual.GetProperty("SourceEntityId").GetUInt32(), Is.EqualTo(source.EntityId));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == 7432 &&
            e.Effect.Targets!.Any(t => t.Id == recipient.GameObjectId)), Is.True);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Recipient = recipient.EntityId, Shield = actual, Plan = P6Fight.P6SupportSnapshot }));
    }

    [Test]
    public void FirstPlumeAquaveilTargetsTheWarriorDuringTheSplit()
    {
        StartPlumeSource("WHM", true);
        Assert.That(game.World.Party.PlayerRole, Is.EqualTo(PartyRole.MainTank));
        PrimeP6Weave(); SetP6Clock(46f);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(25861));
        Assert.That(plan!.Target, Is.SameAs(game.World.Party.Player));
        Assert.That(BeginP6Support(plan), Is.True);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(game.World.Party.Player!.FindStatus(2708, source.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void TwoPlannedBenisonsRemainOnTheirOwnTanksWhenAquaveilTargetsWar()
    {
        StartPlumeSource("WHM", false);
        Assert.That(game.World.Party.PlayerRole, Is.EqualTo(PartyRole.MainTank));
        var war = game.World.Party.Player!;
        PrimeP6Weave(); SetP6Clock(109);
        var pldShield = PrepareP6Support()!;
        Assert.That(pldShield.Cast.ActionId, Is.EqualTo(7432));
        Assert.That(pldShield.Target, Is.SameAs(recipient));
        Assert.That(BeginP6Support(pldShield), Is.True); Assert.That(ReleaseP6Support(pldShield), Is.True);
        AdvanceP6Pet(2.6); PrimeP6Weave();
        var warShield = PrepareP6Support()!;
        Assert.That(warShield.Cast.ActionId, Is.EqualTo(7432));
        Assert.That(warShield.Target, Is.SameAs(war));
        Assert.That(BeginP6Support(warShield), Is.True); Assert.That(ReleaseP6Support(warShield), Is.True);
        AdvanceP6Pet(2.6); PrimeP6Weave();
        var aquaveil = PrepareP6Support()!;
        Assert.That(aquaveil.Cast.ActionId, Is.EqualTo(25861));
        Assert.That(aquaveil.Target, Is.SameAs(war));
        Assert.That(BeginP6Support(aquaveil), Is.True); Assert.That(ReleaseP6Support(aquaveil), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(war.FindStatus(2708, source.GameObjectId), Is.Not.Null);
        Assert.That(recipient.FindStatus(2708, source.GameObjectId), Is.Null);
        Assert.That(source.FindStatus(2708, source.GameObjectId), Is.Null);
        var shields = JsonSerializer.SerializeToElement(owned.CaptureExactShields()).EnumerateArray()
            .Where(s => s.GetProperty("StatusId").GetUInt16() == 1218 && s.GetProperty("RemainingHp").GetUInt32() > 0).ToArray();
        Assert.That(shields.Select(s => s.GetProperty("TargetEntityId").GetUInt32()), Is.EquivalentTo(new[] { recipient.EntityId, war.EntityId }));
        Assert.That(bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_DIVINE_BENISON").GetProperty("stacks").GetInt32(), Is.Zero);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { ActualShields = shields, War = war.EntityId, Plan = P6Fight.P6SupportSnapshot }));
    }

    [TestCase("range")] [TestCase("death")]
    public void PlannedTargetedInputCancelledBeforeReleaseDoesNotSpendBenison(string failure)
    {
        StartPlumeSource("WHM", false);
        PrimeP6Weave(); SetP6Clock(109);
        var plan = PrepareP6Support()!;
        Assert.That(plan.Cast.ActionId, Is.EqualTo(7432));
        Assert.That(BeginP6Support(plan), Is.True);
        if (failure == "range") recipient.SetPosition(new Vector3(60, 0, 0));
        else { game.GodMode = false; recipient.Die(27945); Assert.That(recipient.Dead, Is.True); }
        Assert.That(ReleaseP6Support(plan), Is.False);
        Assert.That(bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_DIVINE_BENISON").GetProperty("stacks").GetInt32(), Is.EqualTo(2));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7432), Is.False);
    }

    [Test]
    public void BellAtTheEarlierInstantWindowRetainsOriginalLifetimeAndFiveCharges()
    {
        StartP6Healer("WHM"); SetP6Clock(64.2f);
        var plan = PrepareP6Support()!;
        Assert.That(plan.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(plan), Is.True); Assert.That(ReleaseP6Support(plan), Is.True);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        AdvanceP6Pet(17.5);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        Assert.That(bridge.Actions(25862).Any(a => a.Ready), Is.False);
        AdvanceP6Pet(2.6);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
    }
}
