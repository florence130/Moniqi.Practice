using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruPandoraSupportTests
{
    private static FruPartyProfile.Input[] ScholarPlan() => FruPartyProfile.Instance.Inputs(EdenPhase.Pandora)
        .Where(r => r.Seat == PartyRole.ShieldHealer).ToArray();

    [Test]
    public void OpeningSoilUsesTheCarriedStackAndReturnsBeforeFirstAkhMorn()
    {
        var plan = ScholarPlan();
        var fields = plan.Where(r => r.Action == 188).ToArray();
        Assert.That(fields, Has.Length.EqualTo(6));
        Assert.That(fields.All(r => r.Target == 0), Is.True);
        var opener = plan.TakeWhile(r => r.TimeMs < 8500).ToArray();
        Assert.That(opener.Select(r => r.Action), Is.EqualTo(new uint[]
            { 17870, 16542, 25867, 185, 188, 7436, 17870, 3585, 167 }));

        // Field run: Adlo released at +5.156, Fulgent Blade resolved at +10.997.
        // Allow a weave for a fresh start with no carried stack, then the full recast.
        int first = Math.Max(5156, fields[0].TimeMs) + 750;
        Assert.That(first + 620, Is.LessThan(10997));
        Assert.That(fields[0].TimeMs + 15000, Is.GreaterThan(10997 + 1120));
        var broil = plan.Single(r => r.TimeMs == 34665 && r.Action == 25865);
        var queue = new List<FruPartyProfile.Input>();
        foreach (var input in plan.Where(r => r.TimeMs > 32171 && r.TimeMs <= broil.TimeMs))
            FruPartyCombat.QueueRecordedInput(queue, EdenPhase.Pandora, input);
        Assert.That(queue, Is.EqualTo(new[] { fields[1], broil }));
        int second = Math.Max(fields[1].TimeMs, first + 30000);
        Assert.That(second - fields[1].TimeMs, Is.LessThan(4500));
        Assert.That(second + 620, Is.LessThan(38246));
        Assert.That(fields[2].TimeMs - second, Is.GreaterThanOrEqualTo(30000));
    }

    [Test]
    public void SecondPolarizingReturnReservesSwiftcastForConcitationBeforeThirdHit()
    {
        var plan = ScholarPlan();
        var swifts = plan.Where(r => r.Action == 7561).ToArray();
        Assert.That(swifts.Select(r => r.TimeMs), Is.EqualTo(new[] { 153551, 196700 }));
        var swift = swifts[1];
        Assert.That(swift.Target, Is.EqualTo(-4));
        // The previous Swiftcast actually fired at +153.935. Allow the observed
        // Indomitability lock and the instant shield's full application delay.
        Assert.That(swift.TimeMs - 153935, Is.GreaterThanOrEqualTo(40000));
        var index = Array.IndexOf(plan, swift);
        Assert.That(plan[index - 1].Action, Is.EqualTo(3583));
        var shield = plan[index + 1];
        Assert.That((shield.TimeMs, shield.Action, shield.Target), Is.EqualTo((196862, 37013u, 0)));
        int release = Math.Max(196228 + 750, swift.TimeMs) + 750;
        Assert.That(release - shield.TimeMs, Is.LessThan(FruPartyCombat.SupportRetryMs(EdenPhase.Pandora, shield)));
        Assert.That(release + 1120, Is.InRange(195856, 199525));
        Assert.That(plan.Single(r => r.TimeMs == 200520).Action, Is.EqualTo(16546));
        Assert.That(plan.Single(r => r.TimeMs == 236327).Action, Is.EqualTo(188));
    }
}
