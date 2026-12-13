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

    // Both near-red distances and both handednesses. The two paired seeds mark opposite role sets.
    [TestCase(1073, false)] [TestCase(1078, false)]
    [TestCase(1075, true)] [TestCase(1076, true)]
    public void BothRedMirrorsResolveBeforeBanishAndTheMeleeReturn(int seed, bool pairs)
    {
        var scenario = new MirrorPull();
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, seed));
        Until(8.44f);
        Assert.That(scenario.Boss.Position.Length(), Is.LessThan(.1f), "The original is still swinging at center before the tank drag.");
        Until(28.10f);
        var party = game.World.Party.AllMembers().ToArray();
        var donuts = scenario.Hits.Where(h => h.Action.ActionId is 40203 or 40204 or 40205).ToArray();
        Assert.That(donuts.Select(h => h.Action.ActionId), Is.EquivalentTo(new uint[] { 40203, 40204, 40205, 40205 }));
        Assert.That(donuts.SelectMany(h => h.Hits), Is.Empty);
        var blue = donuts.Single(h => h.Action.ActionId == 40204).Caster;
        var red = donuts.Where(h => h.Action.ActionId == 40205).Select(h => h.Caster)
            .OrderBy(c => Vector3.DistanceSquared(c.Position, blue.Position)).ToArray();
        Assert.That(red[0], Is.Not.SameAs(red[1]));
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
        Until(.08f);
        var original = scenario.DamageTargets.Single();
        Until(131.40f);
        Assert.That(original.Targetable, Is.True);
        Until(131.84f);
        Assert.That(original.Targetable, Is.False);
        Until(160.48f);
        Assert.That(scenario.DamageTargets, Is.Empty);
        Until(160.71f);
        Assert.That(original.Targetable, Is.True);
        Assert.That(scenario.DamageTargets.Single(), Is.SameAs(original));
    }
}
