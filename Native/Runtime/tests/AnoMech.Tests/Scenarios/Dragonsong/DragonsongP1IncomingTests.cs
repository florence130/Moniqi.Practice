using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP1IncomingTests
{
    [Test]
    public void ManualSwapDiscardsOldProvokeAndKeepsHeelUntilSnapshot()
    {
        using var f = new Fixture(mainTankJob: 19, party: new LocalPartyProvider { RoleOverride = PartyRole.OffTank });
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var boss = f.Sword;
        var main = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        main.AiEnabled = true;
        DragonsongFight.Plan(world, .1f, PartyRole.MainTank, DragonsongFight.Move.Provoke, () => boss);
        fight.OnPlayerAction(new(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 7533, boss.GameObjectId.Id), world);
        Assert.That(fight.Holder(boss), Is.SameAs(f.Game.Player));
        DragonsongFight.PlanHeel(world, 0, () => boss, true);
        var pressed = new List<float>();
        var start = world.Events.Elapsed;
        for (int i = 0; i < 125; ++i)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (actor, move, enemy, _) =>
            {
                if (move == DragonsongFight.Move.Provoke) pressed.Add(world.Events.Elapsed - start);
                fight.ConfirmPlannedAction(actor, move, enemy, world.Events.Elapsed);
                return true;
            });
            if (world.Events.Elapsed - start < 3.7f) Assert.That(fight.Holder(boss), Is.SameAs(f.Game.Player));
        }
        Assert.That(pressed, Has.Count.EqualTo(1));
        Assert.That(pressed[0], Is.InRange(4f, 6f));
        Assert.That(fight.Holder(boss), Is.SameAs(main));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void P2StagesMainNorthAndRequestsOneOpeningProvoke(bool fullOpening)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var main = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var off = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        main.AiEnabled = off.AiEnabled = true;
        main.StopMoving();
        off.StopMoving();
        main.SetPosition(new System.Numerics.Vector3(0, 0, 2.7f));
        off.SetPosition(new System.Numerics.Vector3(0, 0, -3));
        var phase = new DragonsongP2StrengthOfTheWardScenario { FromIntermission = fullOpening };
        phase.Run(world, 0);
        var requests = new List<SimPartyNpc>();
        for (int i = 0; i < 60; ++i)
        {
            world.Events.Tick(.05f);
            world.Tick(.05f);
            phase.StageOpening(0);
            fight.PressDue(world, _ => true, (actor, move, enemy, _) =>
            {
                if (move != DragonsongFight.Move.Provoke) return false;
                Assert.That(enemy?.BNpcBaseId, Is.EqualTo(BNpcBaseId.KingThordan));
                requests.Add(actor);
                fight.ConfirmPlannedAction(actor, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(requests, Is.EqualTo(new[] { main }));
        Assert.That(main.Position.Z, Is.LessThan(-2.5f));
        Assert.That(off.Position.Z, Is.GreaterThan(2.5f));
    }

    [Test]
    public void ShirkTransfersEachKnightsOwnBalanceAndCannotForceALargeLeadToSwap()
    {
        using var f = new Fixture(mainTankJob: 19);
        var world = f.Game.World;
        var axe = world.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.SerGrinnaux);
        var sword = f.Sword;
        var main = f.Game.Player!;
        var off = world.Party.Get(PartyRole.OffTank)!;
        var threat = world.SimEvents.Threat;
        world.SetDamageContext("opening", "knights");
        main.AddStatus(79, 0, sourceObject: main.GameObjectId);
        sword.ApplyDamage(1000, 9, source: main);
        axe.ApplyDamage(1000, 9, source: main);
        sword.ApplyDamage(900, 9, source: off);
        axe.ApplyDamage(100, 9, source: off);
        var original = threat.Amount(sword, main);
        Assert.That(original, Is.Positive);
        world.SetDamageContext("next block", "knights");
        Assert.That(threat.Amount(sword, main), Is.EqualTo(original));
        threat.Shirk(world, main, main);
        threat.Shirk(world, main, sword);
        Assert.That(threat.Amount(sword, main), Is.EqualTo(original));
        threat.Shirk(world, main, off);
        Assert.That(threat.Amount(sword, main), Is.EqualTo(original * .75m));
        Assert.That(PartyEnmity.Seats(world, sword)[0], Is.EqualTo((byte)PartyRole.OffTank));
        Assert.That(PartyEnmity.Seats(world, axe)[0], Is.EqualTo((byte)PartyRole.MainTank));
        DragonsongFight.Of(world)!.Provoke(sword, main);
        Assert.That(threat.Amount(sword, main), Is.GreaterThan(threat.Amount(sword, off)));
        Assert.That(PartyEnmity.Seats(world, sword)[0], Is.EqualTo((byte)PartyRole.MainTank));
        main.Die(0);
        Assert.That(threat.Amount(sword, main), Is.Zero);
        world.SetDamageContext("next");
        Assert.That(threat.Amount(sword, off), Is.Zero);
    }

    [Test]
    public void PartyEnmityFollowsEachKnightAndNeverAssignsATank()
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        var axe = world.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.SerGrinnaux);
        var sword = f.Sword;
        var original = fight.Holder(sword);
        world.SimEvents.Meter.BeginPhase("test");
        world.SimEvents.Meter.Add(7, 25, false, false, 500, 1);
        world.SimEvents.Meter.Add(6, 23, false, true, 900, 1);
        Assert.That(PartyEnmity.Seats(world, sword), Is.EqualTo(new byte[] { 1, 0, 7, 2, 3, 4, 5, 6 }));
        Assert.That(PartyEnmity.Seats(world, axe)[0], Is.EqualTo(0));
        Assert.That(fight.Holder(sword), Is.SameAs(original));
        fight.Provoke(sword, world.Party.Get(PartyRole.MainTank)!);
        Assert.That(PartyEnmity.Seats(world, sword)[0], Is.EqualTo(0));
        world.Party.Get(PartyRole.MainTank)!.Die(0);
        Assert.That(PartyEnmity.Seats(world, sword), Is.EqualTo(new byte[] { 1, 7, 2, 3, 4, 5, 6 }));
        sword.SetTargetable(false);
        Assert.That(PartyEnmity.Seats(world, sword), Is.Empty);
        sword.SetTargetable(true);
        world.SimEvents.Meter.Finish();
        Assert.That(PartyEnmity.Seats(world, sword), Is.Empty);
    }

    [Test]
    public void ConfiguredPartySurvivesLatePlayerSeatProjection()
    {
        uint[] roster = [19, 32, 24, 28, 22, 39, 23, 25];
        uint[] incomplete = [19, 32, 24, 28, 22, 39, 23, 0];
        Assert.That(NpcCombatPresets.TryGet(22, out var preset), Is.True);
        var expected = CombatConfiguredPartyAttributes.ComposeNpc(preset!, roster);
        var selected = ClientCombatRuntime.DragonsongPlayerPreset(preset!, roster, incomplete);
        Assert.That(selected, Is.EqualTo(expected));
        Assert.That(CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!, selected!), Is.EqualTo(69011u));
        Assert.That(ClientCombatRuntime.DragonsongPlayerPreset(preset!, null, incomplete), Is.Null);
        Assert.That(ClientCombatRuntime.DragonsongPlayerPreset(preset!, null, roster), Is.EqualTo(expected));
    }

    [Test]
    public void SelectedNumericalP1ConsumesExactShieldsOnceBeforeHpLoss()
    {
        using var f = new Fixture();
        DragonsongFight.Of(f.Game.World)!.SourceOwnsActions = true;
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var before = tank.Health;
        var prepared = 0;
        var committed = 0;
        var confirmed = 0;
        uint nominal = 0;
        f.Game.World.PrepareEnemyDamageAbsorption = (recipient, amount) =>
        {
            Assert.That(recipient, Is.SameAs(tank));
            prepared++;
            nominal = amount;
            return new EnemyDamageAbsorption(amount - 1000, () => true,
                _ => { committed++; return true; }, _ => confirmed++, _ => Assert.Fail("A valid shield receipt became uncertain"));
        };
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.AdelphelAttack, tank), Is.True);
        f.Advance(.7f);
        Assert.That((prepared, committed, confirmed), Is.EqualTo((1, 1, 1)));
        Assert.That(before - tank.Health, Is.EqualTo(nominal - 1000));
        Assert.That(DragonsongNumbersTests.Shown(f.Fake, 28531)[tank.GameObjectId.Id], Is.EqualTo(nominal - 1000));
    }

    [TestCase(ActionId.PlanarPrison, 0)]
    [TestCase(ActionId.Brightwing, 0)]
    [TestCase(ActionId.PureOfHeart, 0)]
    [TestCase(ActionId.PlanarPrison, 10)]
    [TestCase(ActionId.Brightwing, 10)]
    [TestCase(ActionId.PureOfHeart, 10)]
    public void PrisonOrdinaryHitsSpendTheDisplayedDamage(uint actionId, int reduction)
    {
        using var f = new Fixture();
        Assert.That(Plugin.Config.AiTankReductionPercent, Is.EqualTo(10));
        Plugin.Config.AiTankReductionPercent = reduction;
        var fight = DragonsongFight.Of(f.Game.World)!;
        fight.SourceOwnsActions = true;
        var numbers = DragonsongNumbers.For("P1.5", fight)!;
        Assert.That(numbers, Is.SameAs(fight));
        var hit = DragonsongNumbers.Unmitigated("P1.5", actionId)!.Value;
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var before = tank.Health;
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongAutoAttack.Swing(actionId), tank), Is.True);
        f.Advance(1.5f);
        var expected = hit.Tank * (1 - reduction / 100d);
        Assert.That(before - tank.Health, Is.InRange(expected * .94, expected * 1.06));
        Assert.That(DragonsongNumbersTests.Shown(f.Fake, actionId)[tank.GameObjectId.Id], Is.EqualTo(before - tank.Health));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OneUnconfirmedShieldCannotFreezeThePartyOrTheNextHit(bool rejectAtCommit)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        DragonsongFight.Of(world)!.SourceOwnsActions = true;
        var tank = world.Party.Get(PartyRole.MainTank)!;
        var other = world.Party.Get(PartyRole.OffTank)!;
        var before = tank.Health;
        var otherBefore = other.Health;
        bool failed = false, reject = true;
        world.Failed += (_, _) => failed = true;
        world.PrepareEnemyDamageAbsorption = (recipient, amount) =>
        {
            var bad = reject && ReferenceEquals(recipient, tank);
            if (bad && !rejectAtCommit) return null;
            return new EnemyDamageAbsorption(amount, () => true, _ => !bad, _ => { }, _ => { });
        };
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.HoliestOfHoly, f.Sword), Is.True);
        f.Advance(1.1f);
        Assert.That(failed, Is.False);
        Assert.That(world.UnconfirmedHits, Is.EqualTo(1));
        Assert.That(tank.Health, Is.EqualTo(before));
        Assert.That(other.Health, Is.LessThan(otherBefore));
        reject = false;
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.AdelphelAttack, tank), Is.True);
        f.Advance(.7f);
        Assert.That(tank.Health, Is.LessThan(before));
        Assert.That(failed, Is.False);
    }

    [Test]
    public void ProtectionDoesNotSpendAnExactShield()
    {
        using var f = new Fixture(protection: true);
        DragonsongFight.Of(f.Game.World)!.SourceOwnsActions = true;
        f.Game.World.PrepareEnemyDamageAbsorption = (_, _) => throw new InvalidOperationException("Protected damage must not reserve a shield");
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.HoliestOfHoly, f.Sword), Is.True);
        f.Advance(1.1f);
        Assert.That(DragonsongNumbersTests.Shown(f.Fake, ActionId.HoliestOfHoly).Values, Is.All.Zero);
    }

    private sealed class PaladinDarkKnightParty : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(playerJob).ToArray();
            slots[0] = new BotSlot(PartyPresets.Standard[0] with { ClassJob = 19 });
            slots[1] = new BotSlot(PartyPresets.Standard[1] with { ClassJob = 32 });
            return slots;
        }
    }

    [TestCase(9f, 3200, 0, false)]
    [TestCase(29f, 3200, 0, true)]
    [TestCase(109f, 5400, 0, true)]
    [TestCase(188f, 5999, 0, true)]
    [TestCase(188f, 6000, 0, false)]
    [TestCase(188f, 3300, 1, false)]
    [TestCase(194f, 3500, 0, false)]
    public void FinalTowersReserveOnePaidNight(float time, int mana, int arts, bool expected)
    {
        Assert.That(DragonsongReservation.ReserveDarkKnightShield("P7", time, mana, arts, [25.01f, 103.89f, 183.84f]), Is.EqualTo(expected));
        Assert.That(DragonsongReservation.ReserveDarkKnightShield("P7", time, mana, arts), Is.False);
    }

    [TestCase("P2", 23f, 3200, 0, false)]
    [TestCase("P2", 30f, 3200, 0, true)]
    [TestCase("P2", 57f, 5000, 1, false)]
    [TestCase("P2", 60f, 4000, 0, false)]
    [TestCase("P2", 75f, 5500, 0, true)]
    [TestCase("P2", 84f, 5500, 0, false)]
    [TestCase("P5", 145f, 5999, 0, true)]
    [TestCase("P5", 145f, 6000, 0, false)]
    [TestCase("P5", 145f, 3400, 1, false)]
    [TestCase("P5", 157f, 3500, 0, false)]
    [TestCase("P6", 43f, 3500, 0, true)]
    [TestCase("P6", 115f, 3500, 0, true)]
    [TestCase("P6", 60f, 3500, 0, false)]
    [TestCase("P1", 145f, 3500, 0, false)]
    public void FinalMightsReserveOnlyPaidShadowSpenders(string phase, float time, int mana, int arts, bool expected) =>
        Assert.That(DragonsongReservation.ReserveDarkKnightShield(phase, time, mana, arts), Is.EqualTo(expected));

    [Test]
    public void FinalMightsCoverTheDarkKnightAfterThePaladinSpentHallowedGround()
    {
        using var f = new Fixture(party: new PaladinDarkKnightParty());
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var pld = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var drk = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = true;
        var boss = f.Sword;
        var start = world.Events.Elapsed;
        fight.Provoke(boss, pld);
        fight.ConfirmPlannedAction(pld, DragonsongFight.Move.Invulnerability, boss, start - 83f);
        fight.ConfirmPlannedAction(pld, DragonsongFight.Move.Reprisal, boss, start - 2f);
        var casts = new List<(SimPartyNpc Source, DragonsongFight.Move Move, SimCharacter? Target)>();
        var protectedBeforeHeel = false;
        world.Events.Add(8f, () => protectedBeforeHeel = casts.Any(c => c.Source == pld && c.Move == DragonsongFight.Move.Major));
        DragonsongFight.PlanFinalHeel(world, 8, () => boss);
        for (var frame = 0; frame < 300; ++frame)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (bot, move, enemy, target) =>
            {
                if (fight.RechargingAt(bot, move, world.Events.Elapsed)) return false;
                casts.Add((bot, move, target));
                fight.ConfirmPlannedAction(bot, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(protectedBeforeHeel, Is.True, "The major must already be active when Heel lands.");
        Assert.That(casts.Any(c => c.Source == pld && c.Move == DragonsongFight.Move.Bulwark));
        Assert.That(DragonsongFight.Tank(world, boss, PartyRole.OffTank), Is.SameAs(drk));
        Assert.That(casts.Any(c => c.Source == drk && c.Move == DragonsongFight.Move.Reprisal));
        Assert.That(casts.Any(c => c.Source == drk && c.Move == DragonsongFight.Move.Short));
        Assert.That(casts.Any(c => c.Source == drk && c.Move == DragonsongFight.Move.TankCover && c.Target == drk));
        Assert.That(casts.Any(c => c.Source == pld && c.Move == DragonsongFight.Move.TankCover && c.Target == drk));
    }

    private sealed class DarkKnightWarriorParty : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(playerJob).ToArray();
            slots[0] = new BotSlot(PartyPresets.Standard[0] with { ClassJob = 32 });
            slots[1] = new BotSlot(PartyPresets.Standard[1] with { ClassJob = 21 });
            return slots;
        }
    }

    [TestCase("P2", true, 0f, .7f)]
    [TestCase("P2", false, 1.5f, 2.2f)]
    [TestCase("P5", true, 1.5f, 2.2f)]
    public void WhiteMageCoversHeelBeforeTheNextGlare(string phase, bool owned, float veil, float shield)
    {
        using var f = new Fixture(party: new DarkKnightWarriorParty());
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For(phase)!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = owned;
        var healer = (SimPartyNpc)world.Party.Get(PartyRole.RegenHealer)!;
        healer.AiEnabled = true;
        var start = world.Events.Elapsed;
        var actions = new List<(DragonsongFight.Move Move, float Time)>();
        DragonsongFight.HeelSwap(world, 0, () => f.Sword, true);
        for (var i = 0; i < 70; ++i)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, bot => bot == healer, (_, move, _, target) =>
            {
                Assert.That(target, Is.SameAs(world.Party.Get(PartyRole.MainTank)));
                actions.Add((move, world.Events.Elapsed - start));
                return true;
            });
        }
        Assert.That(actions.Select(a => a.Move), Is.EqualTo(new[] { DragonsongFight.Move.TankCooldown, DragonsongFight.Move.TankShield }));
        Assert.That(actions[0].Time, Is.EqualTo(veil).Within(.06f));
        Assert.That(actions[1].Time, Is.EqualTo(shield).Within(.06f));
    }

    [TestCase(true, PartyRole.OffTank, 21u, 47.6f)]
    [TestCase(true, PartyRole.MainTank, 21u, 48.8f)]
    [TestCase(true, PartyRole.OffTank, 32u, 48.8f)]
    [TestCase(false, PartyRole.OffTank, 21u, 46.26f)]
    public void WarriorShortCoversLastDanceAndReturnsBeforeMights(bool owned, PartyRole seat, uint job, float expected)
    {
        var at = DragonsongP2StrengthOfTheWardScenario.DanceShortAt(owned, seat, job);
        Assert.That(at, Is.EqualTo(expected).Within(.001f));
        if (!owned || seat != PartyRole.OffTank || job != 21) return;
        Assert.That(at + 8, Is.GreaterThan(DragonsongP2StrengthOfTheWardState.BashAt +
            DragonsongP2StrengthOfTheWardScenario.LastBladedanceHitAfterBash));
        Assert.That(at + .7f + 25f + .8f, Is.LessThan(74.4f));
    }

    [TestCase("P2", true, 7.85f, true)]
    [TestCase("P2", true, 9.3f, false)]
    [TestCase("P2", false, 7.85f, false)]
    [TestCase("P5", true, 7.85f, false)]
    public void WhiteMageCanShieldWarriorAfterCureReleases(string phase, bool owned, float available, bool expected)
    {
        using var f = new Fixture(party: new DarkKnightWarriorParty());
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For(phase)!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = owned;
        var healer = (SimPartyNpc)world.Party.Get(PartyRole.RegenHealer)!;
        healer.AiEnabled = true;
        var start = world.Events.Elapsed;
        var casts = new List<(DragonsongFight.Move Move, SimCharacter? Target)>();
        DragonsongFight.HeelSwap(world, 0, () => f.Sword, true);
        for (var i = 0; i < 200; ++i)
        {
            world.Events.Tick(.05f);
            var t = world.Events.Elapsed - start;
            fight.PressDue(world, bot => bot == healer && (t >= 2.25f && t < 5 || t >= available), (_, move, _, target) =>
            {
                casts.Add((move, target));
                return true;
            });
        }
        var off = world.Party.Get(PartyRole.OffTank);
        Assert.That(casts.Count(c => c.Move == DragonsongFight.Move.TankShield && c.Target == off), Is.EqualTo(expected ? 1 : 0));
        if (owned && phase == "P2") Assert.That(casts.First().Move, Is.EqualTo(DragonsongFight.Move.TankCooldown));
    }

    [Test]
    public void StrengthLeavesBothMajorsUnavailableForWarriorSwap()
    {
        using var f = new Fixture(party: new DarkKnightWarriorParty());
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var drk = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var war = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = true;
        var boss = f.Sword;
        var start = world.Events.Elapsed;
        fight.Provoke(boss, drk);
        fight.ConfirmPlannedAction(drk, DragonsongFight.Move.Invulnerability, boss, start - 83f);
        fight.ConfirmPlannedAction(drk, DragonsongFight.Move.Reprisal, boss, start - 2f);
        var casts = new List<(SimPartyNpc Source, DragonsongFight.Move Move, SimCharacter? Target)>();
        fight.ConfirmPlannedAction(war, DragonsongFight.Move.Major, boss, start - 22f);
        DragonsongFight.HeelSwap(world, 0, () => boss, true);
        for (var frame = 0; frame < 300; ++frame)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (bot, move, enemy, target) =>
            {
                if (fight.RechargingAt(bot, move, world.Events.Elapsed)) return false;
                casts.Add((bot, move, target));
                fight.ConfirmPlannedAction(bot, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(casts.Any(c => c.Source == war && c.Move == DragonsongFight.Move.ThrillOfBattle));
        Assert.That(casts.Any(c => c.Source == war && c.Move == DragonsongFight.Move.Equilibrium));
        Assert.That(casts.Any(c => c.Source == drk && c.Target == war && c.Move == DragonsongFight.Move.TankCover));
    }

    [TestCase(8f, 46, false, false, true)]
    [TestCase(8f, 45, false, false, false)]
    [TestCase(5.1f, 55, false, false, true)]
    [TestCase(5.1f, 54, false, false, false)]
    [TestCase(5.1f, 55, false, true, false)]
    [TestCase(5f, 60, true, false, true)]
    [TestCase(5f, 60, false, false, false)]
    [TestCase(3f, 60, true, false, false)]
    [TestCase(9f, 55, false, true, false)]
    [TestCase(float.PositiveInfinity, 22, false, false, true)]
    public void DragonKingKeepsUrgentHeals(float lead, int hp, bool casting, bool danger, bool defer) =>
        Assert.That(DragonsongFight.FinalRecoveryCanWait(lead, hp / 100m, casting, danger), Is.EqualTo(defer));

    [TestCase(60, 12, false, 72)]
    [TestCase(60, 12, true, 60)]
    [TestCase(45, 30, false, 45)]
    public void DragonKingCountsAppliedBarriersOutsideDanger(int hp, int shield, bool danger, int expected) =>
        Assert.That(DragonsongFight.FinalRecoveryRatio((uint)hp, (uint)shield, 100, danger), Is.EqualTo(expected / 100m));

    [TestCase(375, 0, 0, true)]
    [TestCase(375, 1, 0, false)]
    [TestCase(6000, 0, .9, true)]
    [TestCase(6000, 0, .4, false)]
    [TestCase(9500, 0, 1, false)]
    public void DragonKingWeavesThinAirOrRecoversEmptyMp(int mp, int active, double gcd, bool use) =>
        Assert.That(CombatWhiteMageActionPolicy.NeedsThinAir90(mp, active, gcd, finalPlan: true), Is.EqualTo(use));

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal Fixture(bool protection = false, byte? mainTankJob = null, IPartyProvider? party = null)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            if (mainTankJob.HasValue) Fake.BattleCharas.Player.ClassJob = mainTankJob.Value;
            Game.GodMode = protection;
            var run = new DragonsongRun();
            Game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(run, party ?? new LocalPartyProvider { RoleOverride = mainTankJob.HasValue ? PartyRole.MainTank : null }, null, 0, 2026));
            Advance(.2f);
        }
        internal SimEnemy Sword => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.SerAdelphel);
        internal void Advance(float seconds)
        { for (var i = 0; i < seconds * 60; i++) Fake.Frame(1f / 60f, Game.Tick); }
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void OrdinaryRaidwideRemovesActualHpFromPlayerAndAllSevenBots()
    {
        using var f = new Fixture();
        var members = f.Game.World.Party.AllMembers().ToArray();
        var before = members.ToDictionary(m => m, m => m.Health);
        Assert.That(members.OfType<SimPartyNpc>().Count(), Is.EqualTo(7));
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.HoliestOfHoly, f.Sword), Is.True);
        f.Advance(1.1f);
        var shown = DragonsongNumbersTests.Shown(f.Fake, ActionId.HoliestOfHoly);
        foreach (var member in members)
        {
            Assert.That(member.Health, Is.LessThan(before[member]), member.EntityId.ToString());
            Assert.That(before[member] - member.Health, Is.EqualTo(Math.Min(before[member], shown[member.GameObjectId.Id])));
        }
    }

    [Test]
    public void AutoAttackTakesTankHpInsteadOfOnlyShowingFlytext()
    {
        using var f = new Fixture();
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var before = tank.Health;
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.AdelphelAttack, tank), Is.True);
        f.Advance(.7f);
        var shown = DragonsongNumbersTests.Shown(f.Fake, 28531)[tank.GameObjectId.Id];
        Assert.That(shown, Is.GreaterThan(0));
        Assert.That(tank.Health, Is.EqualTo(before - shown));
    }

    [Test]
    public void ExplicitPracticeProtectionStillSuppressesNumericalDamage()
    {
        using var f = new Fixture(protection: true);
        var members = f.Game.World.Party.AllMembers().ToArray();
        var before = members.Select(m => m.Health).ToArray();
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.HoliestOfHoly, f.Sword), Is.True);
        f.Advance(1.1f);
        Assert.That(members.Select(m => m.Health), Is.EqualTo(before));
        Assert.That(DragonsongNumbersTests.Shown(f.Fake, ActionId.HoliestOfHoly).Values, Is.All.Zero);
    }

    [TestCase(82)] [TestCase(409)] [TestCase(0)]
    public void HeelVulnerabilityUsesTheOriginalTanksActiveProtection(int status)
    {
        using var f = new Fixture();
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        fight.SourceOwnsActions = true;
        f.Game.World.Numbers = fight;
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var before = tank.Health;
        tank.AddStatus(StatusId.PhysicalVulnerabilityUp, 10f);
        if (status > 0) tank.AddStatus((ushort)status, 10f, 1, overrideStacks: true, sourceObject: tank.GameObjectId);
        var single = DragonsongActions.AscalonsMight with { Area = new() { AdjustTargets = (_, _) => [tank] } };
        Assert.That(f.Sword.TryResolveAndReleaseNow(single, tank), Is.True);
        f.Advance(1.2f);
        Assert.That(tank.Health, Is.EqualTo(status == 82 ? before : status == 409 ? 1u : 0u));
    }

    [TestCase("early")] [TestCase("late")] [TestCase("cooldown")] [TestCase("rejected")]
    public void HeelDecisionUsesTheHolderAndChecksProtectionBeforeTheMights(string mode)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var boss = f.Sword;
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var tank = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        tank.AiEnabled = true;
        ((SimPartyNpc)world.Party.Get(PartyRole.OffTank)!).AiEnabled = true;
        if (mode == "late") tank.AddStatus(863, 8f);
        if (mode == "cooldown") fight.ConfirmPlannedAction(tank, DragonsongFight.Move.Invulnerability, boss, world.Events.Elapsed);
        fight.Provoke(boss, tank);
        DragonsongFight.PlanHeel(world, 0, () => boss, false);
        var start = world.Events.Elapsed;
        var invulnerabilityAt = -1f;
        for (var i = 0; i < 160; ++i)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (bot, move, enemy, _) =>
            {
                if (move == DragonsongFight.Move.Invulnerability)
                {
                    if (mode is "rejected" or "cooldown") return false;
                    invulnerabilityAt = world.Events.Elapsed - start;
                    bot.AddStatus(409, 10f, 1, overrideStacks: true, sourceObject: bot.GameObjectId);
                }
                fight.ConfirmPlannedAction(bot, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(fight.Holder(boss), Is.SameAs(mode is "cooldown" or "rejected" ? world.Party.Get(PartyRole.OffTank) : tank));
        if (mode == "early") Assert.That(invulnerabilityAt, Is.InRange(1f, 2.5f));
        if (mode == "late") Assert.That(invulnerabilityAt, Is.InRange(4.7f, 5.7f));
    }

    [TestCase(false, false, true, PartyRole.MainTank)]
    [TestCase(true, false, true, PartyRole.OffTank)]
    [TestCase(true, true, true, PartyRole.MainTank)]
    [TestCase(true, false, false, PartyRole.MainTank)]
    public void HeelDecisionUsesTheAvailableTankBeforeCastTargetLock(bool mainSpent, bool offSpent, bool provokeAccepted, PartyRole expected)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var main = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var off = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        main.AiEnabled = off.AiEnabled = true;
        var boss = f.Sword;
        fight.Provoke(boss, main);
        if (mainSpent) fight.ConfirmPlannedAction(main, DragonsongFight.Move.Invulnerability, boss, world.Events.Elapsed);
        if (offSpent) fight.ConfirmPlannedAction(off, DragonsongFight.Move.Invulnerability, boss, world.Events.Elapsed);
        SimCharacter? targetAtCast = null;
        world.Events.Add(6, () => targetAtCast = DragonsongFight.Tank(world, boss, PartyRole.MainTank));
        DragonsongFight.PlanHeel(world, 6, () => boss, false, allowPrecastProvoke: true);
        for (var i = 0; i < 128; ++i)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (actor, move, enemy, _) =>
            {
                if (move == DragonsongFight.Move.Provoke && !provokeAccepted) return false;
                fight.ConfirmPlannedAction(actor, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(targetAtCast, Is.SameAs(world.Party.Get(expected)));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void PaladinDarkKnightHeelsReserveBothDivesOnlyWhenP6Follows(bool continues, bool rejectShort)
    {
        using var f = new Fixture(party: new PaladinDarkKnightParty());
        var world = f.Game.World;
        world.Events.Clear();
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        if (continues) fight.Progression = new DragonsongProgression(world, fight, new DragonsongPhaseActors(world, fight));
        var pld = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var drk = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = true;
        var boss = f.Sword;
        fight.Provoke(boss, pld);
        var start = world.Events.Elapsed;
        var actions = new List<(SimPartyNpc Actor, DragonsongFight.Move Move, float Time)>();
        var targets = new List<SimCharacter?>();
        DragonsongFight.PlanHeel(world, 9, () => boss, true, allowPrecastProvoke: true);
        if (continues) DragonsongFight.PlanFinalHeel(world, 93.6f, () => boss);
        foreach (var at in new[] { 9f, 93.6f })
        {
            world.Events.Add(at, () => targets.Add(DragonsongFight.Tank(world, boss, PartyRole.MainTank)));
            foreach (var delta in new[] { 7.27f, 8.92f, 10.56f })
                world.Events.Add(at + delta, () => targets.Add(DragonsongFight.Tank(world, boss, PartyRole.OffTank)));
        }
        for (var i = 0; i < (continues ? 1060 : 200); i++)
        {
            world.Events.Tick(.1f);
            fight.PressDue(world, _ => true, (actor, move, enemy, _) =>
            {
                if (rejectShort && actor == pld && move == DragonsongFight.Move.Short) return false;
                if (fight.RechargingAt(actor, move, world.Events.Elapsed)) return false;
                actions.Add((actor, move, world.Events.Elapsed - start));
                fight.ConfirmPlannedAction(actor, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(actions.Any(a => a.Move == DragonsongFight.Move.Invulnerability), Is.EqualTo(!continues));
        if (!continues) return;
        Assert.That(targets, Is.EqualTo(new[] { pld, drk, drk, drk, pld, drk, drk, drk }));
        foreach (var tank in new[] { pld, drk })
        {
            Assert.That(actions.Count(a => a.Actor == tank && a.Move == DragonsongFight.Move.Rampart), Is.EqualTo(2));
            Assert.That(actions.Single(a => a.Actor == tank && a.Move == DragonsongFight.Move.Major).Time, Is.InRange(89f, 97f));
            Assert.That(fight.RechargingAt(tank, DragonsongFight.Move.Invulnerability, start + 278), Is.False);
        }
        Assert.That(actions.Any(a => a.Actor == pld && a.Move == DragonsongFight.Move.Bulwark && a.Time < 9), Is.True);
        Assert.That(actions.Count(a => a.Actor == drk && a.Move == DragonsongFight.Move.Short), Is.EqualTo(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FinalHeelLocksTheActualHolderAndReservesBothDiveCooldowns(bool initialProvokeAccepted)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var war = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
        var pld = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        foreach (var bot in world.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = true;
        var boss = f.Sword;
        fight.Provoke(boss, war);
        var start = world.Events.Elapsed;
        // The first Heel has already used Holmgang. It returns before Cauterize.
        fight.ConfirmPlannedAction(war, DragonsongFight.Move.Invulnerability, boss, start - 90f);
        var casts = new List<(SimPartyNpc Source, DragonsongFight.Move Move, SimCharacter? Target)>();
        SimCharacter? heel = null;
        var mights = new List<SimCharacter?>();
        world.Events.Add(8, () => heel = DragonsongFight.Tank(world, boss, PartyRole.MainTank));
        DragonsongFight.PlanFinalHeel(world, 8, () => boss);
        foreach (var at in new[] { 15.27f, 16.92f, 18.56f })
            world.Events.Add(at, () => mights.Add(DragonsongFight.Tank(world, boss, PartyRole.OffTank)));
        for (var frame = 0; frame < 400; ++frame)
        {
            world.Events.Tick(.05f);
            fight.PressDue(world, _ => true, (bot, move, enemy, target) =>
            {
                if (move == DragonsongFight.Move.Provoke && bot == pld && !initialProvokeAccepted && world.Events.Elapsed < start + 8f) return false;
                if (fight.RechargingAt(bot, move, world.Events.Elapsed)) return false;
                casts.Add((bot, move, target));
                fight.ConfirmPlannedAction(bot, move, enemy, world.Events.Elapsed);
                return true;
            });
        }
        Assert.That(heel, Is.SameAs(initialProvokeAccepted ? pld : war));
        Assert.That(mights, Is.EqualTo(Enumerable.Repeat(initialProvokeAccepted ? war : pld, 3)));
        if (!initialProvokeAccepted) return;
        Assert.That(casts.Any(c => c.Move == DragonsongFight.Move.Invulnerability), Is.False);
        Assert.That(casts.Any(c => c.Source == pld && c.Move == DragonsongFight.Move.Major), Is.True);
        Assert.That(casts.Any(c => c.Source == war && c.Move == DragonsongFight.Move.Major), Is.True);
        Assert.That(casts.Any(c => c.Source == war && c.Move == DragonsongFight.Move.Short), Is.True);
        Assert.That(casts.Any(c => c.Source == pld && c.Move == DragonsongFight.Move.TankCover && c.Target == war), Is.True);
        Assert.That(casts.Count(c => c.Move == DragonsongFight.Move.TankShield && c.Target == war), Is.EqualTo(2));
        Assert.That(fight.RechargingAt(war, DragonsongFight.Move.Invulnerability, start + 186), Is.False);
        Assert.That(fight.RechargingAt(pld, DragonsongFight.Move.Invulnerability, start + 186), Is.False);
    }

    [TestCase((byte)21, 43u, false)]
    [TestCase((byte)21, 43u, true)]
    [TestCase((byte)19, 30u, false)]
    [TestCase((byte)32, 3638u, false)]
    [TestCase((byte)37, 16152u, false)]
    public void SoulTetherIncludesTheLocalTankAndUsesItsActualRecast(byte job, uint invulnerability, bool spent)
    {
        using var f = new Fixture(mainTankJob: job);
        var world = f.Game.World;
        var player = f.Game.Player!;
        var fight = (DragonsongFight)DragonsongNumbers.For("P3")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = false;
            Assert.That(DragonsongFight.AutomaticPartyMember(world, PartyRole.MainTank), Is.Null);
            DebugBotControl.Enabled = true;
            if (spent) fight.RecordPlayerTankRecast(player, invulnerability, world.Events.Elapsed);
            AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario.PlanSoulTetherMitigation(world, f.Sword);
            var pressed = new List<uint>();
            for (var i = 0; i < 140; i++)
            {
                world.Events.Tick(.1f);
                fight.SubmitAssignedMove(world, player, intent =>
                {
                    pressed.Add(intent.ActionId);
                    fight.RecordPlayerTankRecast(player, intent.ActionId, world.Events.Elapsed);
                    return true;
                });
            }
            Assert.That(pressed.Count(id => id == invulnerability), Is.EqualTo(spent ? 0 : 1));
            if (spent)
            {
                Assert.That(pressed, Does.Contain(7531u));
                Assert.That(pressed, Does.Contain(44u));
                Assert.That(fight.RechargingAt(player, DragonsongFight.Move.Major, world.Events.Elapsed), Is.True);
            }
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase((byte)21, 43u)]
    [TestCase((byte)19, 30u)]
    public void PlayerTankUsesItsOwnInvulnerabilityBeforeLethalHeavenlyHeel(byte job, uint expected)
    {
        using var f = new Fixture(mainTankJob: job);
        var world = f.Game.World;
        var boss = f.Sword;
        var player = f.Game.Player!;
        var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            f.Fake.BattleCharas.Player.Health = 1;
            Assert.That(world.Party.Get(PartyRole.MainTank), Is.SameAs(player));
            DragonsongFight.PlanHeel(world, 0, () => boss, provokeBack: true);
            var pressed = 0;
            for (var i = 0; i < 35; i++)
            {
                world.Events.Tick(.1f);
                fight.SubmitAssignedMove(world, player, intent =>
                {
                    if (intent.ActionId != expected) return false;
                    Assert.That(intent.Target, Is.SameAs(player));
                    fight.RecordPlayerTankRecast(player, intent.ActionId, world.Events.Elapsed);
                    pressed++;
                    return true;
                });
            }
            Assert.That(pressed, Is.EqualTo(1));
            Assert.That(fight.HeelMightHolder, Is.EqualTo(PartyRole.MainTank));
            Assert.That(fight.RechargingAt(player, DragonsongFight.Move.Invulnerability, world.Events.Elapsed + 20), Is.True);
            Assert.That(DragonsongFight.CanSoloHeel(player, fight, world.Events.Elapsed), Is.False);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void HeelDecisionUsesTheUpperDamageRollAndCommittedProtection()
    {
        using var f = new Fixture();
        var fight = (DragonsongFight)DragonsongNumbers.For("P5")!;
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        Assert.That(DragonsongFight.NeedsEarlyHeelInvulnerability(tank, f.Sword, fight, 2.7f), Is.True);
        tank.AddStatus(863, 8f);
        Assert.That(DragonsongFight.NeedsEarlyHeelInvulnerability(tank, f.Sword, fight, 2.7f), Is.False);
        Assert.That(DragonsongFight.NeedsEarlyHeelInvulnerability(tank, f.Sword, fight, 9f), Is.True);
    }

    [Test]
    public void P2BurnForecastExpiresAtTheOriginalReleaseAndClearsOnTransition()
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = (DragonsongFight)DragonsongNumbers.For("P2")!;
        world.Numbers = fight;
        fight.SourceOwnsActions = true;
        fight.ThordanEnrageReleaseAt = world.Events.Elapsed + 10f;
        Assert.That(fight.ThordanBurnRemaining(world), Is.Null);
        fight.SourceOwnsP1Support = true;
        Assert.That(fight.ThordanBurnRemaining(world), Is.EqualTo(10f).Within(.001f));
        world.Events.Tick(12f);
        Assert.That(fight.ThordanBurnRemaining(world), Is.Zero);
        fight.EnterPhase("P3", [], []);
        Assert.That(fight.ThordanEnrageReleaseAt, Is.Null);
        Assert.That(fight.ThordanBurnRemaining(world), Is.Null);
    }

    [Test]
    public void TankInvulnerabilityIsAppliedBeforeIncomingHpSettlement()
    {
        using var f = new Fixture();
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        tank.AddStatus(82, 10f);
        var before = tank.Health;
        Assert.That(f.Sword.TryResolveAndReleaseNow(DragonsongP1Actions.AdelphelAttack, tank), Is.True);
        f.Advance(.7f);
        Assert.That(tank.Health, Is.EqualTo(before));
        Assert.That(DragonsongNumbersTests.Shown(f.Fake, 28531)[tank.GameObjectId.Id], Is.Zero);
    }
}
