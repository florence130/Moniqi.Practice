using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests.Core.Combat;

public sealed class UserActionResponseOwnershipTests
{
    private sealed class Handler(Action run) : IUserActionHandler
    { public void OnAction(ActionType type, uint actionId, ulong target) => run(); }
    private sealed class Prepared(Func<PlayerActionResponseDisposition> commit) : IPreparedPlayerActionResponse
    { public PlayerActionResponseDisposition Commit() => commit(); }
    [TestCase(PlayerActionResponseDisposition.Owned)]
    [TestCase(PlayerActionResponseDisposition.Uncertain)]
    [TestCase(PlayerActionResponseDisposition.Fallback)]
    public void CommitRemainsAtComboPositionAfterJobAndGaugeReaders(PlayerActionResponseDisposition disposition)
    {
        var order = new List<string>(); var state = "pre-combo";
        var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 9, 100, SourceSequence: 123);
        var handlers = new IUserActionHandler[] { new Handler(() => { Assert.That(state, Is.EqualTo("pre-combo")); order.Add("job"); }),
            new Handler(() => { Assert.That(state, Is.EqualTo("pre-combo")); order.Add("gauge"); }), new ComboHandler(), new Handler(() => order.Add("after")) };
        var prepared = new Prepared(() => { state = "post-combo"; order.Add("commit"); return disposition; });
        UserActions.DispatchResponseHandlers(action, handlers, _ => true, prepared,
            (_, captured) => { Assert.That(captured.SourceSequence, Is.EqualTo(123)); order.Add("fallback"); }, _ => Assert.Fail("Unexpected failure"));
        Assert.That(order, Is.EqualTo(disposition == PlayerActionResponseDisposition.Fallback
            ? new[] { "job", "gauge", "commit", "fallback", "after" } : new[] { "job", "gauge", "commit", "after" }));
    }
    [Test]
    public void MissingPlanKeepsCapturedSequenceAndExistingHandlers()
    {
        var count = 0;
        UserActions.DispatchResponseHandlers(new(PlayerActionStep.Resolved, ActionType.Action, 9, 100, SourceSequence: 65535),
            [new ComboHandler(), new Handler(() => count++)], _ => true, null,
            (_, action) => { Assert.That(action.SourceSequence, Is.EqualTo(65535)); count++; }, _ => Assert.Fail("Unexpected failure"));
        Assert.That(count, Is.EqualTo(2));
    }
    [Test]
    public void ThrowingCommitCannotSendSecondResponseAndLaterHandlersStillRun()
    {
        var uncertain = 0; var later = 0;
        UserActions.DispatchResponseHandlers(new(PlayerActionStep.Resolved, ActionType.Action, 9, 100, SourceSequence: 7),
            [new ComboHandler(), new Handler(() => later++)], _ => true, new Prepared(() => throw new InvalidOperationException()),
            (_, _) => Assert.Fail("A second response must not be emitted"), _ => uncertain++);
        Assert.That(uncertain, Is.EqualTo(1)); Assert.That(later, Is.EqualTo(1));
    }
}
