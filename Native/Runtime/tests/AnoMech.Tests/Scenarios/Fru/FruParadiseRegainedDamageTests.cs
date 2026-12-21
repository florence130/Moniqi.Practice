using AnoMech.Core.Combat;
using System.Globalization;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;

namespace AnoMech.Tests;

public sealed class FruParadiseRegainedDamageTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimEnemy boss = null!, buster = null!, line = null!;
    private IDutyNumbers encounter = null!;
    private FruParadiseRegainedNumbers numbers = null!;

    [SetUp]
    public void SetUp()
    {
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(32, out var knight), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = knight.Hp;
        game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = false;
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        game.StartScenario(scenario.CreateRun(1079));
        FruTestPull.FinishCountdown(fake, game, scenario);
        boss = scenario.DamageTargets.Single();
        encounter = game.World.Numbers!;
        buster = Helper();
        line = Helper();
        numbers = new(encounter, game.World, ActionActorSnapshot.Capture(boss)!, buster, [line]);
    }

    [TearDown]
    public void TearDown() => game.Dispose();

    private SimEnemy Helper() => game.World.SpawnEnemy(new(FruConstants.BNpcBaseId.Helper, Level: 1))!;

    private EnemyActionContext Snapshot(EnemyAction action, SimEnemy source, params SimCharacter[] targets)
    {
        var ctx = new EnemyActionContext(action, source, targets[0], source.Placement(), game.World.Party, 0,
            numbers, new Rng(1079), game.World) { Hits = targets };
        action.Effects[0].Apply(ctx, targets);
        return ctx;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FourSharesSnapshotTheOriginalFeintAndEachRecipientsDefenses(bool light)
    {
        var action = light ? FruActions.CruelPathOfLight : FruActions.CruelPathOfDarkness;
        var targets = game.World.Party.AllMembers().Where(m => !DamageCheck.IsTank(m)).Take(4).ToArray();
        uint[] Shares(SimEnemy source) => Snapshot(action, source, targets).Outcomes.Select(o => o.ConfirmedDamage!.HealthDamage).ToArray();
        var bare = Shares(line);
        var decoy = game.World.SpawnEnemy(boss.SpawnConfig)!;
        decoy.AddStatus(1195, 15);
        Assert.That(Shares(line), Is.EqualTo(bare));
        boss.AddStatus(1195, 15);
        Assert.That(Shares(Helper()), Is.EqualTo(bare));
        var feint = Shares(line);
        line.AddStatus(1195, 15);
        Assert.That(Shares(line), Is.EqualTo(feint));
        line.RemoveStatus(1195);
        targets[0].AddStatus(299, 15);
        targets[0].AddStatus(1894, 15);
        var first = Shares(line);
        targets[0].AddStatus(2711, 20);
        var second = Shares(line);
        for (var i = 0; i < targets.Length; i++)
        {
            Assert.That(bare[i], Is.Positive);
            Assert.That(feint[i], Is.EqualTo(bare[i] * .95).Within(1));
            Assert.That(first[i], Is.EqualTo(i == 0 ? bare[i] * .7695 : feint[i]).Within(1));
            Assert.That(second[i], Is.EqualTo(i == 0 ? bare[i] * .69255 : feint[i]).Within(1));
        }
        boss.RemoveStatus(1195);
        Assert.That(Shares(line)[1], Is.EqualTo(bare[1]));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void FeintPreservesShortStackOverlapAndFrontBaitResistanceFailures(bool light)
    {
        var action = light ? FruActions.CruelPathOfLight : FruActions.CruelPathOfDarkness;
        var seats = game.World.Party.AllMembers().Take(4).ToArray();
        boss.AddStatus(1195, 15);
        Assert.That(Snapshot(action, line, seats[..3]).Outcomes.Count(o => o.Killed), Is.EqualTo(3));
        seats[0].AddStatus(light ? FruConstants.StatusId.LightResistanceDown : FruConstants.StatusId.DarkResistanceDown, 15);
        seats[1].AddStatus(FruConstants.StatusId.MagicVulnerabilityUp, 1);
        var result = Snapshot(action, line, seats);
        Assert.That(result.Outcomes.Where(o => o.Killed).Select(o => o.Target), Is.EquivalentTo(seats[..2]));
        Assert.That(result.Outcomes.Where(o => o.ConfirmedDamage != null).Select(o => o.Target), Is.EquivalentTo(seats[2..]));
    }

    [TestCase(40314u, 449961u, DamageKind.Physical)]
    [TestCase(40315u, 473301u, DamageKind.Physical)]
    [TestCase(39879u, 466230u, DamageKind.Magic)]
    [TestCase(39880u, 479959u, DamageKind.Magic)]
    public void EachWingUsesItsOriginalCasterAndUnmitigatedTankColumn(uint id, uint raw, DamageKind kind)
    {
        var action = id switch
        {
            40314 => FruActions.WingsCleaveLight, 40315 => FruActions.WingsCleaveDark,
            39879 => FruActions.WingsBusterLight, 39880 => FruActions.WingsBusterDark,
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        var caster = kind == DamageKind.Physical ? boss : buster;
        Assert.That(numbers.Hit(action, caster)?.Tank, Is.EqualTo(raw));
        Assert.That(numbers.Hit(action, kind == DamageKind.Physical ? buster : boss), Is.Null);
        Assert.That(numbers.Hit(action, line), Is.Null);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        var bare = Snapshot(action, caster, tank).Outcomes.Single().ConfirmedDamage!;
        Assert.That(bare.Kind, Is.EqualTo(kind));
        Assert.That(bare.HealthDamage, Is.InRange((uint)(raw * .95), (uint)Math.Ceiling(raw * 1.05)));
        boss.AddStatus(1195, 15);
        var reduced = Snapshot(action, caster, tank).Outcomes.Single().ConfirmedDamage!;
        Assert.That(reduced.HealthDamage, Is.EqualTo(bare.HealthDamage * (kind == DamageKind.Physical ? .90 : .95)).Within(1));
        Assert.That(Snapshot(action, caster, game.World.Party.Get(PartyRole.ShieldHealer)!).Outcomes.Single().Killed, Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void WingImpactTriggersWalkingDeadOnlyAfterItsOwnReleasedHit(bool physical)
    {
        game.World.Numbers = numbers;
        try
        {
            var knight = game.World.Party.Player!;
            var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                3638, knight.GameObjectId.Id, SourceSequence: 451);
            var party = FruPartyCombat.Of(game)!;
            party.AcceptPlayer(input);
            Assert.That(party.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Assert.That(knight.FindStatus(810, knight.GameObjectId), Is.Not.Null);
            var receipts = new List<EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += receipts.AddRange;
            var source = physical ? boss : buster;
            var packet = physical ? FruActions.WingsCleaveLight : FruActions.WingsBusterDark;
            source.Cast(packet with { Area = packet.Area with { AdjustTargets = (_, _) => [knight] } }, knight);
            fake.Frame(.04f, game.Tick);
            Assert.That(knight.FindStatus(810, knight.GameObjectId), Is.Not.Null);
            Assert.That(receipts.Where(r => r.ActionId == packet.ActionId), Is.Empty);
            for (int i = 0; i < 25; i++) fake.Frame(.04f, game.Tick);
            var impact = receipts.Single(r => r.ActionId == packet.ActionId);
            Assert.That(impact.GlobalSequence, Is.Positive);
            Assert.That(impact.Source.Actor, Is.SameAs(source));
            Assert.That(impact.Target.Actor, Is.SameAs(knight));
            Assert.That(impact.HealthBefore, Is.GreaterThan(1));
            Assert.That(impact.HealthAfter, Is.EqualTo(1));
            Assert.That(knight.HasStatus(810), Is.False);
            Assert.That(knight.FindStatus(811, knight.GameObjectId), Is.Not.Null);
        }
        finally { game.World.Numbers = encounter; }
    }

    [TestCase(1079, true)]
    [TestCase(1080, false)]
    public void RecordedProvokesAndDistanceBaitsDeliverBothWingOrders(int seed, bool darkFirst)
    {
        string original = RunFirstWings(seed, 35);
        var paladin = game.World.Party.Get(PartyRole.OffTank)!;
        var knight = game.World.Party.Get(PartyRole.MainTank)!;
        var packets = fake.Timeline.Rows.Where(row => row["kind"] == "ability" && IsWing(row["id"])).ToArray();
        var impacts = fake.Timeline.Rows.Where(row => row["kind"] == "impact" && IsWing(row["id"])).ToArray();
        string[] ids = darkFirst ? ["40315", "39880", "40314", "39879"] : ["40314", "39879", "40315", "39880"];
        Assert.That(packets.Select(r => r["id"]), Is.EqualTo(ids));
        var provokes = fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "7533" && r["target"] == original).ToArray();
        Assert.That(provokes.Select(r => r["actor"]), Is.EqualTo(new[] { paladin.EntityId.ToString("X8"), knight.EntityId.ToString("X8") }));
        var barId = darkFirst ? FruConstants.ActionId.WingsDarkThenLight : FruConstants.ActionId.WingsLightThenDark;
        var bar = fake.Timeline.Rows.Single(r => r["kind"] == "cast" && r["id"] == barId.ToString(CultureInfo.InvariantCulture));
        Assert.That(TimeOf(provokes[0]["t"]), Is.LessThan(TimeOf(bar["t"])));
        Assert.That(TimeOf(provokes[1]["t"]), Is.InRange(TimeOf(bar["t"]), TimeOf(packets[0]["t"])));

        // Compare actual impacted seats separately from the nominated animation target.
        var expectedSeats = new[] { paladin, knight, knight, paladin };
        double[] seconds = [56.760, 57.562, 60.504, 61.305];
        Assert.That(packets[1]["actor"], Is.Not.EqualTo(original));
        for (int i = 0; i < ids.Length; i++)
        {
            var packet = packets[i];
            string expected = expectedSeats[i].EntityId.ToString("X8");
            Assert.That(packet["actor"], Is.EqualTo(i % 2 == 0 ? original : packets[1]["actor"]));
            Assert.That(packet["target"], Is.EqualTo(expected));
            Assert.That(TimeOf(packet["t"]), Is.EqualTo(seconds[i]).Within(.14));
            Assert.That(impacts.Where(r => r["id"] == ids[i] && r["actor"] == packet["actor"]).Select(r => r["target"]),
                Is.EqualTo(new[] { expected }), ids[i]);
        }
    }

    [Test]
    public void ProvokeOnAnotherActorDuringTheCastCannotRedirectTheSecondCone()
    {
        // The player is the Dark Knight. Without a recorded player-input adapter their
        // planned Provoke is never released. Send a resolved Provoke to a decoy instead.
        string original = RunFirstWings(1079, 32, scenario =>
        {
            var decoy = Helper();
            scenario.OnPlayerAction(new(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                7533, decoy.GameObjectId.Id, SourceSequence: 673));
        });
        var paladin = game.World.Party.Get(PartyRole.OffTank)!.EntityId.ToString("X8");
        var cones = fake.Timeline.Rows.Where(r => r["actor"] == original && r["kind"] == "ability" && r["id"] is "40314" or "40315").ToArray();
        Assert.That(cones.Select(r => r["id"]), Is.EqualTo(new[] { "40315", "40314" }));
        Assert.That(cones.Select(r => r["target"]), Is.EqualTo(new[] { paladin, paladin }));
    }

    private static bool IsWing(string id) => id is "40314" or "40315" or "39879" or "39880";
    private static double TimeOf(string timestamp) => double.Parse(timestamp, CultureInfo.InvariantCulture);

    private string RunFirstWings(int seed, byte playerJob, Action<FruEncounterScenario>? duringCast = null)
    {
        fake.BattleCharas.Player.ClassJob = playerJob;
        Assert.That(CombatGear100.TryStats(playerJob, out var stats), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        var previous = DebugBotControl.Enabled;
        try
        {
            // These are targeting/geometry checks, including deliberately failing a tank swap.
            game.GodMode = true;
            DebugBotControl.Enabled = true;
            game.StartScenario(scenario.CreateRun(seed));
            var combatStart = FruTestPull.FinishCountdown(fake, game, scenario);
            fake.Timeline.Clock = () => game.Events.Elapsed - combatStart;
            string original = scenario.DamageTargets.Single().EntityId.ToString("X8");
            for (int i = 0; i < 1300; i++) fake.Frame(.04f, game.Tick);
            duringCast?.Invoke(scenario);
            for (int i = 0; i < 275; i++) fake.Frame(.04f, game.Tick);
            return original;
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void EncounterBlockBindsOnlyItsNineDamageHelpersAndRestoresTheDutyNumbers()
    {
        var block = new FruP5ParadiseRegainedScenario();
        using var scope = game.World.Events.CreateScope();
        scope.Run(() => block.Start(game.World, null, boss, second: true, darkFirst: false));
        fake.Frame(.04f, game.Tick);
        var installed = game.World.Numbers!;
        Assert.That(installed, Is.TypeOf<FruParadiseRegainedNumbers>());
        boss.AddStatus(1195, 15);
        var helpers = game.World.Children.OfType<SimEnemy>().Where(e => e != boss && installed.EnemyDebuffs(e).Contains((ushort)1195)).ToArray();
        Assert.That(helpers, Has.Length.EqualTo(9));
        Assert.That(helpers.Count(e => installed.Hit(FruActions.WingsBusterDark, e) != null), Is.EqualTo(1));
        Assert.That(helpers, Does.Not.Contain(line));
        Assert.That(helpers, Does.Not.Contain(buster));
        Assert.That(installed.MeleeLimitBreakDamage(game.World.Party.Get(PartyRole.MeleeDpsA)!, boss, 4243), Is.EqualTo(1_090_421u));
        block.EndEncounterBlock();
        Assert.That(game.World.Numbers, Is.SameAs(encounter));
        Assert.That(helpers.Any(e => installed.EnemyDebuffs(e).Contains((ushort)1195)), Is.False);
    }
}
