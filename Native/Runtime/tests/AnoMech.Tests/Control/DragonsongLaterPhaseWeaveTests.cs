using System.Numerics;
using AnoMech.Control;
using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Ai;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("AST", PartyRole.RegenHealer, 16552u)]
    [TestCase("MNK", PartyRole.MeleeDpsB, 7396u)]
    [TestCase("RDM", PartyRole.CasterDps, 7520u)]
    public void AlternateRaidBuffJoinsNidhoggBurstOnBothInputOwners(string job, PartyRole role, uint id)
    {
        StartLaterPhaseSource(job, "P3", role);
        P6Fight.SourceOwnsP1Support = true;
        var action = bridge.Actions(id).Single(a => a.ActionId == id);
        foreach (var owner in new SimCharacter[] { source, game.Player! })
        {
            SetP6Clock(75f);
            Assert.That(P6Fight.PartyPlanHolds(game.World, owner, source.ClassJob, action, bridge), Is.True);
            SetP6Clock(89f);
            Assert.That(P6Fight.PartyPlanHolds(game.World, owner, source.ClassJob, action, bridge), Is.False);
        }
    }

    [Test] public void TwinManaficationPreservesBothMeleeStepsBeforeItsNextWeave()
    {
        StartP1Source("RDM", PartyRole.CasterDps);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P6"));
        owned.TryBind(boss, out var enemy);
        CombatJobModelAction? Manafication() => CombatJobActionPolicy.Select("RDM", bridge, enemy!, bridge.NativeMetadata,
            action => action.Key != "MANAFICATION", shortCircuitAdmission: true, gcdAware: true);
        P1OriginalInput("RIPOSTE", "first", .72);
        Assert.That(bridge.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(1));
        Assert.That(bridge.Actions(7521).Single(a => a.Key == "MANAFICATION").Ready, Is.True);
        Assert.That(Manafication(), Is.Null);
        bridge.Advance(2);
        P1OriginalInput("ZWERCHHAU", "second", .72);
        Assert.That(bridge.Resource("RDM_MELEE_COUNTER"), Is.EqualTo(2));
        Assert.That(Manafication(), Is.Null);
        bridge.Advance(2);
        P1OriginalInput("REDOUBLEMENT", "third", .72);
        Assert.That(bridge.Resource("RDM_MELEE_COUNTER"), Is.Zero);
        Assert.That(Manafication()?.Key, Is.EqualTo("MANAFICATION"));
    }

    [TestCase(false, false, true)] [TestCase(true, false, false)] [TestCase(false, true, false)]
    public void AstrologianEyeChecksTheActualStackBeforeCommittingAHealingGcd(bool jumper, bool healthy, bool needed)
    {
        StartLaterPhaseSource("AST", "P3", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        patient.SetPosition(source.Position);
        if (!healthy) fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = 26545;
        if (jumper) patient.AddStatus(DragonsongConstants.StatusId.ThirdInLine, 7);
        SetP6Clock(48f);
        var select = typeof(ClientCombatRuntime).GetMethod("AstrologianEyeRecovery", Private)!;
        var selected = (CombatJobModelAction?)select.Invoke(runtime, [source, bridge, (Func<uint, CombatJobActionMetadata?>)bridge.NativeMetadata]);
        Assert.That(selected?.ActionId, Is.EqualTo(needed ? 3600u : (uint?)null));
    }

    [TestCase(25, false, true)]
    [TestCase(35, false, false)]
    [TestCase(25, true, false)]
    public void EyeDignityUsesTheActualThreatenedPartyMemberBeyondGroupHealRange(int distance, bool jumping, bool needed)
    {
        StartLaterPhaseSource("AST", "P3", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        patient.SetPosition(source.Position + new Vector3(distance, 0, 0));
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = 26545;
        if (jumping) patient.AddStatus(DragonsongConstants.StatusId.ThirdInLine, 7);
        Assert.That(owned.TryBind(boss, out var enemy), Is.True);
        Assert.That(bridge.Press("COMBUST_III", "before-eye", [enemy!]), Is.True);
        AdvanceP6Pet(.85);
        SetP6Clock(48f);
        var select = typeof(ClientCombatRuntime).GetMethod("AstrologianEyeHeal", Private)!;
        var selected = ((CombatJobModelAction Action, SimCharacter Target)?)select.Invoke(runtime,
            [source, bridge, (Func<uint, CombatJobActionMetadata?>)bridge.NativeMetadata]);
        Assert.That(selected.HasValue, Is.EqualTo(needed));
        if (selected is not { } heal) return;
        Assert.That(heal.Action.ActionId, Is.EqualTo(3614));
        Assert.That(heal.Target, Is.SameAs(patient));
        Assert.That(owned.TryBind(patient, out var target), Is.True);
        Assert.That(bridge.Press(heal.Action.Key, "eye-patient", [target!], true, true), Is.True);
        Assert.That(bridge.CompleteInput("eye-patient"), Is.True);
        AdvanceP6Pet(1.1);
        Assert.That(patient.Health, Is.GreaterThan(26545));
    }

    [TestCase(9f, true)] [TestCase(17f, true)] [TestCase(25f, false)]
    public void TwinRedMageOpenerAllowsAFreeMedicineWeave(float time, bool allowed)
        => Assert.That(ClientCombatRuntime.DsrMedicineWindow("P6", 35, time, (0, 60), true), Is.EqualTo(allowed));

    [Test] public void ConfiguredBardArrowsExposeTheSourceProcAndSettleAllThreeBarrageHits()
    {
        StartP1Source("BRD", PartyRole.PhysRangedDps);
        Assert.That(bridge.BarrageProfileId, Is.EqualTo(CombatBarrageSettlement.Level90));
        Assert.That(CombatJobNativeData.LoadEmbedded().WithBarrage90().Status("BRD", "BLAST_ARROW_READY"), Is.EqualTo(2692));
        Assert.That(bridge.Press("BARRAGE", "configured-barrage", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("configured-barrage"), Is.True);
        AdvanceP6Pet(.85);
        Assert.That(source.FindStatus(128, source.GameObjectId), Is.Not.Null);
        owned.TryBind(boss, out var enemy);
        var before = boss.Health;
        Assert.That(bridge.Press("REFULGENT_ARROW", "configured-release", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("configured-release"), Is.True);
        AdvanceP6Pet(2);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(bridge.SettledDirectHits, Is.EqualTo(3));
        Assert.That(boss.Health, Is.LessThan(before));
    }

    [Test] public void LocalBardUsesTheSameD3BattleVoiceAndFinaleSlotsAsItsCompanion()
    {
        StartLaterPhaseSource("BRD", "P3", PartyRole.PhysRangedDps);
        P6Fight.SourceOwnsP1Support = true;
        game.Player!.Role = PartyRole.PhysRangedDps;
        foreach (var id in new uint[] { 118, 25785 })
        {
            SetP6Clock(60f);
            Assert.That(P6Fight.PartyPlanHolds(game.World, game.Player!, 23, id), Is.True);
            var slot = DragonsongFight.PartyPlanSeats[nameof(PartyRole.PhysRangedDps)].Slots.Single(s => s.Phase == "P3" && s.Action == id);
            SetP6Clock(slot.At);
            Assert.That(P6Fight.PartyPlanHolds(game.World, source, 23, id), Is.False);
            Assert.That(P6Fight.PartyPlanHolds(game.World, game.Player!, 23, id), Is.False);
        }
    }

    [TestCase("WAR", PartyRole.MainTank, 7389u)]
    [TestCase("PLD", PartyRole.OffTank, 20u)]
    [TestCase("WHM", PartyRole.RegenHealer, 3571u)]
    [TestCase("SCH", PartyRole.ShieldHealer, 7436u)]
    [TestCase("DRG", PartyRole.MeleeDpsA, 3557u)]
    [TestCase("DRG", PartyRole.MeleeDpsB, 3557u)]
    [TestCase("BRD", PartyRole.PhysRangedDps, 118u)]
    [TestCase("BLM", PartyRole.CasterDps, 25796u)]
    public void AssignedSeatUsesOneCooldownPlanForEitherController(string job, PartyRole role, uint action)
    {
        StartLaterPhaseSource(job, "P2", role);
        game.Player!.Role = role;
        var id = source.ClassJob;
        var key = role == PartyRole.MeleeDpsB ? "Player" : role.ToString();
        var slot = DragonsongFight.PartyPlanSeats[key].Slots.First(s => s.Phase == "P2" && s.Action == action);
        foreach (var actor in new SimCharacter[] { source, game.Player! })
        {
            SetP6Clock(slot.OpensAt - .25f);
            Assert.That(P6Fight.PartyPlanHolds(game.World, actor, id, action), Is.True);
            SetP6Clock(slot.At);
            Assert.That(P6Fight.PartyPlanHolds(game.World, actor, id, action), Is.False);
            Assert.That(P6Fight.PartyPlanHolds(game.World, actor, 35, action), Is.Null);
        }
    }

    // Game run 2026-11-14 12:03: P2-P7 bots used the ability-first priority, so with every buff ready at a
    // phase start WAR fired IR/Upheaval/Infuriate/Rampart/Infuriate/Inner Chaos before its first GCD (11.3s)
    // and BRD seven oGCDs before Burst Shot (12.7s). The original weave rule keeps the GCD first everywhere.
    [TestCase("WAR", 7389u)]
    [TestCase("PLD", 20u)]
    [TestCase("PLD", 7383u)]
    public void TwinTankBurnSpendsTheReturnedCooldownAndRecoversItForTheNextPhase(string job, uint id)
    {
        var run = new DragonsongRun([new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()]);
        Start(job, scenarioOverride: run, sourceRole: job == "WAR" ? PartyRole.MainTank : PartyRole.OffTank);
        var fight = P6Fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var action = bridge.Actions(id).Single(a => a.ActionId == id);
        bool? Held() => fight.PartyPlanHolds(game.World, source, source.ClassJob, action, bridge);
        AdvanceP6Pet(48);
        Assert.That(Held(), Is.Not.False);
        AdvanceP6Pet(5);
        Assert.That(fight.Progression!.TwinEnrageRemaining(), Is.GreaterThan(8));
        var dragons = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId is
            DragonsongConstants.BNpcBaseId.NidhoggP6 or DragonsongConstants.BNpcBaseId.HraesvelgrP6).ToArray();
        Assert.That(dragons.Length, Is.EqualTo(2));
        foreach (var dragon in dragons) dragon.ApplyDamage(dragon.Health - 450_000, 7, source: game.Player);
        Assert.That(Held(), Is.False);
        Assert.That(owned.TryBind(dragons[0], out var enemy), Is.True);
        var target = id == 7383 ? enemy! : actor;
        Assert.That(bridge.Press(action.Key, "returned-tank-burst", [target], id != 7383, true), Is.True);
        Assert.That(bridge.CompleteInput("returned-tank-burst"), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Actions(id).Any(a => a.Ready), Is.False);
        dragons[0].ApplyDamage(150_000, 7, source: game.Player);
        Assert.That(Held(), Is.Not.False, "Keep the next opener when the remaining HP cannot fund the extra use.");
        AdvanceP6Pet(7.3);
        foreach (var dragon in dragons) dragon.ApplyDamage(dragon.Health, 7, source: game.Player);
        AdvanceP6Pet(53);
        Assert.That(P6Fight.Phase, Is.EqualTo("P7"));
        Assert.That(bridge.Actions(id).Any(a => a.Ready), Is.True);
    }

    [TestCase("WAR", 7389u)]
    [TestCase("PLD", 20u)]
    [TestCase("PLD", 7383u)]
    public void TwinTankMiddleBurstRecoversAtTouchdown(string job, uint id)
    {
        var run = new DragonsongRun([new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()]);
        Start(job, scenarioOverride: run, sourceRole: job == "WAR" ? PartyRole.MainTank : PartyRole.OffTank);
        var fight = P6Fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        AdvanceP6Pet(.2);
        var dragon = game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6);
        Assert.That(owned.TryBind(dragon, out var enemy), Is.True);
        SetP6Clock(97f);
        var skill = bridge.Actions(id).Single(a => a.ActionId == id);
        Assert.That(skill.Ready, Is.True);
        Assert.That(fight.PartyPlanHolds(game.World, source, source.ClassJob, skill, bridge), Is.False);
        Assert.That(bridge.Press(skill.Key, "twin-middle", [id == 7383 ? enemy! : actor], id != 7383, true), Is.True);
        Assert.That(bridge.CompleteInput("twin-middle"), Is.True);
        bridge.Advance(29, true);
        bridge.Advance(29, true);
        Assert.That(bridge.Actions(id).Single(a => a.ActionId == id).Ready, Is.False);
        bridge.Advance(3.5, true);
        SetP6Clock(158.5f);
        var returned = bridge.Actions(id).Single(a => a.ActionId == id);
        Assert.That(returned.Ready, Is.True);
        Assert.That(fight.PartyPlanHolds(game.World, source, source.ClassJob, returned, bridge), Is.False);
    }

    [Test]
    public void NidhoggLateDragonRecoversSeedOneBurstAndKeepsTheFirstEyeReservation()
    {
        var run = new DragonsongRun([new AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario(),
            new AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesScenario()]);
        Start("DRG", scenarioOverride: run, sourceRole: PartyRole.MeleeDpsA);
        var fight = P6Fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        AdvanceP6Pet(3);
        var nid = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.Nidhogg);
        Assert.That(owned.TryBind(nid, out var enemy), Is.True);
        var geir = bridge.Actions(3555).Single(a => a.Key == "GEIRSKOGUL");
        bool? Held(CombatJobModelAction action) => fight.PartyPlanHolds(game.World, game.Player!, 22, action, bridge);
        void Press(CombatJobModelAction action)
        {
            Assert.That(action.Ready, Is.True, action.Key);
            Assert.That(bridge.Press(action.Key, action.Key, [enemy!], false, true), Is.True, action.Key);
            Assert.That(bridge.CompleteInput(action.Key), Is.True, action.Key);
        }
        nid.ApplyDamage(nid.Health - 860_013, 7, source: source);
        SetP6Clock(80f);
        fight.NidhoggEnrageReleaseAt = game.Events.Elapsed + 14f;
        Assert.That(Held(geir), Is.True);
        SetP6Clock(106.6f);
        fight.SourceOwnsP1Support = false;
        Assert.That(Held(geir), Is.True);
        fight.SourceOwnsP1Support = true;
        fight.NidhoggEnrageReleaseAt = game.Events.Elapsed + 4f;
        Assert.That(Held(geir), Is.True);
        fight.NidhoggEnrageReleaseAt = game.Events.Elapsed + 14f;
        Assert.That(Held(geir), Is.False);
        Press(geir);
        AdvanceP6Pet(.9);
        var follow = bridge.Actions(7400).Single(a => a.Key == "NASTROND");
        Assert.That(Held(follow), Is.Not.True);
        Press(follow);
        AdvanceP6Pet(1);
        SetP6Clock(113f);
        var dive = bridge.Actions(16480).Single(a => a.Key == "STARDIVER");
        fight.NidhoggEnrageReleaseAt = game.Events.Elapsed;
        Assert.That(Held(dive), Is.True);
        fight.NidhoggEnrageReleaseAt = game.Events.Elapsed + 7f;
        Assert.That(Held(dive), Is.False);
        Press(dive);
        AdvanceP6Pet(2.3);
        nid.ApplyDamage(nid.Health - 428_791, 7, source: source);
        Assert.That(Held(geir), Is.True, "Hold a fresh use when only the last few hits are left.");
        // The finishing weave needs at least five seconds before the kill to recover during the first Eye slot.
        AdvanceP6Pet(1);
        nid.ApplyDamage(nid.Health, 7, source: source);
        AdvanceP6Pet(55.7);
        Assert.That(P6Fight.Phase, Is.EqualTo("P4"));
        Assert.That(P6Fight.LogTime(game.World), Is.InRange(43f, 43.5f));
        Assert.That(bridge.Actions(3555).Any(a => a.Key == "GEIRSKOGUL" && a.Ready), Is.True);
        Assert.That(P6Fight.PartyPlanHolds(game.World, game.Player!, 22, geir, bridge), Is.False);
    }

    private void StartLaterPhaseSource(string job, string phase, PartyRole sourceRole = PartyRole.MainTank, bool numerical = false,
        byte? playerJob = null)
    {
        Start(job, sourceRole: sourceRole, numericalBarriers: numerical, playerJob: playerJob);
        P6Fight.SourceOwnsActions = true;
        P6Fight.EnterPhase(phase, [], []);
        if (numerical) typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source); bridge.Dispose();
        var preset = NpcCombatFixture.Preset(source.ClassJob);
        bridge = runtime.GetOrCreateNpcModel(source, preset)!;
        source.SetPosition(boss.Position + new Vector3(0, 0, job == "BRD" ? 10 : 2));
    }

    [Test]
    public void EyeOpeningFundsBothSoilsAndTheActualOffTankExcogBeforeEnergyDrain() => RunEyeFlowBudget(false);

    [Test]
    public void EyeOpeningFreeExcogPreservesBothSoilsAndTheEmergencyLustrate() => RunEyeFlowBudget(true);

    private void RunEyeFlowBudget(bool recite)
    {
        StartLaterPhaseSource("SCH", "P4", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(0);
        P6Fight.PlanEyeOpening(game.World, () => boss);
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "eye-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("eye-combat"), Is.True);
        Step(2.6);
        Assert.That(bridge.Press("AETHERFLOW", "eye-flow", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("eye-flow"), Is.True);
        bool Holds() => (bool)typeof(ClientCombatRuntime).GetMethod("HoldsFinalSoilStack", Private)!.Invoke(runtime, [source, bridge])!;
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(3));
        Assert.That(Holds(), Is.True);
        Step(6.3);
        Assert.That(source.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(P6Fight.EyeReservedAetherflow(game.World, bridge), Is.EqualTo(2));
        if (recite)
        {
            Step(11.3);
            var prime = PrepareP6Support();
            Assert.That(prime?.Cast.ActionId, Is.EqualTo(16542u));
            Assert.That(BeginP6Support(prime!) && ReleaseP6Support(prime!), Is.True);
            Step(1.2);
        }
        else Step(12.5);
        DragonsongFight.Plan(game.World, 0, PartyRole.ShieldHealer, DragonsongFight.Move.TankShield, () => boss, PartyRole.OffTank);
        Step(1.5);
        Assert.That(recipient.FindStatus(1220, source.GameObjectId), Is.Not.Null);
        if (recite)
        {
            Assert.That(bridge.Resource("RECITATION"), Is.Zero);
            Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
            Step(10);
            var tank = game.World.Party.Get(PartyRole.MainTank)!;
            fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 42432;
            owned.TryBind(tank, out var tankToken);
            Assert.That(bridge.Press("LUSTRATE", "eye-emergency", [tankToken!], true, true), Is.True);
            Assert.That(bridge.CompleteInput("eye-emergency"), Is.True);
        }
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        Assert.That(Holds(), Is.True);
        Step(recite ? 15.3 : 25.3);
        DragonsongFight.Plan(game.World, 0, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => boss);
        Step(1.2);
        Assert.That(source.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
        Assert.That(P6Fight.EyeReservedAetherflow(game.World, bridge), Is.Zero);
        Assert.That(Holds(), Is.False);
    }

    [TestCase(127f, true, false)]
    [TestCase(131f, true, true)]
    [TestCase(131f, false, false)]
    [TestCase(139f, true, false)]
    public void P5AfterMeteorsCoversWoundedPartyOnceBeforeQuaga(float now, bool wounded, bool expected)
    {
        StartLaterPhaseSource("WHM", "P5", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        if (wounded)
            foreach (var member in game.World.Party.ActiveMembers().OfType<SimPartyNpc>())
                fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        SetP6Clock(now);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, 133, 2, 20) == 140f, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(P6Fight.GroupHealApproaching(game.World, source, 133), Is.True);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.EqualTo(133u));
        P6Fight.ConfirmGroupHealSlot(source, "P5", 133, 140f);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, 133, 2, 20), Is.Null);
    }

    [Test]
    public void MirageRecoveryCoversTheRedHealerEvenWhenSeveralSeatsAreWounded()
    {
        StartLaterPhaseSource("WHM", "P4", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        foreach (var member in game.World.Party.ActiveMembers().OfType<SimPartyNpc>())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        var proxy = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        proxy.Health = 15917;
        source.AddStatus(DragonsongConstants.StatusId.Clawbound, 20f);
        SetP6Clock(35f);
        var plan = PrepareP6Support();
        Assert.That(plan, Is.Not.Null);
        Assert.That(plan!.Target, Is.SameAs(source));
        Assert.That(plan.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
        Assert.That(BeginP6Support(plan) && ReleaseP6Support(plan), Is.True);
        bridge.Advance(2, false);
        Assert.That(source.Health, Is.GreaterThan(15917u));
    }

    [TestCase("SCH", PartyRole.ShieldHealer)]
    [TestCase("WHM", PartyRole.RegenHealer)]
    public void MirageRecoveryProtectsTheBlueTankBeforeTheEyeAuto(string job, PartyRole role)
    {
        StartLaterPhaseSource(job, "P4", role);
        P6Fight.SourceOwnsP1Support = true;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 8933;
        SetP6Clock(56f);
        var plan = PrepareP6Support();
        Assert.That(plan?.Target, Is.SameAs(tank));
        Assert.That(BeginP6Support(plan!) && ReleaseP6Support(plan!), Is.True);
        bridge.Advance(2.5, false);
        Assert.That(tank.Health + tank.ConfirmedShieldHp, Is.GreaterThan(13321));
    }

    [TestCase("WHM", PartyRole.RegenHealer)]
    [TestCase("SCH", PartyRole.ShieldHealer)]
    public void MirageRecoveryPreparesForTwoSwingsOnTheBlueTank(string job, PartyRole role)
    {
        StartLaterPhaseSource(job, "P4", role);
        P6Fight.SourceOwnsP1Support = true;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 28000;
        SetP6Clock(54.7f);
        Assert.That(PrepareP6Support()?.Target, Is.SameAs(tank));
    }

    [Test]
    public void MirageRecoverySharesTwoUrgentTanksAfterTheOtherHealersInstantCast()
    {
        StartLaterPhaseSource("SCH", "P4", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        var warrior = game.World.Party.Get(PartyRole.MainTank)!;
        var paladin = game.World.Party.Get(PartyRole.OffTank)!;
        warrior.SetPosition(source.Position);
        paladin.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(warrior.Proxy!.Slot)!.Health = 7397;
        fake.BattleCharas.ActorAt(paladin.Proxy!.Slot)!.Health = 12212;
        SetP6Clock(56.9f);
        P6Fight.ReleasedEyeHeal(game.World.Party.Get(PartyRole.RegenHealer)!, paladin, game.World.Events.Elapsed);
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(warrior));
        Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
        bridge.Advance(2.5, false);
        Assert.That(warrior.Health + warrior.ConfirmedShieldHp, Is.GreaterThan(13321));
    }

    [Test]
    public void MirageRecoveryKeepsTheActualTargetAfterColorSwapUntilDamageArrives()
    {
        StartLaterPhaseSource("WHM", "P4", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 43846;
        SetP6Clock(56.1f);
        var now = game.World.Events.Elapsed;
        var execute = Guid.NewGuid();
        var hit = new AnoMech.Core.Game.ActionResolved(DragonsongActions.MirageDiveAoe, boss, new(boss.Position, 0), [tank], [], [], 0, execute);
        P6Fight.ObservePendingHit(hit, now);
        P6Fight.ObservePendingHit(hit, now);
        Assert.That(P6Fight.PendingHits(tank, now).Count(), Is.EqualTo(1));
        Assert.That(P6Fight.PendingHits(tank, now + hit.Action.Timing.DamageDelay), Is.Empty);
        Assert.That(PrepareP6Support()?.Target, Is.SameAs(tank));
        P6Fight.RetirePendingHit(new(execute, hit.Action.ActionId, null, new(tank, tank.EntityId, tank.GameObjectId.Id), 43846, 7397, 36449, [], game.World.DamageContext));
        Assert.That(P6Fight.PendingHits(tank, now), Is.Empty);
    }

    [Test]
    public void MirageRecoveryPlacesSacredSoilAtTheBlueEye()
    {
        StartLaterPhaseSource("SCH", "P4", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "combat", [enemy!], false, true) && bridge.CompleteInput("combat"), Is.True);
        Step(2.5);
        Assert.That(bridge.Press("AETHERFLOW", "flow", [actor], true, true) && bridge.CompleteInput("flow"), Is.True);
        Step(1);
        SetP6Clock(48.2f);
        var flow = bridge.Resource("AETHERFLOW");
        DragonsongFight.Plan(game.World, 0, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => boss);
        game.Events.Tick(0);
        combat.Update(game.World);
        Step(1.5);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(flow - 1));
        var blue = game.World.Coordinates.ToGlobal(AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesScenario.BlueEye);
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 188).Effect.Position, Is.EqualTo(blue));
    }

    [TestCase("WHM", PartyRole.RegenHealer)]
    [TestCase("SCH", PartyRole.ShieldHealer)]
    public void SteepInRageRecoveryCoversTheWhiteMageAfterTheLastMirage(string job, PartyRole role)
    {
        StartLaterPhaseSource(job, "P4", role);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(66f);
        var mage = game.World.Party.Get(PartyRole.RegenHealer)!;
        mage.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(mage.Proxy!.Slot)!.Health = 31568;
        boss.Casting.NativeCast(DragonsongConstants.ActionId.SteepInRage, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 6, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var plan = PrepareP6Support();
        Assert.That(plan?.Target, Is.SameAs(mage), $"Action {plan?.Cast.ActionId} must reach the threatened healer");
        Assert.That(BeginP6Support(plan!) && ReleaseP6Support(plan!), Is.True);
        bridge.Advance(2.5, false);
        Assert.That(mage.Health + mage.ConfirmedShieldHp, Is.GreaterThan(40188));
    }

    [Test]
    public void SelectedTowerMoveStartsLocalSteeringAtTheCastAfterTrinity()
    {
        StartLaterPhaseSource("WHM", "P7", PartyRole.RegenHealer);
        SetP6Clock(0f);
        P6Fight.SetFinalOutputDeadline(260f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        var player = game.World.Party.AllMembers().OfType<SimPlayer>().Single();
        player.SetPosition(new Vector3(-3, 0, 0));
        var cycle = new DragonsongP7Cycle(0, true, [0, 0, 0], [true, false, false], [], 5);
        var moves = new AiManager(game.World);
        DragonsongP7MoguAi.Towers(cycle, game.World, moves);
        Assert.That(moves.NextImmediateMoveIn(player), Is.EqualTo(cycle.AkhMornCastAt + .2f).Within(.01f));
        Assert.That(moves.NextImmediateMoveIn(source), Is.EqualTo(float.MaxValue));
        Assert.That(moves.NextScheduledMoveIn(source), Is.EqualTo(cycle.AkhMornCastAt + .2f).Within(.01f));
        P6Fight.SourceOwnsActions = false;
        Assert.That(moves.NextImmediateMoveIn(source), Is.EqualTo(cycle.InOut2At + .1f).Within(.01f),
            "Only the selected caster plan can reserve time for the second move.");
    }

    [TestCase("PLD", PartyRole.OffTank, 17u, (ushort)74)]
    [TestCase("WAR", PartyRole.MainTank, 44u, (ushort)89)]
    public void TrinityTankDefenseCoversBothStrikesWithTheReadyPersonalCooldown(string job, PartyRole role, uint action, ushort status)
    {
        StartLaterPhaseSource(job, "P7", role, numerical: true);
        SetP6Clock(173f);
        P6Fight.SetFinalOutputDeadline(260f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        DragonsongP7Scenario.PlanTrinityTankDefense(game.World, () => boss);
        Step(9.3);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == action), Is.True);
        var mitigation = source.FindStatus(status, source.GameObjectId);
        Assert.That(mitigation, Is.Not.Null);
        Assert.That(mitigation!.RemainingTime, Is.GreaterThan(1f));
    }

    private SimPartyNpc StartFirstOrb(string job, DragonGlow glow, bool carryBoth)
    {
        StartLaterPhaseSource(job, "P5", job == "SCH" ? PartyRole.ShieldHealer : PartyRole.RegenHealer, numerical: true);
        var tank = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        var now = game.World.Events.Elapsed;
        P6Fight.ConfirmPlannedAction(tank, DragonsongFight.Move.Major, boss, now - 40f);
        if (carryBoth) P6Fight.ConfirmPlannedAction(tank, DragonsongFight.Move.Rampart, boss, now - 35f);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(10.32f);
        tank.SetPosition(source.Position);
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89431;
        native.Health = 62943;
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, false, glow, () => boss, () => boss);
        return tank;
    }

    [TestCase(DragonGlow.Both, true, true)]
    [TestCase(DragonGlow.Both, false, false)]
    [TestCase(DragonGlow.Nidhogg, true, false)]
    [TestCase(DragonGlow.Hraesvelgr, true, false)]
    public void FirstOrbSchUsesOneAdloOnlyForAnExposedTank(DragonGlow glow, bool carryBoth, bool needsShield)
    {
        var tank = StartFirstOrb("SCH", glow, carryBoth);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId == 185, Is.EqualTo(needsShield));
        if (!needsShield) return;
        Assert.That(plan!.Target, Is.SameAs(tank));
        Assert.That(BeginP6Support(plan), Is.True);
        AdvanceP6Pet(plan.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1.3);
        Assert.That(tank.FindStatus(297, source.GameObjectId), Is.Not.Null);
        Assert.That(tank.Health, Is.GreaterThan(62943));
        Assert.That(tank.ConfirmedShieldHp, Is.Positive);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(185));
    }

    [Test]
    public void FirstOrbWhmCoversBothSharedHitsAndTheFollowingSwingWithP5Cooldowns()
    {
        var tank = StartFirstOrb("WHM", DragonGlow.Both, true);
        resolver.SupportEnabled = true;
        Step(8);
        Assert.That(tank.FindStatus(1218, source.GameObjectId), Is.Not.Null);
        Assert.That(tank.Health + (long)tank.ConfirmedShieldHp, Is.GreaterThan(2 * 36622 + 15043));
        EnableEncounterFeedback();
        foreach (var amount in new uint[] { 36622, 36622, 15043 })
        {
            var impact = owned.PrepareEncounterShieldAbsorption(tank, amount);
            var execution = Guid.NewGuid();
            Assert.That(impact, Is.Not.Null);
            Assert.That(impact!.IsCurrent() && impact.Commit(execution), Is.True);
            impact.Confirm(execution);
            EncounterHit(impact.HealthDamage, 0, tank);
            Assert.That(tank.IsAlive(), Is.True);
        }
        Assert.That(tank.Health, Is.Positive);
    }

    [TestCase("WHM", DragonGlow.Both, 17767u, true)]
    [TestCase("SCH", DragonGlow.Both, 17767u, true)]
    [TestCase("SCH", DragonGlow.Both, 89000u, false)]
    [TestCase("SCH", DragonGlow.Nidhogg, 89000u, false)]
    public void SecondSharedOrbsUseRealHealingOnlyWhenTheTankCannotSurvive(string job, DragonGlow glow, uint hp, bool threatened)
    {
        StartLaterPhaseSource(job, "P6", job == "WHM" ? PartyRole.RegenHealer : PartyRole.ShieldHealer, numerical: true);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(130.64f);
        var tank = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        tank.SetPosition(source.Position);
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89281;
        native.Health = hp;
        tank.AddStatus(74, 12f, sourceObject: tank.GameObjectId);
        var mainTank = game.World.Party.Get(PartyRole.MainTank)!;
        mainTank.AddStatus(82, 12f, sourceObject: mainTank.GameObjectId);
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, true, glow, () => boss, () => boss);
        var method = typeof(ClientCombatRuntime).GetMethod("TryPrepareSharedOrbRecovery", Private)!;
        object?[] args = [source, bridge, null];
        Assert.That((bool)method.Invoke(runtime, args)!, Is.EqualTo(threatened));
        if (!threatened) return;
        var plan = (PartySupportPlan)args[2]!;
        Assert.That(plan.Target, Is.SameAs(tank));
        Assert.That(plan.Cast.ActionId, Is.EqualTo(job == "WHM" ? 140u : 185u));
        Assert.That(BeginP6Support(plan), Is.True);
        AdvanceP6Pet(plan.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1.3);
        if (job == "WHM") Assert.That(tank.Health, Is.GreaterThan(2 * 22686));
        else Assert.That(tank.Health > hp && tank.ConfirmedShieldHp > 0, Is.True);
    }

    [TestCase(124f, 31863u, true)]
    [TestCase(124f, 73800u, false)]
    [TestCase(119f, 31863u, false)]
    public void SecondSharedOrbsBeginTankRecoveryDuringTheThreePostPlumeAutos(float clock, uint hp, bool expected)
    {
        StartLaterPhaseSource("WHM", "P6", PartyRole.RegenHealer, numerical: true);
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(clock);
        var tank = game.World.Party.Get(PartyRole.OffTank)!;
        tank.SetPosition(source.Position + new Vector3(24, 0, 0));
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89281;
        native.Health = hp;
        var method = typeof(ClientCombatRuntime).GetMethod("TryPreparePostPlumeTankRecovery", Private)!;
        object?[] args = [source, bridge, null];
        Assert.That((bool)method.Invoke(runtime, args)!, Is.EqualTo(expected));
        if (expected) Assert.That(((PartySupportPlan)args[2]!).Target, Is.SameAs(tank));
    }

    [Test]
    public void SecondSharedOrbsBothLandAfterBenedictionWasSpentOnTheOpeningTank()
    {
        StartLaterPhaseSource("WHM", "P6", PartyRole.RegenHealer, numerical: true);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        var mainTank = game.World.Party.Get(PartyRole.MainTank)!;
        owned.TryBind(mainTank, out var mainToken);
        Assert.That(bridge.Press("BENEDICTION", "earlier-orb", [mainToken!], true, true), Is.True);
        Assert.That(bridge.CompleteInput("earlier-orb"), Is.True);
        AdvanceP6Pet(2);
        mainTank.AddStatus(82, 12f, sourceObject: mainTank.GameObjectId);
        var tank = game.World.Party.Get(PartyRole.OffTank)!;
        tank.SetPosition(source.Position + new Vector3(24, 0, 0));
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89281;
        native.Health = 17767;
        tank.AddStatus(74, 12f, sourceObject: tank.GameObjectId);
        SetP6Clock(130.64f);
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, true, DragonGlow.Both, () => boss, () => boss);
        resolver.SupportEnabled = true;
        Step(8);
        Assert.That(tank.Health + (long)tank.ConfirmedShieldHp, Is.GreaterThan(2 * 22686));
        EnableEncounterFeedback();
        foreach (var amount in new uint[] { 22686, 22686 })
        {
            var impact = owned.PrepareEncounterShieldAbsorption(tank, amount)!;
            var execution = Guid.NewGuid();
            Assert.That(impact.IsCurrent() && impact.Commit(execution), Is.True);
            impact.Confirm(execution);
            EncounterHit(impact.HealthDamage, 0, tank);
            Assert.That(tank.IsAlive(), Is.True);
        }
    }

    [TestCase(DragonGlow.Hraesvelgr, PartyRole.MainTank)]
    [TestCase(DragonGlow.Nidhogg, PartyRole.OffTank)]
    public void SoloTankBreathDirectsBenisonAndTheAvailableAdloAtTheActualBait(DragonGlow glow, PartyRole role)
    {
        StartLaterPhaseSource("SCH", "P6", PartyRole.ShieldHealer, numerical: true);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(10.32f);
        var tank = (SimPartyNpc)game.World.Party.Get(role)!;
        tank.SetPosition(source.Position);
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89431;
        native.Health = 89431;
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, false, glow, () => boss, () => boss);
        Assert.That(P6Fight.TankBreathRecovery?.Tanks, Is.EquivalentTo(new[] { tank }));
        Assert.That(P6Fight.TankBreathRecovery?.Solo, Is.EqualTo(role));
        AdvanceP6Pet(2.8);
        var plan = PrepareP6Support();
        Assert.That(plan?.Target, Is.SameAs(tank));
        Assert.That(plan!.Cast.ActionId, Is.EqualTo(185u));
        Assert.That(BeginP6Support(plan), Is.True);
        AdvanceP6Pet(plan.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(tank.Health + (long)tank.ConfirmedShieldHp, Is.GreaterThan(89592));
    }

    [TestCase(DragonGlow.Hraesvelgr, PartyRole.MainTank)]
    [TestCase(DragonGlow.Nidhogg, PartyRole.OffTank)]
    public void SoloTankBreathWhiteMageUsesTheFirstAvailableBenisonOnTheBusterTank(DragonGlow glow, PartyRole role)
    {
        StartLaterPhaseSource("WHM", "P6", PartyRole.RegenHealer, numerical: true);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        var tank = (SimPartyNpc)game.World.Party.Get(role)!;
        tank.SetPosition(source.Position);
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89431;
        native.Health = 73497;
        SetP6Clock(10.32f);
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, false, glow, () => boss, () => boss);
        resolver.SupportEnabled = true;
        Step(7.9);
        Assert.That(tank.FindStatus(1218, source.GameObjectId), Is.Not.Null);
        Assert.That(tank.Health + (long)tank.ConfirmedShieldHp, Is.GreaterThan(89592));
    }

    [TestCase("WAR", PartyRole.MainTank, 44u)] [TestCase("PLD", PartyRole.OffTank, 17u)]
    public void SecondTankBreathKeepsPersonalDefenseAcrossBothOrbs(string job, PartyRole seat, uint major)
    {
        StartLaterPhaseSource(job, "P6", seat, numerical: true);
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(130.64f);
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, true, DragonGlow.Both, () => boss, () => boss);
        Step(8.9);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == major), Is.True);
        Assert.That(source.FindStatus(1191, source.GameObjectId)?.RemainingTime, Is.GreaterThan(1f));
    }

    [TestCase("WAR", PartyRole.MainTank, false, 2678u, false)]
    [TestCase("PLD", PartyRole.OffTank, false, 77u, false)]
    [TestCase("WAR", PartyRole.MainTank, true, 1191u, false)]
    [TestCase("PLD", PartyRole.OffTank, true, 1191u, false)]
    [TestCase("WAR", PartyRole.MainTank, false, 2678u, true)]
    [TestCase("PLD", PartyRole.OffTank, false, 77u, true)]
    [TestCase("WAR", PartyRole.MainTank, true, 1191u, true)]
    [TestCase("PLD", PartyRole.OffTank, true, 1191u, true)]
    public void HallowedPlumePersonalDefenseReachesTheTankAtSnapshot(string job, PartyRole role, bool second, uint status, bool manualPartner)
    {
        var partner = role == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
        StartLaterPhaseSource(job, "P6", role, numerical: true,
            playerJob: manualPartner ? (byte)(role == PartyRole.MainTank ? 19 : 21) : null);
        var other = game.World.Party.Get(partner)!;
        Assert.That(other is SimPlayer, Is.EqualTo(manualPartner));
        P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(second ? 111.16f : 43.13f);
        DragonsongP6ScenarioBase.PlanHallowedPlumeDefense(game.World, second, () => boss);
        Step(8.1);
        Assert.That(source.FindStatus((ushort)status, source.GameObjectId)?.IsActive, Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == other.EntityId &&
            e.Effect.ActionId is 7531 or 22 or 7388 or 25751 or 25746 or 7535), Is.False);
    }

    [TestCase("BRD", PartyRole.PhysRangedDps, true, 7405u, 1934u)]
    [TestCase("BLM", PartyRole.CasterDps, false, 7560u, 1203u)]
    [TestCase("WAR", PartyRole.MainTank, true, 7535u, 1193u)]
    [TestCase("PLD", PartyRole.OffTank, false, 7535u, 1193u)]
    public void GigaflareMitigationCoversTheThirdHitWithTheAvailableRole(string job, PartyRole seat, bool first, uint action, uint status)
    {
        StartLaterPhaseSource(job, "P7", seat, numerical: true);
        SetP6Clock(54f);
        P6Fight.SetFinalOutputDeadline(260f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        recipient.SetPosition(source.Position);
        DragonsongP7Scenario.PlanGigaflareMitigation(game.World, () => boss, first);
        Step(6.5);
        typeof(ClientCombatRuntime).GetMethod("TickPartyBuffs", Private)!.Invoke(runtime, [(double)game.Events.Elapsed]);
        Assert.That(fake.BattleCharas.ActionEffects.Any(effect => effect.Source == source.EntityId && effect.Effect.ActionId == action), Is.True);
        var protectedActor = action == 7405 ? recipient : boss;
        var protection = protectedActor.FindStatus((ushort)status, source.GameObjectId);
        Assert.That(protection, Is.Not.Null, $"{job} action {action} must apply status {status} to its intended recipient");
        Assert.That(protection!.RemainingTime, Is.GreaterThan(6f));
        if (action == 7560)
        {
            Assert.That(source.FindStatus((ushort)status, source.GameObjectId), Is.Null);
            Step(11);
            Assert.That(boss.FindStatus((ushort)status, source.GameObjectId), Is.Null);
        }
    }

    [TestCase("WHM", PartyRole.RegenHealer)]
    [TestCase("SCH", PartyRole.ShieldHealer)]
    public void SanctityRecoversTheLocalGroupWhenTheLowestPatientIsAcrossTheArena(string job, PartyRole role)
    {
        StartLaterPhaseSource(job, "P2", role);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(126f);
        source.SetPosition(new Vector3(-17, 0, 6));
        recipient.SetPosition(source.Position + Vector3.UnitX);
        var distant = game.World.Party.Get(PartyRole.CasterDps)!;
        distant.SetPosition(new Vector3(17, 0, -6));
        foreach (var patient in new[] { (SimCharacter)source, recipient, distant })
            fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient == distant ? 2000u : 15000u;
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId, Is.AnyOf(16534u, 131u, 124u, 3583u, 186u));
        Assert.That(heal!.Target, Is.Not.SameAs(distant));
        Assert.That(BeginP6Support(heal), Is.True);
        AdvanceP6Pet(heal.Cast.CastSeconds + .01);
        Assert.That(ReleaseP6Support(heal), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(source.Health + source.ConfirmedShieldHp, Is.GreaterThan(15000));
        Assert.That(recipient.Health + recipient.ConfirmedShieldHp, Is.GreaterThan(15000));
    }

    [Test]
    public void GigaflarePreparesRecoveryWhileTheSecondHitIsStillInFlight()
    {
        StartLaterPhaseSource("WHM", "P7", PartyRole.RegenHealer);
        SetP6Clock(142.7f);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        recipient.SetPosition(source.Position);
        foreach (var patient in new SimCharacter[] { source, recipient })
            fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * 4 / 5;
        boss.Casting.NativeCast(28115u, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 3, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var execute = Guid.NewGuid();
        var second = DragonsongActions.GigaflaresEdgeAoe with { ActionId = 28114 };
        var resolved = new AnoMech.Core.Game.ActionResolved(second, boss, new(boss.Position, 0), [source, recipient], [], [], 0, execute);
        P6Fight.ObservePendingHit(resolved, game.World.Events.Elapsed);
        P6Fight.ObservePendingHit(resolved, game.World.Events.Elapsed);
        Assert.That(P6Fight.PendingHits(recipient, game.World.Events.Elapsed).Count(), Is.EqualTo(1));
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId, Is.AnyOf(16534u, 131u));
        P6Fight.RetirePendingHit(new(execute, 28114, null, new(recipient, recipient.EntityId, recipient.GameObjectId.Id), 53000, 27000, 26000, [], game.World.DamageContext));
        Assert.That(P6Fight.PendingHits(recipient, game.World.Events.Elapsed), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GigaflareKeepsAetherflowForSoilWhileAllowingAnotherRecovery(bool refillAfterLastTower)
    {
        StartLaterPhaseSource("SCH", "P7", PartyRole.ShieldHealer, numerical: true);
        P6Fight.SetFinalOutputDeadline(220f);
        SetP6Clock(refillAfterLastTower ? 125f : 119f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        P6Fight.SetFinalImpacts(new DragonsongP7State(game.World.Rng));
        P6Fight.SecondGigaflareAt = 138.8f;
        owned.TryBind(boss, out var enemy);
        void Press(string key, CombatActorToken target, bool healing)
        {
            Assert.That(bridge.Press(key, key, [target], healing, true), Is.True);
            Assert.That(bridge.CompleteInput(key), Is.True);
            AdvanceP6Pet(key == "RUIN_II" ? 2.6 : .85);
        }
        bool Reserve(bool damage) => (bool)typeof(ClientCombatRuntime).GetMethod("ReserveSecondGigaflareFlow", Private)!.Invoke(runtime, [source, bridge, damage])!;
        Press("RUIN_II", enemy!, false);
        Press("AETHERFLOW", actor, true);
        Press("EXCOGITATION", actor, true);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(Reserve(true), Is.True);
        Assert.That(Reserve(false), Is.True, "Budget Soil and a paid Indomitability before spending on another patient.");
        Press("RECITATION", actor, true);
        // Recitation covers Indomitability. Only a late refill still needs
        // the second stack for the final tower's Soil.
        Assert.That(Reserve(true), Is.True);
        Assert.That(Reserve(false), Is.EqualTo(refillAfterLastTower));
        Press("INDOMITABILITY", actor, true);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(Reserve(false), Is.True);
        SetP6Clock(134.3f);
        DragonsongP7Scenario.PlanGigaflareMitigation(game.World, () => boss, false);
        Step(2f);
        Assert.That(source.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
    }

    [Test]
    public void GigaflareRecoveryHealsMultipleInjuredSeatsWithOneCast()
    {
        StartLaterPhaseSource("WHM", "P7", PartyRole.RegenHealer);
        SetP6Clock(60f);
        P6Fight.SetFinalOutputDeadline(260f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        recipient.SetPosition(source.Position);
        foreach (var member in new SimCharacter[] { source, recipient })
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        boss.Casting.NativeCast(28115u, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 3, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.AnyOf(16534u, 131u));
        Assert.That(BeginP6Support(plan!) && ReleaseP6Support(plan!), Is.True);
        bridge.Advance(3, false);
        Assert.That(source.Health, Is.GreaterThan(source.MaxHealth / 2));
        Assert.That(recipient.Health, Is.GreaterThan(recipient.MaxHealth / 2));
    }

    [TestCase(21, 7389u, 60f, 27f, true)]
    [TestCase(19, 20u, 60f, 87f, true)]
    [TestCase(19, 7383u, 60f, 26f, false)]
    [TestCase(22, 3555u, 60f, 62f, false)]
    [TestCase(22, 85u, 60f, 93f, true)]
    [TestCase(22, 3557u, 120f, 87f, false)]
    [TestCase(19, 20u, 120f, 27f, false)]
    [TestCase(21, 20u, 60f, 87f, false)]
    public void NidhoggPersonalBurstPairsMinuteCooldownsWithChain(int job, uint action, float recast, float clock, bool expected)
        => Assert.That(DragonsongReservation.NidhoggPersonalBurstOpen((byte)job, action, recast, clock), Is.EqualTo(expected));

    [TestCase(39.25f, .27f)]
    [TestCase(40.02f, .27f)]
    [TestCase(54.70f, .66f)]
    [TestCase(57.25f, .64f)]
    [TestCase(64.58f, .43f)]
    [TestCase(70.17f, .40f)]
    [TestCase(72.03f, 0f)]
    public void NidhoggCasterMovementUsesTheNextDiveBoundary(float clock, float expected)
        => Assert.That(DragonsongFight.NidhoggCasterMovementIn(clock), Is.EqualTo(expected).Within(.002f));

    [Test]
    public void NidhoggCasterMovementEndsAfterSoulTetherAndRequiresAClock()
    {
        Assert.That(DragonsongFight.NidhoggCasterMovementIn(null), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.NidhoggCasterMovementIn(85f), Is.EqualTo(float.MaxValue));
    }

    [TestCase(13.4f, 80, false, false)]
    [TestCase(15.2f, 50, false, true)]
    [TestCase(15.2f, 49, false, false)]
    [TestCase(15.2f, 80, true, false)]
    [TestCase(25.4f, 80, false, false)]
    public void NidhoggOpeningRecoveryKeepsTheNextHitCovered(float clock, int percent, bool raidwide, bool canWait)
        => Assert.That(NidhoggRecovery.OpeningCanWait(clock, percent / 100m, raidwide), Is.EqualTo(canWait));

    [TestCase(false, 90, true, true)]
    [TestCase(true, 90, true, false)]
    [TestCase(false, 79, true, false)]
    [TestCase(false, 90, false, false)]
    public void NidhoggCoveredDiveRequiresALiveHealAndTime(bool imminent, int percent, bool otherCast, bool canWait)
        => Assert.That(NidhoggRecovery.CoveredDiveHeal(imminent, percent / 100m, otherCast), Is.EqualTo(canWait));

    [TestCase(84.5f, 55, false, false, false)]
    [TestCase(89.2f, 46, false, false, true)]
    [TestCase(89.2f, 46, true, false, false)]
    [TestCase(89.2f, 30, false, false, false)]
    [TestCase(89.2f, 46, false, true, false)]
    [TestCase(102f, 46, false, false, false)]
    public void NidhoggAfterTethersKeepsHealingForTheExposedTankAndEmergencies(float clock, int percent, bool holder,
        bool imminent, bool canWait)
        => Assert.That(NidhoggRecovery.AfterTethersCanWait(clock, percent / 100m, holder, imminent), Is.EqualTo(canWait));

    [TestCase(62f, true, false)]
    [TestCase(68f, true, true)]
    [TestCase(62f, false, true)]
    [TestCase(75f, false, false)]
    public void NidhoggReferenceCoveredRecoveryLeavesTimeForTheNextRealHit(float clock, bool tank, bool canWait)
        => Assert.That(NidhoggRecovery.HasAnotherGcd(clock, tank), Is.EqualTo(canWait));

    [TestCase("WHM", PartyRole.RegenHealer, 16534u, 48.301f)]
    [TestCase("SCH", PartyRole.ShieldHealer, 186u, 53.349f)]
    public void NidhoggReferenceHealersShareTheSameKillAndConfirmEachSlotOnce(string job, PartyRole role, uint action, float at)
    {
        StartLaterPhaseSource(job, "P3", role);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(18.993f);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, action, 0), Is.Null);
        SetP6Clock(at);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, action, 0), Is.EqualTo(at));
        P6Fight.ConfirmGroupHealSlot(source, "P3", action, at);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, action, 0), Is.Null);
    }

    [TestCase("P2", 12.4f, DragonsongConstants.BNpcBaseId.KingThordan)]
    [TestCase("P3", 86.9f, DragonsongConstants.BNpcBaseId.Nidhogg)]
    public void ZeroPotencyChainUsesTheDamageTarget(string phase, float clock, uint bossId)
    {
        StartLaterPhaseSource("SCH", phase, PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(false);
        boss = game.World.SpawnEnemy(new EnemySpawnConfig(bossId, Level: 90, Targetable: true, Placement: new(source.Position, 0)))!;
        fake.Frame(.05f, game.Tick);
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(clock);
        var chain = PrepareP6Support();
        Assert.That(chain?.Cast.ActionId, Is.EqualTo(7436));
        Assert.That(chain!.Target, Is.SameAs(boss));
        Assert.That(BeginP6Support(chain) && ReleaseP6Support(chain), Is.True);
        AdvanceP6Pet(1.1);
        typeof(ClientCombatRuntime).GetMethod("TickPartyBuffs", Private)!.Invoke(runtime, [(double)game.Events.Elapsed]);
        Assert.That(boss.FindStatus(1221, source.GameObjectId), Is.Not.Null);
        Assert.That(source.FindStatus(1221, source.GameObjectId), Is.Null);
        Assert.That(ClientCombatRuntime.HasScholarOpeningChain(boss, bridge.SourceActor.GameObjectId), Is.True);
        Assert.That(ClientCombatRuntime.HasScholarOpeningChain(boss, recipient.GameObjectId.Id), Is.False);
    }

    [Test]
    public void NidhoggSeraphUsesTheExistingEosAndOriginalSummon()
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(37.2f);
        var summon = PrepareP6Support();
        Assert.That(summon?.Cast.ActionId, Is.EqualTo(16545));
        Assert.That(BeginP6Support(summon!) && ReleaseP6Support(summon!), Is.True);
        AdvanceP6Pet(2);
        Assert.That(bridge.Summons.Any(pet => pet.PetRow == 15 && pet.State == "ready"), Is.True);
    }

    [Test]
    public void NidhoggMissedAmplifierRecoversAnEmptyPolyglotWithTimeToSpendIt()
    {
        StartP1Source("BLM");
        P6Fight.EnterPhase("P3", [], []);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(true);
        P1OriginalInput("FIRE_III", "fire-for-amplifier", 4.0);
        P1OriginalInput("SCATHE", "instant-for-amplifier", .8);
        SetP6Clock(102f);
        P6Fight.NidhoggEnrageReleaseAt = game.Events.Elapsed + 15f;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25796));
        Assert.That(BeginP6Support(support!) && ReleaseP6Support(support!), Is.True);
        AdvanceP6Pet(1.0);
        Assert.That(bridge.Resource("POLYGLOT"), Is.Positive);
    }

    [TestCase(0f, 0f, -4f)]
    [TestCase(MathF.PI, 0f, 4f)]
    [TestCase(MathF.PI / 2f, -4f, 0f)]
    public void NidhoggRearPositionFollowsTheActualFacing(float rotation, float dx, float dz)
    {
        var center = new Vector3(1, 0, -3);
        var rear = AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceMoguAi.NidhoggRearPosition(center, rotation);
        Assert.That(Vector3.Distance(rear, center + new Vector3(dx, 0, dz)), Is.LessThan(.001f));
    }

    [Test]
    public void P3BlackMagePlacesLeyLinesInTheOriginalOpeningWindow()
    {
        StartP1Source("BLM");
        P6Fight.EnterPhase("P3", [], []);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(true);
        P1OriginalInput("SCATHE", "opening-instant", .8);
        SetP6Clock(3.1f);
        var field = PrepareP6Support();
        Assert.That(field?.Cast.ActionId, Is.EqualTo(CombatDsrLeyLinesRules.Action));
        Assert.That(field!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(field) && ReleaseP6Support(field), Is.True);
        AdvanceP6Pet(1.1);
        Assert.That(source.FindStatus(738, source.GameObjectId)?.IsActive, Is.True);
        var action = bridge.Actions(CombatDsrLeyLinesRules.Action).Single(a => a.Key == "LEY_LINES");
        SetP6Clock(57.8f);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 25, action, bridge), Is.True);
        SetP6Clock(88f);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 25, action, bridge), Is.Not.True);
        P6Fight.EnterPhase("P2", [], []);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(165.3f);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 25, action, bridge), Is.True);
    }

    [TestCase(false, 2f, true)]
    [TestCase(true, 2f, false)]
    [TestCase(false, 19f, false)]
    public void PaladinInterveneUsesAnEmptyMeleeWeave(bool moving, float distance, bool expected)
    {
        StartLaterPhaseSource("PLD", "P3", PartyRole.OffTank);
        bridge.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        P1OriginalInput("FAST_BLADE", "intervene-weave", .8);
        source.SetPosition(boss.Position + new Vector3(0, 0, distance));
        fake.Frame(.05f, game.Tick);
        var action = CombatOffense90.Select(CombatOffense90.Profile90, bridge, target!,
            id => (CombatJobActionMetadata?)typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!.Invoke(runtime, [source, id]), candidate => candidate.ActionId == 16461, movementRequired: moving);
        Assert.That(action?.ActionId == 16461, Is.EqualTo(expected));
    }

    [TestCase(240_000u, 9f, true)]
    [TestCase(240_000u, 5f, false)]
    [TestCase(360_000u, 13f, false)]
    [TestCase(40_000u, 2.5f, false)]
    public void ThordanCarryChecksTheHealthAndTimeLeft(uint hp, float seconds, bool expected)
        => Assert.That(DragonsongReservation.CanCarrySenToNidhogg(hp, 7_439_000, seconds), Is.EqualTo(expected));

    [TestCase("WHM", 21110u, 3.9f, true)]
    [TestCase("SCH", 21110u, 3.9f, true)]
    [TestCase("WHM", 60000u, 3.9f, false)]
    [TestCase("WHM", 21110u, 0.2f, false)]
    [TestCase("WHM", 21110u, -0.1f, false)]
    public void TrinityRecoveryUsesTheEndangeredTankAndCurrentImpact(string job, uint hp, float remaining, bool rescue)
    {
        StartLaterPhaseSource(job, "P7", job == "WHM" ? PartyRole.RegenHealer : PartyRole.ShieldHealer);
        game.World.Numbers = DragonsongNumbers.For("P7");
        var king = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.DragonKingThordan, Level: 90, Targetable: true))!;
        fake.Frame(.05f, game.Tick);
        king.SetPosition(Vector3.Zero);
        foreach (var member in game.World.Party.ActiveMembers())
            member.SetPosition(new Vector3(0, 0, 6));
        game.World.Party.Get(PartyRole.MeleeDpsA)!.SetPosition(Vector3.Zero);
        game.World.Party.Get(PartyRole.MainTank)!.SetPosition(new Vector3(0, 0, -7));
        recipient.SetPosition(new Vector3(6, 0, 0));
        SetP6Clock(100f);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        var (ranks, catcher) = DragonsongP7Scenario.TrinityTargets(game.World, king, P6Fight.Holder(king));
        Assert.That(ranks, Does.Contain(recipient));
        Assert.That(catcher, Is.SameAs(game.World.Party.Get(PartyRole.MeleeDpsA)));
        var tank = fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        tank.MaxHealth = 89281;
        tank.Health = hp;
        P6Fight.TrinityTankImpactAt = game.World.Events.Elapsed + remaining;
        var aimedAtTank = runtime.TryPrepareTrinityTankRecovery(source, bridge, remaining, out var plan);
        Assert.That(aimedAtTank, Is.EqualTo(rescue));
        if (rescue) Assert.That(plan!.Target, Is.SameAs(recipient));
    }

    [Test]
    public void SplitHealChoosesTheBestReachableCenterAndHonorsThePriorityPatient()
    {
        StartP1Source("WHM", PartyRole.RegenHealer);
        var patients = game.World.Party.ActiveMembers().Where(member => member != source).Take(5).ToArray();
        var area = new CombatJobActionMetadata(131, 30, 0, CanTargetParty: true, EffectRange: 6);
        source.SetPosition(Vector3.Zero);
        float[] positions = [-10, -9, 9, 10, 11];
        for (var i = 0; i < positions.Length; i++) patients[i].SetPosition(new Vector3(positions[i], 0, 0));

        Assert.That(RecoveryTarget.GroupCenter(source, patients, area, true, true, false), Is.SameAs(patients[2]));
        Assert.That(RecoveryTarget.GroupCenter(source, patients, area, true, true, true), Is.SameAs(patients[0]));
        Assert.That(RecoveryTarget.GroupCenter(source, patients, area, true, false, false), Is.SameAs(patients[0]));
        Assert.That(RecoveryTarget.GroupCenter(source, patients, area, false, true, false), Is.Null);
        Assert.That(RecoveryTarget.GroupCenter(source, patients, area with { Range = 2 }, true, true, false), Is.Null);
    }

    [TestCase(true, 140u)] [TestCase(false, 16531u)]
    public void ThirdGigaflareChoosesAnInstantRescueWhenTheHealCastWouldLandLate(bool spendLilies, uint expected)
    {
        StartLaterPhaseSource("WHM", "P7", PartyRole.RegenHealer);
        SetP6Clock(145.7f);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        if (spendLilies)
        {
            for (var spent = 0; bridge.Resource("LILLIES") > 0 && spent < 4; spent++)
            {
                var input = $"prior-solace-{spent}";
                Assert.That(bridge.Press("AFFLATUS_SOLACE", input, [actor], true, true), Is.True);
                Assert.That(bridge.CompleteInput(input), Is.True);
                AdvanceP6Pet(2.6);
            }
            Assert.That(bridge.Resource("LILLIES"), Is.Zero);
        }
        recipient.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = 24078;
        Assert.That(bridge.Press("TETRAGRAMMATON", "prior-tetra", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("prior-tetra"), Is.True);
        AdvanceP6Pet(1.1);
        boss.Casting.NativeCast(28115u, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, .8f, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var rescue = PrepareP6Support();
        Assert.That(rescue?.Cast.ActionId, Is.EqualTo(expected));
        Assert.That(rescue!.Target, Is.SameAs(recipient));
    }

    [TestCase(28058u)]
    [TestCase(28114u)]
    [TestCase(28115u)]
    public void AllThreeGigaflaresTriggerRecoveryForAWoundedCaster(uint action)
    {
        StartLaterPhaseSource("WHM", "P7", PartyRole.RegenHealer);
        SetP6Clock(60f);
        P6Fight.SetFinalOutputDeadline(260f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        Assert.That(P6Fight.HasFinalRaidPlan90, Is.True);
        recipient.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth * 7 / 10;
        boss.Casting.NativeCast(action, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 3, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(recipient));
        Assert.That(heal!.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
    }

    [TestCase(27.5f, true)]
    [TestCase(34f, false)]
    public void NidhoggDiveBellPlacesFiveChargesAtTheArenaCenter(float time, bool expected)
    {
        StartLaterPhaseSource("WHM", "P3", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        source.SetPosition(new Vector3(7, 0, 0));
        fake.Frame(.05f, game.Tick);
        PrimeP6Weave();
        SetP6Clock(time);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId == 25862, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(BeginP6Support(plan!) && ReleaseP6Support(plan!), Is.True);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 25862);
        Assert.That(effect.Effect.Position, Is.EqualTo(game.World.Coordinates.ToGlobal(Vector3.Zero)));
    }

    [TestCase(28f, true)]
    [TestCase(31f, false)]
    public void NidhoggDiveExpedientCoversTheFirstJump(float time, bool expected)
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(time);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId == 25868, Is.EqualTo(expected));
        if (expected) Assert.That(BeginP6Support(plan!) && ReleaseP6Support(plan!), Is.True);
    }

    [TestCase(2.2f)]
    [TestCase(91.5f)]
    public void NidhoggAsylumCoversTheTank(float clock)
    {
        StartLaterPhaseSource("WHM", "P3", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(source.Position + new Vector3(18, 0, 0));
        fake.Frame(.05f, game.Tick);
        PrimeP6Weave();
        SetP6Clock(clock);
        var field = PrepareP6Support();
        Assert.That(field?.Cast.ActionId, Is.EqualTo(3569u));
        Assert.That(BeginP6Support(field!) && ReleaseP6Support(field!), Is.True);
        AdvanceP6Pet(3.1);
        Assert.That(tank.FindStatus(1912, source.GameObjectId)?.IsActive, Is.True);
        Assert.That(source.FindStatus(1912, source.GameObjectId), Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void NidhoggBlessingRequiresWoundedAllies(bool wounded)
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        PrimeP6Weave();
        if (wounded)
            foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                var tank = game.World.Party.Get(role)!;
                fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = tank.MaxHealth / 2;
            }
        SetP6Clock(31.7f);
        var ability = PrepareP6Support();
        Assert.That(ability?.Cast.ActionId == 16543u, Is.EqualTo(wounded));
        if (wounded) Assert.That(BeginP6Support(ability!) && ReleaseP6Support(ability!), Is.True);
    }

    [Test]
    public void NidhoggDissipationRefillsEmptyAetherflowAfterSoulTether()
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        PrimeP6Weave();
        AdvanceP6Pet(.45);
        Assert.That(bridge.Resource("IN_COMBAT"), Is.Positive);
        SetP6Clock(91.7f);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
        var refill = PrepareP6Support();
        Assert.That(refill?.Cast.ActionId, Is.EqualTo(3587u));
        Assert.That(BeginP6Support(refill!) && ReleaseP6Support(refill!), Is.True);
        AdvanceP6Pet(1.1);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(3));
    }

    [Test]
    public void ThordanMightOpenerPutsExcogOnTheTankWithoutSpendingTheSoilStack()
    {
        StartLaterPhaseSource("SCH", "P2", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        PrimeP6Weave();
        AdvanceP6Pet(.45);
        SetP6Clock(6.5f);
        var prime = PrepareP6Support();
        Assert.That(prime?.Cast.ActionId, Is.EqualTo(16542u));
        Assert.That(BeginP6Support(prime!) && ReleaseP6Support(prime!), Is.True);
        AdvanceP6Pet(2.6);
        PrimeP6Weave();
        SetP6Clock(10f);
        var ward = PrepareP6Support();
        Assert.That(ward?.Cast.ActionId, Is.EqualTo(7434u));
        Assert.That(ward!.Target, Is.SameAs(game.World.Party.Get(PartyRole.MainTank)));
        Assert.That(BeginP6Support(ward) && ReleaseP6Support(ward), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(bridge.Resource("EXCOGITATION"), Is.Positive);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
    }

    [TestCase(50f, false, false)]
    [TestCase(51.4f, false, true)]
    [TestCase(52.6f, true, false)]
    [TestCase(56.6f, false, false)]
    [TestCase(172.6f, false, true)]
    public void P7ScholarUsesTheGapBeforeHealingWithoutSkippingTriage(float time, bool critical, bool expected)
    {
        StartLaterPhaseSource("SCH", "P7", PartyRole.ShieldHealer);
        boss.SetTargetable(false);
        boss = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.DragonKingThordan,
            Level: 90, Targetable: true, Placement: new(source.Position, 0)))!;
        fake.Frame(.05f, game.Tick);
        PrepareP6Eos();
        SetP6Clock(52.6f);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        SetP6Clock(time);
        if (critical) fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / 2;
        var chain = PrepareP6Support();
        Assert.That(chain?.Cast.ActionId == 7436, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(chain!.Target, Is.SameAs(boss));
        Assert.That(BeginP6Support(chain) && ReleaseP6Support(chain), Is.True);
        AdvanceP6Pet(1.1);
        typeof(ClientCombatRuntime).GetMethod("TickPartyBuffs", Private)!.Invoke(runtime, [(double)game.Events.Elapsed]);
        Assert.That(boss.FindStatus(1221, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(7436).Any(a => a.Ready), Is.False);
    }

    [TestCase(64f, false, false, true)]
    [TestCase(74f, true, false, true)]
    [TestCase(74f, false, false, false)]
    [TestCase(74f, true, true, false)]
    [TestCase(78f, true, false, false)]
    public void P5ScholarWeavesChainOnTheReturnedKing(float time, bool battleVoice, bool critical, bool expectChain)
    {
        StartLaterPhaseSource("SCH", "P5", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(false);
        boss = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.KingThordanP5,
            Level: 90, Targetable: true, Placement: new(source.Position, 0)))!;
        fake.Frame(.05f, game.Tick);
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(time);
        if (battleVoice) source.AddStatus(141, duration: 10, sourceObject: game.World.Party.Get(PartyRole.PhysRangedDps)!.GameObjectId);
        if (critical) fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / 4;
        var chain = PrepareP6Support();
        Assert.That(chain?.Cast.ActionId == 7436, Is.EqualTo(expectChain));
        if (!expectChain) return;
        Assert.That(chain!.Target, Is.SameAs(boss));
        Assert.That(BeginP6Support(chain) && ReleaseP6Support(chain), Is.True);
        AdvanceP6Pet(1.1);
        typeof(ClientCombatRuntime).GetMethod("TickPartyBuffs", Private)!.Invoke(runtime, [(double)game.Events.Elapsed]);
        Assert.That(boss.FindStatus(1221, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(7436).Any(a => a.Ready), Is.False);
    }

    [TestCase(3.65f, 63, false, true)]
    [TestCase(3.65f, 63, true, false)]
    [TestCase(3.65f, 42, false, false)]
    [TestCase(2.25f, 64, false, false)]
    [TestCase(73.69f, 93, true, true)]
    [TestCase(73.69f, 55, true, false)]
    [TestCase(80f, 93, true, false)]
    public void NidhoggScholarRecoveryPreservesOpeningTankHitsTowerDamageAndSoulTether(float clock, int hp, bool tank, bool wait)
        => Assert.That(NidhoggRecovery.ScholarCanWait(clock, hp / 100m, tank), Is.EqualTo(wait));

    [TestCase(84f, 1.3, false)] [TestCase(91f, 1.3, true)] [TestCase(92f, 0, true)]
    [TestCase(92f, .6, false)] [TestCase(98f, 2.4, false)]
    public void TwinBurnWhiteMageUsesAReadyMedicineOnTheLateNidhoggBurst(float clock, double gcd, bool allowed)
        => Assert.That(ClientCombatRuntime.NidhoggWhiteMageMedicineWindow(clock, gcd), Is.EqualTo(allowed));

    [TestCase(151f, false)] [TestCase(152.2f, false)] [TestCase(154f, true)]
    [TestCase(156.8f, true)] [TestCase(157.6f, false)]
    public void TwinBurnBlackMageMedicineFitsBetweenPyreticAndTargetableDragons(float clock, bool allowed)
        => Assert.That(ClientCombatRuntime.TwinBlackMageLandingMedicineWindow(clock), Is.EqualTo(allowed));

    [TestCase(3.65f, PartyRole.MeleeDpsA, 63)]
    [TestCase(73.69f, PartyRole.MainTank, 93)]
    public void NidhoggScholarRecoveryLeavesTheDamageActionAvailableAtBothRecordedOverheals(float clock, PartyRole role, int hp)
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        var whm = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        whm.AiEnabled = true;
        var target = game.World.Party.Get(role)!;
        var native = fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;
        native.Health = (uint)(native.MaxHealth * hp / 100);
        SetP6Clock(clock);
        var recovery = PrepareP6Support();
        Assert.That(recovery?.Cast.ActionId, Is.Not.EqualTo(190));
        Assert.That(PrepareP1OffensivePath(), Is.Not.Null);
    }

    [TestCase("SCH", 25865u)]
    [TestCase("WHM", 25859u)]
    public void P5HealerLandsDirectDamageBeforeWrathDeparture(string job, uint directSpell)
    {
        StartLaterPhaseSource(job, "P5");
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(28);
        if (job == "WHM")
        {
            owned.TryBind(boss, out var enemy);
            Assert.That(bridge.Press("AFFLATUS_MISERY", "p5-spend-blood", [enemy!], false, true), Is.True);
            Assert.That(bridge.CompleteInput("p5-spend-blood"), Is.True);
            AdvanceP6Pet(2.5);
            SetP6Clock(28);
        }
        var spell = PrepareP1OffensivePath();
        Assert.That(spell?.ActionId, Is.EqualTo(directSpell));
        runtime.CancelPrepared(source, spell!);
        SetP6Clock(30.9f);
        Assert.That(PrepareP1OffensivePath()?.ActionId, Is.EqualTo(job == "SCH" ? 16540u : 16532u));
    }

    [TestCase(2.8f, 25865u)]
    [TestCase(1.5f, 17870u)]
    [TestCase(.85f, 0u)]
    public void P5ScholarFinishesBeforeTheActualDamageDeadline(float remaining, uint expected)
    {
        StartLaterPhaseSource("SCH", "P5", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(165);
        P6Fight.ThordanEnrageReleaseAt = game.World.Events.Elapsed + remaining;
        var damage = PrepareP1OffensivePath();
        if (expected != 0) Assert.That(damage?.ActionId, Is.EqualTo(expected));
        else Assert.That(damage?.ActionId, Is.Not.EqualTo(25865u).And.Not.EqualTo(17870u).And.Not.EqualTo(167u));
    }

    [TestCase(3.4f, 25859u)]
    [TestCase(2.25f, 16532u)]
    [TestCase(1.1f, 0u)]
    public void MeteorWhiteMageAccountsForApplicationAfterCast(float remaining, uint expected)
    {
        StartLaterPhaseSource("WHM", "P5", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("AFFLATUS_MISERY", "spent-blood", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("spent-blood"), Is.True);
        AdvanceP6Pet(2.5);
        boss.SetTargetable(false);
        boss = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.MeteorCircle,
            Level: 90, Targetable: true, Placement: new(source.Position + new Vector3(0, 0, 8), 0)))!;
        fake.Frame(.05f, game.Tick);
        SetP6Clock(122);
        new AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensAi().BeginMeteorWindow(game.World, remaining);
        var action = PrepareP1OffensivePath()?.ActionId;
        if (expected == 0) Assert.That(action, Is.Not.EqualTo(16532u).And.Not.EqualTo(25859u));
        else Assert.That(action, Is.EqualTo(expected));
    }

    [TestCase(100, false)]
    [TestCase(96, false)]
    [TestCase(85, true)]
    public void OpeningMightTimesCureBetweenHitsOnlyForAnOutstandingDeficit(int percent, bool expected)
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(14);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = tank.MaxHealth * (uint)percent / 100;
        var heal = PrepareP6Support();
        if (expected)
        {
            Assert.That(heal?.Target, Is.SameAs(tank));
            Assert.That(heal!.Cast.ActionId, Is.EqualTo(135));
            Assert.That(14f + heal.Cast.CastSeconds + .98f, Is.InRange(16.05f, 17.4f));
        }
        else Assert.That(heal, Is.Null, "A reference time alone must not spend a healing GCD.");
        if (heal != null) runtime.CancelPrepared(source, heal.Cast);
    }

    [Test]
    public void OpeningMightHealsAgainWhileBenedictionIsOnCooldown()
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(16);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.Health = tank.MaxHealth / 3;
        var first = PrepareP6Support();
        Assert.That(first?.Cast.ActionId, Is.EqualTo(140));
        Assert.That(BeginP6Support(first!) && ReleaseP6Support(first!), Is.True);
        AdvanceP6Pet(1.1);
        native.Health = tank.MaxHealth / 3;
        var backup = PrepareP6Support();
        Assert.That(backup?.Target, Is.SameAs(tank));
        Assert.That(backup!.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void P5MeteorScholarKeepsTheDamageGcdUnlessRecoveryIsCritical(bool critical)
    {
        StartLaterPhaseSource("SCH", "P5", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        PrepareP6Eos();
        boss.SetTargetable(false);
        boss = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.MeteorCircle,
            Level: 90, Targetable: true, Placement: new(source.Position + new Vector3(0, 0, 8), 0)))!;
        fake.Frame(.05f, game.Tick);
        SetP6Clock(122);
        new AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensAi().BeginMeteorWindow(game.World, 14.8f);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / (critical ? 4u : 2u);
        var support = PrepareP6Support();
        if (critical)
        {
            Assert.That(support, Is.Not.Null, "A critical party member retains access to support");
            return;
        }
        Assert.That(support, Is.Null);
        var damage = PrepareP1OffensivePath();
        Assert.That(damage?.ActionId, Is.EqualTo(25865), "Ready Broil IV on a live meteor");
    }

    [Test]
    public void P5WhiteMageSavesTheHealthyGcdAndBuildsBloodDuringDowntime()
    {
        StartLaterPhaseSource("WHM", "P5", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(14);
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("AFFLATUS_MISERY", "p5-blood", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("p5-blood"), Is.True);
        AdvanceP6Pet(2.5);
        for (int i = 0; i < 2; i++)
        {
            var sequence = $"p5-lily-{i}";
            Assert.That(bridge.Press("AFFLATUS_RAPTURE", sequence, [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            AdvanceP6Pet(2.5);
        }
        Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(1));
        SetP6Clock(15);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(16534));
        boss.SetTargetable(false);
        SetP6Clock(34);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.EqualTo(16534));
    }

    [TestCase(0f, 3.5f, 0)]
    [TestCase(118.40f, 3.5f, 2)]
    [TestCase(118.49f, 3.5f, 1)]
    [TestCase(121.54f, 1f, 0)]
    public void LateHoliestCountsOnlySwingsStillDueBeforeImpact(float now, float remaining, int count)
        => Assert.That(AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsScenario.CountAxeSwings(now, remaining), Is.EqualTo(count));

    [TestCase(85u, 170f, 26f, false)]
    [TestCase(85u, 185f, 11f, true)]
    [TestCase(16478u, .8f, 0f, false)]
    [TestCase(16478u, 3f, 0f, true)]
    public void ThordanOffensiveInsertionsProtectTheNextReservation(uint actionId, float now, float remaining, bool held)
    {
        StartLaterPhaseSource("DRG", "P2", PartyRole.MeleeDpsA);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(now);
        if (remaining > 0) P6Fight.ThordanEnrageReleaseAt = game.World.Events.Elapsed + remaining;
        var action = bridge.Actions(actionId).Single(a => a.Ready && a.ActionId == actionId);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 22, action, bridge), Is.EqualTo(held));
    }

    [Test]
    public void InjuredSanctityCometRunnerGetsDirectHealingBeforeLeavingRange()
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(131f);
        recipient.AddStatus(DragonsongConstants.StatusId.Prey, 15f);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / 3;
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(recipient));
        Assert.That(heal!.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
        Assert.That(BeginP6Support(heal) && ReleaseP6Support(heal), Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AncientQuagaAssizeWeavesDamageAndRecoveryForAnInRangeCaster(bool inRange)
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(66f);
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        caster.SetPosition(source.Position + new Vector3(inRange ? 2 : 30, 0, 0));
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health = caster.MaxHealth / 2;
        boss.Casting.NativeCast(25542, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 4, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var hp = boss.Health;
        var heal = PrepareP6Support();
        if (!inRange)
        {
            Assert.That(heal?.Cast.ActionId, Is.Not.EqualTo(3571u));
            return;
        }
        Assert.That(heal?.Cast.ActionId, Is.EqualTo(3571u));
        Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(caster.Health, Is.GreaterThan(caster.MaxHealth / 2));
        Assert.That(boss.Health, Is.LessThan(hp));
    }

    [TestCase(14f, 0d, true, true)]
    [TestCase(14f, 1.3d, true, true)]
    [TestCase(14f, .5d, true, false)]
    [TestCase(14f, 0d, false, false)]
    [TestCase(35f, 0d, true, false)]
    public void MissedScholarOpenerRecoversMedicineDuringTheOriginalChain(float clock, double gcd, bool chain, bool expected)
        => Assert.That(ClientCombatRuntime.CanRecoverScholarOpeningMedicine(clock, gcd, chain), Is.EqualTo(expected));

    [TestCase(25u, 1.7f, true, true)]
    [TestCase(25u, 8f, true, true)]
    [TestCase(21u, 6f, true, true)]
    [TestCase(22u, 8f, true, true)]
    [TestCase(28u, 9f, true, true)]
    [TestCase(25u, 33f, true, false)]
    [TestCase(25u, 8f, false, true)]
    [TestCase(21u, 165f, true, true)]
    [TestCase(22u, 164f, true, true)]
    [TestCase(24u, 8f, true, true)]
    [TestCase(23u, 8f, true, true)]
    [TestCase(28u, 12f, true, false)]
    [TestCase(23u, 164f, true, true)]
    [TestCase(28u, 174f, true, true)]
    public void ContinuousThordanMedicineAllowsAnOpeningDoseAndLateRecovery(uint job, float time, bool continuous, bool expected)
        => Assert.That(ClientCombatRuntime.DsrMedicineWindow("P2", job, time, (13f, 0f), continuous), Is.EqualTo(expected));

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void SecondEyeRecoveryCoversAnInjuredStackMemberWithinRange(bool jumping, bool expected)
    {
        StartLaterPhaseSource("SCH", "P3", PartyRole.ShieldHealer);
        P6Fight.SourceOwnsP1Support = true;
        var bard = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        bard.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(bard.Proxy!.Slot)!.Health = bard.MaxHealth / 3;
        if (jumping) bard.AddStatus(DragonsongConstants.StatusId.ThirdInLine, 7);
        SetP6Clock(46.5f);
        var at = P6Fight.NextGroupHealSlot(game.World, source, 186, 2, 15);
        Assert.That(at.HasValue, Is.EqualTo(expected));
        if (at is not { } time) return;
        P6Fight.ConfirmGroupHealSlot(source, "P3", 186, time);
        Assert.That(P6Fight.NextGroupHealSlot(game.World, source, 186, 2, 15), Is.Null);
    }

    [Test]
    public void AncientQuagaSingleTankRecoveryRemainsAvailableWithSeveralInjured()
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        Assert.That(bridge.Press("BENEDICTION", "earlier-buster", [actor], healing: true), Is.True);
        AdvanceP6Pet(1.5);
        SetP6Clock(66f);
        foreach (var seat in new[] { PartyRole.CasterDps, PartyRole.PhysRangedDps })
        {
            var member = game.World.Party.Get(seat)!;
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
        }
        recipient.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = 1;
        boss.Casting.NativeCast(25542, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 4, false);
        boss.Casting.BeginActionExecution(Guid.NewGuid());
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(recipient));
        Assert.That(heal!.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
        Assert.That(BeginP6Support(heal), Is.True);
        AdvanceP6Pet(heal.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(heal), Is.True);
        AdvanceP6Pet(1.1);
        Assert.That(recipient.Health, Is.GreaterThan(1));
    }

    [TestCase(true)] [TestCase(false)]
    public void P1BardUsesOriginalRainOnlyWithTwoTargetsInTheCircle(bool stacked)
    {
        StartP1Source("BRD");
        boss.SetPosition(new Vector3(4, 0, 0));
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        second.SetPosition(new Vector3(stacked ? 5 : 35, 0, 0));
        var bloodletter = bridge.Actions(110).First(a => a.ActionId == 110 && a.Ready);
        var chosen = (CombatJobModelAction)typeof(ClientCombatRuntime).GetMethod("SelectP1Cleave", Private)!.Invoke(runtime,
            [source, boss, bridge, bloodletter, null, (Func<CombatJobModelAction, bool>)(_ => true)])!;
        Assert.That(chosen.ActionId, Is.EqualTo(stacked ? 117u : 110u));
        var before = new[] { boss.Health, second.Health };
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, chosen, false, out var cast), Is.True);
        var shot = new PartySupportPlan(boss, cast!);
        Assert.That(BeginP6Support(shot) && ReleaseP6Support(shot), Is.True);
        AdvanceP6Pet(2);
        Assert.That(boss.Health, Is.LessThan(before[0]));
        Assert.That(second.Health, stacked ? Is.LessThan(before[1]) : Is.EqualTo(before[1]));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BlackMageDowntimeQueryDoesNotReplaceTheNextCombatWindow(bool alreadyPlanned)
    {
        StartP1Source("BLM", PartyRole.CasterDps);
        P6Fight.EnterPhase("P2", [], []);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(false);
        SetP6Clock(58f);
        var original = alreadyPlanned ? new CombatBossModWindow(DowntimeIn: 32f, RaidBuffsIn: 8f) : null;
        bridge.BossModWindow = original;
        Assert.That(CombatBossModBlm90.Snapshot(bridge), Is.Null);

        DragonsongUtility.Downtime(new(runtime, source, bridge), P6Fight);

        Assert.That(CombatBossModBlm90.Snapshot(bridge), Is.Not.Null, "The rotation must actually see the idle frame.");
        Assert.That(bridge.BossModWindow, Is.SameAs(original));
    }

    [TestCase(58f, false)]
    [TestCase(62f, true)]
    [TestCase(100f, false)]
    [TestCase(150f, true)]
    public void P2BlackMagePreparesTriplecastForThordanReturn(float clock, bool expected)
    {
        StartP1Source("BLM");
        P6Fight.EnterPhase("P2", [], []);
        P6Fight.SourceOwnsP1Support = true;
        Assert.That(bridge.DsrLeyLinesProfile, Is.EqualTo(CombatDsrLeyLinesRules.Profile90));
        boss.SetTargetable(false);
        SetP6Clock(clock);
        var preparation = PrepareP6Support();
        Assert.That(preparation?.Cast.ActionId == 7421, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(preparation!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(preparation) && ReleaseP6Support(preparation), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Resource("TRIPLECAST"), Is.EqualTo(3));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(7421));
    }

    [TestCase(44f, false, 114u)]
    [TestCase(86f, true, 116u)]
    public void ThordanSongChangesRetainTheOriginalSelfCast(float time, bool targetable, uint expected)
    {
        StartLaterPhaseSource("BRD", "P2", PartyRole.PhysRangedDps);
        P6Fight.SourceOwnsP1Support = true;
        owned.TryBind(boss, out var target);
        Assert.That(bridge.Press("BURST_SHOT", "opening", [target!]), Is.True);
        AdvanceP6Pet(.8);
        PlaySong(targetable ? "MAGES_BALLAD" : "WANDERERS_MINUET");
        AdvanceP6Pet(2);
        if (targetable)
        {
            Assert.That(bridge.Press("BURST_SHOT", "second", [target!]), Is.True);
            AdvanceP6Pet(.8);
        }
        boss.SetTargetable(targetable);
        SetP6Clock(time);
        var song = PrepareP6Support();
        Assert.That(song?.Cast.ActionId, Is.EqualTo(expected));
        Assert.That(song!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(song) && ReleaseP6Support(song), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Resource(targetable ? "ARMYS_PAEON" : "MAGES_BALLAD"), Is.EqualTo(1));
    }

    [Test]
    public void P2BardWeavesReservedMinuetOverCarriedBallad()
    {
        StartLaterPhaseSource("BRD", "P2", PartyRole.PhysRangedDps);
        P6Fight.SourceOwnsP1Support = true;
        owned.TryBind(boss, out var target);
        Assert.That(bridge.Press("BURST_SHOT", "pull", [target!]), Is.True);
        AdvanceP6Pet(.8);
        PlaySong("MAGES_BALLAD");
        AdvanceP6Pet(1);
        Assert.That(bridge.Press("BURST_SHOT", "song-weave", [target!]), Is.True);
        AdvanceP6Pet(.8);
        SetP6Clock(10);
        var song = PrepareP6Support();
        Assert.That(song?.Cast.ActionId, Is.EqualTo(3559));
        Assert.That(BeginP6Support(song!) && ReleaseP6Support(song!), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Resource("WANDERERS_MINUET"), Is.EqualTo(1));
    }

    [Test]
    public void ThordanCarriedDualcastLetsAHealerPrecastWhileTheRedMageKeepsItsProc()
    {
        StartLaterPhaseSource("RDM", "P2", PartyRole.CasterDps);
        Assert.That(owned.TryBind(boss, out var enemy), Is.True);
        Assert.That(bridge.Press("JOLT_III", "checkpoint-jolt", [enemy!]), Is.True);
        AdvanceP6Pet(3);
        Assert.That(bridge.Resource("DUALCAST"), Is.EqualTo(1));
        var pulls = 0;
        P6Fight.WaitForOpeningCast(game.World, () => pulls++);
        Assert.That(P6Fight.SelectOpeningSpell(game.World, source, bridge), Is.Null);
        var healer = (SimPartyNpc)game.World.Party.Get(PartyRole.ShieldHealer)!;
        var preset = NpcCombatFixture.Preset(healer.ClassJob);
        var healerModel = runtime.GetOrCreateNpcModel(healer, preset)!;
        var spell = P6Fight.SelectOpeningSpell(game.World, healer, healerModel);
        Assert.That(spell, Is.Not.Null);
        P6Fight.OpeningCastStarted(game.World, source, 25855, 0);
        P6Fight.OpeningCastStarted(game.World, healer, spell!.ActionId, spell.CastSeconds);
        game.Events.Tick(spell.CastSeconds - .1f);
        Assert.That(pulls, Is.Zero);
        game.Events.Tick(.2f);
        Assert.That(pulls, Is.EqualTo(1));
        Assert.That(bridge.Resource("DUALCAST"), Is.EqualTo(1));
    }

    [TestCase(1, 34651u)]
    [TestCase(2, 34652u)]
    public void P2PictomancerPrecastsTheNextCarriedHue(int steps, uint expected)
    {
        StartLaterPhaseSource("PCT", "P2", PartyRole.CasterDps);
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        foreach (var key in new[] { "FIRE_IN_RED", "AERO_IN_GREEN" }.Take(steps))
        {
            Assert.That(bridge.Press(key, key, [target!]), Is.True);
            AdvanceP6Pet(3);
        }
        var pulls = 0;
        P6Fight.WaitForOpeningCast(game.World, () => pulls++);
        var spell = P6Fight.SelectOpeningSpell(game.World, source, bridge);
        Assert.That(spell?.ActionId, Is.EqualTo(expected));
        P6Fight.OpeningCastStarted(game.World, source, expected, spell!.CastSeconds);
        game.Events.Tick(spell.CastSeconds - .1f);
        Assert.That(pulls, Is.Zero);
        game.Events.Tick(.2f);
        Assert.That(pulls, Is.EqualTo(1));
    }

    [TestCase(true, 3576u)]
    [TestCase(false, 3577u)]
    public void ThordanPrecastWithCarriedFirestarterUsesTheActualElementalCast(bool transpose, uint expected)
    {
        StartLaterPhaseSource("BLM", "P2", PartyRole.CasterDps);
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.Press("FIRE_III", "fire", [target!]), Is.True);
        AdvanceP6Pet(4.5);
        Assert.That(bridge.Press("MANAFONT", "font", [actor], healing: true), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Press("PARADOX", "paradox", [target!]), Is.True);
        AdvanceP6Pet(3);
        if (transpose)
        {
            Assert.That(bridge.Press("TRANSPOSE", "ice", [actor], healing: true), Is.True);
            AdvanceP6Pet(1);
        }
        Assert.That(bridge.Resource("FIRESTARTER"), Is.EqualTo(1));
        var pulls = 0;
        P6Fight.WaitForOpeningCast(game.World, () => pulls++);
        var spell = P6Fight.SelectOpeningSpell(game.World, source, bridge);
        Assert.That(spell?.ActionId, Is.EqualTo(expected));
        P6Fight.OpeningCastStarted(game.World, source, expected, spell!.CastSeconds);
        game.Events.Tick(spell.CastSeconds - .1f);
        Assert.That(pulls, Is.Zero);
        game.Events.Tick(.2f);
        Assert.That(pulls, Is.EqualTo(1));
        Assert.That(bridge.Resource("FIRESTARTER"), Is.EqualTo(1));
    }

    [TestCase(154f, 2, 2f, true)]
    [TestCase(154f, 1, 2f, false)]
    [TestCase(154f, 0, 2f, false)]
    [TestCase(154f, 2, 50f, false)]
    [TestCase(161f, 2, 2f, false)]
    public void UltimateEndMedicaRecoversMultipleNearbyAtRiskMembers(float time, int injured, float distance, bool expected)
    {
        StartLaterPhaseSource("WHM", "P2", PartyRole.RegenHealer);
        P6Fight.SourceOwnsP1Support = true;
        P6Fight.PlanUltimateEndSupport(game.World, () => boss);
        SetP6Clock(time);
        var members = new[] { recipient, game.World.Party.Get(PartyRole.CasterDps)! };
        for (int i = 0; i < injured; i++)
        {
            members[i].SetPosition(source.Position + Vector3.UnitX * (i == 0 ? 1 : distance));
            fake.BattleCharas.ActorAt(members[i].Proxy!.Slot)!.Health = 1000;
        }
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId == 124, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(BeginP6Support(heal!), Is.True);
        AdvanceP6Pet(heal!.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(heal), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(members.All(member => member.Health > 1000), Is.True);
        foreach (var member in members) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = 1000;
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(124));
    }

    [TestCase("PLD", 20u, PartyRole.OffTank, 154.7f, true)]
    [TestCase("PLD", 20u, PartyRole.OffTank, 166f, false)]
    [TestCase("BRD", 118u, PartyRole.PhysRangedDps, 156.1f, true)]
    [TestCase("BRD", 118u, PartyRole.PhysRangedDps, 168.5f, false)]
    [TestCase("DRG", 16478u, PartyRole.MeleeDpsA, 152.8f, false)]
    public void UltimateEndBurstReservesFinishersAndKeepsRepeatableHits(string job, uint id, PartyRole role, float now, bool held)
    {
        StartLaterPhaseSource(job, "P2", role);
        P6Fight.SourceOwnsP1Support = true;
        P6Fight.PlanUltimateEndSupport(game.World, () => boss);
        SetP6Clock(now);
        P6Fight.ThordanEnrageReleaseAt = game.World.Events.Elapsed + 196f - now;
        var action = bridge.Actions(id).First(a => a.ActionId == id);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, source.ClassJob, action, bridge), Is.EqualTo(held));
    }

    [TestCase(18f, true)]
    [TestCase(7f, false)]
    [TestCase(0f, true)]
    public void P2FinalJumpUsesTheActualEnrageDeadline(float remaining, bool hold)
    {
        StartLaterPhaseSource("DRG", "P2", PartyRole.MeleeDpsA);
        P6Fight.SourceOwnsP1Support = true;
        SetP6Clock(189);
        P6Fight.ThordanEnrageReleaseAt = game.World.Events.Elapsed + remaining;
        var jump = bridge.Actions(16478).Single(action => action.Ready && action.ActionId == 16478);
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 22, jump, bridge), Is.EqualTo(hold));
        P6Fight.ThordanEnrageReleaseAt = null;
        Assert.That(P6Fight.PartyPlanHolds(game.World, source, 22, jump, bridge), Is.True);
    }

    [TestCase("WAR", "P2", "HEAVY_SWING")]
    [TestCase("WAR", "P5", "HEAVY_SWING")]
    [TestCase("BRD", "P2", "BURST_SHOT")]
    public void LaterPhaseBotsOpenWithTheReadyGcdAndWeaveOnlyInsideItsWindow(string job, string phase, string firstGcd)
    {
        StartLaterPhaseSource(job, phase);
        Assert.That(P6Fight.Phase, Is.EqualTo(phase));
        var abilitiesReady = bridge.Actions().Count(a => a.Kind == "ability" && a.Ready && a.DamagePotency > 0);
        Assert.That(abilitiesReady, Is.GreaterThan(0), "fixture: an offensive oGCD is ready at the phase start");
        var first = PrepareP1OffensivePath();
        Assert.That(first, Is.Not.Null);
        var chosen = bridge.Actions(first!.ActionId).First();
        Assert.That(chosen.Kind, Is.Not.EqualTo("ability"), $"{chosen.Key} was chosen while a GCD was ready");
        runtime.CancelPrepared(source, first);

        owned.TryBind(boss, out var target);
        var gcd = bridge.Actions().First(a => a.Kind != "ability" && a.Ready && a.ComboReady &&
            (a.Key == firstGcd || a.ResolvedKey == firstGcd || a.ActionId == first.ActionId));
        Assert.That(bridge.Press(gcd.Key, "late-weave-gcd", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("late-weave-gcd"), Is.True);
        AdvanceP6Pet(.7);
        Assert.That(CombatJobActionPolicy.GcdRemaining(bridge), Is.GreaterThan(.75), "fixture: the GCD's own lock has ended");
        // WAR's rotation holds IR/Upheaval until Surging Tempest; BRD weaves its songs and buffs here.
        var weave = PrepareP1OffensivePath();
        if (job == "BRD") Assert.That(weave, Is.Not.Null);
        if (weave != null)
        {
            Assert.That(bridge.Actions(weave.ActionId).First().Kind, Is.EqualTo("ability"), "the window after a GCD holds only an oGCD");
            runtime.CancelPrepared(source, weave);
        }

        AdvanceP6Pet(CombatJobActionPolicy.GcdRemaining(bridge) - .5);
        Assert.That(CombatJobActionPolicy.GcdRemaining(bridge), Is.LessThan(.75));
        var late = PrepareP1OffensivePath();
        if (late != null)
        {
            Assert.That(bridge.Actions(late.ActionId).First().Kind, Is.Not.EqualTo("ability"), "no oGCD clips the next GCD");
            runtime.CancelPrepared(source, late);
        }
    }
}

