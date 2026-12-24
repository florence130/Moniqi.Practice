using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class NativeHealerBarrierTests
{
    private FakeGame fake=null!;
    private Game game=null!;
    private OwnedWorldCombatTransport transport=null!;
    private SimPartyNpc healer=null!,target=null!,other=null!;
    private CombatActorToken source=null!,recipient=null!,second=null!,enemy=null!;
    private long generation;
    [SetUp] public void Setup()
    {
        fake=FakeGame.Install();game=new();generation=1;
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=25;game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
        healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(p=>p.ClassJob==28);
        target=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        transport=new(game.World,Guid.NewGuid(),()=>generation,()=>true,()=>true);
        Assert.That(transport.TryBind(healer,out var h),Is.True);source=h!;
        Assert.That(transport.TryBind(target,out var t),Is.True);recipient=t!;
        Assert.That(transport.TryBind(other,out var o),Is.True);second=o!;
        Assert.That(transport.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile),out var e),Is.True);enemy=e!;
    }
    [TearDown] public void Stop(){transport.ClearExactShields();game.Dispose();}
    private byte? Hud(SimPartyNpc actor)=>((ICombatShieldReadback)actor.Proxy!).ReadCombatShieldPercent();
    private CombatNativeHealerBarrierPlan Prepare(uint action=185,uint job=28,int level=90,bool critical=false,bool emergency=false,CombatActorToken? to=null)
    {
        var plan=transport.PrepareHealerBarrier(source,to??recipient,job,action,level,1000,critical,emergency,out var reason);
        Assert.That(plan,Is.Not.Null,reason);return plan!;
    }
    private CombatResolutionResult Confirm(CombatNativeHealerBarrierPlan plan,CombatActorToken? to=null)=>new(plan.Execution,"applied","Synthetic confirmed healing receipt",
        plan.Amount.TotalHealing,0,target.Health,target.Health,123,true,ActionId:plan.Amount.Action,SourceEntityId:source.EntityId,TargetEntityId:(to??recipient).EntityId);
    private void Commit(CombatNativeHealerBarrierPlan plan,CombatActorToken? to=null)=>Assert.That(transport.CommitHealerBarrier(plan,Confirm(plan,to)).State,Is.EqualTo("registered"));
    [TestCase(32u, 7393u, 7, 1178)]
    [TestCase(30u, 2241u, 20, 488)]
    public void Party100PersonalShieldOverVeilAndAdloPreservesTheScholarBalance(uint job, uint action, int duration, int status)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { BarrierOrderProfile = CombatBarrierOrderProfile.Party100V1 };
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var owner), Is.True);
        Assert.That(transport.TryBind(other, out var paladin), Is.True);
        source = scholar!;
        recipient = owner!;
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = (byte)job;
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.ClassJob = 19;
        Commit(Prepare(level: 100));
        uint scholarHp = target.ConfirmedShieldHp;
        Assert.That(scholarHp, Is.Positive);
        Assert.That(transport.DeployDivineVeil100(paladin!, 50, Guid.NewGuid()), Is.True);
        var veilHp = target.ConfirmedShieldHp - scholarHp;
        var personal = transport.PreparePercentBarrier(recipient, recipient, job, action, 100, duration, out var reason);
        Assert.That(personal, Is.Not.Null, reason);
        var release = new CombatResolutionResult(personal!.Execution, "applied", "Confirmed self barrier",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 2, ResponseEmissionStarted: true,
            ActionId: action, SourceEntityId: recipient.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(personal, release).State, Is.EqualTo("registered"));
        var hit = transport.PrepareEncounterShieldAbsorption(target, personal.Amount + veilHp + 1);
        Assert.That(hit, Is.Not.Null);
        Assert.That(hit!.HealthDamage, Is.Zero);
        var execution = Guid.NewGuid();
        Assert.That(hit.Commit(execution), Is.True);
        hit.Confirm(execution);
        Assert.That(target.FindStatus((ushort)status, target.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1362, other.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(scholarHp - 1));
    }

    [Test]
    public void CrestOnSeraphicVeilAndGalvanizePreservesTheConfirmedLayerOrder()
    {
        Assert.That(CombatPartyBarrierOrder100.Find([1917u, 297u, 2597u])?.Statuses, Is.EqualTo(new uint[] { 2597, 1917, 297 }));
        Assert.That(CombatPartyBarrierOrder100.Find([1917u, 297u, 2597u, 1457u]), Is.Null);
    }

    [TestCase(488u, 1917u, 1362u, 297u)]
    [TestCase(3903u, 1362u, 2697u, 297u)]
    public void FourPartyShieldsUseTheReviewedOrderAcrossLinkedAbsorptions(uint first, uint second, uint third, uint fourth)
    {
        Assert.That(CombatPartyBarrierOrder100.Find([third, fourth, second, first])?.Statuses,
            Is.EqualTo(new[] { first, second, third, fourth }));
        Assert.That(CombatPartyBarrierOrder100.Find([first, second, first, fourth]), Is.Null);
        Assert.That(CombatPartyBarrierOrder100.Find([first, second, 1457, fourth]), Is.Null);
    }

    [Test]
    public void Party100BenisonVeilAndGalvanizeUseTheirObservedOrderOnAnEncounterHit()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        var white = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.ClassJob = 19;
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var ally), Is.True);
        Assert.That(transport.TryBind(other, out var paladin), Is.True);
        Assert.That(transport.TryBind(white, out var mage), Is.True);
        source = scholar!;
        recipient = ally!;
        Commit(Prepare(level: 100));
        uint galvanize = target.ConfirmedShieldHp;
        Assert.That(transport.DeployDivineVeil100(paladin!, 50, Guid.NewGuid()), Is.True);
        uint veil = target.ConfirmedShieldHp - galvanize;
        Assert.That(veil, Is.Positive);
        Assert.That(transport.RegisterPotencyShield100(mage!, recipient, 7432, 28870), Is.True);
        Assert.That(transport.TryPrepareShield(recipient, target.ConfirmedShieldHp, 28870 + veil + 1,
            out var absorption, out var why), Is.True, why);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), absorption!, out why), Is.True, why);
        Assert.That(target.FindStatus(1218, white.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1362, other.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(galvanize - 1));
    }

    [Test]
    public void EdenConcitationCanLandAfterImprovisedFinish()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        transport.TryBind(healer, out var scholar);
        transport.TryBind(target, out var ally);
        transport.TryBind(other, out var dancer);
        source = scholar!;
        recipient = ally!;
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.ClassJob = 38;
        var finish = transport.PreparePercentBarrier(dancer!, recipient, 38, 25789, 100, 30, out var reason);
        Assert.That(finish, Is.Not.Null, reason);
        var receipt = new CombatResolutionResult(finish!.Execution, "applied", "Confirmed Improvised Finish",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 2, ResponseEmissionStarted: true,
            ActionId: 25789, SourceEntityId: dancer!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(finish, receipt).State, Is.EqualTo("registered"));
        var shield = Prepare(37013, level: 100);
        Commit(shield);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(finish.Amount + shield.Amount.Barriers.Single().Amount));
        Assert.That(target.FindStatus(2697, other.GameObjectId), Is.Not.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
    }

    [TestCase(1218u)]
    [TestCase(1362u)]
    public void Party100ImprovisedFinishConsumesTheOuterBarrierBeforeGalvanize(uint outer)
    {
        var order = CombatPartyBarrierOrder100.Find(new uint[] { 297, outer, 2697 });
        Assert.That(order, Is.Not.Null);
        Assert.That(order!.Statuses, Is.EqualTo(new uint[] { outer, 2697, 297 }));
        Assert.That(CombatPartyBarrierOrder100.Find(new uint[] { 297, outer, 2697, 1918 }), Is.Null);
    }

    [Test]
    public void ImprovisedFinishOverCriticalAdloKeepsTheRemainingGalvanize()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { BarrierOrderProfile = CombatBarrierOrderProfile.Party100V1 };
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var ally), Is.True);
        Assert.That(transport.TryBind(other, out var dancer), Is.True);
        source = scholar!;
        recipient = ally!;
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.ClassJob = 38;
        Commit(Prepare(level: 100, critical: true));
        uint adlo = target.ConfirmedShieldHp / 2;
        Assert.That(adlo, Is.GreaterThan(1));
        var finish = transport.PreparePercentBarrier(dancer!, recipient, 38, 25789, 100, 30, out var reason);
        Assert.That(finish, Is.Not.Null, reason);
        var release = new CombatResolutionResult(finish!.Execution, "applied", "Confirmed Improvised Finish",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 2, ResponseEmissionStarted: true,
            ActionId: 25789, SourceEntityId: dancer!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(finish, release).State, Is.EqualTo("registered"));
        var hit = transport.PrepareEncounterShieldAbsorption(target, finish.Amount + adlo + 1);
        Assert.That(hit, Is.Not.Null);
        Assert.That(hit!.HealthDamage, Is.Zero);
        var execution = Guid.NewGuid();
        Assert.That(hit.Commit(execution), Is.True);
        hit.Confirm(execution);
        Assert.That(target.FindStatus(2697, other.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1918, healer.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(adlo - 1));
    }
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(223)]
    [TestCase(2023)]
    public void SelectedShakeAfterCriticalAdloKeepsEachOriginalRemainingAmount(int beyondShake)
    {
        Commit(Prepare(critical: true));
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        Assert.That(transport.TryBind(warrior, out var provider), Is.True);
        var shake = transport.PrepareDsrShake(provider!, recipient, CombatShieldDefinitions.DsrShakeProfile,
            90, 15, 30, Guid.NewGuid(), out var reason);
        Assert.That(shake, Is.Not.Null, reason);
        var confirmed = new CombatResolutionResult(shake!.Execution, "applied", "Original native barrier receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7388, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(shake, confirmed).State, Is.EqualTo("registered"));
        var total = target.ConfirmedShieldHp;
        var adlo = (total - shake.Amount) / 2;
        var hit = checked((uint)((long)shake.Amount + beyondShake));
        Assert.That(transport.TryPrepareShield(recipient, total, hit, out var planned, out reason), Is.True, reason);
        var remaining = planned!.Preview.Entries.ToDictionary(entry => entry.Key.StatusId, entry => entry.After);
        Assert.Multiple(() =>
        {
            Assert.That(remaining[1457], Is.EqualTo(Math.Max(0, -beyondShake)));
            Assert.That(remaining[1918], Is.EqualTo(Math.Max(0, (long)adlo - Math.Max(0, beyondShake))));
            Assert.That(remaining[297], Is.EqualTo(adlo - Math.Max(0L, beyondShake - (long)adlo)));
        });
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), planned, out reason), Is.True, reason);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(total - hit));
    }

    [TestCase(186u, false, true)]
    [TestCase(185u, true, true)]
    [TestCase(186u, false, false)]
    public void ScholarBarrierAfterSeraphicVeilPreservesBothOriginalAmounts(uint action, bool critical, bool selected)
    {
        const uint veilHp = 5052, heal = 4491;
        var veil = selected
            ? transport.PrepareDsrPetBarrierAtApplication(source, recipient, veilHp, false, 30, out var reason, Guid.NewGuid())
            : transport.PrepareHealerBarrier(source, recipient, 28, 16547, 90, veilHp, false, false, out reason);
        Assert.That(veil, Is.Not.Null, reason);
        Commit(veil!);
        var cast = transport.PrepareHealerBarrier(source, recipient, 28, action, 90, heal, critical, false, out reason);
        if (!selected)
        {
            Assert.That(cast, Is.Null);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(veilHp));
            return;
        }
        Assert.That(cast, Is.Not.Null, reason);
        Commit(cast!);
        var remaining = target.ConfirmedShieldHp;
        Assert.That(remaining, Is.GreaterThan(veilHp));
        foreach (var damage in new[] { veilHp - 1, 2u })
        {
            Assert.That(transport.TryPrepareShield(recipient, remaining, damage, out var hit, out reason), Is.True, reason);
            var pet = hit!.Preview.Entries.Single(entry => entry.Key.StatusId == 1917);
            Assert.That(pet.After, Is.EqualTo(damage == 2 ? 0 : 1));
            Assert.That(transport.ConsumeShield(Guid.NewGuid(), hit, out reason), Is.True, reason);
            remaining -= damage;
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(remaining));
        }
        Assert.That(target.FindStatus(1917, healer.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(transport.PrepareHealerBarrier(source, recipient, 28, action, 90, heal, critical, false, out _), Is.Null);
    }

    [Test]
    public void SelectedShakeAfterSeraphicVeilSettlesRepeatedSharedHits() =>
        CheckShakeAndSeraphicVeil(false);

    [TestCase(605, true)]
    [TestCase(605, false)]
    [TestCase(635, true)]
    [TestCase(635, false)]
    [TestCase(0, true)]
    public void OwnedLevel90ConsolationAndShakeRespectBothApplicationOrders(int itemLevel, bool shakeFirst)
    {
        var sync = itemLevel switch
        {
            605 => CombatJobSync.Level90Item605V1,
            635 => CombatJobSync.Level90Item635V1,
            _ => CombatJobSync.Standalone,
        };
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true) { JobSync = sync };
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var member), Is.True);
        source = scholar!;
        recipient = member!;
        CheckShakeAndSeraphicVeil(shakeFirst, sync == CombatJobSync.Standalone);
    }

    private void CheckShakeAndSeraphicVeil(bool shakeFirst, bool reject = false)
    {
        const uint veilHp = 7912, firstHit = 3529;
        void Consolation()
        {
            var veil = transport.PrepareDsrPetBarrierAtApplication(source, recipient, veilHp, false, 30, out var why, Guid.NewGuid());
            if (reject) { Assert.That(veil, Is.Null); return; }
            Assert.That(veil, Is.Not.Null, why);
            Commit(veil!);
        }
        if (!shakeFirst) Consolation();
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        Assert.That(transport.TryBind(warrior, out var provider), Is.True);
        var shake = transport.PrepareDsrShake(provider!, recipient, CombatShieldDefinitions.DsrShakeProfile,
            90, 15, 30, Guid.NewGuid(), out var reason);
        Assert.That(shake, Is.Not.Null, reason);
        var receipt = new CombatResolutionResult(shake!.Execution, "applied", "Original barrier receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7388, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(shake, receipt).State, Is.EqualTo("registered"));
        if (shakeFirst) Consolation();
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shake.Amount + (reject ? 0 : veilHp)));
        if (reject) return;
        var before = target.Health;
        foreach (uint damage in new[] { firstHit, veilHp - firstHit + 223 })
        {
            var settlement = transport.PrepareEncounterShieldAbsorption(target, damage);
            Assert.That(settlement, Is.Not.Null);
            var execution = Guid.NewGuid();
            Assert.That(settlement!.HealthDamage, Is.Zero);
            Assert.That(settlement.Commit(execution), Is.True);
            settlement.Confirm(execution);
            if (damage == firstHit) Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shake.Amount + veilHp - firstHit));
        }
        Assert.That(target.FindStatus(1917, healer.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1457, warrior.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shake.Amount - 223));
        Assert.That(target.Health, Is.EqualTo(before));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ManawardAndSelectedShakeConsumeOnlyConfirmedDamage(bool shakeFirst)
    {
        var mage = game.Player!;
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        Assert.That(transport.TryBind(mage, out var player), Is.True);
        Assert.That(transport.TryBind(warrior, out var tank), Is.True);
        uint Grant(bool shake)
        {
            var provider = shake ? tank! : player!;
            var execution = Guid.NewGuid();
            var plan = shake
                ? transport.PrepareDsrShake(provider, player!, CombatShieldDefinitions.DsrShakeProfile, 90, 15, 30, execution, out var reason)
                : transport.PreparePercentBarrier(provider, player!, 25, 157, 90, 20, out reason, execution);
            Assert.That(plan, Is.Not.Null, reason);
            var release = new CombatResolutionResult(execution, "applied", "Native barrier release", 0, 0,
                mage.Health, mage.Health, 124, true, ActionId: shake ? 7388u : 157u, SourceEntityId: provider.EntityId, TargetEntityId: player!.EntityId);
            Assert.That(transport.CommitPercentBarrier(plan!, release).State, Is.EqualTo("registered"));
            return plan!.Amount;
        }
        var first = Grant(shakeFirst);
        var second = Grant(!shakeFirst);
        var ward = shakeFirst ? second : first;
        var shake = shakeFirst ? first : second;
        Assert.That(transport.TryPrepareShield(player!, ward + shake, ward / 3, out var hit, out var reason), Is.True, reason);
        var balances = hit!.Preview.Entries.ToDictionary(entry => entry.Key.StatusId, entry => entry.After);
        Assert.That(balances[168], Is.EqualTo(ward - ward / 3));
        Assert.That(balances[1457], Is.EqualTo(shake));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), hit, out reason), Is.True, reason);
        Assert.That(mage.ConfirmedShieldHp, Is.EqualTo(ward + shake - ward / 3));
    }

    [Test]
    public void DivineVeilExpiresIndependentlyAndCannotBePreparedForADeadMember()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = CombatJobSync.Level90Item635V1 };
        var paladin = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 19);
        Assert.That(transport.TryBind(paladin, out var provider), Is.True);
        Assert.That(transport.TryBind(target, out var member), Is.True);
        var plan = transport.PrepareDivineVeil90(provider!, member!, Guid.NewGuid(), out var reason);
        Assert.That(plan, Is.Not.Null, reason);
        var receipt = new CombatResolutionResult(plan!.Execution, "applied", "Confirmed Veil", 0, 0, target.Health,
            target.Health, 124, true, ActionId: 3540, SourceEntityId: provider!.EntityId, TargetEntityId: member!.EntityId);
        Assert.That(transport.CommitPercentBarrier(plan, receipt).State, Is.EqualTo("registered"));
        game.Events.Advance(29);
        Assert.That(transport.ExactShieldHp(member), Is.EqualTo(paladin.MaxHealth / 10));
        game.Events.Advance(2);
        Assert.That(transport.CaptureExactShields(), Is.Empty);
        Assert.That(Hud(target), Is.Zero);
        Assert.That(target.FindStatus(1362, paladin.GameObjectId), Is.Null);
        target.Die(3540, "Expired barrier test");
        Assert.That(transport.PrepareDivineVeil90(provider, member, Guid.NewGuid(), out _), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DivineVeilAndGalvanizeKeepTheirOwnBalancesAtLevel90(bool veilFirst)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = CombatJobSync.Level90Item635V1 };
        var paladin = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 19);
        Assert.That(transport.TryBind(paladin, out var provider), Is.True);
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var member), Is.True);
        source = scholar!;
        recipient = member!;
        if (!veilFirst) Commit(Prepare(186));
        var veil = transport.PrepareDivineVeil90(provider!, recipient, Guid.NewGuid(), out var reason);
        Assert.That(veil, Is.Not.Null, reason);
        var receipt = new CombatResolutionResult(veil!.Execution, "applied", "Confirmed Veil", 0, 0, target.Health,
            target.Health, 124, true, ActionId: 3540, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(veil, receipt).State, Is.EqualTo("registered"));
        Assert.That(transport.CommitPercentBarrier(veil, receipt).Amount, Is.EqualTo(paladin.MaxHealth / 10));
        if (veilFirst) Commit(Prepare(186));
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(veil.Amount + 1600));
        Assert.That(transport.TryPrepareShield(recipient, veil.Amount + 1600, veil.Amount + 223, out var hit, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), hit!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1362, paladin.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(1377));
    }

    [TestCase(false, 185u, 1800u)]
    [TestCase(true, 185u, 1800u)]
    [TestCase(true, 186u, 1600u)]
    public void SelectedShakeAbsorbsBeforeGalvanizeOnTheSameNativeRecipient(bool shakeFirst, uint spell, uint galvanize)
    {
        if (shakeFirst)
        {
            transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
                { JobSync = CombatJobSync.Level90Item605V1 };
            Assert.That(transport.TryBind(healer, out var scholar), Is.True);
            Assert.That(transport.TryBind(target, out var member), Is.True);
            source = scholar!;
            recipient = member!;
        }
        else Commit(Prepare(spell));
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        Assert.That(transport.TryBind(warrior, out var provider), Is.True);
        var shake = transport.PrepareDsrShake(provider!, recipient, CombatShieldDefinitions.DsrShakeProfile,
            90, 15, 30, Guid.NewGuid(), out var reason);
        Assert.That(shake, Is.Not.Null, reason);
        var release = new CombatResolutionResult(shake!.Execution, "applied", "Original native barrier receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7388, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(shake, release).State, Is.EqualTo("registered"));
        if (shakeFirst) Commit(Prepare(spell));
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shake.Amount + galvanize));
        Assert.That(transport.TryPrepareShield(recipient, shake.Amount + galvanize, shake.Amount + 223, out var hit, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), hit!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1457, warrior.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(transport.TryPrepareShield(recipient, galvanize - 223, 1, out _, out reason), Is.True, reason);
    }

    [TestCase(18995u, 18995u)]
    [TestCase(28474u, 9516u)]
    public void SelectedCriticalAdloAbsorbsGigaflareAndCarriesTheBalanceIntoTheNextHit(uint damage, uint balance)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true) { JobSync = CombatJobSync.Level90Item605V1 };
        Assert.That(transport.TryBind(healer, out var scholar) && scholar != null, Is.True);
        Assert.That(transport.TryBind(target, out var tank) && tank != null, Is.True);
        source = scholar!;
        recipient = tank!;
        var critical = transport.PrepareHealerBarrier(source, recipient, 28, 185, 90, 10553, true, false, out var reason);
        Assert.That(critical, Is.Not.Null, reason);
        Commit(critical!);
        uint Absorb(uint hit)
        {
            var impact = transport.PrepareEncounterShieldAbsorption(target, hit);
            Assert.That(impact, Is.Not.Null);
            var execution = Guid.NewGuid();
            Assert.That(impact!.IsCurrent() && impact.Commit(execution), Is.True);
            impact.Confirm(execution);
            return impact.HealthDamage;
        }
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(37990));
        Assert.That(Absorb(damage), Is.Zero);
        Assert.That(target.FindStatus(1918, healer.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(balance));
        Assert.That(Absorb(balance + 1000), Is.EqualTo(1000));
        Assert.That(target.ConfirmedShieldHp, Is.Zero);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Null);
    }

    [Test]
    public void StrongerDeployedGalvanizeKeepsItsOwnBalanceBehindExistingCatalyze()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        Assert.That(transport.TryBind(target, out var original), Is.True);
        Assert.That(transport.TryBind(other, out var donor), Is.True);
        source = scholar!;
        recipient = original!;
        var critical = transport.PrepareHealerBarrier(source, recipient, 28, 185, 100, 1000, true, false, out var reason);
        Assert.That(critical, Is.Not.Null, reason);
        Commit(critical!);
        var larger = transport.PrepareHealerBarrier(source, donor!, 28, 185, 100, 2000, false, false, out reason);
        Assert.That(larger, Is.Not.Null, reason);
        Commit(larger!, donor);
        Assert.That(transport.DeployGalvanize(source, donor!, 30), Is.True);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(5400));
        foreach (var (hit, catalyze, galvanize) in new[] { (1500u, 300u, 3600u), (500u, 0u, 3400u) })
        {
            Assert.That(transport.TryPrepareShield(recipient, target.ConfirmedShieldHp, hit, out var plan, out reason), Is.True, reason);
            var entries = plan!.Preview.Entries.ToDictionary(entry => entry.Key.StatusId);
            Assert.That(entries[1918].After, Is.EqualTo(catalyze));
            Assert.That(entries[297].After, Is.EqualTo(galvanize));
            Assert.That(transport.ConsumeShield(Guid.NewGuid(), plan, out reason), Is.True, reason);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(catalyze + galvanize));
        }
    }

    [Test]
    public void SelectedBenisonAfterCriticalAdloSurvivesConsecutiveEyeHitsWithExactBalances()
    {
        var critical = transport.PrepareHealerBarrier(source, recipient, 28, 185, 90, 10553, true, false, out var why);
        Assert.That(critical, Is.Not.Null, why);
        Commit(critical!);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(37990));
        Assert.That(transport.TryPrepareShield(recipient, 37990, 14159, [1918u, 297u],
            "Prior Catalyze consumption on the original P4 tank", out var prior, out why), Is.True, why);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), prior!, out why), Is.True, why);
        var whm = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        Assert.That(transport.TryBind(whm, out var provider), Is.True);
        var benison = transport.PrepareDsrBenison(provider!, recipient, CombatDsrHealerSupportRules.Profile90,
            90, 11230, 15, Guid.NewGuid(), out why);
        Assert.That(benison, Is.Not.Null, why);
        var release = new CombatResolutionResult(benison!.Execution, "applied", "Original Benison receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7432, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitDsrBenison(benison, release).State, Is.EqualTo("registered"));
        void Absorb(uint damage, uint expectedHp)
        {
            Assert.That(transport.TryPrepareShield(recipient, target.ConfirmedShieldHp, damage, out _, out var reason), Is.True, reason);
            var hit = transport.PrepareEncounterShieldAbsorption(target, damage);
            Assert.That(hit, Is.Not.Null, $"Incoming {damage} against {target.ConfirmedShieldHp} shield HP");
            Assert.That(hit!.HealthDamage, Is.Zero);
            var execution = Guid.NewGuid();
            Assert.That(hit.IsCurrent(), Is.True);
            Assert.That(hit.Commit(execution), Is.True);
            hit.Confirm(execution);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(expectedHp));
        }
        Absorb(10866, 24195);
        Assert.That(target.FindStatus(1218, whm.GameObjectId), Is.Not.Null);
        Absorb(5400, 18795);
        Assert.That(target.FindStatus(1218, whm.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1918, healer.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Absorb(18795, 0);
    }

    [TestCase(true, false, false, false, true)]
    [TestCase(false, true, false, false, true)]
    [TestCase(true, true, false, false, true)]
    [TestCase(false, true, true, false, true)]
    [TestCase(false, true, false, true, true)]
    [TestCase(true, false, false, false, false)]
    public void DsrSelfBlackestNightAfterHealerShields(bool benison, bool scholarShield, bool critical, bool pet, bool selected)
    {
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = 32;
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = selected ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        Assert.That(transport.TryBind(target, out var owner), Is.True);
        Assert.That(transport.TryBind(healer, out var scholar), Is.True);
        recipient = owner!;
        source = scholar!;
        if (pet)
        {
            var veil = transport.PrepareDsrPetBarrierAtApplication(source, recipient, 5052, false, 30, out var why, Guid.NewGuid());
            Assert.That(veil, Is.Not.Null, why);
            Commit(veil!);
        }
        if (scholarShield) Commit(Prepare(critical: critical));
        if (benison)
        {
            var whm = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
            Assert.That(transport.TryBind(whm, out var provider), Is.True);
            var barrier = transport.PrepareDsrBenison(provider!, recipient, CombatDsrHealerSupportRules.Profile90,
                90, 11230, 15, Guid.NewGuid(), out var why);
            Assert.That(barrier, Is.Not.Null, why);
            var release = new CombatResolutionResult(barrier!.Execution, "applied", "Benison", 0, 0,
                target.Health, target.Health, 124, true, ActionId: 7432, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
            Assert.That(transport.CommitDsrBenison(barrier, release).State, Is.EqualTo("registered"));
        }
        var before = target.ConfirmedShieldHp;
        var personal = transport.PreparePercentBarrier(recipient, recipient, 32, 7393, 90, 7, out var reason);
        if (!selected)
        {
            Assert.That(personal, Is.Null);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(before));
            return;
        }
        Assert.That(personal, Is.Not.Null, reason);
        var self = new CombatResolutionResult(personal!.Execution, "applied", "Blackest Night",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 125, ResponseEmissionStarted: true,
            ActionId: 7393, SourceEntityId: recipient.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(personal, self).State, Is.EqualTo("registered"));
        Assert.That(transport.PreparePercentBarrier(recipient, recipient, 32, 7393, 90, 7, out _), Is.Null);
        Assert.That(transport.TryPrepareShield(recipient, before + personal.Amount, personal.Amount + 111,
            out var first, out reason), Is.True, reason);
        var next = benison ? 1218 : pet ? 1917 : critical ? 1918 : 297;
        Assert.That(first!.Preview.Entries.Single(e => e.Key.StatusId == next).Absorbed, Is.EqualTo(111));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), first, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1178, target.GameObjectId), Is.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(before - 111));
    }

    [TestCase(true, 13105u, 7783u)]
    [TestCase(true, 11230u, 5060u)]
    [TestCase(false, 11230u, 5060u)]
    public void DsrSelfBlackestNightBreaksBeforeBenisonOnMights(bool selected, uint benison, uint spill)
    {
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = 32;
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = selected ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        Assert.That(transport.TryBind(target, out var owner), Is.True);
        recipient = owner!;
        var personal = transport.PreparePercentBarrier(recipient, recipient, 32, 7393, 90, 7, out var reason);
        Assert.That(personal, Is.Not.Null, reason);
        var self = new CombatResolutionResult(personal!.Execution, "applied", "Confirmed self barrier",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 2, ResponseEmissionStarted: true,
            ActionId: 7393, SourceEntityId: recipient.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(personal, self).State, Is.EqualTo("registered"));
        var whiteMage = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        Assert.That(transport.TryBind(whiteMage, out var provider), Is.True);
        var barrier = transport.PrepareDsrBenison(provider!, recipient, CombatDsrHealerSupportRules.Profile90,
            90, benison, 15, Guid.NewGuid(), out reason);
        Assert.That(barrier, Is.Not.Null, reason);
        var release = new CombatResolutionResult(barrier!.Execution, "applied", "Original Benison action receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7432, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitDsrBenison(barrier, release).State, Is.EqualTo("registered"));
        Assert.That(transport.TryPrepareShield(recipient, personal.Amount + benison, personal.Amount + spill,
            out var first, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), first!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1178, target.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1218, whiteMage.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(benison - spill));
        Assert.That(transport.TryPrepareShield(recipient, benison - spill, benison - spill + 32561,
            out var next, out reason), Is.True, reason);
        Assert.That(next!.Preview.RemainingDamage, Is.EqualTo(32561));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), next, out reason), Is.True, reason);
        Assert.That(target.ConfirmedShieldHp, Is.Zero);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public void DsrHolosAndBenisonOnFaith(bool selected, bool benisonFirst)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = selected ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob = 40;
        var whm = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        Assert.That(transport.TryBind(healer, out var sage), Is.True);
        Assert.That(transport.TryBind(whm, out var provider), Is.True);
        Assert.That(transport.TryBind(target, out var tank), Is.True);
        source = sage!;
        recipient = tank!;
        const uint holos = 6739, benison = 11230, faith = 1855;
        void AddHolos()
        {
            var shield = transport.PrepareHealerBarrier(source, recipient, 40, 24310, 90, holos, false, false, out var why);
            Assert.That(shield, Is.Not.Null, why);
            Commit(shield!);
        }
        if (!benisonFirst) AddHolos();
        var barrier = transport.PrepareDsrBenison(provider!, recipient, CombatDsrHealerSupportRules.Profile90,
            90, benison, 15, Guid.NewGuid(), out var reason);
        Assert.That(barrier, Is.Not.Null, reason);
        var release = new CombatResolutionResult(barrier!.Execution, "applied", "Benison", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7432, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitDsrBenison(barrier, release).State, Is.EqualTo("registered"));
        if (benisonFirst) AddHolos();
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(benison + holos));
        Assert.That(transport.TryPrepareShield(recipient, benison + holos, faith, out var first, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), first!, out reason), Is.True, reason);
        var firstStatus = selected || benisonFirst ? 1218u : 3365u;
        Assert.That(first!.Preview.Entries.Single(e => e.Key.StatusId == 1218).After,
            Is.EqualTo(firstStatus == 1218 ? benison - faith : benison));
        Assert.That(first.Preview.Entries.Single(e => e.Key.StatusId == 3365).After,
            Is.EqualTo(firstStatus == 3365 ? holos - faith : holos));
        Assert.That(transport.TryPrepareShield(recipient, benison + holos - faith, benison - faith + 100,
            out var next, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), next!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1218, whm.GameObjectId), firstStatus == 3365 ? Is.Not.Null : Is.Null);
        Assert.That(target.FindStatus(3365, healer.GameObjectId), firstStatus == 3365 ? Is.Null : Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(holos - 100));
    }

    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void DsrBrutalShellUnderShakeConsumesOnlyTheOriginalLayers(bool selected, bool shakeFirst)
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = selected ? CombatJobSync.Level90Item605V1 : CombatJobSync.Standalone };
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 21);
        target = other == warrior ? target : other;
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = 37;
        Assert.That(transport.TryBind(warrior, out var provider), Is.True);
        Assert.That(transport.TryBind(target, out var tank), Is.True);
        source = recipient = tank!;
        const uint shell = 3727, remainder = 588;
        uint GrantShake()
        {
            var plan = transport.PrepareDsrShake(provider!, recipient, CombatShieldDefinitions.DsrShakeProfile,
                90, 15, 30, Guid.NewGuid(), out var reason);
            Assert.That(plan, Is.Not.Null, reason);
            var receipt = new CombatResolutionResult(plan!.Execution, "applied", "Original native barrier receipt", 0, 0,
                target.Health, target.Health, 124, true, ActionId: 7388, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
            Assert.That(transport.CommitPercentBarrier(plan, receipt).State, Is.EqualTo("registered"));
            return plan.Amount;
        }
        var shake = shakeFirst ? GrantShake() : 0u;
        var combo = transport.PrepareComboBarrier(recipient, 16139, 90, shell, false, Guid.NewGuid(), out var reason);
        if (!selected && shakeFirst)
        {
            Assert.That(combo, Is.Null);
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shake));
            return;
        }
        Assert.That(combo, Is.Not.Null, reason);
        Commit(combo!);
        if (!shakeFirst) shake = GrantShake();
        var total = shell + shake;
        Assert.That(transport.TryPrepareShield(recipient, total, 1000, out var first, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), first!, out reason), Is.True, reason);
        Assert.That(first!.Preview.Entries.Single(e => e.Key.StatusId == 1898).After, Is.EqualTo(shell - 1000));
        Assert.That(first.Preview.Entries.Single(e => e.Key.StatusId == 1457).After, Is.EqualTo(shake));
        Assert.That(transport.TryPrepareShield(recipient, total - 1000, total - 1000 - remainder, out var next, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), next!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1898, target.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(1457, warrior.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(remainder));
    }

    [Test]
    public void SelectedBenisonAbsorbsBeforeGalvanizeAcrossConsecutiveEncounterHits()
    {
        Commit(Prepare());
        var whiteMage = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        Assert.That(transport.TryBind(whiteMage, out var provider), Is.True);
        const uint benison = 11230, galvanize = 1800;
        var barrier = transport.PrepareDsrBenison(provider!, recipient, CombatDsrHealerSupportRules.Profile90,
            90, benison, 15, Guid.NewGuid(), out var reason);
        Assert.That(barrier, Is.Not.Null, reason);
        var release = new CombatResolutionResult(barrier!.Execution, "applied", "Original Benison action receipt", 0, 0,
            target.Health, target.Health, 124, true, ActionId: 7432, SourceEntityId: provider!.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitDsrBenison(barrier, release).State, Is.EqualTo("registered"));
        const uint initialHit = 3411;
        Assert.That(transport.TryPrepareShield(recipient, benison + galvanize, initialHit, out var first, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), first!, out reason), Is.True, reason);
        Assert.That(first!.Preview.Entries.Single(entry => entry.Key.StatusId == 1218).After, Is.EqualTo(benison - initialHit));
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(transport.TryPrepareShield(recipient, benison - initialHit + galvanize, benison - initialHit + 223,
            out var secondHit, out reason), Is.True, reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(), secondHit!, out reason), Is.True, reason);
        Assert.That(target.FindStatus(1218, whiteMage.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(297, healer.GameObjectId), Is.Not.Null);
        Assert.That(transport.TryPrepareShield(recipient, galvanize - 223, galvanize, out var last, out reason), Is.True, reason);
        Assert.That(last!.Preview.RemainingDamage, Is.EqualTo(223));
    }

    [TestCase(28u,185u,90,297u,1800u)]
    [TestCase(28u,186u,80,297u,1150u)]
    [TestCase(28u,37013u,100,297u,1800u)]
    [TestCase(28u,37015u,100,297u,1800u)]
    [TestCase(28u,37016u,100,297u,1800u)]
    [TestCase(40u,24291u,90,2607u,1800u)]
    [TestCase(40u,24292u,90,2609u,3200u)]
    [TestCase(40u,37034u,100,2609u,3600u)]
    public void ConfirmedOverhealDeliversSourceOwnedStatusAndExactHud(uint job,uint action,int level,uint status,uint expected)
    {
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=(byte)job;
        var plan=Prepare(action,job,level);Commit(plan);
        Assert.That(target.FindStatus((ushort)status,healer.GameObjectId),Is.Not.Null);
        var native=((ICombatStatusReadback)target.Proxy!).ReadCombatStatuses()!;
        Assert.That(native.Any(s=>s.StatusId==status&&s.SourceEntityId==source.EntityId),Is.True);
        Assert.That(Hud(target),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(expected,target.MaxHealth)));
        Assert.That(transport.TryPrepareShield(recipient,expected,100,out var quote,out var reason),Is.True,reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),quote!,out reason),Is.True,reason);
        Assert.That(Hud(target),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(expected-100,target.MaxHealth)));
        Assert.That(transport.CommitHealerBarrier(plan,Confirm(plan)).State,Is.EqualTo("registered"));
        Assert.That(transport.TryPrepareShield(recipient,expected-100,100,out _,out reason),Is.True,reason);
    }
    [TestCase(28u,185u,297u,1918u)] [TestCase(40u,24291u,2607u,2608u)]
    public void CriticalBarriersConsumeEarlierAppliedStatusFirstAndHonorAnExplicitOrder(uint job,uint action,uint main,uint extra)
    {
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=(byte)job;
        var plan=Prepare(action,job,critical:true);Commit(plan);
        Assert.That(transport.CaptureExactShields(),Has.Length.EqualTo(2));
        Assert.That(transport.TryPrepareShield(recipient,3600,2000,out var quote,out var reason),Is.True,reason);
        Assert.That(quote!.Preview.Entries[0].Key.StatusId,Is.EqualTo(main));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),quote,out reason),Is.True,reason);
        Assert.That(target.FindStatus((ushort)main,healer.GameObjectId),Is.Null);
        Assert.That(target.FindStatus((ushort)extra,healer.GameObjectId),Is.Not.Null);
        Assert.That(transport.TryPrepareShield(recipient,1600,2000,out quote,out reason),Is.True,reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),quote!,out reason),Is.True,reason);
        Assert.That(Hud(target),Is.Zero);Assert.That(transport.CaptureExactShields(),Is.Empty);
        var next=Prepare(action,job,critical:true,to:second);Commit(next,second);
        Assert.That(transport.TryPrepareShield(second,3600,2000,[extra,main],"Explicit synthetic test order",out var ordered,out reason),Is.True,reason);
        Assert.That(ordered!.Preview.Entries[0].Key.StatusId,Is.EqualTo(extra));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),ordered,out reason),Is.True,reason);
        Assert.That(other.FindStatus((ushort)extra,healer.GameObjectId),Is.Null);
        Assert.That(other.FindStatus((ushort)main,healer.GameObjectId),Is.Not.Null);
        Assert.That(transport.TryPrepareShield(second,1600,2000,out ordered,out reason),Is.True,reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),ordered!,out reason),Is.True,reason);
        Assert.That(Hud(other),Is.Zero);
    }
    [Test] public void CriticalFullAbsorptionAndCleanupDoNotRequireAnArbitraryOrder()
    {
        Commit(Prepare(critical:true));
        Assert.That(transport.TryPrepareShield(recipient,3600,5000,out var quote,out var reason),Is.True,reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),quote!,out reason),Is.True,reason);
        Assert.That(quote!.Preview.RemainingDamage,Is.EqualTo(1400));Assert.That(Hud(target),Is.Zero);
        Commit(Prepare(critical:true));transport.ClearExactShields();Assert.That(Hud(target),Is.Zero);
        Assert.That(target.ActiveStatuses.Any(s=>s.StatusId is 297 or 1918),Is.False);
    }
    [Test] public void EmergencyTacticsPreservesLegacyShieldAndDoesNotResetTheSharedLedger()
    {
        Assert.That(transport.RegisterExactShield(recipient,recipient,1457,2000,30,"Legacy fixture",out var reason),Is.True,reason);
        var plan=Prepare(critical:true,emergency:true);Assert.That(plan.Amount.TotalHealing,Is.EqualTo(4600));Commit(plan);
        Assert.That(target.ActiveStatuses.Any(s=>s.StatusId is 297 or 1918),Is.False);
        Assert.That(transport.TryPrepareShield(recipient,2000,500,out _,out reason),Is.True,reason);
        Assert.That(Hud(target),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(2000,target.MaxHealth)));
    }
    [Test] public void NativeShieldCensusTamperingAndPartialHealingBlockReplay()
    {
        var plan=Prepare();fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ShieldPercent=99;
        var outcome=transport.CommitHealerBarrier(plan,Confirm(plan));Assert.That(outcome.State,Is.EqualTo("uncertain"));
        fake.BattleCharas.ActorAt(target.Proxy.Slot)!.ShieldPercent=0;
        Assert.That(transport.CommitHealerBarrier(plan,Confirm(plan)),Is.EqualTo(outcome));
        Assert.That(transport.TryPrepareShield(recipient,0,100,out _,out _),Is.False);
        var partial=Prepare(to:second);var receipt=Confirm(partial,second) with {State="partial"};
        var failed=transport.CommitHealerBarrier(partial,receipt);Assert.That(failed.State,Is.EqualTo("uncertain"));
        Assert.That(transport.CommitHealerBarrier(partial,Confirm(partial,second)),Is.EqualTo(failed));
        Assert.That(transport.CaptureExactShields(),Is.Empty);
    }
    [Test] public void UnknownSageShieldIsRejectedByBothLegacyAndNewRegistration()
    {
        target.AddStatus(2609,30,sourceObject:healer.GameObjectId);
        Assert.That(transport.PrepareHealerBarrier(source,recipient,28,185,90,1000,false,false,out _),Is.Null);
        Assert.That(transport.RegisterExactShield(recipient,recipient,1457,2000,30,"fixture",out _),Is.False);
    }
    [Test] public void StaleNativeHealthAndReboundJobStopAnIssuedHealWithoutAddingBarriers()
    {
        var plan=Prepare();var receipt=Confirm(plan);
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.Health--;
        var failed=transport.CommitHealerBarrier(plan,receipt);Assert.That(failed.State,Is.EqualTo("uncertain"));
        Assert.That(transport.CommitHealerBarrier(plan,receipt),Is.EqualTo(failed));Assert.That(transport.CaptureExactShields(),Is.Empty);
        var otherPlan=Prepare(to:second);var otherReceipt=Confirm(otherPlan,second);
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=24;
        Assert.That(transport.CommitHealerBarrier(otherPlan,otherReceipt).State,Is.EqualTo("uncertain"));
    }
    [Test] public void ExpiryDispelAndGenerationChangeCannotReusePreparedBarriers()
    {
        Commit(Prepare(critical:true));Assert.That(transport.TryPrepareShield(recipient,3600,5000,out var quote,out _),Is.True);
        target.RemoveStatus(1918,healer.GameObjectId);Assert.That(transport.ShieldPlanCurrent(quote!,out _),Is.False);
        Assert.That(transport.TryPrepareShield(recipient,1800,100,out _,out _),Is.True);
        game.Events.Advance(31);Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(Hud(target),Is.Zero);
        var stale=Prepare();generation++;Assert.That(transport.CommitHealerBarrier(stale,Confirm(stale)).State,Is.EqualTo("rejected"));
    }
    [Test] public void TwoRecipientsUseIndependentLedgersThroughSharedIncomingSettlement()
    {
        Commit(Prepare());var plan=Prepare(to:second);Commit(plan,second);
        var service=new CombatResolutionService(new CombatActionCatalog([]),transport);
        var input=IncomingDamageCalculatorTests.Fixture(recipient.EntityId,recipient.GameObjectId) with {ShieldAmount=1800,ShieldSource="Confirmed healer barrier fixture"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,recipient,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"synthetic presentation"),new(false,100,"synthetic geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
        Assert.That(result.ShieldAbsorbed,Is.EqualTo(1377));Assert.That(result.AppliedDelta,Is.Zero);
        Assert.That(service.Resolve(request),Is.EqualTo(result));
        Assert.That(transport.TryPrepareShield(recipient,423,100,out _,out var reason),Is.True,reason);
        Assert.That(transport.TryPrepareShield(second,1800,100,out _,out reason),Is.True,reason);
    }
    [Test] public void NativeBreakCarriesTheOriginalSageBarrierExecutionAcrossAReplacement()
    {
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=40;
        var events=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=events.Add;
        var first=Prepare(24291,40);Commit(first);
        Assert.That(transport.TryPrepareShield(recipient,1800,1800,out var one,out var reason),Is.True,reason);
        var hit=Guid.NewGuid();Assert.That(transport.ConsumeShield(hit,one!,out reason),Is.True,reason);
        var replacement=Prepare(24291,40);Commit(replacement);
        transport.ConfirmShieldConsumption(hit,one!);
        Assert.That(events,Has.Count.EqualTo(1));Assert.That(events[0].OriginalBarrierExecution,Is.EqualTo(first.Execution));
        Assert.That(events[0].StatusId,Is.EqualTo(2607));Assert.That(events[0].Source,Is.EqualTo(source));
        Assert.That(transport.TryPrepareShield(recipient,1800,1800,out var two,out reason),Is.True,reason);
        var nextHit=Guid.NewGuid();Assert.That(transport.ConsumeShield(nextHit,two!,out reason),Is.True,reason);
        transport.ConfirmShieldConsumption(nextHit,two!);
        Assert.That(events[1].OriginalBarrierExecution,Is.EqualTo(replacement.Execution));
        Assert.That(events[1].OriginalBarrierExecution,Is.Not.EqualTo(events[0].OriginalBarrierExecution));
    }
    [Test]
    public void Level100RadiantAegisBeforeDivineCaressConsumesTheEarlierAppliedBarrierOnAPartialHit()
    {
        transport = new(game.World, Guid.NewGuid(), () => generation, () => true, () => true)
            { JobSync = CombatJobSync.Level100Item735V1 };
        var whiteMage = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(bot => bot.ClassJob == 24);
        fake.BattleCharas.ActorAt(target.Proxy!.Slot)!.ClassJob = 27;
        Assert.That(transport.TryBind(target, out var summoner), Is.True);
        Assert.That(transport.TryBind(whiteMage, out var caressSource), Is.True);
        recipient = summoner!;
        var aegis = transport.PreparePercentBarrier(recipient, recipient, 27, 25799, 100, 30, out var reason);
        Assert.That(aegis, Is.Not.Null, reason);
        var release = new CombatResolutionResult(aegis!.Execution, "applied", "Confirmed Radiant Aegis barrier",
            HealthBefore: target.Health, HealthAfter: target.Health, GlobalSequence: 2, ResponseEmissionStarted: true,
            ActionId: 25799, SourceEntityId: recipient.EntityId, TargetEntityId: recipient.EntityId);
        Assert.That(transport.CommitPercentBarrier(aegis, release).State, Is.EqualTo("registered"));
        var aegisHp = target.ConfirmedShieldHp;
        Assert.That(aegisHp, Is.GreaterThan(1));
        Assert.That(transport.BeginDivineCaress(caressSource!, 100, 30, 10_000, (_, _) => { }), Is.True);
        var caressHp = target.ConfirmedShieldHp - aegisHp;
        Assert.That(caressHp, Is.GreaterThan(1));
        var hit = transport.PrepareEncounterShieldAbsorption(target, aegisHp + 1);
        Assert.That(hit, Is.Not.Null);
        Assert.That(hit!.HealthDamage, Is.Zero);
        var execution = Guid.NewGuid();
        Assert.That(hit.Commit(execution), Is.True);
        hit.Confirm(execution);
        Assert.That(target.FindStatus(2702, target.GameObjectId), Is.Null);
        Assert.That(target.FindStatus(3903, whiteMage.GameObjectId), Is.Not.Null);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(caressHp - 1));
    }
}
