using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public sealed class FruP3OracleRouteTests
{
    private sealed class MechanicPull(IScenario mechanic, int? ai) : IScenario
    {
        public string Name => mechanic.Name;
        public IPhase Phase => FruZone.P3;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal readonly List<ActionResolved> Hits = [];
        public void Run(SimWorld world, int? selectedAi) => mechanic.Run(world, ai);
        public void OnActionResolved(ActionResolved action) => Hits.Add(action);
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

    [TestCase(false, 1079)] [TestCase(true, 1079)]
    [TestCase(false, 2027)] [TestCase(true, 2027)]
    public void BlizzardStacksAndOnlyTheFireHoldersLeave(bool dpsIce, int seed)
    {
        var block = new FruP3UltimateRelativityScenario();
        ((FruP3UltimateRelativityStateOverrides)block.SettingsOverrides).DpsIce = dpsIce;
        var pull = new MechanicPull(block, 0);
        game.StartScenario(new(pull, FruRecordedParty.Create(), null, 0, seed));
        Until(13);
        var party = game.World.Party.AllMembers().ToArray();
        var ice = party.Single(m => m.FindStatus(StatusId.DarkBlizzardWaiting) != null);
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.OracleP3);
        for (int wave = 0; wave < 3; wave++)
        {
            pull.Hits.Clear();
            var fireAt = FruP3UltimateRelativityState.FireAt(wave);
            Until(fireAt + .25f);
            var fires = pull.Hits.Where(h => h.Action.ActionId == ActionId.DarkFire).ToArray();
            var holders = fires.Select(h => h.Hits.Single()).ToArray();
            var stack = pull.Hits.Single(h => h.Action.ActionId == ActionId.UnholyDarkness);
            Assert.That(holders, Has.Length.EqualTo(wave == 1 || wave == (dpsIce ? 2 : 0) ? 2 : 3));
            Assert.That(stack.Hits, Is.EquivalentTo(party.Except(holders)));
            Assert.That(stack.Hits, Does.Contain(ice));
            Until(fireAt + 1.95f);
            foreach (var member in holders.OfType<ISimPartyMember>().Where(m => m.Role.IsTank() || m.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB))
            {
                var actor = (SimCharacter)member;
                Assert.That(Vector3.Distance(actor.Position, boss.Position) - actor.HitboxRadius - boss.HitboxRadius,
                    Is.LessThanOrEqualTo(3f), $"{member.Role}, fire wave {wave + 1}");
            }
        }
        Until(60f);
        Assert.That(party.Count(m => m.IsAlive()), Is.EqualTo(8));
    }

    [Test]
    public void SameOracleReturnsFromSouthAndFrontlineSetsUpBeforeChimatsuri()
    {
        game.GodMode = true;
        var encounter = FruEncounterScenario.FromStage(EdenPhase.Oracle);
        game.StartScenario(encounter.CreateRun(1079));
        float pull = FruPartyProfile.OraclePreparationMs / 1000f;
        Until(pull + .2f);
        var boss = encounter.DamageTargets.Single();
        Until(pull + 7.35f);
        Assert.That(boss.Position, Is.EqualTo(new Vector3(0, 0, 10)));
        Until(pull + 8.1f);
        Assert.That(encounter.DamageTargets.Single(), Is.SameAs(boss));
        Assert.That(boss.Position.Length(), Is.LessThan(.1f));
        Until(pull + 82f);
        Assert.That(game.World.Party.Get(PartyRole.OffTank)!.Position.Z, Is.LessThan(-7f));
        Until(pull + 90.7f);
        foreach (var (seat, member) in game.World.Party.FilledSlots().Where(s => s.role.IsTank() || s.role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB))
        {
            Assert.That(member.Position.X * (seat.IsTank() ? -1 : 1), Is.Positive);
            Assert.That(Vector3.Distance(member.Position, boss.Position), Is.LessThan(5.5f));
        }
        Assert.That(encounter.DamageTargets.Single(), Is.SameAs(boss));
    }

    [TestCase(14f)] [TestCase(-14f)] [TestCase(4f)]
    public void SpiritTakerUsesTheMarkedPlayerThenTheSameOracleReturnsToCenter(float x)
    {
        game.GodMode = true;
        var block = new FruP3ApocalypseScenario();
        ((FruP3ApocalypseStateOverrides)block.SettingsOverrides).SpiritTakerTarget = PartyRole.RegenHealer;
        var pull = new MechanicPull(block, null);
        game.StartScenario(new(pull, FruRecordedParty.Create(), null, 0, 1079));
        Until(24.5f);
        var target = game.World.Party.Get(PartyRole.RegenHealer)!;
        target.SetPosition(new Vector3(x, 0, 0));
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.OracleP3);
        Until(25f);
        var strike = pull.Hits.Single(h => h.Action.ActionId == ActionId.SpiritTaker);
        Assert.That(strike.Caster, Is.SameAs(boss));
        Assert.That(strike.Hits, Does.Contain(target));
        Assert.That(boss.Position, Is.EqualTo(Vector3.Zero));
        Until(27.9f);
        var offset = MathF.CopySign(MathF.Max(0, MathF.Abs(x) - boss.HitboxRadius - target.HitboxRadius), x);
        Assert.That(boss.Position.X, Is.EqualTo(offset).Within(.06f));
        Assert.That(boss.Position.Z, Is.EqualTo(0f).Within(.06f));
        Until(28.4f);
        Assert.That(boss.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(boss.Targetable, Is.True);
    }
}
