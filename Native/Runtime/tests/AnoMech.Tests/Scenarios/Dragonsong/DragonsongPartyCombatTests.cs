using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dsr;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

// DragonsongPartyCombat with a stand-in for Codex's runtime: every bot attacks for a fixed amount
// once in range and not moving.
public class DragonsongPartyCombatTests
{
    private const uint Hit = 10_000;

    private sealed class FixedResolver : IDsrNpcCombatResolver
    {
        public int Resolved;
        public int Prepared;
        public readonly List<SimPartyNpc> PreparedSources = [];
        public Func<SimPartyNpc, bool> Eligible = _ => true;
        public bool CanQueryOrdinaryActions(SimPartyNpc source) => Eligible(source);
        public bool Decline;
        public float CastSeconds;
        public bool SourceCadence;
        public bool Selected;
        public bool OwnsRequiredActions => Selected;
        public Func<SimPartyNpc, double?>? Gcd;
        public double? GcdRemaining(SimPartyNpc source) => Gcd?.Invoke(source);
        public readonly List<(SimPartyNpc Source, float Time)> Began = [];
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        {
            Prepared++;
            PreparedSources.Add(source);
            if (Decline) { plan = null; return false; }
            plan = new(CastSeconds, 2.5f, 0, 25f, preset.Action.ActionId, SourceOwnedMana: true, SourceOwnedCadence: SourceCadence);
            return true;
        }

        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        {
            Began.Add((source, world.Events.Elapsed));
            return true;
        }

        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        {
            Resolved++;
            return target.ApplyDamage(Hit, preset.Action.ActionId, source: source, executionId: executionId) > 0;
        }
    }

    private static (FakeGame Fake, Game Game, FixedResolver Resolver, DragonsongPartyCombat Combat) StartP3(bool p7 = false)
    {
        var fake = FakeGame.Install();
        if (p7) fake.BattleCharas.PreloadedActors.Add(BNpcBaseId.DragonKingThordan);
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        IScenario scenario = p7 ? new AnoMech.Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario() : new DragonsongP3DiveFromGraceScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 2026));
        var resolver = new FixedResolver();
        return (fake, game, resolver, new DragonsongPartyCombat(resolver));
    }

    private static void Run(FakeGame fake, Game game, DragonsongPartyCombat combat, float seconds)
    {
        for (var i = 0; i < seconds * 60; i++) fake.Frame(1f / 60f, dt => { game.Tick(dt); combat.Update(game.World); });
    }

    private static SimEnemy Nidhogg(Game game)
        => game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.Nidhogg);

    [TestCase(true)] [TestCase(false)]
    [TestCase(true,"P1")] [TestCase(true,"P2")] [TestCase(true,"P6")]
    public void SelectedP7CanQueryAWeaveAfterConfirmedCastBeforeItsDelayedNativeEffect(bool selected,string phase="P7")
    {
        var (fake, game, resolver, combat) = StartP3(p7: true);
        using var lifetime = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5);
        var fight = DragonsongFight.Of(game.World)!;
        game.World.Numbers = DragonsongNumbers.For(phase, fight);
        typeof(DragonsongFight).GetField("finalRaidWindows", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(fight, new float[] { 0, 120 });
        var caster = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
        foreach (var member in game.World.Party.AllMembers().OfType<SimPartyNpc>()) member.AiEnabled = member == caster;
        caster.StopMoving();
        caster.SetPosition(game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.SpawnConfig.IsHostile).Position);
        var native = fake.BattleCharas.Find(caster.EntityId)!;
        native.HoldCastUntilResponse = true;
        resolver.Selected = selected; resolver.Decline = false; resolver.CastSeconds = 1.5f; resolver.SourceCadence = true; resolver.Gcd = _ => 1;
        Run(fake, game, combat, .2f);
        Assert.That(native.IsCasting, Is.True);
        resolver.Decline = true;
        var prepared = resolver.Prepared;
        Run(fake, game, combat, 1f);
        Assert.That(resolver.Prepared, Is.EqualTo(prepared), "An incomplete cast remains unavailable.");
        Run(fake, game, combat, 1f);
        Assert.That(native.IsCasting, Is.True, "Querying the original source model does not fabricate a native release or clear its bar.");
        Assert.That(resolver.Prepared > prepared, Is.EqualTo(selected), "Only a selected confirmed source cast releases the scheduler's extra bar gate.");
        if (selected)
        {
            prepared = resolver.Prepared;
            Run(fake, game, combat, .06f);
            Assert.That(resolver.Prepared, Is.GreaterThan(prepared), "The narrow original healer weave window must not wait for the ordinary100ms poll.");
            native.IsCasting = false;
            prepared = resolver.Prepared;
            Run(fake, game, combat, .06f);
            Assert.That(resolver.Prepared, Is.GreaterThan(prepared), "The same short source window still needs prompt polling after the native bar has closed.");
        }
    }

    [Test]
    public void LockedSourceYieldsItsDecisionAndCanActImmediatelyOnRelease()
    {
        var (fake, game, resolver, combat) = StartP3();
        using var lifetime = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5);
        resolver.Selected = true;
        var members = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        var allowed = members[^1];
        resolver.Eligible = bot => bot == allowed;
        resolver.PreparedSources.Clear();
        var limited = new DragonsongPartyCombat(resolver, ordinaryDecisionBudget: 1);
        limited.Update(game.World);
        allowed = members[0];
        limited.Update(game.World);
        Assert.That(resolver.PreparedSources, Is.EqualTo(new[] { members[^1], members[0] }));
    }

    [Test]
    public void OrdinaryDecisionBudgetSpreadsWorkFairlyWithoutSkippingTheParty()
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5);
        resolver.Prepared = 0;
        resolver.PreparedSources.Clear();
        var limited = new DragonsongPartyCombat(resolver, ordinaryDecisionBudget: 2);
        for (var i = 0; i < 4; i++)
        {
            var before = resolver.Prepared;
            limited.Update(game.World);
            Assert.That(resolver.Prepared - before, Is.InRange(0, 2));
        }
        var party = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        Assert.That(resolver.PreparedSources, Is.EquivalentTo(party));
        limited.Update(game.World);
        Assert.That(resolver.PreparedSources.Count, Is.EqualTo(party.Length));
        fake.Frame(.11f, game.Tick);
        for (var i = 0; i < 4; i++) limited.Update(game.World);
        Assert.That(resolver.PreparedSources.GroupBy(source => source).All(group => group.Count() == 2), Is.True);
    }

    [TestCase("P7", false)] [TestCase("P7", true)]
    [TestCase("P2", false)] [TestCase("P2", true)]
    [TestCase("P5", false)] [TestCase("P5", true)]
    public void SelectedOpenWeavesAreNotStarvedByUnreadyGcds(string phase, bool readyGcd)
    {
        var (fake, game, resolver, combat) = StartP3();
        using var lifetime = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5);
        game.World.Numbers = DragonsongNumbers.For(phase);
        var fight = DragonsongFight.Of(game.World)!;
        resolver.Selected = true;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP1Support = true;
        if (phase == "P7")
            typeof(DragonsongFight).GetField("finalRaidWindows", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(fight, new float[] { 2.5f, 122.5f });
        var party = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        var bard = party.Single(p => p.ClassJob == 23);
        var tank = party.Single(p => p.ClassJob == 21);
        resolver.Gcd = p => readyGcd && p == tank ? 0 : p == bard ? 1.5 : .3;
        resolver.PreparedSources.Clear();
        new DragonsongPartyCombat(resolver, ordinaryDecisionBudget: 1).Update(game.World);
        Assert.That(resolver.PreparedSources, Is.EqualTo(new[] { readyGcd ? tank : bard }));
    }

    // A GPU-bound client at 15fps must not cut the bots' decisions to a quarter (2026-11-14: 13-18fps gave 7 bots
    // ~7 decisions/s); fight time earns the turns, and no frame spends more than the credit cap.
    [TestCase(15, false)]
    [TestCase(60, false)]
    [TestCase(10, true)]
    [TestCase(15, true)]
    public void OrdinaryDecisionThroughputFollowsFightTimeNotFrameRate(int fps, bool modelsOnEveryFrame)
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5);
        var limited = new DragonsongPartyCombat(resolver, ordinaryDecisionBudget: 1);
        var before = resolver.Prepared;
        var most = 0;
        for (var frame = 0; frame < 3 * fps; frame++)
        {
            var modelFrame = modelsOnEveryFrame || frame % 2 == 0;
            fake.Frame(1f / fps, dt =>
            {
                game.Tick(dt);
                var start = resolver.Prepared;
                limited.Update(game.World, ordinaryDecisions: !modelFrame);
                most = Math.Max(most, resolver.Prepared - start);
            });
        }
        Assert.That(resolver.Prepared - before, Is.InRange(75, 95), "~30 ordinary decisions per second of fight time");
        Assert.That(most, Is.LessThanOrEqualTo(4));
    }

    [Test]
    public void UnavailableOrdinaryActionsAreNotReevaluatedAtDisplayFrameRate()
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        resolver.Decline = true;
        Run(fake, game, combat, 5.5f);
        Assert.That(resolver.Prepared, Is.InRange(100, 245));
        Assert.That(resolver.Began, Is.Empty);
    }

    // Nidhogg spawns with his logged HP, and the bots take it down by what they deal.
    [Test]
    public void TheBotsWearDownTheBossFromItsLoggedHp()
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        Run(fake, game, combat, 0.1f);
        Assert.That(Nidhogg(game).MaxHealth, Is.EqualTo(6_449_440u));
        Run(fake, game, combat, 12f);
        var boss = Nidhogg(game);
        Assert.That(resolver.Resolved, Is.GreaterThan(7));
        Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth - resolver.Resolved * Hit));
    }

    [Test]
    public void DefaultPlansRetainTheirRecastEvenWhenTheirManaIsSourceOwned()
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        Run(fake, game, combat, 12f);
        Assert.That(resolver.Began, Is.Not.Empty);
        foreach (var group in resolver.Began.GroupBy(b => b.Source))
        {
            var starts = group.Select(b => b.Time).ToArray();
            Assert.That(starts.Length, Is.GreaterThanOrEqualTo(2));
            for (var i = 1; i < starts.Length; i++)
                Assert.That(starts[i], Is.GreaterThanOrEqualTo(starts[i - 1] + 2.5f));
        }
    }

    // No P3 phase ends on Nidhogg's HP yet: however much he is dealt, he holds at 1.
    [Test]
    public void TheBossHoldsAtOneHp()
    {
        var (fake, game, _, combat) = StartP3();
        using var _ = game;
        Run(fake, game, combat, 0.1f);
        fake.BattleCharas.Find(Nidhogg(game).EntityId)!.Health = 15_000;
        Run(fake, game, combat, 12f);
        Assert.That(Nidhogg(game).Health, Is.EqualTo(1u));
        Assert.That(Nidhogg(game).Dead, Is.False);
    }

    [TestCase(0u)][TestCase(1u)]
    public void TheLastHitRemainsAvailableOnlyWhenTheBossCanActuallyDie(uint floor)
    {
        var (fake, game, resolver, combat) = StartP3();
        using var _ = game;
        fake.Frame(.1f, game.Tick);
        var boss = Nidhogg(game);
        boss.HealthFloor = floor;
        boss.SetTargetable(true);
        fake.BattleCharas.Find(boss.EntityId)!.Health = 1;
        Assert.That(DragonsongPartyCombat.Target(game.World), Is.SameAs(floor == 0 ? boss : null));
        Assert.That(DragonsongPartyCombat.Target(game.World, game.Player!), Is.SameAs(floor == 0 ? boss : null));
        Run(fake, game, combat, 2);
        Assert.That(boss.Dead, Is.EqualTo(floor == 0));
        Assert.That(boss.Health, Is.EqualTo(floor));
        Assert.That(resolver.Resolved, Is.EqualTo(floor == 0 ? 1 : 0));
    }
}
