using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Tea.I2TemporalStasis;

namespace AnoMech.Tests;

public sealed class MusicPreparationTests
{
    private sealed class Output : IDisposable
    {
        internal int Disposals;
        public void Dispose() => Interlocked.Increment(ref Disposals);
    }

    [Test]
    public void ReplacingAPendingLoadRetiresItsLateResultWithoutBlockingThePull()
    {
        var slot = new MusicPreparation<Output>();
        var pending = new TaskCompletionSource<Output>(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new Output();
        var accepted = new Output();
        slot.Set(4, -15, pending.Task);
        Assert.That(slot.Matches(4, .013f), Is.True);
        Assert.That(slot.Matches(5, 0), Is.False);
        Assert.That(slot.Matches(4, 193.87f), Is.False);
        Assert.That(slot.TryTake(out _, out _), Is.False);
        slot.Set(4, 193.87f, Task.FromResult(accepted));
        Assert.That(slot.TryTake(out var result, out var error), Is.True);
        Assert.That(error, Is.Null);
        Assert.That(result, Is.SameAs(accepted));
        Assert.That(slot.TryTake(out _, out _), Is.False);
        slot.Discard();
        pending.SetResult(late);
        Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref late.Disposals) == 1, 3000), Is.True);
        Assert.That(accepted.Disposals, Is.Zero);
    }

    [Test]
    public void PlaybackFallbackRetiresTheSlowOutputAndLeavesTheNewTrackAlone()
    {
        var slot = new MusicPreparation<Output>();
        var slow = new TaskCompletionSource<Output>(TaskCreationOptions.RunContinuationsAsynchronously);
        slot.Set(4, 180, slow.Task);
        Assert.That(slot.TryTake(out _, out _, 1.9f), Is.False);
        Assert.That(slot.TryTake(out var missing, out var error, .2f), Is.True);
        Assert.That(missing, Is.Null);
        Assert.That(error, Does.Contain("timed out"));
        Assert.That(slot.TryTake(out _, out _, 1), Is.False);
        var next = new Output();
        slot.Set(10, 0, Task.FromResult(next));
        var late = new Output();
        slow.SetResult(late);
        Assert.That(slot.TryTake(out var output, out error, 3f), Is.True);
        Assert.That(output, Is.SameAs(next));
        Assert.That(error, Is.Null);
        Assert.That(SpinWait.SpinUntil(() => Volatile.Read(ref late.Disposals) == 1, 3000), Is.True);
        Assert.That(next.Disposals, Is.Zero);
    }

    [Test]
    public void ChangingSelectionCancelsTheUnpublishedWorker()
    {
        var slot = new MusicPreparation<Output>();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        slot.Begin(4, 0, token =>
        {
            started.SetResult(token);
            if (!token.WaitHandle.WaitOne(3000)) throw new TimeoutException();
            token.ThrowIfCancellationRequested();
            return new Output();
        });
        Assert.That(started.Task.Wait(3000), Is.True);
        slot.Set(8, 0, Task.FromResult(new Output()));
        Assert.That(started.Task.Result.IsCancellationRequested, Is.True);
        Assert.That(slot.Matches(8, 0), Is.True);
        slot.Discard();
    }

    [Test]
    public void AFailedLoadIsConsumedOnceAndCanBeRetried()
    {
        var slot = new MusicPreparation<Output>();
        slot.Set(10, 0, Task.FromException<Output>(new IOException("unavailable")));
        Assert.That(slot.TryTake(out var output, out var error), Is.True);
        Assert.That(output, Is.Null);
        Assert.That(error, Is.EqualTo("unavailable"));
        Assert.That(slot.Matches(10, 0), Is.False);
        slot.Set(10, 0, Task.FromResult(new Output()));
        Assert.That(slot.TryTake(out output, out error), Is.True);
        Assert.That(output, Is.Not.Null);
        Assert.That(error, Is.Null);
    }

    [Test]
    public void StagedCuesPrepareTheActualTrackWithoutSubmittingPlayback()
    {
        FakeGame.Install();
        var bgm = (FakeBgm)Natives.Bgm;
        IScenario eden = FruEncounterScenario.FromStage(EdenPhase.Ice);
        eden.PrepareMusic(bgm);
        Assert.That(bgm.Prepared, Is.EqualTo((FruZone.P2.Bgm, 0f, true)));
        eden = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        eden.PrepareMusic(bgm);
        Assert.That(bgm.Prepared!.Value.Id, Is.EqualTo(FruZone.P5.Bgm));
        Assert.That(bgm.Prepared.Value.Offset, Is.GreaterThan(0));
        IScenario tea = new TeaI2TemporalStasisScenario();
        tea.PrepareMusic(bgm);
        Assert.That(bgm.Prepared, Is.EqualTo((tea.Phase.Bgm, 193.87f, false)));
        Assert.That(bgm.PhaseTracks, Is.Empty);
    }
}
