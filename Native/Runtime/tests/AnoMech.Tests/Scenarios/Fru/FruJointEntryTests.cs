using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruJointEntryTests
{
    private sealed class Pull : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly TraceLog Log;
        internal readonly float Opening;
        internal readonly FruEncounterScenario Scenario = FruEncounterScenario.FromStage(EdenPhase.Both);
        internal SimWorld World => Game.World;
        internal SimEnemy Usurper => Enemy(EdenActor.JointUsurper);
        internal SimEnemy Oracle => Enemy(EdenActor.JointOracle);

        internal Pull(bool recordedInputs, int seed = 1079, bool drivePlayer = false, byte playerJob = 35)
        {
            Fake.BattleCharas.Player.ClassJob = playerJob;
            if (drivePlayer)
            {
                Fake.BattleCharas.Player.Level = 100;
                Fake.BattleCharas.Player.Health = Fake.BattleCharas.Player.MaxHealth = CombatGear100.For(playerJob).Hp;
            }
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Log = TraceLog.Create(() => Game.Events.Elapsed);
            DalamudServices.Install(nameof(Plugin.Log), Log);
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.GodMode = !drivePlayer;
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.StartScenario(Scenario.CreateRun(seed));
            Step(.08f);
            if (drivePlayer)
            {
                var combat = FruPartyCombat.Of(Game)!;
                FruPartyCombatTests.DriveRecordedPlayer(Game, combat);
                combat.DragoonAiActive = playerJob == 22;
            }
            if (!recordedInputs)
                foreach (var npc in World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
            Opening = FruTestPull.FinishCountdown(Fake, Game, Scenario);
        }

        private SimEnemy Enemy(EdenActor actor) => World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)actor);
        internal void Step(float seconds)
        {
            for (int i = 0; i < (int)Math.Ceiling(seconds / .04 - .0001); i++) Fake.Frame(.04f, Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }

    [TestCase(1079, -10f)]
    [TestCase(1082, 10f)]
    public void MaterializationAndAkhRhaiUseTheOpeningSideAndMmwBaitGroups(int seed, float openingZ)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var pull = new Pull(recordedInputs: true, seed: seed);
            pull.Step(8.04f);
            Assert.That(pull.Usurper.Position, Is.EqualTo(new Vector3(0, 0, openingZ)));
            Assert.That(pull.Scenario.DamageTargets, Is.EqualTo(new[] { pull.Usurper }));
            Assert.That(FruJointSequence.OpeningConfig(pull.World, true, 3f).Placement.Position.Z, Is.EqualTo(-10f));
            Assert.That(FruJointSequence.OpeningConfig(pull.World, true, -3f).Placement.Position.Z, Is.EqualTo(10f));
            pull.Step(11.2f);
            foreach (var (role, member) in pull.World.Party.FilledSlots())
            {
                var mark = (openingZ < 0 ? 1 : 3) + (role.IsTank() ? 1 : 0);
                var point = FruConstants.InnerCircleWaymarks[mark + 3].Offset;
                Assert.That(Vector3.Distance(member.Position, point), Is.LessThan(.8f), $"{role} mark {mark}");
            }
            pull.Step(9.4f);
            var rows = pull.Fake.Timeline.Rows;
            var puddles = rows.Where(r => r["kind"] == "cast" && r["id"] == "40237").ToArray();
            Assert.That(puddles, Has.Length.EqualTo(8));
            foreach (var row in puddles)
                Assert.That(float.Parse(row["z"], CultureInfo.InvariantCulture), Is.EqualTo(100 + .7f * openingZ).Within(.8));
            var xs = puddles.Select(r => float.Parse(r["x"], CultureInfo.InvariantCulture)).ToArray();
            Assert.That(xs.Count(x => Math.Abs(x - (100 + .707f * openingZ)) < .8f), Is.EqualTo(6));
            Assert.That(xs.Count(x => Math.Abs(x - (100 - .707f * openingZ)) < .8f), Is.EqualTo(2));
            var swings = rows.Where(r => r["kind"] == "ability" && r["id"] is "40177" or "40178").ToArray();
            Assert.That(swings.Select(r => r["id"]), Is.EqualTo(new[] { "40177", "40178", "40177", "40178", "40177", "40178" }));
            // Ability x/z is the designated tank's position. The handler logs each caster's
            // real origin at Start, before applying the action to that target.
            var origins = pull.Log.Lines.Where(line => line.Contains("[EnemyAction] Cast:") &&
                (line.Contains("(40177) by") || line.Contains("(40178) by")))
                .Select(line => line.Split(" from (")[1].Split(')')[0]).ToArray();
            Assert.That(origins, Has.Length.EqualTo(swings.Length));
            for (int i = 0; i < swings.Length; i += 2)
            {
                Assert.That(swings[i]["actor"], Is.Not.EqualTo(swings[i + 1]["actor"]));
                Assert.That(swings[i]["target"], Is.Not.EqualTo(swings[i + 1]["target"]));
                Assert.That(origins[i], Is.EqualTo(origins[i + 1]));
            }
            Assert.That(Math.Abs(float.Parse(origins[2].Split(',')[1], CultureInfo.InvariantCulture)), Is.LessThan(6.5f));
            Assert.That(pull.Usurper.Position, Is.EqualTo(Vector3.Zero));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase((byte)35)]
    [TestCase((byte)22)]
    public void CrystallizeMovesBothOriginalsAndReturnsMeleeInRangeBeforeOneSevenStacks(byte playerJob)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var pull = new Pull(recordedInputs: true, drivePlayer: true, playerJob: playerJob);
            var ice = pull.Usurper;
            var dark = pull.Oracle;
            pull.Step(82f);
            Assert.That(ice.Position.X, Is.EqualTo(-3.55f).Within(.05));
            Assert.That(dark.Position.X, Is.EqualTo(3.53f).Within(.05));
            int before = pull.Fake.Timeline.Rows.Count;
            pull.Step(3.4f);
            var jumps = pull.Fake.Timeline.Rows.Skip(before).Where(r => r["kind"] == "ability" && r["id"] is "40175" or "40117");
            Assert.That(jumps.Select(r => (r["actor"], r["id"])), Is.EquivalentTo(new[] {
                (ice.EntityId.ToString("X8"), "40175"), (dark.EntityId.ToString("X8"), "40117") }));
            Assert.That(ice.Position, Is.EqualTo(new Vector3(0, 0, 5)));
            Assert.That(dark.Position, Is.EqualTo(Vector3.Zero));
            Assert.That(pull.Scenario.DamageTargets, Is.EquivalentTo(new[] { ice, dark }));
            pull.Step(43.8f); // +129.2, just before Return records the Y.
            var saved = pull.World.Party.FilledSlots().ToDictionary(s => s.role, s => s.member.Position);
            var front = (saved[PartyRole.MainTank] + saved[PartyRole.OffTank]) / 2;
            Assert.That(Vector3.Distance(saved[PartyRole.MainTank], saved[PartyRole.OffTank]), Is.GreaterThan(11.5f));
            foreach (var (role, position) in saved.Where(pair => !pair.Key.IsTank()))
            {
                Assert.That(Math.Abs(position.X), Is.LessThan(.5f), role.ToString());
                Assert.That(position.Z * Math.Sign(front.Z), Is.InRange(3f, 4f), role.ToString());
            }
            pull.Step(9.2f); // Rewind's 0.9 s carry has settled, before the first push.
            foreach (var (role, member) in pull.World.Party.FilledSlots())
            {
                Assert.That(Vector3.Distance(member.Position, saved[role]), Is.LessThan(.15f), role.ToString());
                Assert.That(member.HasConfirmedKnockbackImmunity, Is.True, role.ToString());
            }
            pull.Step(4f);
            foreach (var (role, member) in pull.World.Party.FilledSlots())
            {
                Assert.That(Vector3.Distance(member.Position, saved[role]), Is.LessThan(.15f), role.ToString());
                Assert.That(member.HasConfirmedKnockbackImmunity, Is.False, role.ToString());
            }
            pull.Step(2.7f);
            foreach (var (role, member) in pull.World.Party.FilledSlots())
                Assert.That(Vector3.Distance(member.Position, saved[role]), Is.EqualTo(20).Within(.15f), role.ToString());
            pull.Step(4.6f); // After both targetability updates and before MT separates.
            Assert.That(pull.Scenario.DamageTargets, Is.EquivalentTo(new[] { ice, dark }));
            var melee = new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB };
            void AssertReachable()
            {
                foreach (var role in melee)
                {
                    var member = pull.World.Party.Get(role)!;
                    foreach (var boss in new[] { ice, dark })
                        Assert.That(Vector3.Distance(member.Position, boss.Position),
                            Is.LessThanOrEqualTo(3f + member.HitboxRadius + boss.HitboxRadius), $"{role} -> {boss.BNpcBaseId}");
                }
            }
            AssertReachable();
            pull.Step(3.6f);
            AssertReachable();
            var main = pull.World.Party.Get(PartyRole.MainTank)!;
            var off = pull.World.Party.Get(PartyRole.OffTank)!;
            Assert.That(Vector3.Distance(main.Position, off.Position), Is.GreaterThan(8f));
            before = pull.Fake.Timeline.Rows.Count;
            pull.Step(3.8f);
            var stacks = pull.Fake.Timeline.Rows.Skip(before).Where(r => r["kind"] == "ability").ToArray();
            Assert.That(stacks.Count(r => r["id"] == "40248" && r["target"] == main.EntityId.ToString("X8") && r["detail"].StartsWith("hits=1 [")), Is.EqualTo(4));
            Assert.That(stacks.Count(r => r["id"] == "40303" && r["target"] == off.EntityId.ToString("X8") && r["detail"].StartsWith("hits=7 [")), Is.EqualTo(4));
            Assert.That(pull.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void DarklitScholarHitsBothOriginalsAfterTheNearBaitAndRejoinsItsFourPersonStack()
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var pull = new Pull(recordedInputs: true);
            var scholar = pull.World.Party.Get(PartyRole.ShieldHealer)!;
            var main = pull.World.Party.Get(PartyRole.MainTank)!;
            var off = pull.World.Party.Get(PartyRole.OffTank)!;
            var ice = pull.Usurper;
            var dark = pull.Oracle;
            pull.Step(59.72f); // After the far jump, before the near bait snapshots.
            Assert.That(Vector3.Distance(scholar.Position, dark.Position), Is.GreaterThan(5f + dark.HitboxRadius));

            List<(float At, uint Target)> hits = [];
            FruPartyCombat.Of(pull.Game)!.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == scholar.EntityId && hit.ActionId == 25866 && hit.State == "applied" &&
                    hit.HealthAfter < hit.HealthBefore && hit.HealthBefore - hit.HealthAfter == hit.AppliedDelta)
                    hits.Add((pull.Game.Events.Elapsed - pull.Opening, hit.TargetEntityId));
            };
            pull.Step(1.4f); // At the first recorded input, before the HP writes.
            foreach (var boss in new[] { ice, dark })
                Assert.That(Vector3.Distance(scholar.Position, boss.Position), Is.LessThanOrEqualTo(5f + boss.HitboxRadius));
            pull.Step(13f);
            var originals = new[] { ice.EntityId, dark.EntityId };
            // Distinguish the two action releases and require a real HP debit on each original at each.
            Assert.That(hits.Where(h => h.At is > 61f and < 62.5f).Select(h => h.Target), Is.EquivalentTo(originals));
            Assert.That(hits.Where(h => h.At is > 63.5f and < 65f).Select(h => h.Target), Is.EquivalentTo(originals));

            var rows = pull.Fake.Timeline.Rows.Where(row => row["kind"] == "ability").ToArray();
            var baits = rows.Where(row => row["actor"] == dark.EntityId.ToString("X8") && row["id"] is "40284" or "40285").ToArray();
            Assert.That(baits.Select(row => row["id"]), Is.EqualTo(new[] { "40284", "40285" }));
            Assert.That(baits.All(row => row["target"] == main.EntityId.ToString("X8") && row["detail"].StartsWith("hits=1 [")), Is.True);
            Assert.That(rows.Count(row => row["id"] == "40248" && row["target"] == main.EntityId.ToString("X8") && row["detail"].StartsWith("hits=4 [")), Is.EqualTo(4));
            Assert.That(rows.Count(row => row["id"] == "40303" && row["target"] == off.EntityId.ToString("X8") && row["detail"].StartsWith("hits=4 [")), Is.EqualTo(4));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void RecordedProvokesSelectTheirOwnBossIncludingWhenBothAreTargetable()
    {
        using var pull = new Pull(recordedInputs: true);
        var first = pull.Usurper;
        var second = pull.Oracle;
        var knight = pull.World.Party.Get(PartyRole.MainTank)!;
        var paladin = pull.World.Party.Get(PartyRole.OffTank)!;
        pull.Step(26.2f);
        Assert.That(pull.Scenario.DamageTargets, Is.EquivalentTo(new[] { first, second }));
        pull.Step(2f);
        var rows = pull.Fake.Timeline.Rows;
        var packets = rows.Select((row, index) => (row, index)).Where(x => x.row["kind"] == "ability" && x.row["id"] == "7533").ToArray();
        Assert.That(packets, Has.Length.EqualTo(2));
        var expected = new[] { (knight, first), (paladin, second) };
        for (int i = 0; i < packets.Length; ++i)
        {
            var (source, target) = expected[i];
            var (packet, index) = packets[i];
            Assert.That(packet["actor"], Is.EqualTo(source.EntityId.ToString("X8")));
            Assert.That(packet["target"], Is.EqualTo(target.EntityId.ToString("X8")));
            var targetChanges = rows.Skip(index + 1).TakeWhile(row => row["t"] == packet["t"])
                .Where(row => row["kind"] == "ac_target" && row["id"] == "0x32" && row["target"] == packet["actor"]).ToArray();
            Assert.That(targetChanges.Select(row => row["actor"]), Is.EqualTo(new[] { packet["target"] }));
        }
    }

    [Test]
    public void ShirkTransfersBothBossBalancesOnceAndOnlyChangesTheCloseRace()
    {
        using var pull = new Pull(recordedInputs: false);
        pull.Step(26.2f);
        var first = pull.Usurper;
        var second = pull.Oracle;
        var main = pull.World.Party.Get(PartyRole.MainTank)!;
        var off = pull.World.Party.Get(PartyRole.OffTank)!;
        var threat = pull.World.SimEvents.Threat;
        first.ApplyDamage(1000, 9, source: main);
        first.ApplyDamage(900, 9, source: off);
        second.ApplyDamage(400, 9, source: main);
        second.ApplyDamage(1000, 9, source: off);
        threat.Shirk(pull.World, main, off, peerInput: 7);
        Assert.That(PartyEnmity.Seats(pull.World, first)[0], Is.EqualTo((byte)PartyRole.OffTank));
        Assert.That(PartyEnmity.Seats(pull.World, second)[0], Is.EqualTo((byte)PartyRole.OffTank));
        var one = threat.Amount(first, main);
        var two = threat.Amount(second, main);
        Assert.That(one, Is.Positive);
        Assert.That(two, Is.EqualTo(one * .4m));
        threat.Shirk(pull.World, main, off, peerInput: 7);
        Assert.That(threat.Amount(first, main), Is.EqualTo(one));
        Assert.That(threat.Amount(second, main), Is.EqualTo(two));
    }

    [Test]
    public void ProvokeReceiptsRejectStaleAndRepeatedInputsAndKeepEachBossAggroIndependent()
    {
        using var pull = new Pull(recordedInputs: false);
        pull.Step(26.2f);
        var first = pull.Usurper;
        var second = pull.Oracle;
        var knight = ActionActorSnapshot.Capture(pull.World.Party.Get(PartyRole.MainTank)!)!;
        var paladin = ActionActorSnapshot.Capture(pull.World.Party.Get(PartyRole.OffTank)!)!;
        var ice = ActionActorSnapshot.Capture(first)!;
        var dark = ActionActorSnapshot.Capture(second)!;
        var context = pull.World.DamageContext;
        var execution = Guid.NewGuid();
        var scholar = ActionActorSnapshot.Capture(pull.World.Party.Get(PartyRole.ShieldHealer)!)!;
        Assert.That(pull.Scenario.OnNpcProvokeReleased(scholar, dark, context, execution, 17), Is.False);
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, dark, context, execution, 0), Is.False);
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, dark, context with { Generation = context.Generation - 1 }, execution, 17), Is.False);
        var decoy = pull.World.SpawnEnemy(new((uint)EdenActor.JointOracle, Level: 100, Targetable: true))!;
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, ActionActorSnapshot.Capture(decoy), context, execution, 17), Is.False);
        Assert.That(PartyEnmity.Seats(pull.World, decoy), Is.Empty);
        Assert.That(PartyEnmity.Seats(pull.World, first)[0], Is.EqualTo(0));
        Assert.That(PartyEnmity.Seats(pull.World, second)[0], Is.EqualTo(1));
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, dark, context, execution, 17), Is.True);
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, ice, context, execution, 18), Is.False);
        Assert.That(pull.Scenario.OnNpcProvokeReleased(paladin, dark, context, Guid.NewGuid(), 17), Is.False);
        Assert.That(pull.Scenario.OnNpcProvokeReleased(paladin, ice, context, Guid.NewGuid(), 18), Is.True);
        Assert.That(PartyEnmity.Seats(pull.World, first)[0], Is.EqualTo(1));
        Assert.That(PartyEnmity.Seats(pull.World, second)[0], Is.EqualTo(0));
        int start = pull.Fake.BattleCharas.ActionEffects.Count;
        pull.Step(2.5f);
        var swings = pull.Fake.BattleCharas.ActionEffects.Skip(start).Where(p => p.Effect.ActionId is 40177 or 40178).ToArray();
        Assert.That(swings.Select(p => (p.Effect.ActionId, p.Effect.AnimationTarget?.Id)),
            Is.EquivalentTo(new[] { (40177u, (ulong?)paladin.GameObjectId), (40178u, (ulong?)knight.GameObjectId) }));
        second.Despawn();
        Assert.That(pull.Scenario.OnNpcProvokeReleased(knight, dark, context, Guid.NewGuid(), 19), Is.False);
    }

    [Test]
    public void DragoonChoosesAMeleeTargetBeforeBalancingTheTwoBosses()
    {
        using var pull = new Pull(recordedInputs: false);
        pull.Step(26.2f);
        var party = FruPartyCombat.Of(pull.Game)!;
        var player = pull.World.Party.Player!;
        party.DragoonAiActive = true;
        var ice = pull.Usurper;
        var dark = pull.Oracle;
        player.SetPosition(Vector3.Zero);
        ice.SetPosition(Vector3.UnitX);
        dark.SetPosition(new Vector3(18, 0, 0));
        ice.ApplyDamage(1_000_000, 4243, source: player);
        Assert.That(ice.Health, Is.LessThan(dark.Health));
        Assert.That(party.DragoonTarget(player), Is.SameAs(ice));
        dark.SetPosition(-Vector3.UnitX);
        Assert.That(party.DragoonTarget(player), Is.SameAs(dark));
        dark.SetTargetable(false);
        Assert.That(party.DragoonTarget(player), Is.SameAs(ice));
        ice.SetTargetable(false);
        Assert.That(party.DragoonTarget(player), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EarlyUsurperDeathKeepsTheOriginalBodyForExitUnlessRemoved(bool replaceBody)
    {
        using var pull = new Pull(recordedInputs: false);
        pull.Step(26.2f);
        var first = pull.Usurper;
        var second = pull.Oracle;
        var original = ActionActorSnapshot.Capture(first)!;
        var player = pull.World.Party.Player!;
        first.ApplyDamage(first.Health, 4243, source: player);
        pull.Step(12f);
        Assert.That(first.Dead && first.IsActive && first.Health == 0, Is.True);
        Assert.That(first.Proxy, Is.SameAs(original.Proxy));
        Assert.That(pull.Scenario.DamageTargets, Does.Not.Contain(first));
        Assert.That(first.GameObjectId.Id, Is.EqualTo(original.GameObjectId));
        Assert.That(pull.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId == 40231), Is.False);
        if (replaceBody)
        {
            first.Despawn();
            var decoy = pull.World.SpawnEnemy(new((uint)EdenActor.JointUsurper, Level: 100, Targetable: true))!;
            Assert.That(decoy, Is.Not.SameAs(first));
        }
        second.ApplyDamage(second.Health, 4243, source: player);
        pull.Step(9.5f);
        var exit = pull.Fake.BattleCharas.ActionEffects.Where(p => p.Effect.ActionId is 40231 or 40232).ToArray();
        if (replaceBody)
        {
            Assert.That(exit, Is.Empty);
            Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.Both));
            return;
        }
        Assert.That(exit.Select(p => p.Effect.ActionId), Is.EqualTo(new[] { 40231u, 40232u }));
        Assert.That(exit[0].Source, Is.EqualTo(original.EntityId));
        Assert.That(exit[0].Effect.AnimationTarget?.Id, Is.EqualTo(original.GameObjectId));
        pull.Step(9f);
        var cues = pull.Fake.Timeline.Rows;
        bool Cue(string id, string flags) => cues.Any(r => r["kind"] == "map_effect" && r["id"] == id && r["detail"].EndsWith(flags));
        Assert.That(Cue("46", "flags=0x100004"), Is.False);
        Assert.That(Cue("47", "flags=0x20001"), Is.False);
        pull.Step(4f);
        Assert.That(Cue("46", "flags=0x100004"), Is.True);
        Assert.That(Cue("47", "flags=0x20001"), Is.False);
        pull.Step(17f);
        Assert.That(Cue("47", "flags=0x20001"), Is.False);
        Assert.That(first.IsActive && second.IsActive, Is.True);
        var reveal = pull.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)EdenActor.Pandora);
        Assert.That(reveal.Targetable, Is.False);
        pull.Step(29f);
        Assert.That(Cue("47", "flags=0x20001"), Is.True);
        Assert.That(reveal.Targetable, Is.False);
        pull.Step(8.5f);
        Assert.That(pull.Scenario.DamageTargets.Single(), Is.SameAs(reveal));
        Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.Pandora));
        Assert.That(first.IsActive, Is.False);
        Assert.That(pull.Scenario.CanComplete, Is.False);
    }

    [Test]
    public void RestartRetiresTheEarlyCorpseAndRejectsProvokesFromThePreviousPull()
    {
        using var pull = new Pull(recordedInputs: false);
        var original = pull.Usurper;
        var target = ActionActorSnapshot.Capture(original)!;
        var npc = ActionActorSnapshot.Capture(pull.World.Party.Get(PartyRole.OffTank)!)!;
        var context = pull.World.DamageContext;
        var ordinary = pull.World.SpawnEnemy(new(17833, Level: 100, Targetable: true, MaxHealth: 1000))!;
        ordinary.ApplyDamage(ordinary.Health, 4243, source: pull.World.Party.Player);
        original.ApplyDamage(original.Health, 4243, source: pull.World.Party.Player);
        pull.Step(10.5f);
        Assert.That(ordinary.IsActive, Is.False);
        Assert.That(original.IsActive && original.Dead, Is.True);
        var next = FruEncounterScenario.FromStage(EdenPhase.Both);
        pull.Game.StartScenario(next.CreateRun(1077));
        FruTestPull.FinishCountdown(pull.Fake, pull.Game, next);
        var live = next.DamageTargets.Single();
        Assert.That(live.BNpcBaseId, Is.EqualTo((uint)EdenActor.JointUsurper));
        Assert.That(live, Is.Not.SameAs(original));
        Assert.That(original.IsActive, Is.False);
        Assert.That(next.OnNpcProvokeReleased(npc, target, context, Guid.NewGuid(), 17), Is.False);
        Assert.That(pull.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId is 40231 or 40232), Is.False);
    }

    [Test]
    public void ChangingContextBetweenTheOriginalExitAndItsHelperStopsTheTransition()
    {
        using var pull = new Pull(recordedInputs: false);
        pull.Step(26.2f);
        foreach (var boss in pull.Scenario.DamageTargets) boss.ApplyDamage(boss.Health, 4243, source: pull.World.Party.Player);
        var packets = pull.Fake.BattleCharas.ActionEffects;
        for (int i = 0; i < 210 && !packets.Any(p => p.Effect.ActionId == 40231); i++) pull.Step(.04f);
        Assert.That(packets.Count(p => p.Effect.ActionId == 40231), Is.EqualTo(1));
        pull.World.SetDamageContext("different stage generation");
        pull.Step(1.5f);
        Assert.That(packets.Any(p => p.Effect.ActionId == 40232), Is.False);
        Assert.That(pull.Scenario.CombatPhase, Is.EqualTo(EdenPhase.Both));
    }
}
