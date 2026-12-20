using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP1ProgressionTests
{
    [Test]
    public void FirstGrinnauxSteelAutoSnapshotsBeforeTheDamageBoost()
    {
        using var f = new Fixture();
        f.Game.GodMode = false;
        var axe = f.Knight(BNpcBaseId.SerGrinnaux);
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        f.Knight(BNpcBaseId.SerAdelphel).ApplyDamage(uint.MaxValue, 7, source: f.Game.Player);
        f.Advance(3.9f);
        Assert.That(axe.HasStatus(3129), Is.True);
        var shown = DragonsongNumbersTests.Shown(f.Fake, 28532)[tank.GameObjectId.Id];
        Assert.That(shown, Is.InRange(1u, 99999u), "The first original auto must not inherit the later Steel amplification");
        Assert.That(tank.IsAlive(), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SteelDoesNotAdoptAReplacementOrRefreshedAmplification(bool refresh)
    {
        using var f = new Fixture();
        var fight = DragonsongFight.Of(f.Game.World)!;
        var sword = f.Knight(BNpcBaseId.SerAdelphel);
        Assert.That(fight.GrantP1Steel(f.Game.World, sword), Is.Not.Null);
        Assert.That(fight.ApplyP1SteelRecovery(f.Game.World, sword), Is.True);
        var action = AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1Actions.HoliestOfHoly;
        Assert.That(fight.Hit(action, sword), Is.EqualTo(DragonsongNumbers.P1Hit(action.ActionId, true)));
        if (!refresh) sword.RemoveStatus(3129);
        sword.AddStatus(3129, 100f);
        Assert.That(fight.Hit(action, sword), Is.EqualTo(DragonsongNumbers.P1Hit(action.ActionId)));
        Assert.That(fight.ApplyP1SteelRecovery(f.Game.World, sword), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PreSteelDeathTimerSurvivesMechanicRetirementAndPreservesExplicitFailure(bool force)
    {
        using var f = new Fixture();
        foreach (var member in f.Game.World.Party.AllMembers()) member.AddStatus(82, 100f);
        f.Game.GodMode = false;
        using (var mechanic = f.Game.World.Events.CreateScope())
            mechanic.Run(() => f.Game.Kill((ISimPartyMember)f.Game.World.Party.Get(PartyRole.PhysRangedDps)!, "before Steel", 7));
        f.Knight(BNpcBaseId.SerGrinnaux).ApplyDamage(uint.MaxValue, 7, source: f.Game.Player);
        if (force) f.Game.World.Fail("explicit forced stop", freeze: true);
        f.Advance(5.2f);
        Assert.That(f.Game.Paused, Is.EqualTo(force));
        if (force) return;
        foreach (var member in f.Game.World.Party.AllMembers().Where(m => m.IsAlive()).ToArray())
            f.Game.Kill((ISimPartyMember)member, "remaining party wiped", 7);
        f.Advance(5.2f);
        Assert.That(f.Game.Paused, Is.True, "The abandoned first-death timer must not latch out the final wipe");
    }

    [Test]
    public void SteelRestoresTheOriginalKnightAndItsFollowingRaidwideKillsTheParty()
    {
        using var f = new Fixture();
        var sword = f.Knight(BNpcBaseId.SerAdelphel);
        var axe = f.Knight(BNpcBaseId.SerGrinnaux);
        sword.ApplyDamage(500000, 7, source: f.Game.Player);
        axe.ApplyDamage(axe.Health, 7, source: f.Game.Player);
        f.Advance(4.1f);
        Assert.That(sword.HasStatus(325), Is.True);
        Assert.That(sword.HasStatus(3129), Is.True);
        Assert.That(sword.Health, Is.EqualTo(sword.MaxHealth));
        Assert.That(sword.ApplyDamage(100000, 7, source: f.Game.Player), Is.Zero);
        Assert.That(DragonsongFight.QuoteOutgoingDamage(f.Game.World, f.Game.Player!, sword,
            AnoMech.Core.Combat.CombatDamageCategory.Direct).State,
            Is.EqualTo(AnoMech.Core.Combat.CombatDamageAdmissionState.Denied));
        f.Game.GodMode = false;
        f.Advance(8f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.HoliestOfHoly), Is.True);
        Assert.That(f.Game.World.Party.AllMembers().All(m => m.Dead && m.Health == 0), Is.True);
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Knights));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AdelphelFollowsItsTankBackAfterExecution(bool interrupt)
    {
        using var f = new Fixture(ai: true);
        var knight = f.Knight(BNpcBaseId.SerAdelphel);
        var role = DragonsongFight.P1ExecutionTank(f.Game.World);
        var tank = f.Game.World.Party.Get(role)!;
        f.Advance(72f);
        Assert.That(knight.Casting.ActionId, Is.EqualTo(ActionId.HoliestHallowing));
        // This fixture does not run the NPC combat driver. A missed interrupt
        // holds the sword at its casting position until the full heal finishes.
        if (interrupt)
            f.Run.OnPlayerAction(new(PlayerActionStep.Resolved, ActionType.Action, 7538, knight.GameObjectId.Id));
        Assert.That(knight.IsCasting, Is.EqualTo(!interrupt));
        f.Advance(interrupt ? 5f : 7f);
        Assert.That(System.Numerics.Vector3.Distance(knight.Position, tank.Position), Is.LessThan(5.5f),
            $"Adelphel {knight.Position} must have returned with {role} {tank.Position} by {f.Game.World.Events.Elapsed:F2}s.");
        Assert.That(new System.Numerics.Vector2(knight.Position.X, knight.Position.Z).Length(), Is.LessThan(8));
    }

    [Test]
    public void MeleeUsesAReachableKnightWithoutAbandoningTheFinalHealthBalance()
    {
        using var f = new Fixture();
        var sword = f.Knight(BNpcBaseId.SerAdelphel);
        var axe = f.Knight(BNpcBaseId.SerGrinnaux);
        var tank = f.Game.World.Party.Get(PartyRole.OffTank)!;
        tank.SetPosition(axe.Position);
        axe.ApplyDamage(1000, 7);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World, tank), Is.SameAs(axe));
        axe.ApplyDamage(axe.MaxHealth / 10, 7);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World, tank), Is.SameAs(sword));
        sword.ApplyDamage(sword.Health - 200000, 7);
        axe.ApplyDamage(axe.Health - 190000, 7);
        Assert.That(DragonsongPartyCombat.Target(f.Game.World, tank), Is.SameAs(sword));
    }

    [Test]
    public void KnockbackBotPreparationArrivesWithTwoSecondsOfMargin()
    {
        using var f = new Fixture(ai: true);
        f.Advance(56.5f);
        Assert.That(f.Game.World.Events.Elapsed, Is.LessThan(58));
        foreach (var member in f.Game.World.Party.AllMembers().OfType<SimPartyNpc>())
            Assert.That(new System.Numerics.Vector2(member.Position.X, member.Position.Z).Length(), Is.EqualTo(1f).Within(.15f),
                $"{member.EntityId} must already hold the one-yalm knockback preparation point");
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new();
        internal Fixture(bool ai = false)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider(), ai ? 0 : null, 0, 2026));
            Advance(1);
        }
        internal SimEnemy Knight(uint id) => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == id);
        internal void Advance(float seconds)
        { for (var i = 0; i < seconds * 60; i++) Fake.Frame(1f / 60f, Game.Tick); }
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void BothConfirmedHitsAreRequiredAndTransitionKeepsPlayerResources()
    {
        using var f = new Fixture();
        var sword = f.Knight(BNpcBaseId.SerAdelphel);
        var axe = f.Knight(BNpcBaseId.SerGrinnaux);
        Assert.That(sword.MaxHealth, Is.EqualTo(3337516));
        var player = f.Game.Player!;
        player.AddStatus(1211, 100f);
        sword.ApplyDamage(sword.Health, 7, source: player);
        f.Advance(.5f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Knights));
        Assert.That(sword.Targetable, Is.False);
        Assert.That(axe.Casting.ActionId, Is.EqualTo(25293));
        axe.ApplyDamage(axe.Health, 7, source: player);
        f.Advance(3.5f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Knights));
        f.Advance(1f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.PureOfHeart));
        Assert.That(f.Game.Player, Is.SameAs(player));
        Assert.That(player.HasStatus(1211), Is.True);
        Assert.That(sword.IsActive, Is.False);
        Assert.That(axe.IsActive, Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId is 25292 or 25293), Is.False);
    }

    [Test]
    public void UnattributedHealthChangeCannotAdvanceAndSoftEnrageDoesNotSkipPhase()
    {
        using var f = new Fixture();
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        foreach (var id in new[] { BNpcBaseId.SerAdelphel, BNpcBaseId.SerGrinnaux })
        {
            var knight = f.Knight(id);
            knight.ApplyDamage(knight.Health, 7);
        }
        f.Advance(130);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Knights));
        Assert.That(f.Run.CanComplete, Is.False);
        Assert.That(failures.Any(s => s.Contains("both knights")), Is.True);
    }

    [Test]
    public void FirstKnightAloneTriggersSurvivorEnrage()
    {
        using var f = new Fixture();
        var failures = new List<string>();
        f.Game.World.Failed += (reason, _) => failures.Add(reason);
        var knight = f.Knight(BNpcBaseId.SerGrinnaux);
        knight.ApplyDamage(knight.Health, 7, source: f.Game.Player);
        f.Advance(5);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 25292), Is.True);
        Assert.That(failures.Any(s => s.Contains("both knights")), Is.True);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Knights));
    }
}
