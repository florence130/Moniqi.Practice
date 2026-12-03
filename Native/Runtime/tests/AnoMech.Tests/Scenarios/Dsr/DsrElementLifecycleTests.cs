using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrElementLifecycleTests
{
    private static void Until(Rules.DsrEncounter e, float at)
    { while (e.Time < at && !e.Paused) e.Advance(.025f); }

    private static (Rules.DsrEncounter Encounter, int Fire, int Ice) FirstBreaths(bool unbalanced)
    {
        var e = new Rules.DsrEncounter(19) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false); Until(e, 29);
        var goals = DsrWyrmsbreathRoles.Plan(e);
        foreach (var (slot, position) in goals) e.Party[slot].Position = position;
        var fire = e.Hazards.Where(h => h.ActionId == 27958).OrderBy(h => h.TargetSlot).First().TargetSlot;
        var ice = e.Hazards.Where(h => h.ActionId == 27959).OrderBy(h => h.TargetSlot).First().TargetSlot;
        if (unbalanced) e.Party[ice].Position = new(0, -18);
        Until(e, 36);
        return (e, fire, ice);
    }

    [TestCase(false)] [TestCase(true)]
    public void ActualSingleElementHitsExpireAfterElevenSecondsAndUseTheExistingFailureMode(bool protectedPractice)
    {
        var (e, fire, ice) = FirstBreaths(true);
        Assert.That(e.Party[fire].StatusStacks.ContainsKey(2898), Is.True);
        Assert.That(e.Party[ice].StatusStacks.ContainsKey(2899), Is.True);
        var expires = e.Party[fire].StatusExpires[2898];
        Assert.That(expires, Is.EqualTo(46.525f).Within(.06f));
        Until(e, expires - .06f);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("元素失衡到期")), Is.Empty);
        e.ProtectedPractice = protectedPractice;
        Until(e, expires + .1f);
        Assert.That(e.Party[fire].StatusStacks.ContainsKey(2898), Is.False);
        Assert.That(e.Party[ice].StatusStacks.ContainsKey(2899), Is.False);
        Assert.That(e.Party[fire].StatusStacks.ContainsKey(960), Is.True);
        Assert.That(e.Party[ice].StatusStacks.ContainsKey(3480), Is.True);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("元素失衡到期")).All(f => f.At >= expires - .03f), Is.True);
        Assert.That(e.Failures.Count(f => f.Reason.Contains("元素失衡到期")), Is.EqualTo(2));
        Assert.That(e.Failed, Is.EqualTo(!protectedPractice)); Assert.That(e.Paused, Is.EqualTo(!protectedPractice));
    }

    [Test]
    public void ActualBalancedPairHitsLeaveNoFirstWaveElementOrExpiryFailure()
    {
        var (e, _, _) = FirstBreaths(false);
        Assert.That(e.Party.All(p => !p.StatusStacks.ContainsKey(2898) && !p.StatusStacks.ContainsKey(2899)), Is.True);
        Until(e, 48);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("元素失衡到期")), Is.Empty);
    }

    [Test]
    public void NaturalPhaseTransitionPreservesThePendingFirstWaveExpiryOnTheSameMember()
    {
        var (e, fire, _) = FirstBreaths(true);
        var member = e.Party[fire];
        var remaining = member.StatusExpires[2898] - e.Time;
        e.DamageBoss("NidhoggP6", 100); e.DamageBoss("HraesvelgrP6", 100);
        Assert.That(e.ContinuePhasePreservingParty(), Is.True);
        Assert.That(e.Party[fire], Is.SameAs(member));
        Until(e, remaining + .1f);
        Assert.That(member.StatusStacks.ContainsKey(960), Is.True);
        Assert.That(e.Failures.Any(f => f.Slot == fire && f.Reason.Contains("元素失衡到期")), Is.True);
    }

    [Test]
    public void PyreticMovementIsDetectedDuringThePreHitWindowAndStopsAfterActualCleanse()
    {
        var e = new Rules.DsrEncounter(19) { ProtectedPractice = true, TrainingAssist = false };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false); Until(e, 166);
        var light = e.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27967);
        e.Party[4].Position = new(light.Origin.X, -4);
        e.ObserveStatus(4, 2898, 1, 11); Until(e, 167);
        e.Failures.Clear(); e.MovePlayer(4, new(.1f, 0));
        Assert.That(e.Failures.Count(f => f.Slot == 4 && f.Reason == "热病期间移动"), Is.EqualTo(1));
        Assert.That(e.Paused || e.Failed, Is.False);
        Until(e, 168.6f); e.MovePlayer(4, new(.1f, 0));
        Assert.That(e.Party[4].PyreticUntil, Is.Zero);
        Assert.That(e.Failures.Count(f => f.Slot == 4 && f.Reason == "热病期间移动"), Is.EqualTo(1));
    }

    [TestCase("cleanse")] [TestCase("retry")] [TestCase("jump")]
    public void RemovedStatusOrNewRunCannotReceiveAnOldFirstWaveExpiry(string cleanup)
    {
        var (e, _, _) = FirstBreaths(true);
        if (cleanup == "cleanse")
            foreach (var p in e.Party) { e.ObserveStatus(p.Slot, 2898, 0, 0); e.ObserveStatus(p.Slot, 2899, 0, 0); }
        else if (cleanup == "retry") { e.Retry(); e.SetPaused(false); }
        else { e.SelectPhase(Rules.Phase.P3Nidhogg); e.SetPaused(false); }
        e.Failures.Clear(); e.Advance(10); e.Advance(4);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("元素失衡到期")), Is.Empty);
    }

    [TestCase(false)] [TestCase(true)]
    public void SecondWaveTransformsBeforeTheOriginalDiveAndClearsOnlyActualOppositeHits(bool wrongSide)
    {
        var e = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false); Until(e, 166);
        foreach (var p in e.Party)
            foreach (var status in new[] { 2898, 2899, 960, 3480 }) e.ObserveStatus(p.Slot, status, 0, 0);
        var dark = e.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27966);
        var light = e.Hazards.Single(h => h.IsWildCharge && h.ActionId == 27967);
        e.Party[0].Position = new(dark.Origin.X, -18); e.Party[1].Position = new(light.Origin.X, -18);
        e.Party[4].Position = new(wrongSide ? dark.Origin.X : light.Origin.X, -4);
        e.Party[5].Position = new(wrongSide ? light.Origin.X : dark.Origin.X, -4);
        e.ObserveStatus(4, 2898, 1, 20); e.ObserveStatus(5, 2899, 1, 20);
        Until(e, 166.85f);
        Assert.That(e.Party[4].PyreticUntil, Is.Zero); Assert.That(e.Party[5].StatusStacks.ContainsKey(3480), Is.False);
        Until(e, 167);
        Assert.That(e.Party[4].Element, Is.EqualTo("Pyretic")); Assert.That(e.Party[5].Element, Is.EqualTo("DeepFreeze"));
        Assert.That(e.Party[4].StatusExpires[960], Is.EqualTo(196.93f).Within(.06f));
        var goals = DsrMechanicAi.Plan(e);
        Assert.That(goals[4], Is.EqualTo(e.Party[4].Position)); Assert.That(goals[5], Is.EqualTo(e.Party[5].Position));
        e.Failures.Clear(); Until(e, 168.6f);
        Assert.That(e.Party[4].StatusStacks.ContainsKey(960), Is.EqualTo(wrongSide));
        Assert.That(e.Party[5].StatusStacks.ContainsKey(3480), Is.EqualTo(wrongSide));
        Assert.That(e.Failures.Any(f => f.Reason.Contains("元素抗性错误侧")), Is.EqualTo(wrongSide));
    }

    [TestCase(false)] [TestCase(true)]
    public void DeepFreezeLocksOrdinaryRuleMovementAndProtectionStillBypassesControl(bool protectedPractice)
    {
        var e = new Rules.DsrEncounter(7) { ProtectedPractice = protectedPractice, TrainingAssist = false };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        var before = e.Party[4].Position;
        e.ObserveStatus(4, 3480, 1, 30); e.MovePlayer(4, new(1, 0));
        Assert.That(e.Party[4].Position, Is.EqualTo(before + new Rules.Vec2(protectedPractice ? 1 : 0, 0)));
        e.ObserveStatus(4, 3480, 0, 0); e.MovePlayer(4, new(1, 0));
        Assert.That(e.Party[4].Position, Is.EqualTo(before + new Rules.Vec2(protectedPractice ? 2 : 1, 0)));
    }
}
