using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dsr;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongInterruptTests
{
    private sealed class Resolver(bool ready, bool success) : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public int Begun, Released;
        public PartyRole? Seat;
        public bool TryPrepareRequiredAction(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcActionIntent intent, out DsrNpcCastPlan? plan)
        { plan = ready ? new(0, .65f, 0, 25, intent.ActionId, SourceOwnedMana: true) : null; return ready; }
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        { Begun++; Seat = source.Role; return true; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        { Released++; return success; }
    }

    [TestCase(72.1f, PartyRole.OffTank)]
    [TestCase(90.2f, PartyRole.PhysRangedDps)]
    [TestCase(109.3f, PartyRole.MainTank)]
    public void MoguInterruptWaitsForTheDesignatedSeatBeforeAllowingABackup(float clock, PartyRole seat)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP1KnightsScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.CasterDps }, null, 0, 2026));
        fake.Frame(.1f, game.Tick);
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsP1Support = fight.SourceOwnsActions = true;
        DragonsongFight.Clock(game.World, clock);
        fake.Frame(.01f, game.Tick);
        var knight = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SerAdelphel);
        var actors = game.World.Party.AllMembers().OfType<SimPartyNpc>()
            .Where(npc => npc.Role.IsTank() || npc.Role == PartyRole.PhysRangedDps).ToArray();
        foreach (var actor in actors) actor.SetPosition(knight.Position);
        var resolver = new Resolver(true, true);
        var combat = new DragonsongPartyCombat(resolver);
        Assert.That(combat.ObservedP1Interrupt(game.World, 21, seat), Is.Null);
        knight.Cast(DragonsongP1Actions.HoliestHallowing);
        foreach (var actor in actors)
            Assert.That(combat.ObservedP1Interrupt(game.World, actor.ClassJob, actor.Role).HasValue, Is.EqualTo(actor.Role == seat));
        combat.Update(game.World);
        Assert.That(resolver.Seat, Is.EqualTo(seat));
        Assert.That(resolver.Begun, Is.EqualTo(1));
        for (var i = 0; i < 50; i++) fake.Frame(1f / 60, game.Tick);
        Assert.That(knight.IsCasting, Is.False);
        knight.Cast(DragonsongP1Actions.HoliestHallowing);
        for (var i = 0; i < 150; i++) fake.Frame(1f / 60, game.Tick);
        foreach (var actor in actors)
            Assert.That(combat.ObservedP1Interrupt(game.World, actor.ClassJob, actor.Role), Is.Not.Null);
    }

    [TestCase("success")] [TestCase("not-ready")] [TestCase("rejected")] [TestCase("new-cast")]
    public void OnlyConfirmedStillCurrentInterruptCancelsHallowing(string mode)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new DragonsongP1KnightsScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
        fake.Frame(.1f, game.Tick);
        var knight = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SerAdelphel);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        { npc.AiEnabled = npc.ClassJob is 19 or 21 or 23; npc.SetPosition(knight.Position); }
        knight.Cast(DragonsongP1Actions.HoliestHallowing);
        var resolver = new Resolver(mode != "not-ready", mode != "rejected");
        var combat = new DragonsongPartyCombat(resolver);
        var ranged = combat.ObservedP1Interrupt(game.World, 23);
        Assert.That(ranged?.Action, Is.EqualTo(7551u));
        Assert.That(ranged?.Knight, Is.SameAs(knight));
        Assert.That(ranged?.Execution, Is.EqualTo(knight.Casting.ActionExecutionId));
        Assert.That(combat.ObservedP1Interrupt(game.World, 21)?.Action, Is.EqualTo(7538u));
        Assert.That(combat.ObservedP1Interrupt(game.World, 28), Is.Null);
        combat.Update(game.World);
        Assert.That(knight.IsCasting, Is.True, "Reservation is not an interrupt success.");
        if (mode != "not-ready") Assert.That(combat.ObservedP1Interrupt(game.World, 23), Is.Null, "A pending party interrupt owns this cast.");
        Assert.That(resolver.Begun, Is.EqualTo(mode == "not-ready" ? 0 : 1), "One reservation for the shared cast.");
        if (mode == "new-cast")
        {
            knight.CancelCast(CastCancelReason.Cancelled);
            knight.Cast(DragonsongP1Actions.HoliestHallowing);
        }
        for (var i = 0; i < 45; i++) fake.Frame(1f / 60, game.Tick);
        Assert.That(knight.IsCasting, Is.EqualTo(mode != "success"));
        Assert.That(resolver.Released, Is.EqualTo(mode is "new-cast" or "not-ready" ? 0 : 1));
    }
}
