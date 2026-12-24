using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ActionKitTests
{
    private static ActionSwing Start(ActionKit kit, float now, uint expected, ActionButton button = ActionButton.Light)
    {
        Assert.That(kit.Attack(now, button, 0), Is.EqualTo(ActionResponse.Started));
        var swing = kit.Windup!.Value;
        Assert.That(swing.Move.SheetId, Is.EqualTo(expected));
        return swing;
    }

    [Test]
    public void ConnectAdvancesOnceThroughTheFourDragoonActions()
    {
        using var arena = new ActionLabTests.Arena();
        arena.Begin();
        var kit = arena.Run.Kit;
        float at = 0;
        foreach (uint expected in new uint[] { 29486, 29487, 29488, 41449 })
        {
            var swing = Start(kit, at, expected);
            kit.Complete(swing, swing.Impact, true);
            kit.Complete(swing, swing.Impact, true);
            at += 2.5f;
        }
        Assert.That(kit.Chain(at), Is.Zero);
        Assert.That(kit.Next(false, at).SheetId, Is.EqualTo(29486));
        Assert.That(kit.Book!.Rules.Points, Is.EqualTo(2));
    }

    [Test]
    public void MissExpiryAndInterruptedWindupNeverGrantComboOrConsumeRiposte()
    {
        using var arena = new ActionLabTests.Arena();
        arena.Begin();
        var kit = arena.Run.Kit;
        var first = Start(kit, 0, 29486);
        kit.Complete(first, first.Impact, true);
        Assert.That(kit.Chain(first.Impact + ActionKit.ChainSeconds), Is.Zero);
        float t = first.Impact + ActionKit.ChainSeconds;
        var late = Start(kit, t, 29486);
        kit.Complete(late, t, false);
        Assert.That(kit.Chain(t), Is.Zero);
        kit.RewardDefense(t + .2f);
        var strike = Start(kit, t + .7f, 29491, ActionButton.Heavy);
        Assert.That(kit.Dodge(t + .75f, default), Is.EqualTo(ActionResponse.Started));
        kit.Complete(strike, strike.Impact, true);
        var missed = Start(kit, t + 1.2f, 29491, ActionButton.Heavy);
        kit.Complete(missed, missed.Impact, false);
        Assert.That(kit.Attack(t + 2, ActionButton.Heavy, 0), Is.EqualTo(ActionResponse.Spent));
        var landed = Start(kit, t + 2.6f, 29486);
        Assert.That(landed.Move.Riposte, Is.True);
        kit.Complete(landed, landed.Impact, true);
        Assert.That(kit.CounterRemaining(t + 2.7f), Is.Zero);
        Assert.That(kit.Attack(t + 3, ActionButton.Heavy, float.NaN), Is.EqualTo(ActionResponse.Blocked));
    }

    [Test]
    public void BufferKeepsOneIntentAcrossTheBoundaryAndDropsStaleOrCancelledInputs()
    {
        using var arena = new ActionLabTests.Arena();
        arena.Begin();
        var kit = arena.Run.Kit;
        var first = Start(kit, 0, 29486);
        kit.Complete(first, 0, true);
        Assert.That(kit.Attack(.05f, ActionButton.Heavy, 0), Is.EqualTo(ActionResponse.Recovering));
        Assert.That(kit.Attack(1.99f, ActionButton.Light, 0), Is.EqualTo(ActionResponse.Spent));
        Assert.That(kit.Attack(2.1f, ActionButton.Light, 0), Is.EqualTo(ActionResponse.Buffered));
        Assert.That(kit.Attack(2.2f, ActionButton.Light, 0), Is.EqualTo(ActionResponse.Recovering));
        Assert.That(kit.TakeQueued(2.49f), Is.Null);
        kit.Advance(2.5f);
        Assert.That(kit.TakeQueued(2.5f), Is.EqualTo(ActionButton.Light));
        Assert.That(kit.TakeQueued(2.51f), Is.Null);
        var second = Start(kit, 2.5f, 29487);
        kit.Complete(second, second.Impact, true);
        Assert.That(kit.Attack(2.7f, ActionButton.Heavy, 0), Is.EqualTo(ActionResponse.Buffered));
        Assert.That(kit.Dodge(2.8f, default), Is.EqualTo(ActionResponse.Started));
        Assert.That(kit.Queued, Is.Null);
        Assert.That(kit.Attack(3, ActionButton.Heavy, 0), Is.EqualTo(ActionResponse.Buffered));
        kit.Advance(4);
        Assert.That(kit.TakeQueued(4), Is.Null);
    }
    [Test]
    public void TwoStepsRefillInSeriesAndOnlyThreatenedStepsGiveCredit()
    {
        using var arena = new ActionLabTests.Arena();
        arena.Begin();
        var kit = arena.Run.Kit;
        Assert.That(kit.Dodge(0, Vector3.UnitX), Is.EqualTo(ActionResponse.Started));
        Assert.That(kit.StepOrigin, Is.EqualTo(Vector3.UnitX));
        Assert.That(kit.Defend(.1f, false, false), Is.EqualTo(ActionDefense.Outside));
        Assert.That(kit.Defend(.1f, false, true), Is.EqualTo(ActionDefense.Evaded));
        Assert.That(kit.Defend(.1f, true, false), Is.EqualTo(ActionDefense.Evaded));
        Assert.That(kit.Defend(ActionKit.EvadeSeconds, true, true), Is.EqualTo(ActionDefense.Hit));
        Assert.That(kit.Dodge(.1f, default), Is.EqualTo(ActionResponse.Recovering));
        Assert.That(kit.Dodge(.4f, default), Is.EqualTo(ActionResponse.Started));
        Assert.That(kit.Dodge(.9f, default), Is.EqualTo(ActionResponse.Spent));
        kit.Advance(ActionKit.StepRefill - .01f);
        Assert.That(kit.Steps, Is.Zero);
        kit.Advance(ActionKit.StepRefill);
        Assert.That(kit.Steps, Is.EqualTo(1));
        kit.Advance(2 * ActionKit.StepRefill);
        Assert.That(kit.Steps, Is.EqualTo(2));
    }

    [Test]
    public void IndependentActionsWeaveButFollowUpsAndCounterRespectRealRecasts()
    {
        using var arena = new ActionLabTests.Arena();
        arena.Begin();
        var kit = arena.Run.Kit;
        var gcd = Start(kit, 0, 29486);
        kit.Complete(gcd, 0, true);
        Assert.That(kit.Slot(0, 0).Total, Is.EqualTo(2.5f));
        Assert.That(kit.Cooldown(ActionButton.Job3, .6f), Is.EqualTo(1.9f).Within(.001f));
        var jump = Start(kit, .61f, 29494, ActionButton.Job5);
        kit.Complete(jump, .61f, false);
        Assert.That(kit.Slot(4, 1).Action, Is.EqualTo(29495));
        Assert.That(kit.Slot(4, 1).Remaining, Is.EqualTo(1.5f));
        var line = Start(kit, 2.5f, 29495, ActionButton.Job5);
        kit.Complete(line, 2.5f, true);
        kit.RewardDefense(3);
        Assert.That(kit.Slot(4, 3).Action, Is.EqualTo(29494));
        Assert.That(kit.Slot(4, 3).Total, Is.EqualTo(20));
        Assert.That(kit.Slot(4, 3).Remaining, Is.EqualTo(17.61f).Within(.001f));
        Assert.That(kit.Attack(3.2f, ActionButton.Job5, 0), Is.EqualTo(ActionResponse.Spent));
        var spring = Start(kit, 5, 29490, ActionButton.Job3);
        kit.Complete(spring, 5, true);
        Assert.That(kit.Slot(2, 5).Total, Is.EqualTo(16));
        Assert.That(kit.Cooldown(ActionButton.Light, 5), Is.EqualTo(2.5f));
    }
    [Test]
    public void OriginalGeometryRespectsHitboxEdgesFacingAndRotation()
    {
        var line = new ActionArea(new(Vector3.Zero, 0), CastType.Rectangle, 12, HalfWidth: 1.5f);
        Assert.That(line.Covers(new(1.8f, 0, 12), .5f), Is.True);
        Assert.That(line.Covers(new(1.8f, 0, 13.4f), .5f), Is.False);
        Assert.That(line.Covers(new(0, 0, -.51f), .5f), Is.False);
        var cone = new ActionArea(new(Vector3.Zero, MathF.PI / 2), CastType.Cone, 4.6f, MathF.PI / 4);
        Assert.That(cone.Covers(new(4.9f, 20, 0), .5f), Is.True);
        Assert.That(cone.Covers(new(-1, 0, 0), .5f), Is.False);
        Assert.That(cone.Covers(Vector3.UnitZ * 4, .5f), Is.False);
        var circle = new ActionArea(default, CastType.Circle, 5.8f);
        Assert.That(circle.Covers(new(0, 0, -5.8f)), Is.True);
        Assert.That(circle.Covers(new(0, 0, -5.81f)), Is.False);
        Assert.That(new ActionArea(default, CastType.None, 99).Covers(Vector3.Zero), Is.False);
    }
}
