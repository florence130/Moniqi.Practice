using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruP2MirrorRouteTests
{
    private sealed class MirrorPull : IScenario
    {
        public string Name => "Usurper mirror route";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal SimEnemy Boss = null!;
        internal readonly List<ActionResolved> Hits = [];
        internal readonly List<float> MeleeBanishGaps = [];
        private FruMirrorMirror? mirror;
        private SimWorld world = null!;

        public void Run(SimWorld current, int? ai)
        {
            world = current;
            Boss = world.SpawnEnemy(new((uint)EdenActor.Usurper, NameId: FruConstants.BNpcNameId.Usurper,
                Level: 100, Targetable: true, Placement: new(Vector3.Zero, 0)))!;
            mirror = new(world, Boss, new FruPositioning(world), () => world.Party.Get(PartyRole.OffTank));
        }

        public void OnActionResolved(ActionResolved action)
        {
            Hits.Add(action);
            if (action.Action.ActionId is not (40222 or 40223)) return;
            foreach (var member in action.Hits.OfType<SimPartyNpc>().Where(m => m.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB))
                MeleeBanishGaps.Add(Vector3.Distance(member.Position, Boss.Position) - member.HitboxRadius - Boss.HitboxRadius);
        }

        public void OnRunEnd(SimWorld current) => mirror?.Dispose();
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private bool previousBotControl;

    [SetUp]
    public void SetUp()
    {
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        game = new();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        previousBotControl = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
    }

    [TearDown]
    public void TearDown()
    {
        try { game.Dispose(); }
        finally { DebugBotControl.Enabled = previousBotControl; }
    }

    private void Until(float time)
    {
        int frames = (int)MathF.Ceiling((time - game.Events.Elapsed) / .04f) + 4;
        for (int i = 0; game.Events.Elapsed < time && i < frames; i++) fake.Frame(.04f, game.Tick);
        Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(time));
    }

    private (int Slot, string Flags)[] MirrorEffects() => fake.Timeline.Rows
        .Where(r => r["kind"] == "map_effect" && int.Parse(r["id"]) is >= 1 and <= 8)
        .Select(r => (int.Parse(r["id"]), r["detail"].Split("flags=")[1])).ToArray();

    private static int MirrorSlot(Vector3 position) => 1 + Enumerable.Range(0, 8)
        .Single(i => Vector3.Distance(position, FruMirrorLayout.Position(i)) < .05f);

    [Test]
    public void PracticeFeedReportsMirrorsAndTeleportsInArenaCoordinates()
    {
        var log = game.World.Raidboss;
        log.Request();
        var scenario = new MirrorPull();
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1073));
        Until(4);
        log.Request();
        var initial = log.Read("test", 1238)!;
        Assert.That(initial.scene, Is.EqualTo(1));
        var appearances = initial.lines.Select(s => s.Split('|')).Where(f => f[0] == "M0" &&
            f[2] is "00020001" or "02000100" && Convert.ToInt32(f[3], 16) is >= 1 and <= 8).ToArray();
        Assert.That(appearances.Select(f => f[2]), Is.EquivalentTo(new[] { "00020001", "02000100", "02000100" }));
        Assert.That(appearances.Select(f => Convert.ToInt32(f[3], 16)), Is.EquivalentTo(MirrorEffects().Select(m => m.Slot)));
        var boss = scenario.Boss;
        Assert.That(initial.lines.Count(line => line.StartsWith("M1|") && line.Contains($"|{boss.EntityId:X8}|{boss.BNpcBaseId:X}|")), Is.EqualTo(1));
        boss.SetPosition(new Vector3(3, 1, -7));
        var moved = log.Read("test", 1238)!;
        Assert.That(moved.lines[^1], Does.StartWith("M3|").And.Contain($"|{boss.EntityId:X8}|{boss.BNpcBaseId:X}|103.0000|93.0000|1.0000|"));
        Assert.That(moved.last, Is.EqualTo(initial.last + 1));
    }

    [Test]
    public void AbortingBeforeTheKicksClearsEachMirrorOnceWithItsOwnExit()
    {
        var scenario = new MirrorPull();
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1073));
        Until(4);
        var appeared = MirrorEffects();
        Assert.That(appeared.Select(e => e.Flags), Is.EquivalentTo(new[] { "0x20001", "0x2000100", "0x2000100" }));
        Assert.That(appeared.Select(e => e.Slot).Distinct().Count(), Is.EqualTo(3));
        scenario.OnRunEnd(game.World);
        scenario.OnRunEnd(game.World);
        Until(34);
        Assert.That(MirrorEffects().Skip(3), Is.EquivalentTo(appeared.Select(e =>
            (e.Slot, e.Flags == "0x20001" ? "0x80004" : "0x4000004"))));
        Assert.That(scenario.Hits.Where(h => h.Action.ActionId is 40204 or 40205), Is.Empty);
    }

    [Test]
    public void MoogleMirrorOrderFacesEachSourceInAllFortyLayouts()
    {
        PartyRole[] ranged = [PartyRole.RegenHealer, PartyRole.PhysRangedDps, PartyRole.CasterDps, PartyRole.ShieldHealer];
        PartyRole[] melee = [PartyRole.MainTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.OffTank];
        var layouts = (from white in Enumerable.Range(0, 8) from distance in new[] { 1, 2, 3 }
                       from sign in new[] { -1, 1 } select FruMirrorLayout.Relative(white, distance, sign)).Distinct().ToArray();
        Assert.That(layouts, Has.Length.EqualTo(40));
        foreach (var layout in layouts)
        {
            var white = FruMirrorLayout.Position(layout.Blue);
            var a = FruMirrorLayout.Position(layout.RedA);
            var b = FruMirrorLayout.Position(layout.RedB);
            var boss = -.45f * white;
            var across = new Vector3(white.Z, 0, -white.X);
            if (Math.Abs(Vector3.Distance(a, white) - Vector3.Distance(b, white)) < .01f)
            {
                Assert.That(layout.Equidistant, Is.True);
                Assert.That(Vector3.Dot(a, across), Is.Negative);
                Assert.That(Vector3.Dot(b, across), Is.Positive);
            }
            else Assert.That(Vector3.Distance(a, white), Is.LessThan(Vector3.Distance(b, white)));
            var first = Enum.GetValues<PartyRole>().ToDictionary(r => r, r => FruMirrorMirror.FirstSpot(layout, r, boss));
            var red = Enum.GetValues<PartyRole>().ToDictionary(r => r, r => FruMirrorMirror.RedSpot(layout, r));
            void Check(Dictionary<PartyRole, Vector3> spots, Vector3 source, PartyRole[] order)
            {
                var right = Vector3.Normalize(new Vector3(-source.Z, 0, source.X));
                var closest = spots.OrderBy(p => Vector3.DistanceSquared(p.Value, source)).Take(4).ToArray();
                Assert.That(closest.Select(p => p.Key), Is.EquivalentTo(order), layout.ToString());
                Assert.That(closest.All(p => p.Value.Length() < 20 && Vector3.Distance(p.Value, source) < 4), Is.True);
                foreach (var aim in closest)
                {
                    var ray = Vector3.Normalize(aim.Value - source);
                    Assert.That(spots.Where(p => Vector3.Dot(Vector3.Normalize(p.Value - source), ray) >=
                        MathF.Cos(MathF.PI / 12)).Select(p => p.Key), Is.EqualTo(new[] { aim.Key }), $"{layout} {aim.Key}");
                }
                if (source == boss)
                {
                    foreach (int i in new[] { 0, 1 })
                    {
                        Assert.That(Vector3.Dot(spots[order[i]], right), Is.Negative);
                        Assert.That(Vector3.Dot(spots[order[3 - i]], right), Is.Positive);
                    }
                    Assert.That(Vector3.Dot(spots[order[0]], boss), Is.GreaterThan(Vector3.Dot(spots[order[1]], boss)));
                }
                else Assert.That(closest.OrderBy(p => Vector3.Dot(p.Value, right)).Select(p => p.Key), Is.EqualTo(order));
            }
            Check(first, white, ranged);
            Check(first, boss, melee);
            Check(red, a, ranged);
            Check(red, b, melee);
            var spread = Enum.GetValues<PartyRole>().ToDictionary(r => r, r => FruMirrorMirror.BanishSpot(layout, r, false));
            foreach (var (role, point) in spread)
            {
                Assert.That(point.Length(), Is.LessThan(19.2f));
                Assert.That(spread.Where(p => p.Key != role).Min(p => Vector3.Distance(p.Value, point)), Is.GreaterThan(5f));
                var partner = (PartyRole)((int)role ^ 4);
                var pair = FruMirrorMirror.BanishSpot(layout, role, true);
                Assert.That(pair, Is.EqualTo(FruMirrorMirror.BanishSpot(layout, partner, true)));
                if (role.IsTank() || role is PartyRole.CasterDps or PartyRole.PhysRangedDps)
                    Assert.That(pair, Is.EqualTo(spread[partner]));
                else Assert.That(pair, Is.EqualTo(point));
            }
        }
    }

    // The two paired seeds mark opposite role sets.
    [TestCase(1073, false)] [TestCase(1078, false)]
    [TestCase(1075, true)] [TestCase(1076, true)]
    public void BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn(int seed, bool pairs)
    {
        var scenario = new MirrorPull();
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, seed));
        Until(8.44f);
        Assert.That(scenario.Boss.Position.Length(), Is.LessThan(.1f), "The original is still swinging at center before the tank drag.");
        var blueBriefs = 0;
        game.World.Teaching.DrainBriefings((_, _, title, instruction) =>
        {
            blueBriefs++;
            Assert.That(title, Is.EqualTo("镜中奇遇"));
            Assert.That(instruction(PartyRole.MeleeDpsA), Does.Contain("最近四人").And.Contain("首领脚下"));
            Assert.That(instruction(PartyRole.RegenHealer), Does.Contain("贴白镜").And.Contain("H1 D3 D4 H2"));
        });
        Assert.That(blueBriefs, Is.EqualTo(1));
        Until(28.10f);
        var party = game.World.Party.AllMembers().ToArray();
        var donuts = scenario.Hits.Where(h => h.Action.ActionId is 40203 or 40204 or 40205).ToArray();
        Assert.That(donuts.Select(h => h.Action.ActionId), Is.EquivalentTo(new uint[] { 40203, 40204, 40205, 40205 }));
        Assert.That(donuts.SelectMany(h => h.Hits), Is.Empty);
        var blue = donuts.Single(h => h.Action.ActionId == 40204).Caster;
        var red = donuts.Where(h => h.Action.ActionId == 40205).Select(h => h.Caster)
            .OrderBy(c => MathF.Round(Vector3.DistanceSquared(c.Position, blue.Position)))
            .ThenBy(c => Vector3.Dot(new Vector3(blue.Position.Z, 0, -blue.Position.X), c.Position)).ToArray();
        Assert.That(red[0], Is.Not.SameAs(red[1]));
        var blueSlot = MirrorSlot(blue.Position);
        var nearSlot = MirrorSlot(red[0].Position);
        var farSlot = MirrorSlot(red[1].Position);
        Assert.That(MirrorEffects(), Is.EquivalentTo(new[]
            { (blueSlot, "0x20001"), (nearSlot, "0x2000100"), (farSlot, "0x2000100") }));
        string[] compass = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];
        var redBriefs = 0;
        game.World.Teaching.DrainBriefings((_, _, title, instruction) =>
        {
            redBriefs++;
            Assert.That(title, Is.EqualTo("镜中奇遇 · 双红镜"));
            var equal = Math.Abs(Vector3.Distance(red[0].Position, blue.Position) - Vector3.Distance(red[1].Position, blue.Position)) < .01f;
            Assert.That(instruction(PartyRole.MeleeDpsA), Does.Contain(equal ? "远程左、近战右" : "较远的").And.Contain($"{compass[farSlot - 1]}侧红镜"));
            Assert.That(instruction(PartyRole.RegenHealer), Does.Contain(equal ? "远程左、近战右" : "较近的").And.Contain($"{compass[nearSlot - 1]}侧红镜"));
        });
        Assert.That(redBriefs, Is.EqualTo(1));
        var cones = scenario.Hits.Where(h => h.Action.ActionId == 40206).ToArray();
        Assert.That(cones, Has.Length.EqualTo(16));
        Assert.That(cones.All(h => h.Hits.Count == 1), Is.True, string.Join(" | ", cones.Where(h => h.Hits.Count != 1).Select(h => $"{h.Origin.Position}: {string.Join(",", h.Hits.OfType<ISimPartyMember>().Select(m => m.Role))}")));
        Assert.That(cones.Take(8).SelectMany(h => h.Hits), Is.EquivalentTo(party));
        var melee = party.OfType<ISimPartyMember>().Where(m => m.Role.IsTank() || m.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB)
            .Cast<SimCharacter>().ToArray();
        foreach (var source in red)
        {
            var actual = cones.Skip(8).Where(h => Vector3.Distance(h.Origin.Position, source.Position) < .05f).SelectMany(h => h.Hits);
            Assert.That(actual, Is.EquivalentTo(source == red[1] ? melee : party.Except(melee)));
        }
        var reaper = game.World.Party.Get(PartyRole.MeleeDpsB)!;
        Assert.That(reaper.Position.Length(), Is.LessThan(19.2f), "Allow for the main player's final step near the 20y boundary.");
        var gap = Vector3.Distance(reaper.Position, scenario.Boss.Position) - reaper.HitboxRadius - scenario.Boss.HitboxRadius;
        Assert.That(gap, Is.LessThanOrEqualTo(CombatAutoAttackProfiles.Find(39)!.Range));

        Until(32.3f);
        if (pairs)
        {
            var whiteMage = game.World.Party.Get(PartyRole.RegenHealer)!;
            Assert.That(Vector3.Distance(whiteMage.Position, reaper.Position), Is.LessThanOrEqualTo(15f),
                "The second melee must be in Assize and Rapture range before the pair snapshots.");
        }
        Until(35.95f);
        Assert.That(MirrorEffects().Skip(3), Is.EquivalentTo(new[]
            { (blueSlot, "0x80004"), (nearSlot, "0x4000004"), (farSlot, "0x4000004") }));
        var banish = scenario.Hits.Where(h => h.Action.ActionId is 40222 or 40223).ToArray();
        Assert.That(banish, Has.Length.EqualTo(pairs ? 4 : 8));
        Assert.That(banish.All(h => h.Action.ActionId == (pairs ? 40222u : 40223u) && h.Hits.Count == (pairs ? 2 : 1)), Is.True);
        Assert.That(banish.SelectMany(h => h.Hits), Is.EquivalentTo(party));
        Assert.That(scenario.MeleeBanishGaps, Has.Count.EqualTo(2));
        Assert.That(scenario.MeleeBanishGaps, Is.All.LessThanOrEqualTo(3f));
        Assert.That(party.All(p => p.IsAlive()), Is.True);
        // Both melee can reach the next center position before the original warps there.
        foreach (PartyRole seat in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
        {
            var member = game.World.Party.Get(seat)!;
            Assert.That(member.Position.Length(), Is.LessThanOrEqualTo(scenario.Boss.HitboxRadius + member.HitboxRadius + 3f));
        }
    }

    [TestCase(1073, false)] [TestCase(1075, true)] [TestCase(1076, true)]
    public void PacketDelayedBanishSnapshotsEverySeatBeforeTheReturn(int seed, bool pairs)
    {
        var scenario = new MirrorPull();
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, seed));
        Until(28.1f);
        fake.BattleCharas.PacketSpawnFrames = (6, 15);
        Until(33.43f);
        var marks = scenario.Hits.Where(hit => hit.Action.ActionId is 40222 or 40223).ToArray();
        Assert.That(marks, Has.Length.EqualTo(pairs ? 4 : 8));
        Assert.That(marks.All(hit => hit.Hits.Count == (pairs ? 2 : 1)), Is.True);
        Assert.That(marks.SelectMany(hit => hit.Hits), Is.EquivalentTo(game.World.Party.AllMembers()));
        Until(35.95f);
        Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
    }

    [Test]
    public void SameUsurperReopensBeforeTheFirstRecordedPostRampantStrikes()
    {
        // Isolate targetability from the party's HP and job resources on a direct stage entry.
        game.GodMode = true;
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Usurper);
        game.StartScenario(scenario.CreateRun(1079));
        var start = FruTestPull.FinishCountdown(fake, game, scenario);
        Until(start + .08f);
        var original = scenario.DamageTargets.Single();
        Until(start + 131.40f);
        Assert.That(original.Targetable, Is.True);
        Until(start + 131.84f);
        Assert.That(original.Targetable, Is.False);
        Until(start + 160.48f);
        Assert.That(scenario.DamageTargets, Is.Empty);
        Until(start + 160.71f);
        Assert.That(original.Targetable, Is.True);
        Assert.That(scenario.DamageTargets.Single(), Is.SameAs(original));
    }
}
