using AnoMech.Core;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed class NativesCleanupTests
{
    [Test]
    public void OneFailedStepPreservesTheExceptionAndStackAfterLaterOwnersRun()
    {
        var cleanup = new CleanupSteps();
        var error = new InvalidOperationException("uncertain owner");
        var restored = false;
        void RetireOwner() => throw error;

        cleanup.Run(RetireOwner);
        cleanup.Run(() => restored = true);

        var thrown = Assert.Throws<InvalidOperationException>(cleanup.ThrowIfFailed);
        Assert.That(thrown, Is.SameAs(error));
        Assert.That(thrown!.StackTrace, Does.Contain(nameof(RetireOwner)));
        Assert.That(restored, Is.True);
    }

    private sealed class Countdown(Action stop) : IPullCountdownDisplay
    {
        public void Tick(object? owner, float? remaining, int cue) { }
        public void Stop() => stop();
    }

    [Test]
    public void AFailedCountdownAndUserActionCleanupStillReleaseTheInputHooksInOrder()
    {
        var previous = Natives.PullCountdown;
        var fake = FakeGame.Install();
        var order = new List<string>();
        var countdownFailure = new InvalidOperationException("countdown");
        var actionsFailure = new InvalidOperationException("actions");
        Natives.PullCountdown = new Countdown(() =>
        {
            order.Add("countdown");
            throw countdownFailure;
        });
        fake.UserActions.Disposing = () =>
        {
            order.Add("actions");
            throw actionsFailure;
        };
        fake.PlayerInput.Disposing = () => order.Add("hooks");
        try
        {
            var failure = Assert.Throws<AggregateException>(Natives.Dispose)!;
            Assert.That(order, Is.EqualTo(new[] { "countdown", "actions", "hooks" }));
            Assert.That(failure.InnerExceptions.Select(error => error.InnerException),
                Is.EqualTo(new[] { countdownFailure, actionsFailure }));
            Assert.That(Natives.PullCountdown, Is.Null);
        }
        finally
        {
            Natives.PullCountdown = previous;
            fake.UserActions.Disposing = null;
            fake.PlayerInput.Disposing = null;
        }
    }
}
