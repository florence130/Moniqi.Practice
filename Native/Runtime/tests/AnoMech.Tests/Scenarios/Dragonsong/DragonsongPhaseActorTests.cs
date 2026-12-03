using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongPhaseActorTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run;

        internal Fixture(IScenario[] blocks, bool numbers = true, int spawnFrames = 0, PartyRole? playerRole = null)
        {
            Fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Run = new DragonsongRun(blocks);
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider { RoleOverride = playerRole }, 0, 0, 2026));
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void For(float seconds)
        {
            var end = Game.Events.Elapsed + seconds;
            for (var i = 0; i < 20000 && Game.Events.Elapsed < end; i++) Frame();
        }
        internal void Block(int index)
        {
            for (var i = 0; i < 20000 && Run.BlockIndex < index; i++) Frame();
            Assert.That(Run.BlockIndex, Is.EqualTo(index));
            Frame();
        }
        internal SimEnemy Boss(uint npc) => Game.World.Children.OfType<SimEnemy>()
            .Single(e => e.IsActive && e.BNpcBaseId == npc);
        public void Dispose() => Game.Dispose();
    }

    private sealed class Probe(IPhase phase, uint npc, bool stage = false, float duration = 1) : IScenario
    {
        public string Name => "phase actor boundary probe";
        public IPhase Phase => phase;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal SimEnemy? Actor;
        internal SimEnemy? Clone;
        private readonly DragonsongChoreography.Stage presentation = new();
        public void Run(SimWorld world, int? ai)
        {
            if (stage)
                presentation.Play(world,
                    [new(.5f, npc, 1, ActionId.KnightsOfTheRound, 0, 0, 0, 0),
                     new(20, npc, 1, ActionId.KnightsOfTheRound, 0, 0, 0, 0)], 0, to: 22);
            world.Events.Add(0, () =>
            {
                if (!stage) Actor = DragonsongPhaseActors.Spawn(world, new(npc, Level: 90, Targetable: true));
                Clone = world.SpawnEnemy(new(npc, Level: 90));
            });
            world.Events.Add(duration, () => { });
        }
        public void OnRunEnd(SimWorld world) => presentation.Clear();
    }

    [Test]
    public void ContinuousBoundariesKeepPartyVitalsStatusesAndSpentTankCooldownExceptAtP2Opening()
    {
        IPhase[] phases = [DragonsongZone.Knights, DragonsongZone.PureOfHeart, DragonsongZone.Thordan,
            DragonsongZone.Nidhogg, DragonsongZone.Eyes, DragonsongZone.Rescue, DragonsongZone.ThordanReturns,
            DragonsongZone.Dragons, DragonsongZone.DragonKing];
        using var f = new Fixture(phases.Select(p => (IScenario)new Probe(p, BNpcBaseId.KingThordan)).ToArray());
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = true;
        var member = (SimPartyNpc)world.Party.Get(PartyRole.OffTank)!;
        f.Game.GodMode = false;
        var roster = world.Party.FilledSlots().ToArray();
        Assert.That(roster, Has.Length.EqualTo(8));
        foreach (var (role, actor) in roster)
        {
            actor.ApplyDamage((uint)(1234 + (int)role * 17), 0);
            Assert.That(actor.Health, Is.LessThan(actor.MaxHealth), role.ToString());
            actor.AddStatus(1211, 120);
        }
        var healer = world.Party.Get(PartyRole.ShieldHealer)!;
        var pet = world.SpawnEnemy(new(1008, NameId: 408, Level: 90, IsHostile: false, EnemyList: EnemyListMode.Never, ModelCharaId: 407,
            PetOwnership: new(healer.EntityId, 6)))!;
        var orphan = world.SpawnEnemy(new(1008, NameId: 408, Level: 90, IsHostile: false, EnemyList: EnemyListMode.Never, ModelCharaId: 407,
            PetOwnership: new(uint.MaxValue, 6)))!;
        f.Frame();
        pet.AddStatus(1211, 120);
        var petLife = pet.LifeRevision;
        var hp = roster.ToDictionary(slot => slot.role, slot => slot.member.Health);
        fight.ConfirmPlannedAction(member, DragonsongFight.Move.Rampart, null, world.Events.Elapsed);
        for (var i = 1; i < phases.Length; i++)
        {
            f.Block(i);
            Assert.That(((AnoMech.Core.EnemyActions.IDutyNumbers)fight).ConfirmsIncomingDamage, Is.True, fight.Phase);
            Assert.That(DragonsongFight.Of(world), Is.SameAs(fight));
            Assert.That(pet.IsActive && pet.HasStatus(1211), Is.True, fight.Phase);
            Assert.That(pet.LifeRevision, Is.EqualTo(petLife), fight.Phase);
            Assert.That(orphan.IsActive, Is.False, fight.Phase);
            foreach (var (role, actor) in roster)
            {
                Assert.That(world.Party.Get(role), Is.SameAs(actor), $"{fight.Phase} {role}");
                Assert.That(actor.Health, Is.EqualTo(hp[role]), $"{fight.Phase} {role}");
                Assert.That(actor.HasStatus(1211), Is.True, $"{fight.Phase} {role}");
            }
            Assert.That(fight.RechargingAt(member, DragonsongFight.Move.Rampart, world.Events.Elapsed), Is.EqualTo(i != 2), fight.Phase);
            if (i == 2) fight.ConfirmPlannedAction(member, DragonsongFight.Move.Rampart, null, world.Events.Elapsed);
        }
    }

    [Test]
    public void UltimateEndSupportUsesReferenceSeatsOnceBeforeImpact()
    {
        using var f = new Fixture([new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, duration: 30)], playerRole: PartyRole.MeleeDpsB);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = true;
        fight.PlanUltimateEndSupport(world, () => null);
        Assert.That(fight.UltimateEndSupportPlanned, Is.False);
        fight.SourceOwnsP1Support = true;
        fight.PlanUltimateEndSupport(world, () => null);
        fight.PlanUltimateEndSupport(world, () => null);
        var start = world.Events.Elapsed;
        var seen = new List<(PartyRole Role, DragonsongFight.Move Move, float At)>();
        while (world.Events.Elapsed - start < 17f)
        {
            f.Frame();
            fight.PressDue(world, _ => true, (bot, move, _, _) =>
            {
                seen.Add((bot.Role, move, world.Events.Elapsed - start));
                return true;
            });
        }
        Assert.That(seen.Select(s => s.Role), Is.EqualTo(new[] { PartyRole.PhysRangedDps, PartyRole.ShieldHealer,
            PartyRole.RegenHealer, PartyRole.OffTank, PartyRole.CasterDps }));
        Assert.That(seen.Select(s => s.Move), Is.EqualTo(new[] { DragonsongFight.Move.RangedParty, DragonsongFight.Move.HealerField,
            DragonsongFight.Move.Plenary, DragonsongFight.Move.Reprisal, DragonsongFight.Move.Addle }));
        var reference = new[] { 155.152f, 156.174f, 159.954f, 160.267f, 160.755f };
        for (var i = 0; i < seen.Count; ++i)
            Assert.That(seen[i].At + 148.64f, Is.EqualTo(reference[i]).Within(.1f));
    }

    [Test]
    public void ReferenceGroupHealSlotUsesCastCompletionAndConsumesOneConfirmedUse()
    {
        using var f = new Fixture([new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, duration: 65)]);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        var healer = world.Party.Get(PartyRole.RegenHealer)!;
        DragonsongFight.Clock(world, 57.123f);
        f.Frame();
        Assert.That(fight.NextGroupHealSlot(world, healer, 124, 1.5f), Is.Null);
        Assert.That(fight.NextGroupHealSlot(world, healer, 133, 0), Is.Null);
        Assert.That(fight.NextGroupHealSlot(world, healer, 133, 1.5f), Is.EqualTo(58.623f));
        fight.ConfirmGroupHealSlot(healer, fight.Phase, 133, 58.623f);
        Assert.That(fight.NextGroupHealSlot(world, healer, 133, 1.5f), Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void StrengthSplitUsesTheSameSuccorWindowWithoutAnEnemy(bool localScholar)
    {
        var block = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, duration: 65);
        using var f = new Fixture([block], playerRole: localScholar ? PartyRole.ShieldHealer : PartyRole.MeleeDpsA);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var scholar = world.Party.Get(PartyRole.ShieldHealer)!;
        var patient = f.Fake.BattleCharas.ActorAt(scholar.Proxy!.Slot)!;
        patient.MaxHealth = 53183;
        patient.Health = 20103;
        block.Actor!.SetTargetable(false);
        block.Clone!.SetTargetable(false);
        DragonsongFight.Clock(world, 48.12f);
        f.Frame();
        float? Slot() => fight.StrengthGroupHealSlot(world, scholar, 28, 186, 2, 15);
        Assert.That(Slot(), Is.EqualTo(50.119f));
        Assert.That(fight.StrengthGroupHealSlot(world, scholar, 28, 133, 2, 15), Is.Null);
        Assert.That(Slot(), Is.EqualTo(50.119f));
        fight.ConfirmGroupHealSlot(scholar, fight.Phase, 186, 50.119f);
        Assert.That(Slot(), Is.Null);
    }

    [Test]
    public void BoundaryKeepsTheActualBossLifeHealthStatusAndTankButRemovesClones()
    {
        var first = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        var next = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        using var f = new Fixture([first, next]);
        var boss = first.Actor!;
        var native = boss.Proxy;
        var life = boss.LifeRevision;
        var transport = new OwnedWorldCombatTransport(f.Game.World, Guid.NewGuid(), () => 0, () => true, () => true);
        Assert.That(transport.TryBind(boss, out var token), Is.True);
        boss.ApplyDamage(12345, 0);
        var health = boss.Health;
        boss.AddStatus(1211, 100);
        var tank = f.Game.World.Party.Get(PartyRole.OffTank)!;
        DragonsongFight.Of(f.Game.World)!.Provoke(boss, tank);
        f.Block(1);
        Assert.Multiple(() =>
        {
            Assert.That(next.Actor, Is.SameAs(boss));
            Assert.That(boss.Proxy, Is.SameAs(native));
            Assert.That(boss.LifeRevision, Is.EqualTo(life));
            Assert.That(boss.Health, Is.EqualTo(health));
            Assert.That(health, Is.LessThan(boss.MaxHealth));
            Assert.That(boss.HasStatus(1211), Is.True);
            Assert.That(DragonsongFight.Of(f.Game.World)!.Holder(boss), Is.SameAs(tank));
            Assert.That(first.Clone!.IsActive, Is.False);
            Assert.That(next.Clone!.IsActive, Is.True);
            Assert.That(next.Clone, Is.Not.SameAs(boss));
            Assert.That(transport.TryBind(boss, out var rebound), Is.True);
            Assert.That(rebound, Is.SameAs(token));
            Assert.That(transport.TryRead(token!, out var read, out _), Is.True);
            Assert.That(read!.Health, Is.EqualTo(health));
        });
    }

    [Test]
    public void StageCleanupAndIdleLeaveHideTheBossWithoutDespawningIt()
    {
        using var f = new Fixture([new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, true),
            new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan)]);
        var boss = f.Game.World.Children.OfType<SimEnemy>().Single(e => DragonsongPhaseActors.Owns(f.Game.World, e));
        boss.ApplyDamage(23456, 0);
        var health = boss.Health;
        f.For(6);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(boss.Targetable, Is.False);
        f.Block(1);
        Assert.That(((Probe)f.Run.Current).Actor, Is.SameAs(boss));
        Assert.That(boss.Health, Is.EqualTo(health));
        Assert.That(boss.InEnemyList, Is.True);
    }

    [Test]
    public void ADelayedNativeSpawnKeepsItsReservationAcrossTheBoundary()
    {
        var first = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, duration: .01f);
        var next = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan, duration: .01f);
        using var f = new Fixture([first, next], spawnFrames: 12);
        var boss = first.Actor!;
        Assert.That(boss.PacketSpawnPending, Is.True);
        f.Block(1);
        Assert.That(next.Actor, Is.SameAs(boss));
        f.For(1);
        Assert.That(boss.PacketSpawnPending, Is.False);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
    }

    [TestCase("missing")]
    [TestCase("dead")]
    [TestCase("revived")]
    public void AnEndedBossLifeIsNeverReplacedAtTheNextBoundary(string change)
    {
        var first = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        var next = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        using var f = new Fixture([first, next]);
        var boss = first.Actor!;
        if (change != "missing")
        {
            boss.HealthFloor = 0;
            boss.ApplyDamage(boss.MaxHealth, 0);
            Assert.That(boss.Dead, Is.True);
            if (change == "revived")
            {
                boss.ClearRunState();
                f.Fake.BattleCharas.Find(boss.EntityId)!.Health = boss.MaxHealth;
            }
        }
        else boss.Despawn();
        f.Block(1);
        Assert.That(next.Actor, Is.Null);
    }

    [Test]
    public void PhaseChangeRetiresTheOldBossAndResetCreatesANewLife()
    {
        var first = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        var next = new Probe(DragonsongZone.Nidhogg, BNpcBaseId.Nidhogg);
        using var f = new Fixture([first, next]);
        var original = first.Actor!;
        var oldFight = DragonsongFight.Of(f.Game.World)!;
        f.Block(1);
        var phaseThree = next.Actor!;
        Assert.That(original.IsActive, Is.False);
        Assert.That(phaseThree.Health, Is.EqualTo(phaseThree.MaxHealth));
        f.Game.Reset();
        f.Frame();
        Assert.That(phaseThree.IsActive, Is.False);
        Assert.That(oldFight.PhaseActors, Is.Null);
        f.Game.StartScenario(new(f.Run, new LocalPartyProvider(), 0, 0, 2026));
        f.Frame();
        Assert.That(first.Actor, Is.Not.SameAs(original));
        Assert.That(first.Actor!.Health, Is.EqualTo(first.Actor.MaxHealth));
        Assert.That(DragonsongFight.Of(f.Game.World), Is.Not.SameAs(oldFight));
    }

    [Test]
    public void UnselectedPracticeStillUsesSeparateBlockActors()
    {
        var first = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        var next = new Probe(DragonsongZone.Thordan, BNpcBaseId.KingThordan);
        using var f = new Fixture([first, next], numbers: false);
        f.Block(1);
        Assert.That(first.Actor!.IsActive, Is.False);
        Assert.That(next.Actor, Is.Not.SameAs(first.Actor));
    }

    [Test]
    public void ActualPhaseTwoBlocksCarryOneThordanThroughMeteorsAndUltimateEnd()
    {
        using var f = new Fixture([new DragonsongP2StrengthOfTheWardScenario(), new DragonsongP2SanctityOfTheWardScenario(),
            new DragonsongP2SanctityMeteorsScenario(), new DragonsongP2UltimateEndScenario()]);
        var boss = f.Boss(BNpcBaseId.KingThordan);
        boss.ApplyDamage(34567, 0);
        var health = boss.Health;
        var entity = boss.EntityId;
        for (var index = 1; index <= 3; index++)
        {
            f.Block(index);
            Assert.That(f.Boss(BNpcBaseId.KingThordan), Is.SameAs(boss));
            Assert.That(boss.Health, Is.EqualTo(health));
            Assert.That(boss.EntityId, Is.EqualTo(entity));
        }
    }

    [Test]
    public void ActualPhaseFiveReusesThordanAndRestoresItsManualEnemyList()
    {
        using var f = new Fixture([new DragonsongP5WrathOfTheHeavensScenario(), new DragonsongP5DeathOfTheHeavensScenario()]);
        var boss = f.Boss(BNpcBaseId.KingThordanP5);
        boss.ApplyDamage(45678, 0);
        var health = boss.Health;
        f.Block(1);
        Assert.That(f.Boss(BNpcBaseId.KingThordanP5), Is.SameAs(boss));
        Assert.That(boss.Health, Is.EqualTo(health));
        Assert.That(boss.InEnemyList, Is.True);
    }

    [Test]
    public void ActualPhaseSixKeepsBothDragonsAndConsumesContinuationBeforeRestart()
    {
        var first = new DragonsongP6WyrmsbreathScenario();
        var second = new DragonsongP6WrothFlamesScenario();
        var third = new DragonsongP6TouchdownScenario();
        using var f = new Fixture([first, second, third]);
        var nidhogg = f.Boss(BNpcBaseId.NidhoggP6);
        var hraesvelgr = f.Boss(BNpcBaseId.HraesvelgrP6);
        nidhogg.ApplyDamage(56789, 0);
        hraesvelgr.ApplyDamage(67890, 0);
        var hp = (nidhogg.Health, hraesvelgr.Health);
        for (var index = 1; index <= 2; index++)
        {
            f.Block(index);
            Assert.That(f.Boss(BNpcBaseId.NidhoggP6), Is.SameAs(nidhogg));
            Assert.That(f.Boss(BNpcBaseId.HraesvelgrP6), Is.SameAs(hraesvelgr));
            Assert.That((nidhogg.Health, hraesvelgr.Health), Is.EqualTo(hp));
        }
        var priorState = third.CurrentState;
        f.Game.Reset();
        f.Game.StartScenario(new(third, new LocalPartyProvider(), null, 0, 7));
        f.Frame();
        Assert.That(third.CurrentState, Is.Not.SameAs(priorState));
        Assert.That(third.ContinuedState, Is.Null);
        Assert.That(f.Boss(BNpcBaseId.NidhoggP6), Is.Not.SameAs(nidhogg));
    }
}
