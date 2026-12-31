using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P45Rescue;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(true)] [TestCase(false)]
    public void DelayedMultiHitUsesTheOriginalHolmgangFloorAgainstEachImpactHealth(bool floor)
    {
        StartP1Source("WAR");
        var foe = game.World.Children.OfType<SimEnemy>().First(e => e.IsAlive());
        if (floor) source.AddStatus(409,10);
        var first = new ConfirmedEnemyDamage(game.World, foe, source, 90, DamageKind.Physical);
        var second = new ConfirmedEnemyDamage(game.World, foe, source, 90, DamageKind.Physical);
        Assert.That(first.DamageAtImpact(100), Is.EqualTo(90));
        Assert.That(second.DamageAtImpact(10), Is.EqualTo(floor ? 9 : 90));
        Assert.That(second.DamageAtImpact(1), Is.EqualTo(floor ? 0 : 90));
    }

    private SimEnemy StartRescueHealth(bool limitBreak = true, uint zeroReceipt = 0)
    {
        Start("WHM", scenarioOverride: new DragonsongRun([new DragonsongP45RescueScenario()]));
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(new Vector3(-11, 0, 0));
        var ally = (SimEnemy)DragonsongFight.Of(game.World)!.RescueRecipient!.Actor;
        game.World.PrepareEnemyDamageAbsorption = owned.PrepareEncounterShieldAbsorption;
        owned.EncounterFriendlyDamageRecipient = () => DragonsongFight.Of(game.World)?.RescueRecipient;
        owned.EncounterRecoveryPolicy = target => ReferenceEquals(target, ally) ? DragonsongFight.Of(game.World)?.RescueRecovery : null;
        Step(11.1);
        if (zeroReceipt == 25314)
            foreach (var enemy in game.World.Children.OfType<SimEnemy>())
                ((FakeBattleChara)enemy.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == zeroReceipt ? 0u : null;
        if (limitBreak)
        {
            var tank = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
            tank.AiEnabled = true;
            Assert.That(game.World.Party.UseLimitBreak(PartyRole.OffTank, null, ally), Is.True);
            Step(3.5);
            tank.AiEnabled = false;
        }
        else Step(3.5);
        if (zeroReceipt == 25368)
            foreach (var enemy in game.World.Children.OfType<SimEnemy>())
                ((FakeBattleChara)enemy.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == zeroReceipt ? 0u : null;
        game.GodMode = false;
        return ally;
    }

    [TestCase(true)] [TestCase(false)]
    public void RescueImpactSelectsRecoveryDownAndSettlesTheFirstRealShockwave(bool limitBreak)
    {
        var ally = StartRescueHealth(limitBreak);
        Assert.That(ally.ActiveStatuses.Any(s => s.StatusId == (limitBreak ? 2977 : 2978)), Is.True);
        Assert.That(ally.ActiveStatuses.Any(s => s.StatusId == 2193 && s.Stacks == 294), Is.True);
        var received = new List<CombatConfirmedIncomingDamage>();
        owned.IncomingDamageConfirmed += received.Add;
        game.World.EnemyDamageConfirmed += rows => { foreach (var row in rows) owned.ConfirmEncounterDamage(row); };
        Step(1);
        Assert.That(ally.Health, Is.EqualTo(103800), "The first shockwave has not impacted yet.");
        Step(.3);
        var loss = 103800 - ally.Health;
        Assert.That(loss, Is.InRange(limitBreak ? 1235u : 6175u, limitBreak ? 1365u : 6825u));
        Assert.That(received.Count, Is.EqualTo(1), "Only the exact rescue ally should enter incoming-damage feedback.");
    }

    [TestCase(25314u)] [TestCase(25368u)]
    public void RescueCannotInventInitialRecoveryOrShockwaveDamageAfterAZeroNativeReceipt(uint action)
    {
        var ally = StartRescueHealth(zeroReceipt: action);
        if (action == 25314)
        {
            Assert.That(ally.ActiveStatuses.Any(s => s.StatusId is 2977 or 2978 or 2193), Is.False);
            Assert.That(DragonsongFight.Of(game.World)!.RescueRecovery, Is.Null);
        }
        else
        {
            Step(1.4);
            Assert.That(ally.Health, Is.EqualTo(103800));
        }
    }

    [TestCase(true)] [TestCase(false)]
    public void ActualNpcSupportSelectsAndHealsTheRescueAllyOnlyWhenHealingIsAllowed(bool limitBreak)
    {
        var ally = StartRescueHealth(limitBreak);
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 30000;
        var healing = new List<CombatConfirmedHealing>();
        owned.HealingConfirmed += healing.Add;
        resolver.SupportEnabled = true;
        Step(2);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        if (limitBreak)
        {
            var metadata = typeof(AnoMech.Control.ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!
                .Invoke(runtime, [source, 140u]);
            Assert.That(resolver.SupportPlans.Any(p => ReferenceEquals(p.Target, ally)), Is.True,
                $"source={source.IsAlive()}/{source.AiEnabled}/{source.ActionsLocked}/{source.Proxy!.MaxMana}; ally={ally.Targetable}/{ally.Health}; " +
                $"bene={bridge.Actions().Single(a => a.Key == "BENEDICTION").Ready}; metadata={metadata}; plans={string.Join(',', resolver.SupportPlans.Select(p => p.Cast.ActionId))}");
            Assert.That(fake.BattleCharas.ActionEffects.Any(p => p.Source == source.EntityId && p.Effect.ActionId == 140 &&
                p.Effect.Targets!.Any(t => t.Id == ally.GameObjectId)), Is.True,
                $"plans={string.Join(',', resolver.SupportPlans.Select(p => p.Cast.ActionId))}; released={resolver.Released}; hp={ally.Health}");
            Assert.That(healing.Single(h => h.ActionId == 140).HealthAfter, Is.EqualTo(103800));
        }
        else
        {
            Assert.That(resolver.SupportPlans.Any(p => ReferenceEquals(p.Target, ally)), Is.False);
            Assert.That(ally.HasStatus(2978), Is.True);
            Assert.That(healing.Any(receipt => receipt.Target.EntityId == ally.EntityId), Is.False);
            var party = game.World.Party.AllMembers().Select(member => member.EntityId).ToHashSet();
            Assert.That(healing.All(receipt => party.Contains(receipt.Target.EntityId)), Is.True);
        }
    }

    [TestCase(false)] [TestCase(true)]
    public void CriticalRescueAllyGetsEmergencyHealingBeforeLowerHealthPartyMembers(bool partyCritical)
    {
        var ally = StartRescueHealth();
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 16000;
        if (partyCritical)
            foreach (var member in game.World.Party.AllMembers())
                fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 12;
        var healing = new List<CombatConfirmedHealing>();
        owned.HealingConfirmed += healing.Add;
        resolver.SupportEnabled = true;
        Step(2);
        var emergency = fake.BattleCharas.ActionEffects.Where(p => p.Source == source.EntityId && p.Effect.ActionId == 140).ToArray();
        Assert.That(emergency, Has.Length.EqualTo(1));
        Assert.That(emergency[0].Effect.Targets!.Any(t => t.Id == ally.GameObjectId), Is.True);
        Assert.That(healing.Single(h => h.ActionId == 140).HealthAfter, Is.EqualTo(103800));
    }

    [TestCase(false,false)][TestCase(true,false)][TestCase(true,true)]
    public void ObservedRescueRaidwidePrioritizesPartyRecoveryUnlessTheOriginalAllyIsCritical(bool imminent,bool critical)
    {
        var ally=StartRescueHealth();
        Assert.That(bridge.Press("PRESENCE_OF_MIND","prior-buff",[actor],true,true),Is.True);
        Assert.That(bridge.CompleteInput("prior-buff"),Is.True);
        Step(1);
        var cast=game.World.Children.OfType<SimEnemy>().Single(e=>e.Casting.ActionId==25316);
        var nativeCast=fake.BattleCharas.ActorAt(cast.Proxy!.Slot)!;
        nativeCast.CurrentCastTime=nativeCast.TotalCastTime-(imminent?5:20);
        Assert.That(DragonsongFight.Of(game.World)!.ObservesRaidwide(game.World,8),Is.EqualTo(imminent));
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health=critical?16000u:51900u;
        var player=game.Player!;
        fake.BattleCharas.ActorAt(player.Proxy!.Slot)!.Health=player.MaxHealth*3/4;
        var expected=imminent&&!critical?(SimCharacter)player:ally;
        resolver.SupportEnabled=true;
        NpcCombatPresets.TryGet(source.ClassJob,out var preset);
        Assert.That(resolver.TryPrepareSupport(game.World,source,preset!,out var support),Is.True);
        Assert.That(support!.Target,Is.SameAs(expected));
        Assert.That(support.Cast.ActionId,Is.EqualTo(critical?140u:3570u));
        runtime.CancelPrepared(source,support.Cast);
    }

    [Test]
    public void RescueMedicaUsesTheWoundedRangedPairBeforeTheMeleeHit()
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        var enemy = game.World.Children.OfType<SimEnemy>().Single(e => e.Casting.ActionId == 25316);
        var cast = fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        cast.CurrentCastTime = cast.TotalCastTime - 9.9f;
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 86842;
        var ranged = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(ranged.Proxy!.Slot)!.Health = (uint)(ranged.MaxHealth * (53785m / 68225));
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health = (uint)(caster.MaxHealth * (43813m / 62077));
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.EqualTo(133u));
    }

    [TestCase(9.15f, 2, 65779u, true, true)]
    [TestCase(12f, 2, 65779u, true, false)]
    [TestCase(2.9f, 2, 65779u, true, false)]
    [TestCase(9.15f, 1, 65779u, true, false)]
    [TestCase(9.15f, 0, 65779u, true, false)]
    [TestCase(9.15f, 2, 16000u, true, false)]
    [TestCase(9.15f, 2, 65779u, false, false)]
    public void RescueMedicaUsesOneReservationBeforePureOfHeart(float remaining, int wounded, uint health, bool managed, bool expected)
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = managed;
        var charibert = game.World.Children.OfType<SimEnemy>().Single(enemy => enemy.Casting.ActionId == 25316);
        var cast = fake.BattleCharas.ActorAt(charibert.Proxy!.Slot)!;
        cast.CurrentCastTime = cast.TotalCastTime - remaining;
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = health;
        foreach (var member in game.World.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = wounded-- > 0 ? member.MaxHealth * 3 / 4 : member.MaxHealth;
        float? Slot() => P6Fight.NextGroupHealSlot(game.World, source, 133, 2, 20);
        Assert.That(Slot().HasValue, Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(P6Fight.GroupHealApproaching(game.World, source, 133), Is.True);
        Assert.That(Slot(), Is.EqualTo(46.525f));
        P6Fight.ConfirmGroupHealSlot(source, "P4.5", 133, 46.525f);
        Assert.That(Slot(), Is.Null);
    }

    [TestCase(0d)]
    [TestCase(166d)]
    [TestCase(167.2d)]
    public void ContinuousRescueWithBenedictionOnCooldownHealsBeforePureOfHeart(double priorCooldownElapsed)
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = true;
        foreach (var key in new[] { "BENEDICTION", "TETRAGRAMMATON" })
        {
            Assert.That(bridge.Press(key, "earlier-" + key, [actor], healing: true), Is.True);
            Assert.That(bridge.CompleteInput("earlier-" + key), Is.True);
            Step(1.5);
            if (key == "BENEDICTION")
                for (var left = priorCooldownElapsed; left > 0; left -= 30) bridge.Advance(Math.Min(left, 30), false);
        }
        var charibert = game.World.Children.OfType<SimEnemy>().Single(enemy => enemy.Casting.ActionId == 25316);
        var cast = fake.BattleCharas.ActorAt(charibert.Proxy!.Slot)!;
        cast.CurrentCastTime = cast.TotalCastTime - 10;
        Assert.That(bridge.SecondsToNextCharge("cd_BENEDICTION"), Is.EqualTo(177 - priorCooldownElapsed).Within(.05));
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 65779;
        fake.BattleCharas.ActorAt(game.Player!.Proxy!.Slot)!.Health = game.Player.MaxHealth * 3 / 4;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        resolver.SupportEnabled = true;
        Assert.That(resolver.TryPrepareSupport(game.World, source, preset!, out var plan), Is.True);
        Assert.That(plan!.Target, Is.SameAs(ally));
        Assert.That(plan.Cast.ActionId, Is.AnyOf(135u, 16531u));
        Assert.That(BeginP6Support(plan) && ReleaseP6Support(plan), Is.True);
        bridge.Advance(2.5, false);
        Assert.That(ally.Health, Is.GreaterThan(65779u));
    }

    [TestCase(2.5f,48669u,true)]
    [TestCase(3.9f,64000u,true)]
    [TestCase(5f,48669u,false)]
    [TestCase(2.5f,80000u,true)]
    [TestCase(2.5f,87675u,true)]
    [TestCase(2.5f,87676u,false)]
    public void RescueAllyBelowTheUpcomingPureHitGetsBenedictionBeforeCurrentHpBecomesCritical(float remaining,uint health,bool emergency)
    {
        var ally=StartRescueHealth();
        Assert.That(bridge.Press("PRESENCE_OF_MIND","earlier-buff",[actor],true,true),Is.True);
        Assert.That(bridge.CompleteInput("earlier-buff"),Is.True);
        Step(1);
        var charibert=game.World.Children.OfType<SimEnemy>().Single(e=>e.Casting.ActionId==25316);
        var cast=fake.BattleCharas.ActorAt(charibert.Proxy!.Slot)!;
        cast.CurrentCastTime=cast.TotalCastTime-remaining;
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health=health;
        var player=game.Player!;
        fake.BattleCharas.ActorAt(player.Proxy!.Slot)!.Health=player.MaxHealth*3/4;
        NpcCombatPresets.TryGet(source.ClassJob,out var preset);
        resolver.SupportEnabled=true;
        Assert.That(resolver.TryPrepareSupport(game.World,source,preset!,out var support),Is.True);
        Assert.That(support!.Target,Is.SameAs(emergency?(SimCharacter)ally:player));
        Assert.That(support.Cast.ActionId,Is.EqualTo(emergency?140u:3570u));
        runtime.CancelPrepared(source,support.Cast);
    }

    [TestCase("healthy")][TestCase("critical-ally")][TestCase("critical-player")][TestCase("cancelled")][TestCase("raidwide")]
    public void ObservedFinalPierceKeepsHealingGcdsForEmergenciesAndNewRaidwides(string condition)
    {
        var ally=StartRescueHealth();
        foreach(var key in new[]{"PRESENCE_OF_MIND","TETRAGRAMMATON"})
        {
            Assert.That(bridge.Press(key,"earlier-"+key,[actor],true,true),Is.True);
            Assert.That(bridge.CompleteInput("earlier-"+key),Is.True);
            Step(1);
        }
        game.GodMode=true;
        while(game.Events.Elapsed<44.5f)
        {
            fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health=ally.MaxHealth;
            Step(.05);
        }
        foreach(var member in game.World.Party.AllMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=member.MaxHealth;
        var rescue=(DragonsongP45RescueScenario)((DragonsongRun)game.ActiveScenario!).Current;
        var spear=game.World.Children.OfType<SimEnemy>().Single(e=>e.BNpcBaseId==DragonsongConstants.BNpcBaseId.SpearOfTheFury);
        Assert.That(rescue.ObservesFinalPierce,Is.True);
        if(condition=="cancelled")spear.CancelCast(CastCancelReason.Interrupted);
        if(condition=="raidwide")
        {
            // The original caster leaves at 41.6s. Inject the independent
            // raidwide on a live helper without cancelling the observed spear.
            var charibert=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerCharibert,
                Level: 90, Targetable: false))!;
            fake.Frame(.01f, game.Tick);
            charibert.Cast(new EnemyAction(25316){Cast=new(){CastSecondsOverride=5},Effects=[]});
            Assert.That(DragonsongFight.Of(game.World)!.ObservesRaidwide(game.World,8),Is.True);
        }
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health=condition=="critical-ally"?16000u:51900u;
        if(condition=="critical-player")fake.BattleCharas.ActorAt(game.Player!.Proxy!.Slot)!.Health=game.Player.MaxHealth/5;
        resolver.SupportEnabled=true;
        NpcCombatPresets.TryGet(source.ClassJob,out var preset);
        var prepared=resolver.TryPrepareSupport(game.World,source,preset!,out var support);
        Assert.That(prepared,Is.EqualTo(condition!="healthy"));
        if(!prepared)return;
        Assert.That(support!.Target,Is.SameAs(condition=="critical-player"?game.Player:ally));
        Assert.That(support.Cast.ActionId,condition.StartsWith("critical")?Is.EqualTo(140u):Is.Not.EqualTo(140u));
        runtime.CancelPrepared(source,support.Cast);
    }

    [TestCase(false)] [TestCase(true)]
    public void ActualPureOfHeartDamagesTheOriginalAllyAndLatchesItsDefeat(bool lethal)
    {
        var ally = StartRescueHealth();
        game.GodMode = true;
        var receipts = new List<EnemyDamageConfirmation>();
        var failures = new List<string>();
        game.World.Failed += (reason, _) => failures.Add(reason);
        game.World.EnemyDamageConfirmed += rows => receipts.AddRange(rows.Where(r => r.ActionId == 25316 && ReferenceEquals(r.Target.Actor, ally)));
        // Immunity is captured before native delivery. Isolate the actual cast while its bar is still live.
        var caster = game.World.Children.OfType<SimEnemy>().Single(enemy => enemy.Casting.ActionId == 25316);
        var bar = fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;
        for (var i = 0; i < 600 && bar.IsCasting && bar.TotalCastTime - bar.CurrentCastTime > .15f; i++)
            Step(.05);
        Assert.That(bar.IsCasting && bar.CastActionId == 25316, Is.True);
        Assert.That(bar.TotalCastTime - bar.CurrentCastTime, Is.InRange(0f, .15f));
        foreach (var member in game.World.Party.AllMembers())
        {
            var proxy = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            proxy.Health = proxy.MaxHealth = 1000000;
        }
        if (lethal) fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 50000;
        game.GodMode = false;
        for (var i = 0; i < 70 && receipts.Count == 0; i++) Step(.05);
        Assert.That(receipts, Has.Count.EqualTo(1));
        Assert.That(receipts[0].NominalHealthDamage, Is.InRange(60800u, 67200u));
        Assert.That(receipts[0].HealthBefore - receipts[0].HealthAfter,
            Is.EqualTo(Math.Min(receipts[0].HealthBefore, receipts[0].NominalHealthDamage)));
        Assert.That(ally.Dead, Is.EqualTo(lethal));
        Assert.That(failures.Any(f => f.StartsWith("Haurchefant was defeated")), Is.EqualTo(lethal));
        Assert.That(((DragonsongRun)game.ActiveScenario!).CanComplete, Is.False);
    }
}
