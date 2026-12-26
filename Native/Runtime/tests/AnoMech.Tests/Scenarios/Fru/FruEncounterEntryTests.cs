using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruEncounterEntryTests
{
    [TestCase(EdenPhase.Usurper)]
    [TestCase(EdenPhase.Oracle)]
    public void AutoStopWaitsForTheScriptedCheckOnlyAfterMeetingItsHealthRequirement(EdenPhase phase)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        var config = new Configuration { AiAutoStop = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), config);
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var scenario = FruEncounterScenario.FromStage(phase);
        game.StartScenario(scenario.CreateRun(1079));
        for (int frame = 0; frame < 1100 && (frame == 0 || scenario.PartyPreparation ||
            scenario.DamageTargets.Count != 1); ++frame) fake.Frame(.04f, game.Tick);
        var boss = scenario.DamageTargets.Single();
        var stop = game.World.Party.AutoStop;
        Assert.That(stop.Holding(game.World), Is.False);
        Assert.That(boss.ApplyDamage(boss.Health - (boss.MaxHealth - 1) / 5, 4243, source: game.World.Party.Player), Is.Positive);
        fake.Frame(.04f, game.Tick);
        Assert.That(stop.HeldBoss(game.World), Is.SameAs(boss));
        Assert.That(boss.ApplyDamage(1, 4243, source: game.World.Party.Player), Is.EqualTo(1), "Manual damage stays enabled.");
        config.AiAutoStop = false;
        fake.Frame(.04f, game.Tick);
        Assert.That(stop.Holding(game.World), Is.False);
    }

    [TestCase(EdenPhase.Usurper, EdenActor.Usurper)]
    [TestCase(EdenPhase.Both, EdenActor.JointUsurper)]
    [TestCase(EdenPhase.Pandora, EdenActor.Pandora)]
    public void DirectOpeningProvidesTheOriginalBeforeCombat(EdenPhase phase, EdenActor actor)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var scenario = FruEncounterScenario.FromStage(phase);
        game.StartScenario(scenario.CreateRun(1079));
        fake.Frame(.04f, game.Tick);
        Assert.That(scenario.CountdownRemaining, Is.InRange(14f, 15f));
        Assert.That(scenario.DamageTargets, Is.Empty);
        Assert.That(scenario.CountdownTarget!.BNpcBaseId, Is.EqualTo((uint)actor));
        Assert.That(scenario.CountdownTarget.SpawnConfig.Engaged, Is.False);
        Assert.That(scenario.CountdownTarget.Health, Is.EqualTo(scenario.CountdownTarget.MaxHealth));
    }

    [TestCase(1079, 40149u, 1)]
    [TestCase(1077, 40147u, 2)]
    public void FirstCyclonicSnapshotsEachSeatOnceAndMissesTheTurningCones(int seed, uint circle, int share)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new FruEncounterScenario();
        bool previousControl = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(scenario.CreateRun(seed));
            // Through the circle releases, before their delayed HP impacts.
            for (int frame = 0; frame < 816; ++frame) fake.Frame(.04f, game.Tick);
            var seats = game.World.Party.AllMembers().Select(member => member.GameObjectId.Id).ToArray();
            var releases = fake.BattleCharas.ActionEffects.Select(r => r.Effect).ToArray();
            foreach (var (action, count, recipients) in new[] { (40145u, 8, 1), (40146u, 8, 0), (circle, 8 / share, share) })
            {
                var hits = releases.Where(e => e.ActionId == action)
                    .Select(e => (e.Targets ?? []).Select(target => target.Id.Id).Where(seats.Contains).ToArray()).ToArray();
                var seen = hits.SelectMany(group => group).ToHashSet();
                var missing = game.World.Party.FilledSlots().Where(slot => !seen.Contains(slot.member.GameObjectId.Id))
                    .Select(slot => $"{slot.role} HP={slot.member.Health}/{slot.member.MaxHealth}");
                Assert.That(hits.Length, Is.EqualTo(count), $"Action {action}, missing {string.Join(", ", missing)}. {string.Join(" | ", log.Warnings.TakeLast(8))}");
                Assert.That(hits.All(group => group.Length == recipients), Is.True, $"Action {action} target counts: {string.Join(",", hits.Select(g => g.Length))}");
                if (recipients > 0) Assert.That(hits.SelectMany(group => group), Is.EquivalentTo(seats));
            }
        }
        finally { DebugBotControl.Enabled = previousControl; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ScholarCompletesSelfAdloAndReachesTheFirstCyclonicBait(bool lateVisibleBar)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(new FruEncounterScenario().CreateRun(1079));
            var packets = fake.BattleCharas.ActionEffects;
            for (int frame = 0; frame < 580; frame++)
            {
                if (lateVisibleBar && game.World.Party.Get(PartyRole.ShieldHealer) is { Proxy: { } proxy } actor &&
                    actor.Casting.ActionId == 185 && game.Events.Elapsed > 22)
                    fake.BattleCharas.ActorAt(proxy.Slot)!.IsCasting = false;
                fake.Frame(.04f, game.Tick);
            }
            var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
            var self = scholar.GameObjectId;
            Assert.That(scholar.Casting.ActionId, Is.EqualTo(185u));
            Assert.That(scholar.CastMovePauseRemaining, Is.GreaterThan(0f), "The first bait order must leave time for the cast already in progress.");
            var beforeRelease = packets.Count;
            for (int frame = 580; frame < 749; frame++) fake.Frame(.04f, game.Tick);
            Assert.That(packets.Skip(beforeRelease).Any(p => p.Source == scholar.EntityId && p.Effect.ActionId == 185 &&
                (p.Effect.AnimationTarget?.Id == self.Id || p.Effect.Targets?.Any(t => t.Id.Id == self.Id) == true)), Is.True, "The opening self-Adloquium must release before the cone snapshot.");
            Assert.That(System.Numerics.Vector3.Distance(scholar.Position, FruPositioning.Clock(4, 13.5f)), Is.LessThan(.25f));
            Assert.That(packets.Any(p => p.Effect.ActionId == 40145), Is.False);
            for (int frame = 749; frame < 758; frame++) fake.Frame(.04f, game.Tick);
            var cones = packets.Where(p => p.Effect.ActionId == 40145).ToArray();
            Assert.That(cones, Has.Length.EqualTo(8));
            Assert.That(cones.Count(p => p.Effect.Targets?.Any(t => t.Id.Id == self.Id) == true), Is.EqualTo(1));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void ConcitationReachesBothTanksBeforeTwoSeparateBurnMarks()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        Assert.That(CombatGear100.TryStats(35, out var redMage), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        bool previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(new FruEncounterScenario().CreateRun(1079));
            for (int i = 0; i < 1250; i++) fake.Frame(.04f, game.Tick);
            var party = game.World.Party;
            var scholar = party.Get(PartyRole.ShieldHealer)!;
            var tanks = new[] { party.Get(PartyRole.MainTank)!, party.Get(PartyRole.OffTank)! };
            var packets = fake.BattleCharas.ActionEffects;
            int first = packets.Count;
            for (int i = 0; i < 125 && !packets.Skip(first).Any(p => p.Source == scholar.EntityId && p.Effect.ActionId == 37013); i++)
                fake.Frame(.04f, game.Tick);
            var shield = packets.Skip(first).Single(p => p.Source == scholar.EntityId && p.Effect.ActionId == 37013);
            Assert.That(shield.Effect.Targets!.Select(t => t.Id.Id), Is.EquivalentTo(party.AllMembers().Select(m => m.GameObjectId.Id)));
            foreach (var tank in tanks)
                Assert.That(System.Numerics.Vector3.Distance(scholar.Position, tank.Position), Is.LessThanOrEqualTo(20f));
            for (int i = 0; i < 110 && packets.Count(p => p.Effect.ActionId == 40169) < 2; i++) fake.Frame(.04f, game.Tick);
            var burns = packets.Where(p => p.Effect.ActionId == 40169).ToArray();
            Assert.That(burns.Select(p => p.Effect.AnimationTarget?.Id), Is.EquivalentTo(tanks.Select(m => m.GameObjectId.Id)));
            foreach (var hit in burns)
                Assert.That(hit.Effect.Targets!.Select(t => t.Id.Id), Is.EqualTo(new[] { hit.Effect.AnimationTarget!.Value.Id }));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void OpeningAutosFollowScholarPullAndTwoReleasedProvokes()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new FruEncounterScenario();
        var previousControl = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(scenario.CreateRun(1079));
            for (int frame = 0; frame < 1150; ++frame) fake.Frame(.04f, game.Tick);
            var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!.GameObjectId;
            var paladin = game.World.Party.Get(PartyRole.OffTank)!.GameObjectId;
            var knight = game.World.Party.Get(PartyRole.MainTank)!.GameObjectId;
            var packets = fake.BattleCharas.ActionEffects;
            var provokes = packets.Where(packet => packet.Effect.ActionId == 7533).Select(packet => packet.Source);
            Assert.That(provokes, Is.EqualTo(new[] { paladin.ObjectId, knight.ObjectId }));
            var swings = packets.Where(packet => packet.Effect.ActionId == 40116).Select(packet => packet.Effect.AnimationTarget?.Id);
            Assert.That(swings, Is.EqualTo(new[] { scholar.Id, paladin.Id, paladin.Id, knight.Id, knight.Id }), string.Join(" | ", log.Warnings.TakeLast(8)));
        }
        finally { DebugBotControl.Enabled = previousControl; }
    }

    [Test]
    public void RecordedPartyEntersAtFatebreakerAndLandsOpeningInputs()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new FruEncounterScenario();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(scenario.CreateRun(1079));
        for (int frame = 0; frame < 365; ++frame) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.PartyPreparation, Is.True);
        Assert.That(scenario.DamageTargets, Is.Empty);
        var openingTarget = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)EdenActor.Fatebreaker);
        Assert.That(scenario.CountdownTarget, Is.SameAs(openingTarget));
        Assert.That(openingTarget.Health, Is.EqualTo(openingTarget.MaxHealth));
        for (int frame = 0; frame < 235; ++frame) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.PartyPreparation, Is.False);
        Assert.That(game.ActiveScenario, Is.SameAs(scenario));
        Assert.That(game.World.Party.PlayerRole, Is.EqualTo(PartyRole.CasterDps));
        var jobs = game.World.Party.AllMembers().Select(member => (int)member.Proxy!.ClassJob);
        Assert.That(jobs, Is.EquivalentTo(new[] { 32, 19, 24, 28, 30, 39, 38, 35 }));
        Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Fatebreaker));
        var boss = scenario.DamageTargets.Single();
        Assert.That(boss, Is.SameAs(openingTarget));
        Assert.That(boss.BNpcBaseId, Is.EqualTo((uint)EdenActor.Fatebreaker));
        Assert.That(boss.Health, Is.InRange(1u, boss.MaxHealth - 1), string.Join("\n", log.Warnings.Take(12)));
        Assert.That(fake.Timeline.Rows.Any(r => r["kind"] == "cast" && r["id"] is "40144" or "40148"), Is.True);
        Assert.That(scenario.CanComplete, Is.False);
    }
}
