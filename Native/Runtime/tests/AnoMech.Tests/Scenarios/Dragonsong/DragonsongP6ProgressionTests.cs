using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP6ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();
        internal readonly Game Game=new(){GodMode=true};
        internal readonly DragonsongRun Run;
        internal Fixture(bool numbers=true,bool full=false)
        {
            Run=full?new([new DragonsongP6WyrmsbreathScenario(),new DragonsongP6WrothFlamesScenario(),
                new DragonsongP6TouchdownScenario(),new DragonsongP7Scenario()]):
                new([new DragonsongP6TouchdownScenario(),new DragonsongP7Scenario()]);
            Fake.BattleCharas.Player.Mana=Fake.BattleCharas.Player.MaxMana=10000;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration{DragonsongRealDamage=numbers});
            DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(Run.Phase.Zone,SessionMode.Local);
            Game.StartScenario(new(Run,new LocalPartyProvider(),null,0,2026));Frame();
        }
        internal void Frame()=>Fake.Frame(.05f,Game.Tick);
        internal void Until(float t)
        {
            for(var i=0;i<10000&&Game.Events.Elapsed+.001f<t&&!Game.Paused;i++)Frame();
        }
        internal SimEnemy Dragon(uint id)=>Game.World.Children.OfType<SimEnemy>().Single(e=>e.IsActive&&e.BNpcBaseId==id);
        internal void Kill(uint id,SimCharacter? source=null)=>Dragon(id).ApplyDamage(uint.MaxValue,7,source:source??Game.Player);
        public void Dispose()=>Game.Dispose();
    }

    [TestCase(35f, 8u, true, false, false)]
    [TestCase(55f, 8u, true, false, true)]
    [TestCase(55f, 14u, true, false, false)]
    [TestCase(55f, 8u, true, true, false)]
    [TestCase(55f, 8u, false, false, false)]
    [TestCase(63f, 8u, true, false, false)]
    public void P6DpsBeforeWrothKeepsBothAfahChecksReachable(float clock, uint lightDamagePercent,
        bool owned, bool outsideReach, bool attackLight)
    {
        using var f = new Fixture(full: true);
        f.Until(5);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = owned;
        fight.SourceOwnsP6Healing = owned;
        DragonsongFight.Clock(world, clock);
        f.Frame();
        var light = f.Dragon(BNpcBaseId.HraesvelgrP6);
        var dark = f.Dragon(BNpcBaseId.NidhoggP6);
        var center = f.Game.Player!.Position;
        light.SetPosition(center + new System.Numerics.Vector3(outsideReach ? 100 : 2, 0, 0));
        dark.SetPosition(center);
        light.ApplyDamage(light.MaxHealth * lightDamagePercent / 100, 7, source: f.Game.Player);
        foreach (var member in new SimCharacter[] { f.Game.Player, world.Party.Get(PartyRole.MeleeDpsB)! })
        {
            member.SetPosition(center);
            Assert.That(DragonsongPartyCombat.Target(world, member), Is.SameAs(attackLight ? light : dark));
        }
    }

    [TestCase(BNpcBaseId.NidhoggP6)][TestCase(BNpcBaseId.HraesvelgrP6)]
    public void EachOriginalDragonKeepsOneHpUntilItsOwnActualEnrageStarts(uint id)
    {
        using var f=new Fixture();f.Until(5);
        var other=id==BNpcBaseId.NidhoggP6?BNpcBaseId.HraesvelgrP6:BNpcBaseId.NidhoggP6;
        f.Kill(id);f.Frame();
        Assert.That(f.Dragon(id).Health,Is.EqualTo(1));
        Assert.That(f.Dragon(other).HealthFloor,Is.EqualTo(1));
        f.Dragon(id).Cast(DragonsongActions.Shown(ActionId.RevengeOfTheHordeP6));
        Assert.That(f.Dragon(id).HealthFloor,Is.Zero);
        Assert.That(f.Dragon(other).HealthFloor,Is.EqualTo(1));
        f.Dragon(id).CancelCast(CastCancelReason.Interrupted);
        f.Kill(id);f.Frame();
        Assert.That(f.Dragon(other).IsAlive(),Is.True);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated,Is.False);
    }

    [TestCase(BNpcBaseId.NidhoggP6,55f)][TestCase(BNpcBaseId.HraesvelgrP6,74f)]
    public void BothActualKillsAnchorTheInterludeAndLateKillsDoNotUseTheOldCutoff(uint first,float lastAt)
    {
        using var f=new Fixture();f.Until(53);
        var last=first==BNpcBaseId.NidhoggP6?BNpcBaseId.HraesvelgrP6:BNpcBaseId.NidhoggP6;
        Assert.That(f.Dragon(first).HealthFloor,Is.Zero);
        f.Kill(first);f.Frame();
        f.Until(lastAt);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.Dragons));
        Assert.That(f.Dragon(last).IsAlive(),Is.True);
        f.Kill(last);f.Frame();
        var killAt=DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated,Is.True);
        f.Until(killAt+10);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==ActionId.Resentment),Is.False);
        f.Until(killAt+11);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==ActionId.Resentment),Is.True);
        f.Until(killAt+52.3f);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.Dragons));
        f.Until(killAt+52.9f);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.DragonKing));
    }

    [TestCase(BNpcBaseId.NidhoggP6)][TestCase(BNpcBaseId.HraesvelgrP6)]
    public void ARemainingOriginalDragonFailsOnItsActualEnrageRelease(uint killed)
    {
        using var f=new Fixture();f.Until(53);f.Kill(killed);f.Frame();f.Until(76);
        f.Game.GodMode=false;f.Until(84);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.Dragons));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed,Is.True);
        Assert.That(f.Game.Paused,Is.True);
    }

    [TestCase(BNpcBaseId.NidhoggP6, 55f)]
    [TestCase(BNpcBaseId.HraesvelgrP6, 74f)]
    public void HealersFollowTheLastTwinDeathThroughBothEyesAndTheRoyalShockwave(uint first, float lastAt)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
        f.Until(53);
        f.Kill(first);
        f.Until(lastAt);
        Assert.That(fight.P6InterludeRecovery(world), Is.Null);
        f.Kill(first == BNpcBaseId.NidhoggP6 ? BNpcBaseId.HraesvelgrP6 : BNpcBaseId.NidhoggP6);
        f.Frame();
        var killedAt = fight.Progression!.DefeatedAt;
        var burst = fight.P6InterludeRecovery(world)!.Value;
        Assert.That(burst.At - killedAt, Is.EqualTo(11.58f).Within(.01f));
        Assert.That(burst.Hit, Is.EqualTo(DragonsongNumbers.Unmitigated("P6", ActionId.Resentment)));
        fight.SourceOwnsP6Healing = false;
        Assert.That(fight.P6InterludeRecovery(world), Is.Null);
        fight.SourceOwnsP6Healing = true;
        f.Until(killedAt + 12f);
        var shock = fight.P6InterludeRecovery(world)!.Value;
        Assert.That(shock.At - killedAt, Is.EqualTo(27.644f).Within(.01f));
        Assert.That(shock.Hit, Is.EqualTo(DragonsongNumbers.Unmitigated("P6", ActionId.ShockwaveP7)));
        f.Until(killedAt + 27.5f);
        Assert.That(fight.AlternativeEndRecovery, Is.Not.Null);
        Assert.That(fight.P6InterludeRecovery(world), Is.EqualTo(shock), "Shockwave has released but HP has not settled.");
        f.Until(killedAt + 28f);
        Assert.That(fight.P6InterludeRecovery(world), Is.EqualTo(fight.AlternativeEndRecovery));
        Assert.That(fight.AlternativeEndRecovery?.At - killedAt, Is.EqualTo(43.334f).Within(.1f));
        f.Until(killedAt + 53f);
        Assert.That(fight.P6InterludeRecovery(world), Is.Null);
    }

    [TestCase(BNpcBaseId.NidhoggP6)] [TestCase(BNpcBaseId.HraesvelgrP6)]
    public void TwinBurnKeepsTheRealDeadlineThroughOneDragonDeathAndRestoresHealingInTheInterlude(uint first)
    {
        using var f = new Fixture();
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = fight.SourceOwnsP6Healing = true;
        var progress = fight.Progression!;
        f.Until(50);
        Assert.That(progress.TwinEnrageRemaining(), Is.Null);
        f.Until(53);
        Assert.That(progress.TwinEnrageRemaining(), Is.InRange(20f, 25f));
        Assert.That(fight.TwinBurnHealingCanWait(world), Is.False);
        f.Until(62);
        foreach (var member in world.Party.ActiveMembers())
            f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
        Assert.That(fight.TwinBurnHealingCanWait(world), Is.True);
        var sch = world.Party.Get(PartyRole.ShieldHealer)!;
        Assert.That(fight.GroupHealApproaching(world, sch, 186), Is.False);
        Assert.That(fight.NextGroupHealSlot(world, sch, 186, 0), Is.Null);
        var local = world.Party.Get(PartyRole.MeleeDpsB)!;
        var patient = f.Fake.BattleCharas.ActorAt(local.Proxy!.Slot)!;
        patient.Health = local.MaxHealth / 4;
        Assert.That(fight.TwinBurnHealingCanWait(world), Is.False);
        patient.Health = local.MaxHealth;
        var remaining = progress.TwinEnrageRemaining();
        f.Kill(first);
        f.Frame();
        Assert.That(progress.TwinEnrageRemaining(), Is.GreaterThan(0f).And.LessThan(remaining!.Value));
        f.Kill(first == BNpcBaseId.NidhoggP6 ? BNpcBaseId.HraesvelgrP6 : BNpcBaseId.NidhoggP6);
        f.Frame();
        Assert.That(progress.TwinEnrageRemaining(), Is.Null);
        Assert.That(fight.TwinBurnHealingCanWait(world), Is.False);
    }

    [Test]
    public void AClonedDragonCastCannotOpenTheOriginalDeathFloor()
    {
        using var f=new Fixture();f.Until(5);
        var clone=f.Game.World.SpawnEnemy(new(BNpcBaseId.NidhoggP6))!;f.Frame();
        clone.Cast(DragonsongActions.Shown(ActionId.RevengeOfTheHordeP6));
        Assert.That(f.Dragon(BNpcBaseId.HraesvelgrP6).HealthFloor,Is.EqualTo(1));
        var original=f.Game.World.Children.OfType<SimEnemy>().First(e=>e!=clone&&e.BNpcBaseId==BNpcBaseId.NidhoggP6);
        Assert.That(original.HealthFloor,Is.EqualTo(1));
    }

    [TestCase(BNpcBaseId.NidhoggP6)]
    [TestCase(BNpcBaseId.HraesvelgrP6)]
    public void BothEyeActorsArriveOnceAfterTheLastDragonDies(uint first)
    {
        using var f = new Fixture();
        var last = first == BNpcBaseId.NidhoggP6 ? BNpcBaseId.HraesvelgrP6 : BNpcBaseId.NidhoggP6;
        uint[] Eyes() => f.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && e.BNpcBaseId is BNpcBaseId.LeftEye or BNpcBaseId.RightEye)
            .Select(e => e.BNpcBaseId).ToArray();
        f.Until(53);
        f.Kill(first);
        f.Until(59);
        Assert.That(f.Dragon(last).IsAlive(), Is.True);
        Assert.That(Eyes(), Is.Empty);
        f.Kill(last);
        f.Frame();
        var killedAt = DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        f.Until(killedAt + 3.7f);
        Assert.That(Eyes(), Is.Empty);
        f.Until(killedAt + 4.1f);
        Assert.That(Eyes(), Is.EquivalentTo(new[] { BNpcBaseId.LeftEye, BNpcBaseId.RightEye }));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.Resentment), Is.False);
    }

    [Test]
    public void CancelledActualEnragesDoNotInventDeathsOrAnInterlude()
    {
        using var f=new Fixture();f.Until(53);
        f.Dragon(BNpcBaseId.NidhoggP6).CancelCast(CastCancelReason.Interrupted);
        f.Dragon(BNpcBaseId.HraesvelgrP6).CancelCast(CastCancelReason.Interrupted);
        f.Until(125);
        Assert.That(f.Dragon(BNpcBaseId.NidhoggP6).IsAlive(),Is.True);
        Assert.That(f.Dragon(BNpcBaseId.HraesvelgrP6).IsAlive(),Is.True);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.Dragons));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed,Is.False);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(e=>e.BNpcBaseId==BNpcBaseId.LeftEye),Is.False);
    }

    [Test]
    public void ACloneDeathCannotReplaceARequiredOriginalDeath()
    {
        using var f=new Fixture();f.Until(53);f.Kill(BNpcBaseId.NidhoggP6);f.Frame();
        var clone=f.Game.World.SpawnEnemy(new(BNpcBaseId.HraesvelgrP6))!;f.Frame();
        clone.HealthFloor=0;clone.ApplyDamage(uint.MaxValue,7,source:f.Game.Player);f.Frame();
        Assert.That(clone.Dead,Is.True);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated,Is.False);
    }

    [Test]
    public void ContinuousP6KeepsTheSameOriginalsThroughAllThreeBlocks()
    {
        using var f=new Fixture(full:true);
        var nid=f.Dragon(BNpcBaseId.NidhoggP6);var hrae=f.Dragon(BNpcBaseId.HraesvelgrP6);
        f.Until(165);
        Assert.That(f.Run.Current,Is.TypeOf<DragonsongP6TouchdownScenario>());
        Assert.That(f.Dragon(BNpcBaseId.NidhoggP6),Is.SameAs(nid));
        Assert.That(f.Dragon(BNpcBaseId.HraesvelgrP6),Is.SameAs(hrae));
        Assert.That(nid.HealthFloor,Is.Zero);Assert.That(hrae.HealthFloor,Is.Zero);
        f.Kill(BNpcBaseId.NidhoggP6);f.Kill(BNpcBaseId.HraesvelgrP6);f.Frame();
        var at=DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        f.Until(at+52.9f);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.DragonKing));
    }

    [Test]
    public void NonnumericalPracticeRetainsItsTimedEnding()
    {
        using var f=new Fixture(numbers:false);f.Until(119);
        Assert.That(f.Run.Phase,Is.SameAs(DragonsongZone.DragonKing));
    }
}
