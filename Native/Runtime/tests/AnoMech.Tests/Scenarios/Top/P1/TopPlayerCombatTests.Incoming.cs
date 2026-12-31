using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P5;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [Test]
    public void SamuraiReceivesOneForesightFromTheConfirmedHitAndHealsOnTheSourceClock()
    {
        using var session = new Session(34, TopRun.BeetleHealth, TopControlDuty.Intermission,
            countdown: true, delegatePlayer: false, enablePartyAi: false);
        var world = session.Game.World;
        var actor = session.Game.Player!;
        var model = session.Runtime.RoomPlayerModel!;
        var helper = TopRun.SpawnHelper(world)!;
        session.Frames(4);
        var before = model.Resource("KENKI");
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 36962, actor.GameObjectId.Id,
            SourceSequence: 1);
        session.Runtime.ObserveAccepted(input);
        Assert.That(session.Runtime.Prepare(input)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(14);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(before));
        Assert.That(actor.FindStatus(3853, actor.GameObjectId), Is.Not.Null);
        var release = new List<EnemyDamageConfirmation>();
        world.EnemyDamageConfirmed += release.AddRange;
        helper.Cast(TopActions.HwTetherBreak);
        session.Frames(21);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(before + 10), model.IncomingDamageFeedbackReason);
        Assert.That(actor.HasStatusFromAnySource(3853), Is.False);
        Assert.That(actor.FindStatus(3854, actor.GameObjectId), Is.Not.Null);
        var hit = release.Single(r => r.Target.Actor == actor && r.ActionId == TopConstants.ActionId.HwTetherBreak);
        Assert.That(hit.NominalHealthDamage, Is.EqualTo(hit.BeforeMitigation * .9).Within(1));
        session.Frames(75);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(before + 10));
        Assert.That(session.Runtime.Results.Any(r => r.SourceEntityId == actor.EntityId &&
            r.TargetEntityId == actor.EntityId && r.ActionId == 36962 && r.AppliedDelta > 0), Is.True);
        Assert.That(actor.Health, Is.EqualTo(actor.MaxHealth));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MeditationRequiresAnUninterruptedStationaryCombatTick(bool moveEarly)
    {
        using var session = new Session(34, TopRun.BeetleHealth, TopControlDuty.Opening, countdown: true,
            delegatePlayer: false, enablePartyAi: false);
        var samurai = session.Game.Player!;
        var model = session.Runtime.RoomPlayerModel!;
        var boss = session.Run.Boss!;
        samurai.SetPosition(boss.Position + System.Numerics.Vector3.UnitZ * (boss.HitboxRadius + 1));
        void Press(uint action, SimCharacter target, ushort sequence)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, target.GameObjectId.Id,
                SourceSequence: sequence);
            session.Runtime.ObserveAccepted(input);
            Assert.That(session.Runtime.Prepare(input)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        }
        Assert.That(model.PrepareMeditation(10), Is.Null);
        Press(7477, boss, 1);
        session.Frames(60);
        Assert.That(model.PrepareMeditation(3), Is.Null);
        Assert.That(model.PrepareMeditation(6)?.ActionId, Is.EqualTo(7497u));
        var kenki = model.Resource("KENKI");
        Press(7497, samurai, 2);
        session.Frames(moveEarly ? 3 : 80);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(kenki + (moveEarly ? 0 : 10)));
        samurai.SetPosition(samurai.Position + System.Numerics.Vector3.UnitX);
        session.Frames(85);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("MEDITATE"), Is.Zero);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(kenki + (moveEarly ? 0 : 10)));
        Assert.That(model.Resource("MEDITATION"), Is.EqualTo(moveEarly ? 0 : 1));
    }

    [Test]
    public void CorrectRotExpiryClearsTheLatentDefectWithoutAFixedDamageHit()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld,
            countdown: true, delegatePlayer: false);
        var world = session.Game.World;
        var player = session.Game.Player!;
        player.SetPosition(new System.Numerics.Vector3(0, 0, -18));
        var first = TopRun.SpawnHelper(world)!;
        var second = TopRun.SpawnHelper(world)!;
        session.Frames(4);
        var hp = player.Health;
        player.AddStatus(TopConstants.StatusId.LatentUnderflow, 10);
        first.Cast(TopActions.Underflow, player);
        Assert.That(player.HasStatus(TopConstants.StatusId.LatentUnderflow), Is.False);
        player.AddStatus(TopConstants.StatusId.LatentPerformance, 10);
        second.Cast(TopActions.Performance, player);
        Assert.That(player.HasStatus(TopConstants.StatusId.LatentPerformance), Is.False);
        session.Frames(23);
        Assert.That(player.Health, Is.EqualTo(hp));
    }

    [Test]
    public void FlashGaleUsesTheMeasuredDelayAndStillHitsThroughTankInvulnerability()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P6,
            countdown: true, delegatePlayer: false);
        var world = session.Game.World;
        var helper = TopRun.SpawnHelper(world)!;
        session.Frames(5);
        var tank = world.Party.Get(PartyRole.MainTank)!;
        var numbers = world.Numbers!;
        var gale = numbers.Hit(TopActions.FlashGale, helper)!.Value;
        Assert.That(gale.For(tank), Is.EqualTo(37_300u));
        Assert.That(TopActions.FlashGale.Timing.DamageDelay, Is.EqualTo(.625f));
        tank.AddStatus(82, 10, sourceObject: tank.GameObjectId);
        Assert.That(IncomingDamage.UpperEstimate(tank, helper, gale, DamageKind.Magic, .625f, numbers), Is.Positive);
        Assert.That(IncomingDamage.UpperEstimate(tank, helper, gale with { PiercesTankProtection = false },
            DamageKind.Magic, .625f, numbers), Is.Zero);
        var hp = tank.Health;
        helper.Cast(TopActions.FlashGale, tank);
        session.Frames(11);
        Assert.That(tank.Health, Is.EqualTo(hp));
        session.Frames(4);
        Assert.That(tank.Health, Is.LessThan(hp));
        Assert.That(tank.FindStatus(82, tank.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void FinalHelloWorldForecastIncludesBothPatchEndsWithoutChangingTheStackHit()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld,
            countdown: true, delegatePlayer: false);
        var world = session.Game.World;
        var helper = TopRun.SpawnHelper(world)!;
        session.Frames(4);
        var numbers = world.Numbers!;
        var melee = world.Party.Get(PartyRole.MeleeDpsA)!;
        var caster = world.Party.Get(PartyRole.CasterDps)!;
        var forecast = numbers.AssignedDamage(TopActions.Synchronization, helper)!.Value;
        Assert.That(forecast.For(melee), Is.EqualTo(42_900 + 3_300 + 19_800));
        Assert.That(forecast.For(caster), Is.EqualTo(38_800 + 3_050 + 18_300));
        Assert.That(forecast.ReferenceRecipients, Is.Zero);
        var stack = numbers.Hit(TopActions.Synchronization, helper)!.Value;
        Assert.That(stack.For(melee), Is.EqualTo(42_900));
        Assert.That(stack.For(caster), Is.EqualTo(38_800));
        Assert.That(stack.ReferenceRecipients, Is.EqualTo(2));
        Assert.That(numbers.Hit(TopActions.HwTetherBreak, helper)!.Value.For(melee), Is.EqualTo(3_300));
    }

    [Test, Explicit("Follow the fourth remote tether through both Patch hits, the stack and the last Patch pair.")]
    public void FourthRemoteDragoonSurvivesTheTwoPatchesAndTheStackOnTheNormalHealingPlan()
    {
        using var session = new Session(22, TopRun.BeetleHealth, TopControlDuty.HelloWorld, 11, countdown: true);
        var player = session.Game.Player!;
        var run = session.Run;
        var hello = run.HelloWorld!;
        void AdvanceTo(float time)
        {
            for (var frames = 0; hello.Elapsed < time && frames < 2200 && !session.Game.Paused &&
                session.Game.ActiveScenario == run; ++frames) session.Frames(1);
            Assert.That(hello.Elapsed, Is.GreaterThanOrEqualTo(time));
        }
        Assert.That(hello.State.LineRound(player.Role, false), Is.EqualTo(3));
        var released = new List<EnemyDamageConfirmation>();
        AdvanceTo(86);
        Assert.That(player.HasStatus(TopConstants.StatusId.HWPrepRemoteTether), Is.True);
        var upcoming = ((ICombatEncounter90)session.Run).AssignedHit(player);
        Assert.That(upcoming?.Action, Is.EqualTo(TopConstants.ActionId.CriticalSynchronizationBug));
        session.Game.World.EnemyDamageConfirmed += hits =>
            released.AddRange(hits.Where(h => h.Target.EntityId == player.EntityId));
        AdvanceTo(105);
        var sequence = released.Where(h => h.ActionId is TopConstants.ActionId.HwTetherBreak or
            TopConstants.ActionId.CriticalSynchronizationBug).ToArray();
        foreach (var hit in sequence)
            TestContext.Progress.WriteLine($"{hit.WorldTime:F2}s {hit.ActionId} HP {hit.HealthBefore} -> {hit.HealthAfter}, shield {hit.ShieldAbsorbed}");
        const uint patch = TopConstants.ActionId.HwTetherBreak;
        Assert.That(sequence.Select(h => h.ActionId), Is.EqualTo(new[]
            { patch, patch, TopConstants.ActionId.CriticalSynchronizationBug, patch, patch }));
        Assert.That(sequence[0].ShieldAbsorbed + sequence[1].ShieldAbsorbed, Is.Positive);
        Assert.That(sequence[3].HealthBefore, Is.GreaterThan(sequence[2].HealthAfter));
        Assert.That(sequence.Select(h => h.HealthAfter), Is.All.Positive);
        Assert.That(session.Game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
    }

    [Test]
    public void PatchChecksEachRecipientForTheShortVulnerabilityOnTheSecondEnd()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld,
            countdown: true, delegatePlayer: false);
        var world = session.Game.World;
        var player = session.Game.Player!;
        var helper = TopRun.SpawnHelper(world)!;
        var second = TopRun.SpawnHelper(world)!;
        session.Frames(4);
        var hit = world.Numbers!.Hit(TopActions.HwTetherBreak, helper)!.Value;
        var initial = player.Health;
        Assert.That(hit.BeforeMitigation(player, 1), Is.EqualTo(3_300));
        helper.Cast(TopActions.HwTetherBreak);
        Assert.That(hit.BeforeMitigation(player, 1), Is.EqualTo(19_800));
        Assert.That(hit.BeforeMitigation(player, 1, 1), Is.EqualTo(3_300));
        second.Cast(TopActions.HwTetherBreak);
        session.Frames(21);
        Assert.That(initial - player.Health, Is.InRange(21_900u, 24_300u));
        Assert.That(hit.BeforeMitigation(player, 1), Is.EqualTo(3_300));
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(false, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    public void BlasterCapsTheSurvivingTargetsMaximumOnlyUntilTheStatusEnds(bool protectedPractice, bool leaveEarly, bool omega)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: omega ? TopP5Practice.Omega.Id : TopControlDuty.StackChasesFire,
            countdown: true, delegatePlayer: false);
        var game = session.Game;
        game.GodMode = protectedPractice;
        var player = game.Player!;
        var helper = TopRun.SpawnHelper(game.World)!;
        player.SetPosition(new System.Numerics.Vector3(0, 0, -18));
        session.Frames(5);
        var before = player.MaxHealth;
        helper.Cast(omega ? TopActions.Blaster : TopActions.ProgramLoopBlaster, player);
        session.Frames(10);
        Assert.That(player.MaxHealth, Is.EqualTo(before));
        session.Frames(5);
        var expected = protectedPractice ? before : before / 100;
        Assert.That(player.HasStatus(TopConstants.StatusId.HPPenalty), Is.True);
        Assert.That(player.FindStatus(TopConstants.StatusId.HPPenalty)!.RemainingTime,
            Is.EqualTo(omega ? 3 : 9).Within(.3f));
        Assert.That(player.HasStatus(TopConstants.StatusId.TwiceComeRuin), Is.True);
        Assert.That(player.MaxHealth, Is.EqualTo(expected));
        Assert.That(player.Health, Is.EqualTo(expected));
        Assert.That(player.BaseMaxHealth, Is.EqualTo(before));
        if (!leaveEarly)
        {
            helper.Despawn();
            player.RemoveStatus(TopConstants.StatusId.HPPenalty);
            Assert.That(player.MaxHealth, Is.EqualTo(before));
            Assert.That(player.Health, Is.EqualTo(expected), "Losing the penalty cannot supply a free heal.");
        }
        game.Leave();
        session.Frames(3);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
    }

    [TestCase(PartyRole.MeleeDpsA)]
    [TestCase(PartyRole.MainTank)]
    [TestCase(PartyRole.CasterDps)]
    public void MeteorFlareAppliesOneMarkedHitAndSevenMuchSmallerHitsAtImpact(PartyRole markedRole)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P6,
            countdown: true, delegatePlayer: false);
        var game = session.Game;
        var helper = TopRun.SpawnHelper(game.World)!;
        session.Frames(5);
        var marked = game.World.Party.Get(markedRole)!;
        var numbers = game.World.Numbers!;
        var splash = numbers.Hit(TopActions.MeteorFlare, helper)!.Value.For(marked);
        var stack = numbers.Hit(TopActions.MeteorStack, helper)!.Value.For(marked);
        Assert.That(numbers.AssignedDamage(TopActions.MeteorFlare, helper)!.Value.For(marked),
            Is.EqualTo(TopEncounterNumbers.MarkedMeteor.For(marked) + 2 * splash));
        Assert.That(numbers.AssignedDamage(TopActions.MeteorStack, helper)!.Value.For(marked),
            Is.EqualTo(stack + 3 * splash));
        var before = game.World.Party.AllMembers().ToDictionary(member => member, member => member.Health);
        Assert.That(before, Has.Count.EqualTo(8));
        helper.Cast(TopActions.MeteorFlare, marked);
        session.Frames(11);
        Assert.That(before.All(pair => pair.Value == pair.Key.Health), Is.True);
        session.Frames(4);
        foreach (var (member, health) in before)
        {
            var loss = health - member.Health;
            var role = ((ISimPartyMember)member).Role;
            var estimate = role switch
            {
                PartyRole.RegenHealer or PartyRole.ShieldHealer or PartyRole.CasterDps =>
                    member == marked ? 63_700u : 6_600u,
                PartyRole.MainTank or PartyRole.OffTank => member == marked ? 68_500u : 4_600u,
                _ => member == marked ? 68_500u : 7_300u
            };
            var min = (uint)(estimate * (1 - IncomingDamage.Variance));
            var max = (uint)Math.Ceiling(estimate * (1 + IncomingDamage.Variance));
            Assert.That(loss, Is.InRange(Math.Min(health, min), Math.Min(health, max)), $"{role} with {markedRole} marked");
        }
    }

    [TestCase(TopControlDuty.StackChasesFire)]
    [TestCase(TopControlDuty.FireChasesStack)]
    [TestCase(TopControlDuty.Twins)]
    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(TopControlDuty.Monitors)]
    [TestCase(TopControlDuty.P4)]
    [TestCase(TopControlDuty.P5)]
    [TestCase("TopRun.P5.Delta")]
    [TestCase("TopRun.P5.Sigma")]
    [TestCase("TopRun.P5.Omega")]
    [TestCase(TopControlDuty.P6)]
    public void ManualStrikeSettlesOnTheSelectedBossAfterDelayedSpawn(string opening)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening,
            countdown: true, delegatePlayer: false, spawnDelay: 4);
        var (game, runtime) = (session.Game, session.Runtime);
        var player = game.Player!;
        if (opening == TopControlDuty.Twins)
        {
            while (game.Events.Elapsed < TopP2Twins.TargetableAt - .2f) session.Frames(1);
            Assert.That(ClientCombatRuntime.ManualEnemies(game.World, player), Is.Empty);
        }
        session.Frames(12);
        var targets = ClientCombatRuntime.ManualEnemies(game.World, player).ToArray();
        Assert.That(targets, Has.Length.EqualTo(opening == TopControlDuty.Twins ? 2 : 1));
        foreach (var target in targets)
        {
            Assert.That(target.InEnemyList, Is.True);
            Assert.That(target.Proxy!.TargetableStatus & (byte)ObjectTargetableFlags.IsTargetable, Is.Not.Zero);
        }
        // Exercise the other twin, independently of the AI's preferred target.
        var selected = targets[^1];
        player.SetPosition(selected.Position + new System.Numerics.Vector3(0, 0, 2));
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75,
            selected.GameObjectId.Id, SourceSequence: 1);
        Assert.That(runtime.OwnsAction(press), Is.True);
        runtime.ObserveAccepted(press);
        Assert.That(runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(22);
        foreach (var target in targets)
            Assert.That(session.Fake.Timeline.Rows.Any(row => row["kind"] == "enemy_list" &&
                row["actor"] == target.EntityId.ToString("X8") && row["name"] == "added"), Is.True,
                "The native enemy list must receive the same boss entity as the manual target picker.");
        var hit = runtime.Results.Single(r => r.SourceEntityId == player.EntityId && r.ActionId == 75 && r.AppliedDelta > 0);
        Assert.That(hit.TargetEntityId, Is.EqualTo(selected.EntityId));
        Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
        Assert.That(runtime.PlayerAiEnabled, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OpeningSwingsRespectProtectionAndTheLiveTank(bool protectedPractice)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire,
            countdown: true, delegatePlayer: false);
        var game = session.Game;
        game.GodMode = protectedPractice;
        Assert.That(game.World.Numbers, Is.TypeOf<TopEncounterNumbers>());
        Assert.That(game.World.Numbers!.ConfirmsIncomingDamage, Is.True);
        var boss = session.Run.Boss!;
        while (session.CombatTime < 2.8f) session.Frames(1);
        var target = ((IPartyEnmitySource)session.Run).EnmityHolder(boss)!;
        Assert.That(((ISimPartyMember)target).Role.IsTank(), Is.True);
        var before = target.Health;
        while (session.CombatTime < 3.2f) session.Frames(1);
        Assert.That(target.Health, Is.EqualTo(before), "An announced swing is not an impact.");
        while (session.CombatTime < 3.65f) session.Frames(1);
        Assert.That(target.Health < before, Is.EqualTo(!protectedPractice));
        Assert.That(boss.Health, Is.LessThan(boss.MaxHealth));
        Assert.That(game.World.Party.AllMembers().Where(m => m != target).All(m => m.Health == m.MaxHealth), Is.True);
        Assert.That(session.Runtime.PlayerAiEnabled, Is.False);
        game.Leave();
        session.Frames(3);
        Assert.That(game.World.Numbers, Is.Null);
        Assert.That(game.World.PrepareEnemyDamageAbsorption, Is.Null);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
    }

    [Test]
    public void ManualDivineVeilHealsAndShieldsOnlyThePartyMembersWithinReach()
    {
        using var session = new Session(job: 19, health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire,
            countdown: true, delegatePlayer: false, enablePartyAi: false);
        var party = session.Game.World.Party;
        var paladin = session.Game.Player!;
        var near = party.Get(PartyRole.RegenHealer)!;
        var far = party.Get(PartyRole.ShieldHealer)!;
        paladin.SetPosition(new System.Numerics.Vector3(-17, 0, 0));
        near.SetPosition(new System.Numerics.Vector3(-12, 0, 0));
        far.SetPosition(new System.Numerics.Vector3(17, 0, 0));
        foreach (var member in new[] { near, far }) member.ApplyDamage(30_000, 7);
        var nearBefore = near.Health;
        var farBefore = far.Health;
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3540, paladin.GameObjectId.Id,
            SourceSequence: 1);
        session.Runtime.ObserveAccepted(press);
        Assert.That(session.Runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(40);
        var applied = session.Runtime.Results.Where(r => r.ActionId == 3540 && r.SourceEntityId == paladin.EntityId &&
            r.State == "applied").ToArray();
        var hit = applied.Single(r => r.TargetEntityId == near.EntityId);
        Assert.That(hit.AppliedDelta, Is.Positive);
        Assert.That(near.Health - nearBefore, Is.EqualTo(hit.AppliedDelta));
        Assert.That(hit.ShieldRemaining, Is.EqualTo(paladin.MaxHealth / 10));
        Assert.That(near.ConfirmedShieldHp, Is.EqualTo(hit.ShieldRemaining));
        Assert.That(applied.Any(r => r.TargetEntityId == far.EntityId), Is.False);
        Assert.That(far.Health, Is.EqualTo(farBefore));
        Assert.That(far.FindStatus(1362, paladin.GameObjectId), Is.Null);
        var shield = paladin.FindStatus(1362, paladin.GameObjectId)!;
        Assert.That(paladin.ConfirmedShieldHp, Is.EqualTo(paladin.MaxHealth / 10));
        Assert.That(session.Fake.BattleCharas.Player.ShieldPercent, Is.Positive);
        shield.Despawn();
        session.Frames(2);
        Assert.That(paladin.ConfirmedShieldHp, Is.Zero);
        Assert.That(session.Fake.BattleCharas.Player.ShieldPercent, Is.Zero);
        Assert.That(near.ConfirmedShieldHp, Is.EqualTo(hit.ShieldRemaining));
        var remainingShield = near.FindStatus(1362, paladin.GameObjectId)!;
        Assert.That(remainingShield.RemainingTime, Is.EqualTo(30f - 42 * .05f).Within(.05f));
        remainingShield.Tick(remainingShield.RemainingTime);
        session.Frames(2);
        Assert.That(near.FindStatus(1362, paladin.GameObjectId), Is.Null);
        Assert.That(near.ConfirmedShieldHp, Is.Zero);
        Assert.That(session.Runtime.RoomPlayerModel!.Faulted, Is.False);
    }

    [Test]
    public void DivineVeilUsesTheCastingPaladinsMaximumAndOneVisibleShieldPerPartyMember()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopP5Practice.Delta.Id,
            countdown: true, delegatePlayer: true);
        var party = session.Game.World.Party.AllMembers().ToArray();
        var paladin = party.Single(m => m.Proxy!.ClassJob == 19);
        var expected = paladin.MaxHealth / 10;
        for (var i = 0; i < 240 && session.Game.Events.Elapsed < 6.5f && !session.Game.Paused; ++i)
        {
            session.Frames(1);
            if (session.Runtime.Results.Count(r => r.ActionId == 3540 && r.ShieldRemaining > 0) == party.Length) break;
        }
        var receipts = session.Runtime.Results.Where(r => r.ActionId == 3540 && r.SourceEntityId == paladin.EntityId &&
            r.State == "applied" && r.ShieldRemaining > 0).ToArray();
        Assert.That(receipts.Select(r => r.TargetEntityId), Is.EquivalentTo(party.Select(m => m.EntityId)));
        Assert.That(receipts.All(r => r.ShieldRemaining == expected), Is.True);
        Assert.That(party.All(m => m.ConfirmedShieldHp >= expected && m.FindStatus(1362, paladin.GameObjectId) != null), Is.True);
        Assert.That(session.Fake.BattleCharas.Player.ShieldPercent, Is.Positive);
        var world = session.Game.World;
        var owner = (OwnedWorldCombatTransport)world.PrepareEnemyDamageAbsorption!.Target!;
        var hit = new IncomingHit(90_000, 73_800, 0, 0) { CasterAndHealer = 70_500 };
        Plugin.Config.AiTankReductionPercent = 0;
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit, 2f), Is.True);
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit, 31f), Is.False);
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit with { Other = 120_000 }, 2f), Is.False);
        Plugin.Config.AiTankReductionPercent = 10;
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit, 31f), Is.True);
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit with { PiercesTankProtection = true }, 31f), Is.False);
        Plugin.Config.AiTankReductionPercent = 100;
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit with { Other = 120_000 }, 2f), Is.True);
        Assert.That(PartyRecovery.CoveredWithoutMitigation(world, owner, hit with { ReferenceRecipients = 4 }, 2f), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeltaRaidwideHitsThePlayerAndPartyAndTriggersRealRecovery(bool delegated)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopP5Practice.Delta.Id,
            countdown: true, delegatePlayer: delegated);
        var game = session.Game;
        var party = game.World.Party;
        var initial = party.AllMembers().ToDictionary(m => m, m => m.Health);
        var minimum = new Dictionary<SimCharacter, uint>(initial);
        var transport = (OwnedWorldCombatTransport)game.World.PrepareEnemyDamageAbsorption!.Target!;
        var receipts = new List<CombatConfirmedIncomingDamage>();
        var impacts = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += hits =>
            impacts.AddRange(hits.Where(h => h.ActionId == TopConstants.ActionId.RunMiDeltaVersion));
        transport.IncomingDamageConfirmed += hit =>
        {
            if (hit.ActionId == TopConstants.ActionId.RunMiDeltaVersion) receipts.Add(hit);
        };
        var player = game.Player!;
        var playerAttacked = false;
        var healers = new[] { party.Get(PartyRole.RegenHealer)!.EntityId, party.Get(PartyRole.ShieldHealer)!.EntityId };
        var recovered = false;
        var beforeHit = 0u;
        byte visible = 0;
        for (var i = 0; i < 280 && !game.Paused; ++i)
        {
            session.Frames(1);
            foreach (var member in initial.Keys) minimum[member] = Math.Min(minimum[member], member.Health);
            playerAttacked |= session.Runtime.Results.Any(r => r.SourceEntityId == player.EntityId &&
                r.TargetEntityId == session.Run.Boss!.EntityId && r.AppliedDelta > 0);
            recovered |= minimum[player] < initial[player] && session.Runtime.Results.Any(r =>
                healers.Contains(r.SourceEntityId) && r.AppliedDelta > 0 &&
                r.HealthAfter > r.HealthBefore && r.HealthAfter - r.HealthBefore == r.AppliedDelta);
            if (game.Events.Elapsed is > 6.5f and < 6.8f)
            {
                beforeHit = player.ConfirmedShieldHp;
                visible = session.Fake.BattleCharas.Player.ShieldPercent;
            }
        }
        Assert.That(game.Paused, Is.False);
        Assert.That(initial, Has.Count.EqualTo(8));
        Assert.That(minimum[player], Is.Positive.And.LessThan(initial[player]));
        Assert.That(minimum.All(pair => pair.Value > 0 && pair.Value < initial[pair.Key]), Is.True);
        Assert.That(recovered, Is.True);
        Assert.That(playerAttacked, Is.EqualTo(delegated));
        Assert.That(beforeHit, Is.Positive);
        Assert.That(visible, Is.Positive);
        Assert.That(receipts.Select(h => h.Target.EntityId), Is.EquivalentTo(initial.Keys.Select(m => m.EntityId)));
        Assert.That(receipts.All(h => h.ShieldAbsorbedKnown && !h.Protected && h.HealthDamage == h.NominalHealthDamage), Is.True);
        var local = receipts.Single(h => h.Target.EntityId == player.EntityId);
        var impact = impacts.Single(h => h.Target.Actor == player);
        Assert.That(impact.BeforeMitigation, Is.InRange(131100u, 144900u));
        Assert.That(impact.BeforeMitigation, Is.GreaterThan(local.NominalHealthDamage + local.ShieldAbsorbed));
        Assert.That(impact.ShieldAbsorbed, Is.EqualTo(local.ShieldAbsorbed));
        Assert.That(local.ShieldAbsorbed, Is.EqualTo(beforeHit));
        var detail = $"[EncounterHit] action={local.ActionId} raw={impact.BeforeMitigation} " +
            $"afterMitigation={local.NominalHealthDamage + local.ShieldAbsorbed} shield={local.ShieldAbsorbed} " +
            $"hp={local.HealthBefore}->{local.HealthAfter}";
        Assert.That(AnoMech.Core.DiagnosticLog.Snapshot().Any(line => line.EndsWith(detail)), Is.True);
        TestContext.Progress.WriteLine($"Delta delegated={delegated} raw={impact.BeforeMitigation} hp={local.HealthBefore}->{local.HealthAfter} " +
            $"post-mitigation={local.NominalHealthDamage + local.ShieldAbsorbed} absorbed={local.ShieldAbsorbed}");
        Assert.That(session.Runtime.PlayerAiEnabled, Is.EqualTo(delegated));
    }

    [TestCase(TopConstants.ActionId.RunMiDeltaVersion)]
    [TestCase(TopConstants.ActionId.RunMiSigmaVersion)]
    [TestCase(TopConstants.ActionId.RunMiOmegaVersion)]
    public void UnshieldedPhysicalPlayerDiesToTheScheduledRunWithoutPartySupport(uint id)
    {
        var opening = id switch
        {
            TopConstants.ActionId.RunMiDeltaVersion => TopP5Practice.Delta,
            TopConstants.ActionId.RunMiSigmaVersion => TopP5Practice.Sigma,
            _ => TopP5Practice.Omega
        };
        using var session = new Session(health: TopRun.BeetleHealth, opening: opening.Id, countdown: true,
            delegatePlayer: false, enablePartyAi: false);
        var game = session.Game;
        Assert.That(game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(m => !m.AiEnabled), Is.EqualTo(7));
        var player = game.Player!;
        var original = player.Health;
        var hits = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += batch => hits.AddRange(batch.Where(h => h.Target.Actor == player && h.ActionId == id));
        for (var frame = 0; frame < 230 && !game.Paused && hits.Count == 0; ++frame)
            session.Frames(1);
        Assert.That(hits, Has.Count.EqualTo(1), opening.Id);
        var hit = hits.Single();
        Assert.That(hit.Protected, Is.False);
        Assert.That(hit.HealthBefore, Is.EqualTo(original));
        Assert.That(hit.BeforeMitigation, Is.InRange(131100u, 144900u));
        Assert.That(hit.ShieldAbsorbed, Is.EqualTo(0u));
        Assert.That(hit.NominalHealthDamage, Is.EqualTo(hit.BeforeMitigation));
        Assert.That(hit.HealthAfter, Is.Zero);
        Assert.That(player.Dead, Is.True);
    }

    [TestCase(TopConstants.ActionId.RunMiDeltaVersion)]
    [TestCase(TopConstants.ActionId.RunMiSigmaVersion)]
    [TestCase(TopConstants.ActionId.RunMiOmegaVersion)]
    public void UnprotectedDynamisExceedsSyncedHealthBeforeAnyShield(uint id)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopP5Practice.Delta.Id,
            countdown: true, delegatePlayer: false);
        var game = session.Game;
        var player = game.Player!;
        var boss = session.Run.Boss!;
        var numbers = game.World.Numbers!;
        var hit = numbers.Hit(new EnemyAction(id), boss)!.Value;
        Assert.That(hit.For(player), Is.EqualTo(138000));
        Assert.That(hit.For(game.World.Party.Get(PartyRole.ShieldHealer)!), Is.EqualTo(128500));
        Assert.That(hit.For(game.World.Party.Get(PartyRole.OffTank)!), Is.EqualTo(83400));
        var raw = IncomingDamage.Taken(player, hit, DamageKind.Magic, new Rng(5), out _, includeShields: false,
            numbers: numbers, snapshot: []);
        var defended = IncomingDamage.Taken(player, hit, DamageKind.Magic, new Rng(5), out _, includeShields: false,
            numbers: numbers, snapshot: [1193, 1203, 1195, 1873, 1934, 2711]);
        Assert.That(raw, Is.InRange(131100u, 144900u));
        Assert.That(raw, Is.GreaterThan(player.MaxHealth));
        Assert.That(defended, Is.EqualTo(raw * .9 * .9 * .95 * .9 * .9 * .9).Within(1));
        Assert.That(IncomingDamage.UpperEstimate(player, boss, hit, DamageKind.Magic, 0, numbers), Is.EqualTo(144900).Within(1));
    }

    [TestCase((ushort)409)]
    [TestCase((ushort)82)]
    public void SolarRayRequiresTheFirstTanksOwnProtectionThroughTheSecondSnapshot(ushort protection)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P5,
            countdown: true, delegatePlayer: false);
        var party = session.Game.World.Party;
        var main = (SimPartyNpc)party.Get(PartyRole.MainTank)!;
        var off = (SimPartyNpc)party.Get(PartyRole.OffTank)!;
        main.AiEnabled = off.AiEnabled = false;
        var phase = session.Run.P5!;
        session.Frames(65);
        var first = phase.FirstRayTarget!;
        var second = first == main ? off : main;
        Assert.That(phase.NeedsSwap(second), Is.False, "Allow the assigned tank to activate its own cooldown.");
        session.Frames(70);
        Assert.That(phase.NeedsSwap(second), Is.True);
        first.AddStatus(protection, 10, sourceObject: second.GameObjectId);
        Assert.That(phase.NeedsSwap(second), Is.True);
        first.RemoveStatus(protection);
        first.AddStatus(protection, 3, sourceObject: first.GameObjectId);
        Assert.That(phase.NeedsSwap(second), Is.True);
        first.RemoveStatus(protection);
        first.AddStatus(protection, 10, sourceObject: first.GameObjectId);
        Assert.That(phase.NeedsSwap(second), Is.False);
        Assert.That(phase.Holder, Is.SameAs(first));
    }

    [TestCase(TopConstants.ActionId.CosmoMemory, 229100u, 378600u, 371100u)]
    [TestCase(TopConstants.ActionId.MagicNumber, 179700u, 300200u, 265200u)]
    public void FinalRaidwidesApplyOneTankLimitBreakToTheUnmitigatedRoleEstimate(
        uint id, uint tank, uint physical, uint magical)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.P6,
            countdown: true, delegatePlayer: false);
        var world = session.Game.World;
        var numbers = world.Numbers!;
        var hit = numbers.Hit(new EnemyAction(id), session.Run.Boss!)!.Value;
        foreach (var (role, estimate) in new[]
                 { (PartyRole.MainTank, tank), (PartyRole.MeleeDpsA, physical), (PartyRole.RegenHealer, magical) })
        {
            var member = world.Party.Get(role)!;
            Assert.That(hit.For(member), Is.EqualTo(estimate));
            uint Damage(params ushort[] statuses) => IncomingDamage.Taken(member, hit, DamageKind.Magic,
                new Rng(5), out _, includeShields: false, numbers: numbers, snapshot: statuses);
            var raw = Damage();
            Assert.That(raw, Is.GreaterThan(member.MaxHealth));
            foreach (ushort status in new ushort[] { 196, 863, 864, 1931 })
                Assert.That(Damage(status), Is.EqualTo(raw * .2).Within(1), $"{role} status {status}");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OnlyADelegatedHealerMayAutomaticallyRestorePartyHp(bool delegated)
    {
        using var session = new Session(job: 24, health: TopRun.BeetleHealth, opening: TopP5Practice.Delta.Id,
            countdown: true, delegatePlayer: delegated);
        var game = session.Game;
        var player = game.Player!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.RegenHealer));
        var healed = false;
        var minimum = player.Health;
        for (var i = 0; i < 300 && !game.Paused; i++)
        {
            session.Frames(1);
            minimum = Math.Min(minimum, player.Health);
            if (i % 10 == 0)
                healed |= session.Runtime.Results.Any(hit => hit.SourceEntityId == player.EntityId &&
                    hit.HealthAfter > hit.HealthBefore && hit.AppliedDelta > 0);
        }
        Assert.That(minimum, Is.Positive.And.LessThan(player.MaxHealth));
        Assert.That(healed, Is.EqualTo(delegated));
        Assert.That(session.Runtime.PlayerAiEnabled, Is.EqualTo(delegated));
        Assert.That(session.Runtime.RoomPlayerModel!.Faulted, Is.False);
    }

    [Test, Explicit("All three P5 starts with a real eight-seat job clock and no injected hits.")]
    public void DefaultPartyCanCompleteEachP5PracticeWithoutInjectedDamage() => CheckP5Practices(false);

    [Test, Explicit("All three MLM openings must finish with the real job clocks, mitigation and transfers.")]
    public void DefaultPartyCanCompleteEachMlmPracticeWithoutInjectedDamage() => CheckP5Practices(true);

    private static void CheckP5Practices(bool mlm)
    {
        foreach (var practice in TopP5Practice.All)
        {
            using var session = new Session(health: TopRun.BeetleHealth, opening: practice.Id, countdown: true,
                configureParty: _ => Plugin.Config.TopP5Mlm = mlm);
            var game = session.Game;
            var run = session.Run;
            Assert.That(run.P5Strategy, Is.EqualTo(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard));
            var issues = new List<string>();
            var capped = new Dictionary<SimCharacter, uint>();
            game.PartyMemberKilled += (role, reason, _, _) => issues.Add($"{game.Events.Elapsed:F2} {role} {reason}");
            game.MechanicFailed += reason => issues.Add($"{game.Events.Elapsed:F2} {reason}");
            for (var i = 0; i < (practice.Duration + 6) * 20 && !game.Paused &&
                game.Status == SessionStatus.Running && issues.Count == 0; ++i)
            {
                session.Frames(1);
                if (i % 20 == 0) TraceVitals(session);
                if (practice == TopP5Practice.Omega && run.P5 is { SegmentElapsed: >= 58.5f and < 61 })
                    foreach (var member in game.World.Party.ActiveMembers().Where(m => m.HasStatus(TopConstants.StatusId.HPPenalty)))
                    {
                        capped.TryAdd(member, member.BaseMaxHealth);
                        Assert.That(member.MaxHealth, Is.EqualTo(capped[member] / 100));
                        Assert.That(member.Health, Is.InRange(1u, member.MaxHealth));
                    }
            }
            if (practice == TopP5Practice.Omega)
            {
                Assert.That(capped, Has.Count.EqualTo(2));
                foreach (var (member, normal) in capped) Assert.That(member.MaxHealth, Is.EqualTo(normal));
            }
            TestContext.Progress.WriteLine($"{practice.Id} at {game.Events.Elapsed:F2}s, boss {run.Boss?.Health}, " +
                $"party {string.Join(",", game.World.Party.FilledSlots().Select(x => $"{x.role}={x.member.Health}"))}");
            Assert.That(issues, Is.Empty, practice.Id);
            Assert.That(run.P5?.PracticeComplete, Is.True, practice.Id);
            Assert.That(((ICombatEncounter90)run).CombatComplete, Is.True, practice.Id);
            Assert.That(run.P6, Is.Null);
            Assert.That(run.Boss!.Health, Is.LessThan(practice.InitialHealth));
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded), $"Last callback at {game.Events.LastDue:F2}");
            Assert.That(GameRuntimeControlAdapter.DutyComplete(run, game.Status), Is.False);
            Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(practice.Id));
            Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        }
    }
}
