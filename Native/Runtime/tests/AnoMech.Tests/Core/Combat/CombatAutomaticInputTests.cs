using System;
using AnoMech.Core.Combat;
using NUnit.Framework;

namespace AnoMech.Tests.Core.Combat;

public class CombatAutomaticInputTests
{
    [Test]
    public void RefusedWeaponskillKeepsItsSlotAndRejectedWeaveYieldsIt()
    {
        var input = new CombatRotationInput();
        var shot = new CombatJobModelAction("shot", 1, true, 0, 2.5f, 0, default);
        var weave = shot with { Key = "weave", ActionId = 2, Kind = "ability" };
        int attempts = 0;
        Assert.That(input.DecisionDue(0), Is.True);
        Assert.That(input.TrySubmit(0, held => held(shot) ? weave : shot, a => { attempts++; return false; }), Is.False);
        Assert.That(attempts, Is.EqualTo(1));
        Assert.That(input.DecisionDue(.05f), Is.False);
        Assert.That(input.DecisionDue(.1f), Is.True);
        Assert.That(input.TrySubmit(.1f, held => held(shot) ? weave : shot, a => a == shot), Is.True);
        Assert.That(input.TrySubmit(.2f, held => held(weave) ? shot : weave, a => a == shot), Is.True);
    }

    [TestCase(.04, .04f)]
    [TestCase(.4, .1f)]
    [TestCase(0, .1f)]
    [TestCase(null, .1f)]
    public void NextDecisionRespectsObservedRecoveryWithoutSubmittingEarly(double? remaining, float expected)
    {
        var input = new CombatRotationInput();
        Assert.That(input.DecisionDue(2), Is.True);
        Assert.That(input.TrySubmit(2, _ => null, _ => throw new AssertionException("No action was ready"), remaining), Is.False);
        Assert.That(input.DecisionDue(2 + expected - .001f), Is.False);
        Assert.That(input.DecisionDue(2 + expected), Is.True);
    }

    [Test]
    public void ModelRecoveryWakesTheNextNpcDecisionWithoutClaimingAPlayerWeave()
    {
        var input = new CombatRotationInput();
        var ability = new CombatJobModelAction("AMPLIFIER", 25796, true, 0, 120, 0, default, Kind: "ability");
        Assert.That(input.DecisionDue(2), Is.True);
        Assert.That(input.TrySubmit(2, held => held(ability) ? null : ability, _ => true, modelRecovery: .035), Is.True);
        Assert.That(input.DecisionDue(2.034f), Is.False);
        Assert.That(input.DecisionDue(2.036f), Is.True);
    }

    [TestCase(0d, null, true)]
    [TestCase(.1d, null, false)]
    [TestCase(null, null, false)]
    [TestCase(null, -.02d, true)]
    [TestCase(null, .1d, false)]
    [TestCase(.1d, -.02d, false)]
    public void ARefusedProcYieldsToALegalWeaponskillOnlyWhenTheGcdIsReady(double? remaining, double? modelRecovery, bool canFill)
    {
        var input = new CombatRotationInput();
        var proc = new CombatJobModelAction("REFULGENT_ARROW", 7409, true, 0, 2.5f, 0, default);
        var filler = proc with { Key = "BURST_SHOT", ActionId = 16495 };
        var weave = proc with { Key = "EMYPREAL_ARROW", ActionId = 3558, Kind = "ability" };
        var attempts = new System.Collections.Generic.List<uint>();
        CombatJobModelAction Choose(Func<CombatJobModelAction, bool> held) => !held(proc) ? proc : !held(weave) ? weave : filler;
        bool Submit(CombatJobModelAction action) { attempts.Add(action.ActionId); return action == filler; }
        Assert.That(input.TrySubmit(1, Choose, Submit, remaining, modelRecovery), Is.EqualTo(canFill));
        Assert.That(attempts, Is.EqualTo(canFill ? new uint[] { 7409, 16495 } : new uint[] { 7409 }));
    }

    [TestCase(.30, false)]
    [TestCase(.74, false)]
    [TestCase(.75, true)]
    [TestCase(1.60, true)]
    public void LiveWeavesFitTheSameLockAsDragonsong(double seconds, bool fits)
    {
        var input = new CombatRotationInput();
        var ability = new CombatJobModelAction("EMYPREAL_ARROW", 3558, true, 0, 15, 0, default, Kind: "ability");
        CombatJobModelAction? Choose(Func<CombatJobModelAction, bool> held) => held(ability) ? null : ability;
        Assert.That(input.TrySubmit(0, Choose, a => true, seconds), Is.EqualTo(fits));
        Assert.That(CombatDragonsongP1Offense.OriginalAbilityFits("BRD", ability.Key, seconds), Is.EqualTo(fits));
        Assert.That(input.TrySubmit(.1f, Choose, a => true), Is.True, "A downtime song can use a free slot");
    }

    [Test]
    public void FirstFreeFrameAfterAnInputLockWakesTheDecisionOnce()
    {
        var input = new CombatAutomaticInput();
        var attempts = 0;
        (bool Accepted, ushort Before, ushort After)? Try() { attempts++; return null; }
        input.Tick(1, true, Try);
        input.Tick(1.02f, false, Try);
        input.Tick(1.03f, true, Try);
        input.Tick(1.04f, true, Try);
        Assert.That(attempts, Is.EqualTo(2));
    }

    [Test]
    public void Pending_manual_input_or_pause_prevents_submission_and_decisions_are_bounded()
    {
        var input = new CombatAutomaticInput(); var submissions = 0;
        (bool, ushort, ushort)? Submit() { submissions++; return (true, 41, 42); }
        input.Tick(0, false, Submit);
        input.Tick(1, true, Submit);
        for (var i = 1; i < 10; i++) input.Tick(1 + i * .009f, true, Submit);
        input.Tick(2, false, Submit);
        Assert.That(submissions, Is.EqualTo(1));
        Assert.That(input.Accepted, Is.EqualTo(1));
    }

    [TestCase(true, (ushort)41, (ushort)41)]
    [TestCase(false, (ushort)41, (ushort)42)]
    public void Uncertain_native_result_stops_all_later_automatic_requests(bool accepted, ushort before, ushort after)
    {
        var input = new CombatAutomaticInput(); var submissions = 0;
        input.Tick(0, true, () => (accepted, before, after));
        input.Tick(20, true, () => { submissions++; return (true, (ushort)42, (ushort)43); });
        Assert.That(input.Failure, Is.Not.Null);
        Assert.That(submissions, Is.Zero);
        Assert.That(input.Accepted, Is.Zero);
    }

    [Test]
    public void Definitive_refusal_does_not_count_as_a_request_and_a_later_legal_input_can_run()
    {
        var input = new CombatAutomaticInput();
        input.Tick(0, true, () => (false, (ushort)41, (ushort)41));
        input.Tick(1, true, () => (true, ushort.MaxValue, (ushort)0));
        Assert.That(input.Failure, Is.Null);
        Assert.That(input.Accepted, Is.EqualTo(1));
    }

    [Test]
    public void Exception_after_submission_is_not_retried()
    {
        var input = new CombatAutomaticInput(); var submissions = 0;
        input.Tick(0, true, () => { submissions++; throw new InvalidOperationException("request interrupted"); });
        input.Tick(1, true, () => { submissions++; return null; });
        Assert.That(submissions, Is.EqualTo(1));
        Assert.That(input.Failure, Does.Contain("request interrupted"));
    }
}
