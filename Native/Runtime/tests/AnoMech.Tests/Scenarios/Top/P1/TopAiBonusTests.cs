using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void GlobalReductionIncludesThePlayerWithOrWithoutDelegation(bool delegated)
    {
        using var scope = new TestClient.RoomScope();
        using var session = new Session(job: 19);
        session.Runtime.ConfigurePlayerAi(delegated);
        var player = session.Game.Player!;
        var hit = new IncomingHit(10000, 10000, 10000, 10000) { CasterAndHealer = 10000 };
        Plugin.Config.AiTankReductionPercent = 100;
        Assert.That(GlobalDamageReduction.Adjust(player, hit, 10000), Is.Zero);
        Assert.That(IncomingDamage.Taken(player, hit, DamageKind.Physical, new Rng(19), delegated), Is.Zero);
    }

    private sealed class TankDefenses : IDutyNumbers
    {
        public bool TracksLethalDamageForLimitBreak => true;
        public IncomingHit? Hit(EnemyAction action, SimCharacter caster) => null;
    }

    [Test]
    public void GlobalReductionScalesAllSeatsOnceBeforePartyDefenseAndAgreesWithForecast()
    {
        using var scope = new TestClient.RoomScope();
        using var session = new Session();
        var tank = (SimPartyNpc)session.Game.World.Party.Get(PartyRole.MainTank)!;
        var boss = session.Run.Boss!;
        var hit = new IncomingHit(10000, 10000, 10000, 10000) { CasterAndHealer = 10000 };
        var numbers = new TankDefenses();
        Assert.That(Plugin.Config.AiTankReductionPercent, Is.EqualTo(10));
        foreach (var percent in new[] { 10, 0, 27, 100 })
        foreach (var member in session.Game.World.Party.AllMembers())
        {
            Plugin.Config.AiTankReductionPercent = percent;
            var damage = IncomingDamage.Taken(member, hit, DamageKind.Magic, new Rng(12), out var lb,
                out var raw, numbers: numbers, snapshot: []);
            Assert.That(raw, Is.InRange(9500, 10500));
            Assert.That(damage, Is.EqualTo(raw!.Value * (1 - percent / 100d)).Within(1));
            Assert.That(lb, Is.EqualTo(damage));
            Assert.That(IncomingDamage.UpperEstimate(member, boss, hit, DamageKind.Magic, 100, numbers),
                Is.EqualTo(10500 * (1 - percent / 100d)).Within(1));
            Assert.That(GlobalDamageReduction.Adjust(member, hit with { PiercesTankProtection = true }, 10000), Is.EqualTo(10000));
        }
        Assert.That(GlobalDamageReduction.Adjust(boss, hit, 10000), Is.EqualTo(10000));
        tank.AiEnabled = false;
        Assert.That(GlobalDamageReduction.Adjust(tank, hit, 10000), Is.Zero);
    }

    [Test]
    public void LocalConsoleCanSetAiBonusesMidPullWithoutRebuildingTheParty()
    {
        using var scope = new TestClient.RoomScope();
        using var room = new MultiplayerManager();
        DalamudServices.Install(nameof(Plugin.Multiplayer), room);
        using var session = new Session(health: TopRun.BeetleHealth, countdown: true);
        var registry = new DutyRegistry();
        registry.Register(session.Duty);
        var adapter = new GameRuntimeControlAdapter(session.Game, registry, combat: session.Runtime);
        var model = session.Runtime.RoomPlayerModel!;
        var members = session.Game.World.Party.AllMembers().ToArray();
        var run = session.Run;
        void Save(string duty, int damage, int healing)
        {
            ControlOutcome? result = null;
            adapter.Begin(new() { action = "setAiBonuses", dutyId = duty,
                aiBonuses = new() { damagePercent = damage, healingPercent = healing } }, value => result = value);
            Assert.That(result?.Succeeded, Is.True, result?.Message);
        }
        Assert.That(model.BonusForInput(null), Is.EqualTo(
                new CombatAiBonus(AiBonusSettings.DefaultDamage, AiBonusSettings.DefaultHealing)));
        Save("top", 0, 30);
        Assert.That(model.BonusForInput(null), Is.EqualTo(new CombatAiBonus(0, 30)));
        Assert.Throws<InvalidOperationException>(() => Save("fru", 100, 0));
        Assert.Throws<InvalidOperationException>(() => Save("top", 40, 101));
        Assert.That(model.BonusForInput(null), Is.EqualTo(new CombatAiBonus(0, 30)));
        Save("top", 13, 0);
        session.Frames(80);
        Assert.That(session.Run, Is.SameAs(run));
        Assert.That(session.Game.World.Party.AllMembers(), Is.EqualTo(members));
        Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(session.Runtime.Results.Any(hit => hit.CalculationSteps?.GetValueOrDefault("aiDamageBonusPercent") == 13), Is.True);
    }

    [Test]
    public void LocalAiBonusDoesNotInheritAnotherWorldsRoomDuringHandover()
    {
        using var scope = new TestClient.RoomScope();
        var host = new TestClient("Host", PartyRole.MainTank, 635, new TestRelay(635, _ => TestRelay.Perfect),
            isHost: true, slotOffset: 0, spawnFrames: (0, 0));
        host.Config.SaveAiBonuses(new() { damagePercent = 49, healingPercent = 51 });
        host.Do(() => host.Multiplayer.HostSession(TestRelay.Address));
        try
        {
            using var local = new Session(configureParty: _ =>
                Plugin.Config.SaveAiBonuses(new() { damagePercent = 11, healingPercent = 28 }));
            DalamudServices.Install(nameof(Plugin.Multiplayer), host.Multiplayer);
            Assert.That(Plugin.Multiplayer.InSession, Is.True);
            local.Runtime.ConfigurePlayerAi(true);
            Assert.That(local.Runtime.RoomPlayerModel!.BonusForInput(null), Is.EqualTo(new CombatAiBonus(11, 28)));
            local.Runtime.ConfigurePlayerAi(false);
            Assert.That(local.Runtime.RoomPlayerModel.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
        }
        finally { host.Do(host.Multiplayer.LeaveSession); }
    }

    [Test]
    public void AiBonusZeroAndManualUseTheSameSeededRollAsTheDefaultDelegatedPlayer()
    {
        static CombatResolutionResult FirstHit(bool delegated, int damage)
        {
            using var session = new Session(configureParty: _ =>
                Plugin.Config.SaveAiBonuses(new() { damagePercent = damage, healingPercent = 100 }));
            var player = session.Game.Player!;
            session.Runtime.ConfigurePlayerAi(delegated);
            var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75,
                session.Run.Boss!.GameObjectId.Id, SourceSequence: 1);
            session.Runtime.ObserveAccepted(press);
            Assert.That(session.Runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            session.Frames(24);
            return session.Runtime.Results.Single(hit => hit.SourceEntityId == player.EntityId && hit.ActionId == 75 &&
                hit.AppliedDelta > 0);
        }
        var manual = FirstHit(false, 100);
        var zero = FirstHit(true, 0);
        var adjusted = FirstHit(true, 2);
        Assert.That(manual.NominalAmount, Is.EqualTo(zero.NominalAmount));
        Assert.That(zero.CalculationSteps!.ContainsKey("aiDamageBonusPercent"), Is.False);
        Assert.That(adjusted.CalculationSteps!["beforeAiBonus"], Is.EqualTo(zero.NominalAmount));
        Assert.That(adjusted.AppliedDelta, Is.EqualTo(zero.AppliedDelta * 102u / 100u));
        foreach (var key in new[] { "critical", "direct", "variance" })
            Assert.That(adjusted.CalculationSteps[key], Is.EqualTo(zero.CalculationSteps[key]), key);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AiBonusRegenKeepsTheHealersControlAndPercentageAtCast(bool delegated)
    {
        using var session = new Session(24);
        var runtime = session.Runtime;
        var player = session.Game.Player!;
        runtime.ConfigurePlayerAi(delegated);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 137, player.GameObjectId.Id, SourceSequence: 1);
        runtime.ObserveAccepted(press);
        Assert.That(runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        runtime.ConfigurePlayerAi(!delegated);
        Plugin.Config.SaveAiBonuses(new() { damagePercent = 0, healingPercent = 67 });
        var ticks = new Dictionary<Guid, CombatResolutionResult>();
        for (var i = 0; i < 8; ++i)
        {
            session.Frames(20);
            foreach (var hit in runtime.Results.Where(h => h.SourceEntityId == player.EntityId && h.ActionId == 137 &&
                h.FormulaRevision == CombatPeriodicSettlement.HealingRevision && h.State == "applied"))
                ticks.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(ticks.Count, Is.GreaterThanOrEqualTo(2), runtime.RoomPlayerModel?.Failure);
        foreach (var tick in ticks.Values)
        {
            Assert.That(tick.CalculationSteps!.ContainsKey("aiHealingBonusPercent"), Is.EqualTo(delegated));
            if (delegated) CheckBonus(tick, 15, true);
            Assert.That(tick.HealthAfter - tick.HealthBefore, Is.EqualTo(tick.AppliedDelta));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AiBonusFollowsDelegationAtPressEvenIfControlChangesBeforeImpact(bool delegated)
    {
        using var session = new Session(configureParty: _ =>
            Plugin.Config.SaveAiBonuses(new() { damagePercent = 2, healingPercent = 15 }));
        var runtime = session.Runtime;
        var boss = session.Run.Boss!;
        var player = session.Game.Player!;
        runtime.ConfigurePlayerAi(delegated);
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 1);
        runtime.ObserveAccepted(press);
        var response = runtime.Prepare(press)!;
        Assert.That(response.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(response.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        runtime.ConfigurePlayerAi(!delegated);
        Plugin.Config.SaveAiBonuses(new() { damagePercent = 63, healingPercent = 29 });
        session.Frames(24);
        var first = runtime.Results.Single(r => r.ActionId == 75 && r.SourceEntityId == player.EntityId && r.AppliedDelta > 0);
        Assert.That(first.CalculationSteps!.ContainsKey("aiDamageBonusPercent"), Is.EqualTo(delegated));
        if (delegated) CheckBonus(first, 2, false);
        Assert.That(first.HealthBefore - first.HealthAfter, Is.EqualTo(first.AppliedDelta));
        session.Frames(70);
        var botHits = runtime.Results.Where(h => h.SourceEntityId != player.EntityId &&
            h.TargetEntityId == boss.EntityId && h.AppliedDelta > 0 && h.CalculationSteps != null).ToArray();
        Assert.That(botHits, Is.Not.Empty);
        Assert.That(botHits.Any(h => h.CalculationSteps!.GetValueOrDefault("aiDamageBonusPercent") == 63), Is.True);
        if (!delegated)
        {
            var automated = runtime.Results.First(h => h.SourceEntityId == player.EntityId && h.TargetEntityId == boss.EntityId &&
                h.ActionId is not (7 or 75) && h.AppliedDelta > 0);
            CheckBonus(automated, 63, false);
        }
    }

    [Test]
    public void AiBonusUsesConfiguredDamageAndHealingForTheWholeDelegatedParty()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.HelloWorld, countdown: true,
            configureParty: _ => Plugin.Config.SaveAiBonuses(new() { damagePercent = 9, healingPercent = 27 }));
        var hits = new Dictionary<Guid, CombatResolutionResult>();
        var boss = session.Run.Boss!;
        var party = session.Game.World.Party.AllMembers().Select(m => m.EntityId).ToHashSet();
        for (var second = 0; second < 16; ++second)
        {
            session.Frames(20);
            foreach (var hit in session.Runtime.Results.Where(h => h.State == "applied" && h.CalculationSteps != null &&
                h.CalculationSteps.ContainsKey("variance") && party.Contains(h.SourceEntityId)))
                hits.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        var damage = hits.Values.Where(h => h.TargetEntityId == boss.EntityId).ToArray();
        var healing = hits.Values.Where(h => party.Contains(h.TargetEntityId)).ToArray();
        Assert.That(damage.Select(h => h.SourceEntityId).Distinct(), Is.EquivalentTo(party));
        Assert.That(damage.Any(h => h.ActionId == 7), Is.True, "Auto-attacks");
        Assert.That(damage.Any(h => h.FormulaRevision == CombatPeriodicSettlement.DamageRevision), Is.True, "DoT");
        Assert.That(healing, Is.Not.Empty);
        foreach (var hit in damage)
        {
            CheckBonus(hit, 9, false);
            Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
        }
        foreach (var heal in healing)
        {
            CheckBonus(heal, 27, true);
            Assert.That(heal.HealthAfter - heal.HealthBefore, Is.EqualTo(heal.AppliedDelta));
            Assert.That(heal.AppliedDelta, Is.LessThanOrEqualTo(heal.NominalAmount));
        }
    }

    private static void CheckBonus(CombatResolutionResult hit, int percent, bool healing)
    {
        var steps = hit.CalculationSteps!;
        Assert.That(steps.GetValueOrDefault(healing ? "aiHealingBonusPercent" : "aiDamageBonusPercent"),
            Is.EqualTo(percent), $"action {hit.ActionId} from {hit.SourceEntityId}");
        var expected = decimal.Floor(steps["beforeAiBonus"] * (100 + percent) / 100);
        Assert.That(steps["finalAmount"], Is.EqualTo(expected));
        Assert.That(hit.NominalAmount, Is.EqualTo(expected));
    }
}
