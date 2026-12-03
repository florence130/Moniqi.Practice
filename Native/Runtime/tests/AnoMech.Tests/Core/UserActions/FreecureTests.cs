using AnoMech.Core.Game;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class FreecureTests
{
    [TestCase(6u, 31, false)]
    [TestCase(6u, 32, true)]
    [TestCase(24u, 31, false)]
    [TestCase(24u, 32, true)]
    [TestCase(24u, 90, true)]
    [TestCase(28u, 90, false)]
    [TestCase(0u, 90, false)]
    [TestCase(24u, 0, false)]
    public void CureSecondaryCoverageMatchesTheTraitContext(uint job, int level, bool eligible)
    {
        Assert.That(FreecureTraitEffect.Eligible(job, level), Is.EqualTo(eligible));
        Assert.That(JobActions.CoveredSecondaryEffects(120, job, level),
            Is.EqualTo(eligible ? new[] { "cure-freecure-v1" } : Array.Empty<string>()));
        Assert.That(JobActions.CoveredSecondaryEffects(135, job, level), Is.Empty);
    }

    [Test]
    public void IneligibleCasterDoesNotRollAndTheChanceBoundaryIsExclusive()
    {
        var applied = 0;
        var rolls = 0;
        var effect = new FreecureTraitEffect([new RandomEffect(.15f, [new CountEffect(() => applied++)])]);
        var rejected = new ActionContext(120, 0, null!, () => { rolls++; return 0; }, 24, 31);
        effect.Apply(rejected);
        Assert.That((applied, rolls), Is.EqualTo((0, 0)));
        effect.Apply(new(120, 0, null!, () => .15f, 24, 32));
        Assert.That(applied, Is.Zero);
        effect.Apply(new(120, 0, null!, () => .14999f, 6, 32));
        Assert.That(applied, Is.EqualTo(1));
    }

    [Test]
    public void SeedReproducesProcsWithBothOutcomes()
    {
        static bool[] Sequence(int seed)
        {
            var rng = new Rng(seed);
            var results = new List<bool>();
            var proc = false;
            var effect = new FreecureTraitEffect([new RandomEffect(.15f, [new CountEffect(() => proc = true)])]);
            for (var i = 0; i < 128; i++)
            {
                proc = false;
                effect.Apply(new(120, 0, null!, rng.NextSingle, 24, 90));
                results.Add(proc);
            }
            return results.ToArray();
        }
        var actual = Sequence(421);
        Assert.That(actual, Is.EqualTo(Sequence(421)));
        Assert.That(actual, Does.Contain(true));
        Assert.That(actual, Does.Contain(false));
    }

    [Test]
    public void FreecureRefreshExpiresAndOnlyCureIiConsumesIt()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        var duty = new DsrControlDuty(game, () => true);
        duty.Enter(_ => { }); Frame(); duty.Start("P4Eyes", 7, _ => { }); Frame();
        var player = game.Player!;
        var grant = new FreecureTraitEffect([new RandomEffect(.15f, [new StatusEffect(155, 15)])]);
        var context = new ActionContext(120, player.EntityId, player, () => 0, 24, 90);
        grant.Apply(context);
        Assert.That(player.ActiveStatuses.Single(s => s.StatusId == 155).RemainingTime, Is.EqualTo(15));
        player.Tick(8);
        grant.Apply(context);
        Assert.That(player.ActiveStatuses.Count(s => s.StatusId == 155), Is.EqualTo(1));
        Assert.That(player.ActiveStatuses.Single(s => s.StatusId == 155).RemainingTime, Is.EqualTo(15));
        JobActions.ClearStatuses(player, 120);
        Assert.That(player.HasStatus(155), Is.True);
        JobActions.ClearStatuses(player, 190);
        Assert.That(player.HasStatus(155), Is.True);
        JobActions.ClearStatuses(player, 135);
        Assert.That(player.HasStatus(155), Is.False);
        grant.Apply(context);
        player.Tick(15);
        Assert.That(player.HasStatus(155), Is.False);
        game.Leave(); Frame();
    }

    private sealed class CountEffect(Action effect) : IActionEffect
    {
        public void Apply(ActionContext ctx) => effect();
    }
}

