using PartyRole = AnoMech.Core.Game.Party.PartyRole;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private DragonsongFight P6Fight => DragonsongFight.Of(game.World)!;
    [TestCase(41f, 7432u, PartyRole.OffTank)]
    [TestCase(46f, 25861u, PartyRole.MainTank)]
    [TestCase(109.3f, 7432u, PartyRole.OffTank)]
    [TestCase(114.5f, 7432u, PartyRole.MainTank)]
    [TestCase(118f, 25861u, PartyRole.MainTank)]
    public void PlumeBaitCanDefendWithWhiteMageBetweenCasts(float at, uint action, PartyRole role)
    {
        StartP6Healer("WHM", sourceRole: PartyRole.RegenHealer);
        AdvanceP6Pet(3);
        var tank = game.World.Party.Get(role)!;
        tank.SetPosition(source.Position);
        SetP6Clock(at);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(plan!.Target, Is.SameAs(tank));
        Assert.That(BeginP6Support(plan) && ReleaseP6Support(plan), Is.True);
    }

    [Test]
    public void PlumeBaitCanDefendWithScholarBeforeLeavingRange()
    {
        StartP6Healer("SCH", sourceRole: PartyRole.ShieldHealer);
        PrepareP6Eos();
        var tank = game.World.Party.Get(PartyRole.OffTank)!;
        tank.SetPosition(source.Position);
        var body = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        (body.MaxHealth, body.Health) = (98427, 83770);
        SetP6Clock(42.4f);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(185));
        Assert.That(plan!.Target, Is.SameAs(tank));
    }

    [TestCase(45.4f, 7531u)]
    [TestCase(45.4f, 25754u, true)]
    [TestCase(49.5f, 7393u)]
    [TestCase(117.7f, 7393u)]
    public void PlumeBaitCanDefendWithNoWeaponskillInReach(float at, uint action, bool spentRampart = false)
    {
        var dragon = StartP6Healer("DRK", sourceRole: PartyRole.OffTank);
        if (spentRampart)
        {
            Assert.That(bridge.Press("RAMPART", "previous-heel", [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput("previous-heel"), Is.True);
            AdvanceP6Pet(1.5);
        }
        dragon.SetPosition(new Vector3(40, 0, 0));
        SetP6Clock(at);
        var plan = PrepareP6Support();
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(plan!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(plan) && ReleaseP6Support(plan), Is.True);
    }

    [Test]
    public void WrothSecondStackUsesRaptureWithTheDamageStillInFlight()
    {
        var dragon = StartP6Healer("WHM", sourceRole: PartyRole.RegenHealer);
        AdvanceP6Pet(2);
        SetP6Clock(78.1f);
        (uint Max, uint Current)[] bars = [(89431, 83089), (89281, 58834), (56148, 56148), (56148, 56148),
            (59437, 59437), (62027, 62027), (61907, 61907), (56148, 56148)];
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            var seat = game.World.Party.Get(role)!;
            seat.SetPosition(source.Position);
            var body = fake.BattleCharas.ActorAt(seat.Proxy!.Slot)!;
            (body.MaxHealth, body.Health) = bars[(int)role];
        }
        var now = game.World.Events.Elapsed;
        var hit = new AnoMech.Core.Game.ActionResolved(DragonsongActions.AkhMornRest, dragon, new(dragon.Position, 0),
            game.World.Party.ActiveMembers().ToList(), [], [], 0, Guid.NewGuid());
        P6Fight.ObservePendingHit(hit, now - .65f);
        Assert.That(P6Fight.PendingHits(recipient, now).Count(), Is.EqualTo(1));
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId, Is.EqualTo(16534));
        Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
        AdvanceP6Pet(.30);
        var melee = game.World.Party.Get(PartyRole.MeleeDpsA)!;
        var bodyAfterSnapshot = fake.BattleCharas.ActorAt(melee.Proxy!.Slot)!;
        var before = melee.Health;
        bodyAfterSnapshot.Health -= 20037;
        var after = melee.Health;
        P6Fight.RetirePendingHit(new(hit.ExecutionId, hit.Action.ActionId, null, new(melee, melee.EntityId, melee.GameObjectId.Id),
            before, after, before - after, [], game.World.DamageContext));
        Assert.That(P6Fight.PendingHits(melee, game.World.Events.Elapsed), Is.Empty);
        Assert.That(P6Fight.PendingHits(recipient, game.World.Events.Elapsed).Count(), Is.EqualTo(1));
        AdvanceP6Pet(.55);
        Assert.That(recipient.Health, Is.GreaterThan(bars[(int)PartyRole.OffTank].Current));
        Assert.That(melee.Health, Is.GreaterThan(after));
    }

    [TestCase(28.6f, 62383u, true)]
    [TestCase(28.6f, 20558u, false)]
    [TestCase(22.3f, 62383u, false)]
    public void P6OpeningScholarKeepsTheDamageGcdOnlyWhenTheTankCanTakeAfah(float at, uint health, bool attack)
    {
        var dragon = StartP6Healer("SCH", sourceRole: PartyRole.ShieldHealer);
        PrepareP6Eos();
        SetP6Clock(at);
        var tank = fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        tank.MaxHealth = 89281;
        tank.Health = health;
        var plan = PrepareP6Support();
        if (!attack)
        {
            Assert.That(plan?.Cast.ActionId, Is.EqualTo(at < DragonsongP6State.VowApplyAt ? 190u : 185u));
            Assert.That(plan!.Target, Is.SameAs(recipient));
            Assert.That(BeginP6Support(plan), Is.True);
            AdvanceP6Pet(plan.Cast.CastSeconds + .05);
            Assert.That(ReleaseP6Support(plan), Is.True);
            AdvanceP6Pet(1.3);
            Assert.That(recipient.Health, Is.GreaterThan(health));
            Assert.That(P6Fight.LogTime(game.World), Is.LessThan(DragonsongP6State.AkhAfah1At));
            return;
        }
        Assert.That(plan, Is.Null);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        object?[] args = [source, dragon, preset, null];
        Assert.That(typeof(ClientCombatRuntime).GetMethod("TryPrepareModel", Private)!.Invoke(runtime, args), Is.EqualTo(true));
        Assert.That(((DsrNpcCastPlan)args[3]!).ActionId, Is.AnyOf(16540u, 25865u, 25866u));
    }

    [TestCase(26554u, true)]
    [TestCase(12000u, false)]
    public void P6OpeningScholarWaitsForItsReleasedExcogitationIfTheNextClawIsCovered(uint hp, bool wait)
    {
        StartP6Healer("SCH", sourceRole: PartyRole.ShieldHealer);
        PrepareP6Eos();
        owned.TryBind(boss, out var enemy);
        owned.TryBind(recipient, out var patient);
        Assert.That(bridge.Press("RUIN_II", "claw-combat", [enemy!], false, true) && bridge.CompleteInput("claw-combat"), Is.True);
        AdvanceP6Pet(2.6);
        Assert.That(bridge.Press("AETHERFLOW", "claw-refill", [actor], true, true) && bridge.CompleteInput("claw-refill"), Is.True);
        AdvanceP6Pet(1);
        var tank = fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        tank.MaxHealth = 89281;
        tank.Health = hp;
        SetP6Clock(23.4f);
        Assert.That(bridge.Press("EXCOGITATION", "claw-excog", [patient!], true, true) && bridge.CompleteInput("claw-excog"), Is.True);
        Assert.That(bridge.AwaitingExcogitation(patient!), Is.True);
        Assert.That(bridge.AwaitingExcogitation(actor), Is.False);
        SetP6Clock(24.0f);
        var defer = typeof(ClientCombatRuntime).GetMethod("CanDeferP6OpeningTankHeal", Private)!;
        Assert.That(defer.Invoke(runtime, [recipient, bridge, 189u]), Is.EqualTo(wait));
        AdvanceP6Pet(1.2);
        Assert.That(bridge.AwaitingExcogitation(patient!), Is.False);
    }

    [TestCase(64.5f)]
    [TestCase(69.6f)]
    public void WrothLastLilyPaysForInjuredStackBeforeTheFourthHit(float earlierSpend)
    {
        StartP6Healer("WHM");
        AdvanceP6Pet(2);
        for (int i = 0; i < 2; i++)
        {
            var sequence = $"lily-before-wroth-{i}";
            Assert.That(bridge.Press("AFFLATUS_RAPTURE", sequence, [actor], true, true), Is.True);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            AdvanceP6Pet(2.6);
        }
        Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(1));
        SetP6Clock(earlierSpend);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth * 51 / 100;
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.AnyOf(16534u, 16531u));
        Assert.That(bridge.Resource("LILLIES"), Is.EqualTo(1));
        SetP6Clock(79.3f);
        foreach (var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 55 / 100;
        var before = recipient.Health;
        var action = PrepareP6Support();
        Assert.That(action?.Cast.ActionId, Is.EqualTo(16534u));
        Assert.That(BeginP6Support(action!) && ReleaseP6Support(action!), Is.True);
        AdvanceP6Pet(.85);
        Assert.That(bridge.Resource("LILLIES"), Is.Zero);
        Assert.That(recipient.Health, Is.GreaterThan(before));
        Assert.That(P6Fight.LogTime(game.World), Is.LessThan(DragonsongFight.P6AkhMornImpacts()[^1]));
    }

    [Test]
    public void WrothEmptyScholarUsesRecitationForTheOriginalIndomBeforeLastDamage()
    {
        StartP6Healer("SCH");
        PrepareP6Eos();
        SetP6Clock(78.4f);
        foreach (var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 45 / 100;
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
        var prime = PrepareP6Support();
        Assert.That(prime?.Cast.ActionId, Is.EqualTo(16542u));
        Assert.That(BeginP6Support(prime!) && ReleaseP6Support(prime!), Is.True);
        AdvanceP6Pet(1);
        var before = recipient.Health;
        var indom = PrepareP6Support();
        Assert.That(indom?.Cast.ActionId, Is.EqualTo(3583u));
        Assert.That(BeginP6Support(indom!) && ReleaseP6Support(indom!), Is.True);
        AdvanceP6Pet(.9);
        Assert.That(bridge.Resource("RECITATION"), Is.Zero);
        Assert.That(recipient.Health, Is.GreaterThan(before));
        Assert.That(P6Fight.LogTime(game.World), Is.LessThan(DragonsongFight.P6AkhMornImpacts()[^1]));
    }

    [TestCase("WHM", 203f)]
    [TestCase("WHM", 226f)]
    [TestCase("SCH", 226f)]
    public void AlternativeEndRecoveryCoversTheInjuredHealerWithoutAnEnemy(string job, float logTime)
    {
        var healerRole = job == "SCH" ? PartyRole.ShieldHealer : PartyRole.RegenHealer;
        Start(job, mana: 6125, sourceRole: healerRole, numericalBarriers: true);
        game.World.Numbers = DragonsongNumbers.For("P6");
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP6Healing = true;
        SetP6Clock(logTime);
        ((AnoMech.Core.EnemyActions.IDutyNumbers)P6Fight).ActionStarted(DragonsongActions.ShockwaveP7, boss, 0, game.World);
        boss.SetTargetable(false);
        var impact = P6Fight.AlternativeEndRecovery!.Value.At;
        var patients = new[] { source, game.World.Party.Get(PartyRole.CasterDps)! };
        foreach (var member in patients)
        {
            var proxy = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            proxy.MaxHealth = 56148;
            proxy.Health = member == source ? 43262u : 45556u;
        }
        var first = PrepareP6Support();
        Assert.That(first?.Cast.ActionId, job == "SCH" ? Is.EqualTo(186u) : Is.AnyOf(16534u, 131u, 124u));
        Assert.That(BeginP6Support(first!), Is.True);
        AdvanceP6Pet(first!.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(first), Is.True);
        AdvanceP6Pet(2.6);
        foreach (var member in patients)
        {
            Assert.That(owned.TryBind(member, out var token), Is.True);
            Assert.That(member.Health + (long)owned.ExactShieldHp(token!, impact),
                Is.GreaterThan(49495));
        }
        Assert.That(game.World.Events.Elapsed, Is.LessThan(impact));
    }

    [TestCase(false, true, 0f, false)]
    [TestCase(true, false, 0f, false)]
    [TestCase(true, true, 18f, false)]
    [TestCase(true, true, 4f, true)]
    public void AlternativeEndRecoveryWindowRequiresTheSelectedShockwave(bool selected, bool shockwave, float elapsed, bool expected)
    {
        var dragon = StartP6Healer("WHM", selected);
        SetP6Clock(229f);
        ((AnoMech.Core.EnemyActions.IDutyNumbers)P6Fight).ActionStarted(shockwave ? DragonsongActions.ShockwaveP7 : DragonsongActions.AlternativeEnd, dragon, 0, game.World);
        AdvanceP6Pet(elapsed);
        Assert.That(P6Fight.AlternativeEndRecovery?.At > game.World.Events.Elapsed, Is.EqualTo(expected));
        if (expected)
        {
            foreach (var seat in game.World.Party.ActiveMembers())
                fake.BattleCharas.ActorAt(seat.Proxy!.Slot)!.Health = seat.MaxHealth;
            Assert.That(PrepareP6Support(), Is.Null);
        }
        P6Fight.EnterPhase("P7", [], []);
        Assert.That(P6Fight.AlternativeEndRecovery, Is.Null);
    }

    [TestCase(DragonGlow.Hraesvelgr, PartyRole.MainTank)]
    [TestCase(DragonGlow.Nidhogg, PartyRole.OffTank)]
    public void OpeningSoloBreathRecoversTheBaitBeforeItsNextRealClaw(DragonGlow glow, PartyRole role)
    {
        StartFirstOrb("WHM", glow, true);
        var tank = (SimPartyNpc)game.World.Party.Get(role)!;
        tank.SetPosition(source.Position + Vector3.UnitX * 24);
        AdvanceP6Pet(9.1);
        var native = fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!;
        native.MaxHealth = 89431;
        native.Health = 14143;
        var claw = P6Fight.TankBreathRecovery!.Value.Claw!.Value;
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(tank));
        Assert.That(heal!.Cast.ActionId, Is.AnyOf(3570u, 16531u, 135u));
        Assert.That(BeginP6Support(heal), Is.True);
        AdvanceP6Pet(heal.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(heal), Is.True);
        AdvanceP6Pet(1);
        Assert.That(game.World.Events.Elapsed, Is.LessThan(claw.At));
        EnableEncounterFeedback();
        EncounterHit(14784, 0, tank);
        Assert.That(tank.IsAlive() && tank.Health > 0, Is.True);
    }

    [TestCase(2.5f, true)]
    [TestCase(.1f, false)]
    public void OpeningSoloBreathFinishesAdloBeforeTheScheduledSplit(float departureIn, bool fits)
    {
        var tank = StartFirstOrb("SCH", DragonGlow.Hraesvelgr, true);
        AdvanceP6Pet(1.8);
        source.PlannedDepartureAt = game.World.Events.Elapsed + departureIn;
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId == 185, Is.EqualTo(fits));
        if (!fits) return;
        Assert.That(heal!.Target, Is.SameAs(tank));
        Assert.That(BeginP6Support(heal), Is.True);
        AdvanceP6Pet(heal.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(heal), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(tank.ConfirmedShieldHp, Is.Positive);
    }

    [Test]
    public void OpeningSoloBreathInterventionCoversTheBusterAndItsNextSwing()
    {
        StartLaterPhaseSource("PLD", "P6", PartyRole.OffTank, numerical: true);
        game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        P6Fight.SourceOwnsP6Healing = true;
        var tank = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        tank.SetPosition(source.Position);
        SetP6Clock(10.32f);
        DragonsongP6ScenarioBase.PlanTankBreathDefense(game.World, false, DragonGlow.Hraesvelgr, () => boss, () => boss);
        Step(5);
        Assert.That(tank.FindStatus(1174, source.GameObjectId), Is.Null);
        Step(3.9);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == 7382), Is.True);
        Assert.That(tank.FindStatus(2675, source.GameObjectId)?.RemainingTime, Is.GreaterThan(.1f));
        Assert.That(source.FindStatus(1174, source.GameObjectId), Is.Null);
        Assert.That(tank.FindStatus(1174, source.GameObjectId)?.RemainingTime,
            Is.GreaterThan(P6Fight.TankBreathRecovery!.Value.Claw!.Value.At - game.World.Events.Elapsed));
    }

    private SimEnemy StartP6Healer(string job, bool selected = true, PartyRole sourceRole = PartyRole.MainTank)
    {
        Start(job, sourceRole: sourceRole);
        game.World.Numbers = DragonsongNumbers.For("P6");
        P6Fight.SourceOwnsActions = true;
        P6Fight.SourceOwnsP6Healing = selected;
        P6Fight.BindP6SupportPath(game.World, [Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero]);
        var dragon = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90, Targetable: true))!;
        fake.Frame(.05f, game.Tick);
        if (job == "WHM") PrimeP6Weave();
        SetP6Clock(72.3f);
        return dragon;
    }
    [Test]
    public void TouchdownRecoveryUsesRealSoilAndIndomAcrossBothLanesWithoutAnAttackTarget()
    {
        var dragon = StartP6Healer("SCH");
        owned.TryBind(dragon, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "touchdown-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("touchdown-combat"), Is.True);
        AdvanceP6Pet(2.6);
        SetP6Clock(144.5f);
        dragon.SetTargetable(false);
        source.SetPosition(new Vector3(8, 0, -9));
        var refill = PrepareP6Support();
        Assert.That(refill?.Cast.ActionId, Is.EqualTo(166u));
        Assert.That(BeginP6Support(refill!) && ReleaseP6Support(refill!), Is.True);
        AdvanceP6Pet(.9);
        var soil = PrepareP6Support();
        Assert.That(soil?.Cast.ActionId, Is.EqualTo(188u));
        Assert.That(BeginP6Support(soil!) && ReleaseP6Support(soil!), Is.True);
        AdvanceP6Pet(2);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(source.FindStatus(299, source.GameObjectId), Is.Not.Null);
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source, bridge), Is.EqualTo(1));
        source.SetPosition(new Vector3(6.8f, 0, -19.5f));
        var patients = new[] { game.World.Party.Get(PartyRole.CasterDps)!, game.World.Party.Get(PartyRole.PhysRangedDps)! };
        foreach (var patient in patients)
        {
            patient.SetPosition(new Vector3(-6.8f, 0, -19.5f));
            fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = 15663;
        }
        SetP6Clock(154f);
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId, Is.EqualTo(3583u));
        Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(patients.All(m => m.Health > 23000), Is.True);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(1));
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source, bridge), Is.Zero);
    }

    [TestCase(87f, 1)]
    [TestCase(100f, 2)]
    [TestCase(81f, 0)]
    public void TouchdownRecoveryReservesOnlyTheSpendsTheNextRefillCannotCover(float refillTime, int stacks)
    {
        var dragon = StartP6Healer("SCH");
        owned.TryBind(dragon, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "landing-in-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("landing-in-combat"), Is.True);
        AdvanceP6Pet(2.6);
        SetP6Clock(refillTime);
        Assert.That(bridge.Press("AETHERFLOW", "landing-refill", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("landing-refill"), Is.True);
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source, bridge), Is.EqualTo(stacks));
    }

    [TestCase(true)] [TestCase(false)]
    public void WrothGroundBellRetriesWhileWalkingAndExpiresAtItsOriginalDeadline(bool reachesParty)
    {
        StartP6Healer("WHM");
        source.SetPosition(new Vector3(70, 0, 0));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(25862));
        var bell = P6Fight.PlannedP6Support(game.World, source, out _).Single(e => e.Action == 25862);
        Assert.That(bell.SubmittedAt, Is.Null);
        SetP6Clock(reachesParty ? 72.7f : 73.1f);
        if (reachesParty) source.SetPosition(new Vector3(33, 0, 0));
        var support = PrepareP6Support();
        if (!reachesParty)
        {
            Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
            Assert.That(support?.Cast.ActionId, Is.Not.EqualTo(25862));
            Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
            return;
        }
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(support!) && ReleaseP6Support(support!), Is.True);
        var effect = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 25862).Effect;
        var rule = CombatGroundEffectRules.Embedded.Placement("WHM", 25862, 90)!;
        Assert.That(Vector3.Distance(source.Proxy!.Position, effect.Position), Is.LessThanOrEqualTo(rule.PlacementRange));
        Assert.That(P6Fight.CurrentP6SupportPath(game.World).All(point =>
            Vector3.Distance(game.World.Coordinates.ToGlobal(point), effect.Position) + 2 <= rule.HealingRadius), Is.True);
    }

    [TestCase(1, false)] [TestCase(2, true)]
    public void WrothCriticalIndomUsesThePlannedGroupHealForMultipleInjuredSeats(int injured, bool ready)
    {
        StartP6Healer("SCH");
        PrimeP6Weave();
        AdvanceP6Pet(1.8);
        Assert.That(bridge.Press("AETHERFLOW", "wroth-group-refill", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("wroth-group-refill"), Is.True);
        AdvanceP6Pet(.9);
        SetP6Clock(79.4f);
        var entry = P6Fight.PlannedP6Support(game.World, source, out var now).Single(e => e.Action == 3583);
        foreach (var member in game.World.Party.ActiveMembers().Take(injured))
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 4;
        var result = P6Fight.EvaluateP6Support(game.World, source, bridge, entry, now, out var reason);
        Assert.That(result, Is.EqualTo(ready ? DragonsongFight.P6SupportReadiness.Ready : DragonsongFight.P6SupportReadiness.Waiting), reason);
        if (ready)
        {
            var heal = PrepareP6Support();
            Assert.That(heal?.Cast.ActionId, Is.EqualTo(3583));
            Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
            Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        }
    }

    private int weaveSequence;
    [TestCase(true, true, true, 25866u, 2)]
    [TestCase(true, false, true, 25866u, 1)]
    [TestCase(true, true, false, 25866u, 1)]
    [TestCase(false, true, true, 25866u, 1)]
    [TestCase(true, true, true, 25865u, 1)]
    public void P6HealerAreaDeliversOriginalSkillToEligibleDragons(bool selected, bool near, bool targetable, uint action, int count)
    {
        var first = StartP6Healer("SCH");
        P6Fight.SourceOwnsP1Support = selected;
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.HraesvelgrP6, Level: 90, Targetable: targetable))!;
        fake.Frame(.05f, game.Tick);
        source.SetPosition(Vector3.Zero);
        first.SetPosition(new Vector3(3, 0, 0));
        second.SetPosition(new Vector3(near ? -3 : -100, 0, 0));
        var before = new[] { first.Health, second.Health, boss.Health };
        var skill = bridge.Actions(action).Single(a => a.ActionId == action);
        Assert.That(runtime.BuildModelPlan(source, first, bridge, skill, false, out var cast), Is.True);
        var support = new DsrNpcSupportPlan(first, cast!);
        Assert.That(BeginP6Support(support), Is.True);
        if (skill.CastSeconds > 0) AdvanceP6Pet(skill.CastSeconds);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(2);
        var firstDamage = before[0] - first.Health;
        var secondDamage = before[1] - second.Health;
        TestContext.Out.WriteLine($"action={action} firstDamage={firstDamage} secondDamage={secondDamage}");
        Assert.That(firstDamage, Is.Positive);
        Assert.That(secondDamage, count == 2 ? Is.Positive : Is.Zero);
        Assert.That(boss.Health, Is.EqualTo(before[2]));
    }

    [TestCase(0f, true, 117u)]
    [TestCase(80f, true, 110u)]
    [TestCase(0f, false, 110u)]
    public void TwinBardUsesTheSharedChargeOnlyInsideBothHitboxes(float spacing, bool targetable, uint expected)
    {
        var first = StartP6Healer("BRD");
        P6Fight.SourceOwnsP1Support = true;
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.HraesvelgrP6, Level: 90, Targetable: targetable))!;
        fake.Frame(.05f, game.Tick);
        source.SetPosition(Vector3.Zero);
        first.SetPosition(Vector3.Zero);
        second.SetPosition(new Vector3(spacing, 0, 0));
        Assert.That(owned.TryBind(first, out var enemy), Is.True);
        Assert.That(bridge.Press("BURST_SHOT", "bard-weave", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("bard-weave"), Is.True);
        AdvanceP6Pet(.8);
        var original = bridge.Actions(110).Single(a => a.ActionId == 110);
        var data = CombatJobNativeData.LoadEmbedded();
        var selected = runtime.P6TwoTargetAction(source, first, bridge, original, data.Action, _ => false);
        Assert.That(selected?.ActionId, Is.EqualTo(expected));
        Assert.That(selected!.CooldownKey, Is.EqualTo(original.CooldownKey));
        Assert.That(runtime.P6TwoTargetAction(source, first, bridge, original, data.Action, _ => true), Is.EqualTo(original));
    }

    private void PrimeP6Weave()
    {
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        var sequence = "p6-weave-gcd-" + ++weaveSequence;
        Assert.That(bridge.Press(source.ClassJob == 24 ? "DIA" : "RUIN_II", sequence, [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput(sequence), Is.True);
        AdvanceP6Pet(.8);
    }
    private void SetP6Clock(float time)
    { DragonsongFight.Clock(game.World, time); game.Events.Tick(0); }
    private void OpenP6AkhMorn(SimEnemy dragon, float? remaining = null)
    {
        dragon.Casting.NativeCast(27974, ActionType.Action, 0, remaining ?? 75.81f - P6Fight.LogTime(game.World)!.Value, false);
        dragon.Casting.BeginActionExecution(Guid.NewGuid());
    }
    private DsrNpcSupportPlan? PrepareP6Support()
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        resolver.SupportEnabled = true;
        var prepared = resolver.TryPrepareSupport(game.World, source, preset!, out var support);
        resolver.SupportEnabled = false;
        return prepared ? support : null;
    }
    private bool BeginP6Support(DsrNpcSupportPlan support)
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        return resolver.BeginPrepared(game.World, source, preset!, support.Cast);
    }
    private bool ReleaseP6Support(DsrNpcSupportPlan support)
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        return resolver.ResolveSupportPrepared(game.World, source, support.Target, preset!, Guid.NewGuid(), support.Cast);
    }
    private void PrepareP6Eos()
    {
        Assert.That(bridge.Press("SUMMON_EOS", "p6-eos", [actor], true, true), Is.True);
        AdvanceP6Pet(3);
        Assert.That(bridge.CompleteInput("p6-eos"), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Summons.Single().PetRow, Is.EqualTo(6));
        Assert.That(bridge.Summons.Single().State, Is.EqualTo("ready"));
    }
    private void AdvanceP6Pet(double seconds)
    {
        while (seconds > .000001)
        {
            var delta = Math.Min(.05, seconds);
            fake.Frame((float)delta, game.Tick);
            bridge.Advance(delta);
            ((Dictionary<CombatJobModelBridge, double>)typeof(ClientCombatRuntime).GetField("incomingModelWorldTimes", Private)!.GetValue(runtime)!)[bridge] = game.World.Events.Elapsed;
            typeof(ClientCombatRuntime).GetField("previousModelTime", Private)!.SetValue(runtime, (double)game.World.Events.Elapsed);
            seconds -= delta;
        }
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [TestCase(false)] [TestCase(true)]
    public void P6HealerSelectedStandaloneAndContinuousWrothUseTheSameBellPolicy(bool continuous)
    {
        var block = new DragonsongP6WrothFlamesScenario();
        Start("WHM", scenarioOverride: continuous ? new DragonsongRun([block]) : block);
        Assert.That(P6Fight.Phase, Is.EqualTo("P6"));
        P6Fight.SourceOwnsActions = true;
        P6Fight.SourceOwnsP6Healing = true;
        // Start's common fixture intentionally passes SelectedAi=null; invoke the actual existing strategy explicitly.
        ((AnoMech.Core.Game.Ai.IScenarioAi<DragonsongP6State>)block.AiStrats[0]).Run(block.CurrentState, game.World);
        var dragon = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6);
        Assert.That(P6Fight.CurrentP6SupportPath(game.World).Count, Is.EqualTo(4));
        var soil = CombatGroundEffectRules.Embedded.Placement("SCH", 188, 90)!;
        Assert.That(P6Fight.TryP6GroundPosition(game.World, source, soil, out var point), Is.True);
        Assert.That(P6Fight.CurrentP6SupportPath(game.World).All(p => Vector3.Distance(game.World.Coordinates.ToGlobal(p), point) + 2 <= soil.HealingRadius), Is.True);
        PrimeP6Weave();
        SetP6Clock(72.3f);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.EqualTo(25862));
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void P6HealerPolicyDoesNotSelectBellForOtherPresetLevels(int level)
    {
        var dragon = StartP6Healer("WHM");
        OpenP6AkhMorn(dragon);
        NpcCombatPresets.TryGet(source.ClassJob, out var baseline);
        var preset = baseline! with { Profile = baseline.Profile with { Level = level } };
        resolver.SupportEnabled = true;
        resolver.TryPrepareSupport(game.World, source, preset, out var support);
        resolver.SupportEnabled = false;
        Assert.That(support?.Cast.ActionId, Is.Not.EqualTo(25862));
    }

    [Test]
    public void P6HealerBellUsesItsAcceptedGroundPointWhileMovingAndOriginalIncomingHealing()
    {
        var dragon = StartP6Healer("WHM");
        var origin = source.Proxy!.Position;
        source.MoveTo(new Vector3(5, 0, 0));
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(support!.Cast.CastSeconds, Is.Zero);
        Assert.That(support.Cast.SourceOwnedAbility, Is.True);
        Assert.That(BeginP6Support(support), Is.True);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
        source.SetPosition(new Vector3(1, 0, 0));
        Assert.That(ReleaseP6Support(support), Is.True);
        var packet = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 25862).Effect;
        Assert.That(packet.Position, Is.EqualTo(origin));
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        AdvanceP6Pet(1);
        foreach (var member in game.World.Party.AllMembers()) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health /= 2;
        EnableEncounterFeedback();
        var before = recipient.Health;
        EncounterHit(1000, 0, source);
        FeedbackFrames(.2);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(4));
        Assert.That(recipient.Health, Is.GreaterThan(before));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 25863), Is.EqualTo(1));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(25862));
    }

    [TestCase("unselected")]
    [TestCase("unowned")]
    [TestCase("foreign-phase")]
    [TestCase("duplicate-caster")]
    public void P6HealerPlanNeedsTheSelectedOriginalDragonAndPhase(string failure)
    {
        var dragon = StartP6Healer("WHM");
        if (failure == "unselected") P6Fight.SourceOwnsP6Healing = false;
        if (failure == "unowned") P6Fight.SourceOwnsActions = false;
        if (failure == "foreign-phase") game.World.Numbers = DragonsongNumbers.For("P5", P6Fight);
        if (failure == "duplicate-caster")
        {
            game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.NidhoggP6, Level: 90, Targetable: true));
            fake.Frame(.05f, game.Tick);
        }
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(25862));
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
    }

    [TestCase("cancel")]
    [TestCase("replacement")]
    [TestCase("phase")]
    [TestCase("context")]
    [TestCase("unselected")]
    [TestCase("death")]
    public void P6HealerPreparedBellCannotOutliveItsPlanOrOwner(string failure)
    {
        var dragon = StartP6Healer("WHM");
        OpenP6AkhMorn(dragon);
        var support = PrepareP6Support()!;
        Assert.That(support.Cast.ActionId, Is.EqualTo(25862));
        Assert.That(BeginP6Support(support), Is.True);
        if (failure == "cancel") dragon.Casting.Cancel(CastCancelReason.Interrupted);
        if (failure == "replacement") OpenP6AkhMorn(dragon);
        if (failure == "phase") game.World.Numbers = DragonsongNumbers.For("P6", P6Fight);
        if (failure == "context") game.World.SetDamageContext("new-p6-attempt");
        if (failure == "unselected") P6Fight.SourceOwnsP6Healing = false;
        if (failure == "death")
        {
            game.GodMode = false;
            var life = source.LifeRevision;
            Assert.That(source.Die(27974, "P6 healer source-life fixture"), Is.True);
            Assert.That(source.Dead, Is.True);
            Assert.That(source.LifeRevision, Is.GreaterThan(life));
        }
        Assert.That(ReleaseP6Support(support), Is.False);
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
        Assert.That(bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c =>
            c.GetProperty("key").GetString() == "cd_LITURGY_OF_THE_BELL").GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 25862), Is.False);
    }

    [Test]
    public void P6HealerCriticalTargetPrecedesBellAndOffensiveBuffs()
    {
        var dragon = StartP6Healer("WHM");
        OpenP6AkhMorn(dragon);
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / 4;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(140));
        Assert.That(support!.Target, Is.SameAs(recipient));
    }

    [Test]
    public void P6HealerSourceLockPreventsBellWithoutQueryingOrSpending()
    {
        var dragon = StartP6Healer("WHM");
        OpenP6AkhMorn(dragon);
        Assert.That(bridge.Press("LUCID_DREAMING", "p6-lock", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("p6-lock"), Is.True);
        var revision = engine.DispatchRevision;
        Assert.That(PrepareP6Support(), Is.Null);
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision));
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
    }

    [Test]
    public void P6HealerBellRequiresItsNativePlacementReceipt()
    {
        var dragon = StartP6Healer("WHM");
        OpenP6AkhMorn(dragon);
        var support = PrepareP6Support()!;
        Assert.That(BeginP6Support(support), Is.True);
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.ActionEffectReceipt = (_, _) => 0;
        Assert.That(ReleaseP6Support(support), Is.False);
        Assert.That(bridge.Faulted, Is.True);
        Assert.That(bridge.GroundEffectReason, Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 25863), Is.False);
    }

    [Test]
    public void P6HealerSeraphWaitsForOriginalEosReadinessWithoutCompletingItsPlan()
    {
        StartP6Healer("SCH");
        SetP6Clock(64.5f);
        var summon = PrepareP6Support()!;
        Assert.That(summon.Cast.ActionId, Is.EqualTo(17215));
        Assert.That(BeginP6Support(summon), Is.True);
        SetP6Clock(65.3f);
        Assert.That(P6Fight.PlannedP6Support(game.World, source, out _).Single(e => e.Action == 16545).State,
            Is.EqualTo(DragonsongFight.P6SupportState.Planned));
        Assert.That(bridge.Summons.Any(p => p.PetRow == 6 && p.State == "ready"), Is.False);
        resolver.CancelPrepared(source, summon.Cast);
        Assert.That(bridge.Resource("SERAPH_SUMMON_TIMER"), Is.Zero);
    }

    [Test]
    public void P6HealerMissingGroundPlanMarksTheAbilityMissedWithoutSpendingOrWaiting()
    {
        StartP6Healer("WHM");
        game.World.SetDamageContext("ground-path-retired");
        var bell = P6Fight.PlannedP6Support(game.World, source, out _).Single(e => e.Action == 25862);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.Not.EqualTo(25862));
        Assert.That(bridge.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
        Assert.That(bell.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
        Assert.That(P6Fight.P6CoreCoverageMissing(game.World), Is.True);
    }

    [TestCase(4f, false)]
    [TestCase(28.88f, true)]
    [TestCase(37.11f, true)]
    public void P6HealerWrothReservesTheActualRefillWhenItsNextChargeMissesSoil(float refillAt, bool mustReserve)
    {
        StartP6Healer("SCH");
        SetP6Clock(refillAt);
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "wroth-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("wroth-combat"), Is.True);
        AdvanceP6Pet(2.6);
        SetP6Clock(refillAt);
        Assert.That(bridge.Press("AETHERFLOW", "wroth-refill", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("wroth-refill"), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(3));
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source, bridge), Is.EqualTo(mustReserve ? 2 : 0));
        var hold = typeof(ClientCombatRuntime).GetMethod("HoldsFinalSoilStack", Private)!;
        Assert.That(hold.Invoke(runtime, [source, bridge]), Is.EqualTo(mustReserve && P6Fight.LogTime(game.World) <= DragonsongP6State.AkhAfah1At));
        Assert.That(bridge.Press("ENERGY_DRAIN", "wroth-spare", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("wroth-spare"), Is.True);
        AdvanceP6Pet(.8);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(typeof(ClientCombatRuntime).GetMethod("HoldsFinalSoilStack", Private)!.Invoke(runtime, [source, bridge]), Is.EqualTo(mustReserve));
    }

    [Test]
    public void P6HealerReserveUsesOnlyTwoActualAetherflowStacksBeforeAnyCast()
    {
        StartP6Healer("SCH");
        SetP6Clock(62);
        PrepareP6Eos();
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("RUIN_II", "p6-enter-combat", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("p6-enter-combat"), Is.True);
        AdvanceP6Pet(2.6);
        Assert.That(bridge.Press("AETHERFLOW", "p6-real-flow", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("p6-real-flow"), Is.True);
        AdvanceP6Pet(1);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(3));
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source), Is.EqualTo(2));
        bool Holds() => (bool)typeof(ClientCombatRuntime).GetMethod("HoldsFinalSoilStack", Private)!.Invoke(runtime, [source, bridge])!;
        Assert.That(Holds(), Is.False, "The third real stack remains available for output");
        Assert.That(bridge.Press("ENERGY_DRAIN", "p6-spare-flow", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("p6-spare-flow"), Is.True);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2));
        Assert.That(Holds(), Is.True);
        SetP6Clock(81);
        Assert.That(P6Fight.P6ReservedAetherflow(game.World, source), Is.Zero);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.EqualTo(2), "Plan expiry cannot fabricate or spend source resources");
    }

    [TestCase("DNC", 16012)] [TestCase("BRD", 7405)] [TestCase("MCH", 16889)]
    public void WrothPhysicalRangedDefenseCanTakeTheFreeInputBeforeTheNextWeaponskill(string job, int action)
    {
        StartP6Healer(job, sourceRole: PartyRole.PhysRangedDps);
        SetP6Clock(73.42f);
        var entry = P6Fight.PlannedP6Support(game.World, source, out var now).Single(e => e.Action == action);
        var admit = typeof(ClientCombatRuntime).GetMethod("CanSubmitP6Support", Private)!;
        Assert.That(admit.Invoke(runtime, [P6Fight, entry, 0d, now]), Is.True);
        Assert.That(P6Fight.EvaluateP6Support(game.World, source, bridge, entry, now, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Ready));
        var hits = DragonsongFight.P6AkhMornSnapshots();
        Assert.That(entry.Step.Until + .8f, Is.LessThan(hits[0]));
        Assert.That(entry.Step.From + 15f, Is.GreaterThan(hits[^1]));
    }

    [Test]
    public void StationaryRedMageCanWeaveBarrierAfterAddleBeforeStartingAnotherCast()
    {
        StartP6Healer("RDM", sourceRole: PartyRole.CasterDps);
        SetP6Clock(72.45f);
        var entries = P6Fight.PlannedP6Support(game.World, source, out var now);
        var barrier = entries.Single(e => e.Action == 25857);
        Assert.That(entries.First(e => e.Action is 7560 or 25857).Action, Is.EqualTo(7560));
        var admit = typeof(ClientCombatRuntime).GetMethod("CanSubmitP6Support", Private)!;
        Assert.That(admit.Invoke(runtime, [P6Fight, barrier, 0d, now]), Is.True);
        Assert.That(P6Fight.EvaluateP6Support(game.World, source, bridge, barrier, now, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Ready));
        var hits = DragonsongFight.P6AkhMornSnapshots();
        Assert.That(barrier.Step.Until, Is.LessThan(hits[0]));
        Assert.That(barrier.Step.From + 10f, Is.GreaterThan(hits[^1]));
    }

    [TestCase("RPR")] [TestCase("NIN")]
    public void WrothFeintCoversFourSnapshotsAndCanTakeAReadyGcd(string job)
    {
        StartP6Healer(job, sourceRole: PartyRole.MeleeDpsB);
        SetP6Clock(72.6f);
        var entry = P6Fight.PlannedP6Support(game.World, source, out var now).Single(e => e.Action == 7549);
        var snapshots = DragonsongFight.P6AkhMornSnapshots();
        Assert.That(snapshots, Has.Count.EqualTo(4));
        Assert.That(entry.Step.Until + .537f, Is.LessThan(snapshots[0]));
        Assert.That(entry.Step.From + .537f + 10, Is.GreaterThan(snapshots[^1]));
        var admission = typeof(ClientCombatRuntime).GetMethod("CanSubmitP6Support", Private)!;
        Assert.That(admission.Invoke(runtime, [P6Fight, entry, 0d, entry.Step.From]), Is.EqualTo(false));
        Assert.That(admission.Invoke(runtime, [P6Fight, entry, 0d, now]), Is.EqualTo(true));
        Assert.That(P6Fight.EvaluateP6Support(game.World, source, bridge, entry, now, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Ready));
        if (job == "NIN")
        {
            Assert.That(bridge.Press("TEN", "first-mudra", [actor], true, true), Is.True, bridge.Failure);
            Assert.That(bridge.CompleteInput("first-mudra"), Is.True);
            Assert.That(bridge.Resource("MUDRA"), Is.GreaterThan(0));
            Assert.That(P6Fight.EvaluateP6Support(game.World, source, bridge, entry, now, out _), Is.EqualTo(DragonsongFight.P6SupportReadiness.Waiting));
        }
    }

    [TestCase(.81, 66f, 67f, 70f, true)]
    [TestCase(0, 66f, 67f, 70f, false)]
    [TestCase(.6, 68f, 67f, 70f, false)]
    [TestCase(.6, 69.3f, 67f, 70f, true)]
    [TestCase(0, 69.3f, 67f, 70f, false)]
    [TestCase(double.NaN, 69.3f, 67f, 70f, false)]
    public void P6HealerWeaveAdmissionLeavesReadyGcdsToOutputUntilTheDeadline(double remaining, float now, float preferred, float until, bool expected)
        => Assert.That(ClientCombatRuntime.CanWeaveP6Support(remaining, now, preferred, until), Is.EqualTo(expected));

    [Test]
    public void P6HealerOrdinaryDamageDoesNotReplaceOutputWithAGcdHealBeforeThePlannedHits()
    {
        StartP6Healer("WHM");
        SetP6Clock(63);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>().Where(b => b.ClassJob == 28)) bot.AiEnabled = true;
        foreach (var member in game.World.Party.AllMembers()) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 65 / 100;
        Assert.That(PrepareP6Support(), Is.Null, "The ability plan is still viable; GCD healing is not yet required");
        owned.TryBind(boss, out var enemy);
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var next = (CombatJobModelAction?)typeof(ClientCombatRuntime).GetMethod("SelectNpcOffense", Private)!.Invoke(runtime, [source, preset, bridge, enemy, false]);
        Assert.That(next, Is.Not.Null, "An output action remains available; no idle wait for a planned weave");
    }

    [Test]
    public void P6HealerMissedCoverageAllowsOriginalGcdHealingFallback()
    {
        StartP6Healer("WHM");
        AdvanceP6Pet(1.8);
        SetP6Clock(79.3f);
        foreach (var member in game.World.Party.AllMembers()) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 55 / 100;
        var support = PrepareP6Support();
        Assert.That(support, Is.Not.Null);
        Assert.That(bridge.Actions(support!.Cast.ActionId).Single(a => a.ActionId == support.Cast.ActionId).Kind, Is.EqualTo("spell"));
        Assert.That(support.Cast.SourceOwnedAbility, Is.False);
    }

    [Test]
    public void WrothSeraphProtectsTheWestStackAfterCrossingFromTheEastWing()
    {
        StartP6Healer("SCH");
        SetP6Clock(62);
        PrepareP6Eos();
        PrimeP6Weave();
        Vector3[] route = [new(-18,0,5), new(-10.5f,0,5), new(-10.5f,0,12.5f), new(-3,0,12.5f)];
        P6Fight.BindP6SupportPath(game.World, route);
        source.SetPosition(new Vector3(9.6f,0,-6.9f));
        SetP6Clock(63.8f);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(16545));
        source.SetPosition(new Vector3(0,0,-3));
        SetP6Clock(66.4f);
        var summon = PrepareP6Support();
        Assert.That(summon?.Cast.ActionId, Is.EqualTo(16545));
        Assert.That(BeginP6Support(summon!) && ReleaseP6Support(summon!), Is.True);
        AdvanceP6Pet(2.6);
        foreach (var member in game.World.Party.ActiveMembers())
        {
            member.SetPosition(route[0]);
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 4 / 5;
        }
        SetP6Clock(75.05f);
        var heal = PrepareP6Support();
        Assert.That(heal?.Cast.ActionId, Is.EqualTo(16546));
        Assert.That(BeginP6Support(heal!) && ReleaseP6Support(heal!), Is.True);
        AdvanceP6Pet(2.6);
        Assert.That(game.World.Party.ActiveMembers().All(m => m.FindStatus(1917,source.GameObjectId) != null), Is.True);
    }

    [TestCase(63.4f, true)]
    [TestCase(68.6f, false)]
    public void WrothSeraphProtectsThePartyWhenTheScholarGcdDrifts(float summonAt, bool earlyWeave)
    {
        StartP6Healer("SCH");
        SetP6Clock(62);
        PrepareP6Eos();
        game.GodMode = false;
        if (earlyWeave) PrimeP6Weave();
        SetP6Clock(summonAt);
        var summon = PrepareP6Support();
        Assert.That(summon?.Cast.ActionId, Is.EqualTo(16545));
        Assert.That(BeginP6Support(summon!), Is.True);
        Assert.That(ReleaseP6Support(summon!), Is.True);
        AdvanceP6Pet(2.6);
        SetP6Clock(75.05f);
        foreach (var member in game.World.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 4 / 5;
        var first = PrepareP6Support();
        Assert.That(first?.Cast.ActionId, Is.EqualTo(16546));
        Assert.That(BeginP6Support(first!), Is.True);
        Assert.That(ReleaseP6Support(first!), Is.True);
        AdvanceP6Pet(3.1);
        Assert.That(game.World.Party.ActiveMembers().All(m => m.FindStatus(1917, source.GameObjectId) != null), Is.True);
        SetP6Clock(78.5f);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(16546));
        foreach (var member in game.World.Party.ActiveMembers())
        {
            Assert.That(owned.TryBind(member, out var target), Is.True);
            var shield = owned.ExactShieldHp(target!);
            Assert.That(shield, Is.Positive);
            Assert.That(owned.TryPrepareShield(target!, shield, shield, out var absorbed, out var why), Is.True, why);
            Assert.That(owned.ConsumeShield(Guid.NewGuid(), absorbed!, out why), Is.True, why);
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 4;
        }
        var second = PrepareP6Support();
        Assert.That(second?.Cast.ActionId, Is.EqualTo(16546));
        Assert.That(BeginP6Support(second!), Is.True);
        Assert.That(ReleaseP6Support(second!), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(game.World.Party.ActiveMembers().All(m => m.Health > m.MaxHealth / 4 &&
            m.FindStatus(1917, source.GameObjectId) != null), Is.True);
    }

    [Test]
    public void P6HealerSeraphAndConsolationUseTheConfirmedPetAndOriginalChargesWhileMoving()
    {
        var dragon = StartP6Healer("SCH");
        SetP6Clock(62);
        PrepareP6Eos();
        PrimeP6Weave();
        SetP6Clock(67.3f);
        source.MoveTo(new Vector3(5, 0, 0));
        var summon = PrepareP6Support()!;
        Assert.That(summon.Cast.ActionId, Is.EqualTo(16545));
        Assert.That(BeginP6Support(summon), Is.True);
        Assert.That(ReleaseP6Support(summon), Is.True);
        AdvanceP6Pet(1);
        var pet = bridge.Summons.Single();
        Assert.That(pet.PetRow, Is.EqualTo(15));
        Assert.That(pet.State, Is.EqualTo("ready"));
        AdvanceP6Pet(1);
        PrimeP6Weave();
        SetP6Clock(73.3f);
        var backup = PrepareP6Support()!;
        Assert.That(backup.Cast.ActionId, Is.EqualTo(25868), "No assigned WHM is active in this isolated SCH fixture");
        Assert.That(BeginP6Support(backup), Is.True);
        Assert.That(ReleaseP6Support(backup), Is.True);
        AdvanceP6Pet(.8);
        var command = PrepareP6Support()!;
        Assert.That(command.Cast.ActionId, Is.EqualTo(16546));
        Assert.That(command.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(command), Is.True);
        Assert.That(ReleaseP6Support(command), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 16546), Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 16547).Source, Is.EqualTo(pet.Pawn!.EntityId));
        Assert.That(bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_CONSOLATION_INTERNAL").GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(16546));
        PrimeP6Weave();
        SetP6Clock(77.7f);
        game.GodMode = false;
        foreach (var member in game.World.Party.AllMembers())
        {
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 2;
            Assert.That(owned.TryBind(member, out var target), Is.True);
            var shield = JsonSerializer.SerializeToElement(owned.CaptureExactShields()).EnumerateArray()
                .Where(entry => entry.GetProperty("TargetEntityId").GetUInt32() == target!.EntityId)
                .Aggregate(0u, (total, entry) => total + entry.GetProperty("RemainingHp").GetUInt32());
            Assert.That(shield, Is.Positive);
            Assert.That(owned.TryPrepareShield(target!, shield, shield + 1000, out var absorption, out var reason), Is.True, reason);
            Assert.That(absorption!.Preview.Absorbed, Is.EqualTo(shield));
            Assert.That(owned.ConsumeShield(Guid.NewGuid(), absorption!, out reason), Is.True, reason);
            Assert.That(member.FindStatus(1917, source.GameObjectId), Is.Null);
        }
        var recovery = PrepareP6Support()!;
        Assert.That(recovery.Cast.ActionId, Is.EqualTo(16546));
        Assert.That(BeginP6Support(recovery), Is.True);
        Assert.That(ReleaseP6Support(recovery), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(bridge.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_CONSOLATION_INTERNAL").GetProperty("stacks").GetInt32(), Is.Zero);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(16546));
    }
    [TestCase(2f, true)]
    [TestCase(20f, false)]
    public void SecondAfahScholarCoversThePlayersExpiringShieldBeforeTheStack(float duration, bool needsHeal)
    {
        Start("SCH", sourceRole: PartyRole.ShieldHealer, numericalBarriers: true);
        game.World.Numbers = DragonsongNumbers.For("P6");
        P6Fight.SourceOwnsActions = true;
        P6Fight.SourceOwnsP6Healing = true;
        PrepareP6Eos();
        var party = game.World.Party.ActiveMembers().Select(m => { owned.TryBind(m, out var t); return t!; }).ToArray();
        Assert.That(bridge.Press("SUMMON_SERAPH", "seraph-afah", [actor], true, true, party), Is.True);
        Assert.That(bridge.CompleteInput("seraph-afah"), Is.True);
        AdvanceP6Pet(1.2);
        Assert.That(bridge.Press("CONSOLATION", "veil-afah", [actor], true, true, party), Is.True);
        Assert.That(bridge.CompleteInput("veil-afah"), Is.True);
        AdvanceP6Pet(31 - duration);
        SetP6Clock(100f);
        var player = game.World.Party.Player!;
        foreach (var member in new SimCharacter[] { player, source })
        {
            var proxy = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            proxy.MaxHealth = 59437;
            proxy.Health = needsHeal ? 28658u : 43000u;
            Assert.That(owned.TryBind(member, out var target), Is.True);
            Assert.That(member.FindStatus(1917, source.GameObjectId), Is.Not.Null);
            Assert.That(owned.ExactShieldHp(target!, game.World.Events.Elapsed + 7) > 0, Is.EqualTo(!needsHeal));
        }
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId == 186, Is.EqualTo(needsHeal));
        if (!needsHeal) return;
        Assert.That(BeginP6Support(support!), Is.True);
        AdvanceP6Pet(support!.Cast.CastSeconds + .05);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(1.4);
        Assert.That(player.Health + (long)player.ConfirmedShieldHp, Is.GreaterThan(33289));
        Assert.That(player.Health, Is.GreaterThan(28658));
        Assert.That(P6Fight.LogTime(game.World), Is.LessThan(DragonsongP6State.AkhAfah2At));
    }
}
