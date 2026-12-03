using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrJumpOwnershipTests
{
    [TestCase(1, "complete")] [TestCase(7, "complete")] [TestCase(19, "complete")]
    [TestCase(37, "complete")] [TestCase(73, "complete")]
    [TestCase(7, "bystander-death")]
    [TestCase(7, "jump-before")]
    [TestCase(7, "jump-after-snapshot")]
    public void EachRealJumpVariantOwnsOneNativeReleaseWithItsOriginalGeometry(int seed, string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P3Nidhogg, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        var resolved = new List<Rules.Cue>();
        var times = new[] { 37.1f, 47.2f, 58.2f };
        for (var wave = 1; wave <= (operation == "complete" ? 3 : 1); wave++)
        {
            var at = times[wave - 1];
            AdvanceTo(at - .15f);
            var marked = scenario.Encounter.Party.Where(member => member.JumpOrder == wave).ToArray();
            var others = scenario.Encounter.Party.Where(member => member.JumpOrder != wave).ToArray();
            for (var slot = 0; slot < 8; slot++) Set(slot, new(100, 100));
            for (var index = 0; index < marked.Length; index++)
            {
                Set(marked[index].Slot, new(-15 + index * 15, 0));
                game.World.Party.Get(marked[index].Slot)!.SetRotation(index * .7f);
            }
            Set(others[0].Slot, new(-14, 0));
            Set(others[1].Slot, new(-13, 0));
            if (operation == "bystander-death") ((SimPartyNpc)game.World.Party.Get(others.First(member => member.Slot != 0 && member.Slot != others[0].Slot).Slot)!).OnKilled(false);
            if (operation == "jump-before") { Jump(); return; }
            AdvanceTo(at + .05f);
            var cues = scenario.Encounter.Cues.Where(cue => cue.Label == $"第{wave}跳").ToArray();
            Assert.That(cues, Has.Length.EqualTo(marked.Length));
            resolved.AddRange(cues);
            foreach (var cue in cues)
            {
                var member = scenario.Encounter.Party[cue.TargetSlot];
                var hazard = cue.AssociatedHazard;
                Assert.That(hazard, Is.Not.Null);
                Assert.That(cue.ActionId, Is.EqualTo(member.JumpDirection < 0 ? 26384 : member.JumpDirection > 0 ? 26383 : 26382));
                Assert.That(hazard.ActionId, Is.EqualTo(cue.ActionId));
                Assert.That(hazard.Shape, Is.EqualTo(Rules.Shape.Spread));
                Assert.That(hazard.Radius, Is.EqualTo(5));
                Assert.That(hazard.Resolve, Is.EqualTo(at).Within(.001f));
                Assert.That(hazard.NativeCastAlreadyPresented, Is.True);
                Assert.That(cue.NativeCastAlreadyPresented, Is.False);
                Assert.That(cue.HasFacing, Is.True);
                Assert.That(Rules.Vec2.Distance(Rules.Vec2.Direction(cue.Facing), Rules.Vec2.Direction(member.Facing + (member.JumpDirection < 0 ? MathF.PI : 0))), Is.LessThan(.001f));
                Assert.That(Rules.Vec2.Distance(cue.Position, hazard.Origin), Is.LessThan(.001f));
                var expected = scenario.Encounter.Party.Where(p => p.Alive && Rules.Vec2.Distance(p.Position, hazard.Origin) <= 5).Select(p => p.Slot);
                Assert.That(hazard.ResolvedHitSlots, Is.EquivalentTo(expected));
                var towerPoint = hazard.Origin + Rules.Vec2.Direction(member.Facing) * (member.JumpDirection * 14);
                var towers = scenario.Encounter.Hazards.Where(h => h.ActionId == 26385 && Math.Abs(h.Resolve - new[] { 43.9f, 53.8f, 65.4f }[wave - 1]) < .001f);
                Assert.That(towers.Any(tower => Rules.Vec2.Distance(tower.Origin, towerPoint) < .001f), Is.True, "The original14m tower prediction is independent of the jump damage origin.");
            }
            Assert.That(scenario.Encounter.Failures.Any(failure => failure.Reason == $"龙眼跳跃 {wave}：分散重叠"), Is.True);
            if (operation == "jump-after-snapshot") { Jump(); return; }
            for (var slot = 0; slot < 8; slot++) Set(slot, new(200, 200));
            AdvanceTo(at + .8f);
            var releases = Releases();
            Assert.That(releases, Has.Length.EqualTo(resolved.Count), "No generic extra26382may accompany a directional jump.");
            foreach (var cue in cues)
            {
                var release = releases.Single(row => row["id"] == cue.ActionId.ToString() && row["target"] == Id(cue.TargetSlot));
                Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(cue.AssociatedHazard.ResolvedHitSlots.Select(Id)));
                Assert.That(release["damage_type"], Is.Empty);
                var source = game.World.Children.OfType<SimEnemy>().Single(actor => actor.EntityId.ToString("X8") == release["actor"]);
                Assert.That(source.BNpcBaseId, Is.EqualTo(0x313E));
                Assert.That(Vector3.Distance(source.Position, new(cue.Position.X, 0, cue.Position.Y)), Is.LessThan(.001f));
                Assert.That(Rules.Vec2.Distance(Rules.Vec2.Direction(source.Rotation), Rules.Vec2.Direction(cue.Facing)), Is.LessThan(.001f));
            }
        }
        if (operation == "complete") Assert.That(Releases(), Has.Length.EqualTo(8));

        string Id(int slot) => game.World.Party.Get(slot)!.EntityId.ToString("X8");
        void Set(int slot, Rules.Vec2 position) => game.World.Party.Get(slot)!.SetPosition(new Vector3(position.X, 0, position.Y));
        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] is "26382" or "26383" or "26384").ToArray();
        void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 4000 && scenario.Encounter.Time < at; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at));
        }
        void Jump()
        {
            var sources = game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId == 0x313E).ToArray();
            game.StartScenario(new(new DsrScenario(DsrStart.P2Thordan, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 300; frame++) Frame();
            Assert.That(sources.All(actor => !actor.IsActive), Is.True);
            Assert.That(Releases(), Is.Empty);
        }
    }
}
