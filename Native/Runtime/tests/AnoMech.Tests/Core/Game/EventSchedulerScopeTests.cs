using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class EventSchedulerScopeTests
{
    [SetUp]
    public void Install() => DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => 0));

    [Test]
    public void CancellationRemovesMechanicWorkWithoutResettingTimeOrOtherTimers()
    {
        var events = new EventScheduler();
        events.Advance(20);
        using var mechanic = events.CreateScope();
        var fired = new List<string>();
        mechanic.Run(() => events.Add(1, () => fired.Add("old mechanic")));
        events.Add(2, () => fired.Add("player timer"));
        mechanic.Dispose();
        events.Tick(2);
        Assert.That(fired, Is.EqualTo(new[] { "player timer" }));
        Assert.That(events.Elapsed, Is.EqualTo(22));
    }

    [Test]
    public void DelayedChildrenAndHookWorkInheritTheirOwner()
    {
        var events = new EventScheduler();
        using var mechanic = events.CreateScope();
        var fired = new List<string>();
        mechanic.Run(() => events.Add(1, () =>
        {
            fired.Add("parent");
            events.Add(2, () => fired.Add("child"));
        }));
        events.Tick(1);
        mechanic.Run(() => events.Add(3, () => fired.Add("hook")));
        mechanic.Dispose();
        events.Tick(10);
        Assert.That(fired, Is.EqualTo(new[] { "parent" }));
        Assert.That(events.IsEmpty, Is.True);
    }

    [Test]
    public void ACancelledCallbackCannotRepopulateItsScope()
    {
        var events = new EventScheduler();
        using var mechanic = events.CreateScope();
        var fired = false;
        mechanic.Run(() => events.Add(1, () =>
        {
            mechanic.Dispose();
            events.Add(0, () => fired = true);
        }));
        events.Tick(1);
        mechanic.Run(() => fired = true);
        Assert.That(fired, Is.False);
        Assert.That(events.IsEmpty, Is.True);
    }

    [Test]
    public void PlayerTimersCreatedInsideAMechanicAndTheirChildrenSurviveCancellation()
    {
        var events = new EventScheduler();
        using var mechanic = events.CreateScope();
        var fired = new List<string>();
        mechanic.Run(() => events.AddUnowned(1, () =>
        {
            fired.Add("response");
            events.Add(1, () => fired.Add("resource timer"));
        }));
        Assert.That(mechanic.IsEmpty, Is.True);
        mechanic.Dispose();
        events.Tick(1);
        events.Tick(1);
        Assert.That(fired, Is.EqualTo(new[] { "response", "resource timer" }));
    }

    [Test]
    public void ClearInvalidatesOldOwnersEvenIfTheirCallbackIsStillExecuting()
    {
        var events = new EventScheduler();
        using var old = events.CreateScope();
        var fired = false;
        old.Run(() => events.Add(1, () =>
        {
            events.Clear();
            events.Add(0, () => fired = true);
        }));
        events.Tick(1);
        old.Run(() => fired = true);
        Assert.That(old.IsCancelled, Is.True);
        Assert.That(events.IsEmpty, Is.True);
        Assert.That(events.Elapsed, Is.Zero);
        Assert.That(fired, Is.False);
    }

    [Test]
    public void EnteringAnotherOwnerFromACallbackDoesNotMakeItAChildOfTheRetiredOwner()
    {
        var events = new EventScheduler();
        using var first = events.CreateScope();
        var fired = new List<string>();
        first.Run(() => events.Add(1, () =>
        {
            first.Dispose();
            var second = events.CreateScope();
            second.Run(() => events.Add(1, () => fired.Add("next phase")));
        }));
        events.Tick(1);
        events.Tick(1);
        Assert.That(fired, Is.EqualTo(new[] { "next phase" }));
    }

    [Test]
    public void ExceptionsRestoreOwnershipAndDoNotDropOtherCallbacks()
    {
        var events = new EventScheduler();
        using var mechanic = events.CreateScope();
        Assert.Throws<InvalidOperationException>(() => mechanic.Run(() => throw new InvalidOperationException()));
        var fired = new List<string>();
        mechanic.Run(() => events.Add(1, () => throw new InvalidOperationException()));
        events.Add(1, () => fired.Add("unowned"));
        events.Tick(1);
        mechanic.Dispose();
        events.Add(0, () => fired.Add("later"));
        events.Tick(0);
        Assert.That(fired, Is.EqualTo(new[] { "unowned", "later" }));
    }

    [Test]
    public void RunStartOffsetsAndStableOrderStillUseTheExistingSchedulerClock()
    {
        var events = new EventScheduler();
        events.Advance(20);
        using var mechanic = events.CreateScope();
        var fired = new List<int>();
        mechanic.Run(() => events.FromRunStart(() =>
        {
            events.Add(2, () => fired.Add(1));
            events.Add(2, () => fired.Add(2));
            return 0;
        }));
        events.Tick(0);
        Assert.That(fired, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(events.Elapsed, Is.EqualTo(20));
    }
}
