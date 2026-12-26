using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P5FulgentBlade;

namespace AnoMech.Tests;

public sealed class FruAkhMornTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimEnemy pandora = null!;
    private bool previousControl;
    private float combatStart;

    [SetUp]
    public void SetUp()
    {
        previousControl = DebugBotControl.Enabled;
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(35, out var redMage), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
        game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        game.StartScenario(scenario.CreateRun(1079));
        DebugBotControl.Enabled = true;
        combatStart = FruTestPull.FinishCountdown(fake, game, scenario);
        pandora = scenario.DamageTargets.Single();
    }

    [TearDown]
    public void TearDown()
    {
        try { game?.Dispose(); }
        finally { DebugBotControl.Enabled = previousControl; }
    }

    private SimEnemy Helper() => game.World.SpawnEnemy(new(FruConstants.BNpcBaseId.Helper, Level: 1))!;

    private EnemyActionContext Snapshot(EnemyAction action, SimEnemy helper, SimCharacter[] targets)
    {
        var ctx = new EnemyActionContext(action, helper, targets[0], helper.Placement(), game.World.Party, 0,
            game.World.Numbers, new Rng(1079), game.World) { Hits = targets };
        action.Effects[0].Apply(ctx, targets);
        return ctx;
    }

    [TestCase(true)]
    [TestCase(false)]
    public void EachCircleReadsReprisalFromItsOriginalPandoraAtSnapshot(bool left)
    {
        var packet = left ? FruActions.AkhMornPandoraLeft : FruActions.AkhMornPandoraRight;
        var action = FruAkhMorn.FromPandora(packet, ActionActorSnapshot.Capture(pandora));
        var helper = Helper();
        var decoy = game.World.SpawnEnemy(pandora.SpawnConfig)!;
        var targets = game.World.Party.AllMembers().Take(4).ToArray();
        uint[] Amounts() => Snapshot(action, helper, targets).Outcomes.Select(o => o.Damage!.Value.Amount).ToArray();

        var bare = Amounts();
        Assert.That(bare, Has.Length.EqualTo(4));
        Assert.That(bare, Is.All.Positive);
        decoy.AddStatus(1193, 15f);
        Assert.That(Amounts(), Is.EqualTo(bare));
        pandora.AddStatus(1193, 15f);
        var reprisal = Amounts();
        helper.AddStatus(1193, 15f);
        Assert.That(Amounts(), Is.EqualTo(reprisal));
        helper.RemoveStatus(1193);
        foreach (var target in targets) target.AddStatus(299, 15f);
        var soilAndReprisal = Amounts();
        for (var i = 0; i < targets.Length; i++)
        {
            Assert.That(reprisal[i], Is.EqualTo(.90 * bare[i]).Within(1));
            Assert.That(soilAndReprisal[i], Is.EqualTo(.81 * bare[i]).Within(1));
        }
        foreach (var target in targets) target.RemoveStatus(299);
        pandora.RemoveStatus(1193);
        Assert.That(Amounts(), Is.EqualTo(bare));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void JointAkhMornUsesOnlyItsOwnBossAtTheFourPlayerSnapshot(bool iceSide)
    {
        var ice = game.World.SpawnEnemy(new((uint)EdenActor.JointUsurper, Level: 100))!;
        var dark = game.World.SpawnEnemy(new((uint)EdenActor.JointOracle, Level: 100))!;
        var action = iceSide ? FruActions.AkhMornUsurperHit.FromDamageOwner(ice)
            : FruActions.AkhMornOracleHit.FromDamageOwner(dark);
        var helper = Helper();
        var targets = game.World.Party.AllMembers().Take(4).ToArray();
        game.World.Numbers = new FruEncounterNumbers(game.World);
        uint[] Amounts() => Snapshot(action, helper, targets).Outcomes.Select(o => o.Damage!.Value.Amount).ToArray();
        var baseline = Amounts();
        var owner = iceSide ? ice : dark;
        var other = iceSide ? dark : ice;
        other.AddStatus(1193, 15f);
        Assert.That(Amounts(), Is.EqualTo(baseline));
        owner.AddStatus(1193, 15f);
        var reduced = Amounts();
        for (int i = 0; i < targets.Length; i++)
            Assert.That(reduced[i], Is.EqualTo(baseline[i] * .90).Within(1));
        helper.AddStatus(1193, 15f);
        Assert.That(Amounts(), Is.EqualTo(reduced));
        helper.RemoveStatus(1193);
        owner.RemoveStatus(1193);
        Assert.That(Amounts(), Is.EqualTo(baseline));
        other.AddStatus(860, 10f);
        Assert.That(Amounts(), Is.EqualTo(baseline));
        owner.AddStatus(860, 10f);
        Assert.That(Amounts(), Is.EqualTo(reduced));
        helper.AddStatus(860, 10f);
        Assert.That(Amounts(), Is.EqualTo(reduced));
    }

    [Test]
    public void ReprisalKeepsTheShortStackAndDoubleHitFailures()
    {
        var helper = Helper();
        var owner = ActionActorSnapshot.Capture(pandora);
        var left = FruAkhMorn.FromPandora(FruActions.AkhMornPandoraLeft, owner);
        var right = FruAkhMorn.FromPandora(FruActions.AkhMornPandoraRight, owner);
        pandora.AddStatus(1193, 15f);
        var seats = game.World.Party.AllMembers().ToArray();
        var shortStack = Snapshot(left, helper, seats[..3]);
        Assert.That(shortStack.Outcomes.Count(o => o.Killed), Is.EqualTo(3));
        var first = Snapshot(left, helper, seats[..4]);
        left.Effects[1].Apply(first, first.Hits);
        var overlap = Snapshot(right, Helper(), seats[3..7]);
        Assert.That(overlap.Outcomes.Where(o => o.Killed).Select(o => o.Target), Is.EquivalentTo(new[] { seats[3] }));
        Assert.That(overlap.Outcomes.Count(o => o.ConfirmedDamage != null), Is.EqualTo(3));
    }

    [Test]
    public void RecordedFirstPairLandsOnEightLivingRecipients()
    {
        var party = FruPartyCombat.Of(game)!;
        ushort sequence = 0;
        party.RequestPlayerInput = (action, player, target, cast) =>
        {
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++sequence);
            party.AcceptPlayer(input);
            void Release() => party.ReleasePlayer(input with { Step = PlayerActionStep.Resolved });
            if (cast > 0) game.Events.AddUnowned(cast, Release); else Release();
            return true;
        };
        var hits = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += hits.AddRange;
        for (var frame = 1; frame < 39 * 25; frame++) fake.Frame(.04f, game.Tick);
        var pair = hits.Where(r => r.ActionId is 40311 or 40312).ToArray();
        foreach (uint action in new uint[] { 40311, 40312 })
        {
            var circle = pair.Where(r => r.ActionId == action).ToArray();
            Assert.That(circle, Has.Length.EqualTo(4));
            Assert.That(circle.Select(r => r.ExecutionId).Distinct().Count(), Is.EqualTo(1));
            Assert.That(circle.Select(r => r.Source.EntityId).Distinct().Count(), Is.EqualTo(1));
        }
        Assert.That(pair.Select(r => r.Source.EntityId).Distinct().Count(), Is.EqualTo(2));
        Assert.That(pair.Any(r => ReferenceEquals(r.Source.Actor, pandora)), Is.False);
        Assert.That(pair.Select(r => r.Target.Actor), Is.EquivalentTo(game.World.Party.AllMembers()));
        Assert.That(pair.All(r => r.WorldTime - combatStart is > 38.2 and < 38.95 && r.HealthBefore > r.HealthAfter && r.HealthAfter > 0), Is.True);
        var whiteMage = game.World.Party.Get(PartyRole.RegenHealer)!;
        Assert.That(pair.Single(r => ReferenceEquals(r.Target.Actor, whiteMage)).HealthAfter, Is.Positive);
        Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
    }
}
