using System;
using AnoMech.Core.Combat;
using NUnit.Framework;

namespace AnoMech.Tests.Core.Combat;

public class CombatAutomaticInputTests
{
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
