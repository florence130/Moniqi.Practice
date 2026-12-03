using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP1IncomingTests
{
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

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal Fixture(bool protection = false, byte? mainTankJob = null)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            if (mainTankJob.HasValue) Fake.BattleCharas.Player.ClassJob = mainTankJob.Value;
            Game.GodMode = protection;
            var run = new DragonsongRun();
            Game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = mainTankJob.HasValue ? PartyRole.MainTank : null }, null, 0, 2026));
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
