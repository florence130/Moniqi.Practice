using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class RuntimeOperationSlotTests
{
    [Test]
    public void ConfirmationWaitsForObservationAndTheFirstReplyOwnsTheResult()
    {
        var ready = false;
        var slot = new RuntimeOperationSlot();
        var replies = new List<ControlOutcome>();
        slot.Begin(replies.Add, () => ready, operation =>
        {
            operation.Respond(new(true, "accepted"));
            operation.Respond(new(false, "duplicate"));
        });
        slot.Tick();
        Assert.That(slot.Busy, Is.True);
        Assert.That(replies, Is.Empty);
        Assert.Throws<InvalidOperationException>(() => slot.Begin(replies.Add, () => true, _ => Assert.Fail()));
        ready = true;
        slot.Tick();
        slot.Tick();
        Assert.That(slot.Busy, Is.False);
        Assert.That(replies, Is.EqualTo(new[] { new ControlOutcome(true, "accepted") }));
    }

    [Test]
    public void TimeoutRetiresPreparationBeforeReentrantStartAndLateRepliesAreIgnored()
    {
        long now = 0;
        var slot = new RuntimeOperationSlot(() => now);
        var retired = 0;
        var replies = new List<ControlOutcome>();
        RuntimeOperationSlot.Pending? old = null, next = null;
        slot.Begin(outcome =>
        {
            replies.Add(outcome);
            Assert.That(retired, Is.EqualTo(1));
            slot.Begin(replies.Add, () => true, request => next = request);
        }, () => false, request =>
        {
            old = request;
            request.Prepare = () => false;
            request.OnRetire = () => retired++;
        }, timeoutSeconds: 7);
        now = 6999;
        slot.Tick();
        Assert.That(replies, Is.Empty);
        now++;
        slot.Tick();
        old!.Respond(new(true, "stale"));
        slot.Tick();
        Assert.That(slot.Busy, Is.True);
        Assert.That(replies.Single(), Is.EqualTo(new ControlOutcome(false, PracticeFault.CommandTimeout.Message)));
        next!.Respond(new(true, "new"));
        slot.Tick();
        Assert.That(replies.Last().Message, Is.EqualTo("new"));
        Assert.That(retired, Is.EqualTo(1));
        Assert.That(slot.Busy, Is.False);
    }

    [TestCase("submit")]
    [TestCase("prepare")]
    [TestCase("observe")]
    [TestCase("refuse")]
    public void FailureRetiresOnceAndDoesNotLeaveTheAdapterBusy(string stage)
    {
        var slot = new RuntimeOperationSlot();
        var retired = 0;
        var replies = new List<ControlOutcome>();
        void Submit() => slot.Begin(replies.Add, () => throw new InvalidOperationException("observe"), request =>
        {
            request.OnRetire = () => retired++;
            if (stage == "submit") throw new InvalidOperationException(stage);
            if (stage == "prepare") request.Prepare = () => throw new InvalidOperationException(stage);
            else request.Respond(new(stage != "refuse", stage));
        });
        if (stage == "submit") Assert.Throws<InvalidOperationException>(Submit);
        else Submit();
        slot.Tick();
        slot.Tick();
        Assert.That(slot.Busy, Is.False);
        Assert.That(retired, Is.EqualTo(1));
        if (stage == "submit") Assert.That(replies, Is.Empty);
        else Assert.That(replies.Single(), Is.EqualTo(new ControlOutcome(false, stage)));
    }

    [Test]
    public void CleanupFailureCompletesOnceAndAllowsANewOperation()
    {
        var slot = new RuntimeOperationSlot();
        var replies = new List<ControlOutcome>();
        slot.Begin(replies.Add, () => true, request =>
        {
            request.OnRetire = () => throw new InvalidOperationException("cleanup");
            request.Respond(new(true, "accepted"));
        });
        slot.Tick();
        slot.Tick();
        Assert.That(replies.Single(), Is.EqualTo(new ControlOutcome(false, "cleanup")));
        Assert.That(slot.Busy, Is.False);
    }
}
