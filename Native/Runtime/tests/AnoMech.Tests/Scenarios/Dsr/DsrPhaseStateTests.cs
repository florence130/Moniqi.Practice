using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPhaseStateTests
{
    [Test]
    public void RetryRebuildsEveryTimelineAndDropsInFlightCasts()
    {
        var encounter = new DsrEncounter(106);
        foreach (var phase in Enum.GetValues<Phase>())
        {
            encounter.SelectPhase(phase);
            var events = encounter.Timeline.ToArray();
            var original = events.Select(e => (e.At, e.ActionId, e.Group)).ToArray();
            encounter.SetPaused(false);
            encounter.Advance(6);
            if (phase == Phase.P1Knights)
                Assert.That(encounter.CurrentCast("SerAdelphel"), Is.Not.Null);
            foreach (var item in events)
                item.At += 100;

            encounter.Retry();

            Assert.That(encounter.Time, Is.Zero);
            Assert.That(encounter.Paused, Is.True);
            Assert.That(encounter.Casts, Is.Empty);
            Assert.That(encounter.Hazards, Is.Empty);
            Assert.That(encounter.Timeline.Select(e => (e.At, e.ActionId, e.Group)), Is.EqualTo(original));
            Assert.That(encounter.Timeline.Intersect(events), Is.Empty);
        }
    }

    [Test]
    public void OpeningCastAndReleaseShareAnInstanceAfterRetry()
    {
        var encounter = new DsrEncounter(106);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            encounter.SetPaused(false);
            encounter.Advance(9.3f);
            var opening = encounter.Cues.Where(c => c.ActionId == 25300).ToArray();
            var start = opening.Single(c => c.Kind == "CastStart");
            var end = opening.Single(c => c.Kind == "CastEnd");
            Assert.That(start.CastInstanceId, Is.Positive);
            Assert.That(end.CastInstanceId, Is.EqualTo(start.CastInstanceId));
            Assert.That(end.ActorKey, Is.EqualTo(start.ActorKey));
            Assert.That(end.At, Is.EqualTo(start.ReleaseAt).Within(.026f));
            Assert.That(encounter.CurrentCast(start.ActorKey), Is.Null);
            encounter.Retry();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SimultaneousStacksUseAllLiveTargetsBeforeTheFirstResolution(bool reversed)
    {
        var encounter = new DsrEncounter(106);
        encounter.SelectPhase(Phase.P2Thordan);
        for (var i = 0; i < 8; i++)
            encounter.SetPlayerPosition(i, new Vec2(i < 2 ? 0 : i * 2, 0));
        foreach (var target in reversed ? new[] { 1, 0 } : new[] { 0, 1 })
        {
            encounter.Hazards.Add(new Hazard
            {
                Shape = Shape.Stack, ActionId = 25575, TargetSlot = target, Label = $"stack {target}",
                FollowTarget = true, Origin = new Vec2(-12, 0), Radius = 1, RequiredCount = 2, Resolve = .025f
            });
        }
        encounter.SetPaused(false);
        encounter.Advance(.05f);

        var overlaps = encounter.Failures.Where(f => f.Reason.Contains("同时承接多个分摊"));
        Assert.That(overlaps.Select(f => f.Slot), Is.EquivalentTo(new[] { 0, 1, 0, 1 }));
        Assert.That(encounter.Hazards.Take(2).All(h => h.ResolvedHitSlots.SequenceEqual(new[] { 0, 1 })), Is.True);
    }

    [Test]
    public void OneCleansingPoolCannotRemoveTwoDoomsOnTheSameFrame()
    {
        var encounter = new DsrEncounter(106);
        encounter.SelectPhase(Phase.P5Thordan);
        foreach (var slot in new[] { 2, 5 })
        {
            encounter.ObserveStatus(slot, 2976, 1, 5);
            encounter.SetPlayerPosition(slot, default);
        }
        var pool = new Hazard { Shape = Shape.Circle, Label = "净化池", Radius = 1, ReadyAt = .05f, Resolve = 5 };
        encounter.Hazards.Add(pool);
        encounter.SetPaused(false);
        encounter.Advance(.025f);
        Assert.That(pool.Consumed, Is.False);
        encounter.Advance(.1f);
        Assert.That(pool.Consumed && pool.Resolved, Is.True);
        Assert.That(encounter.Party[2].Doom, Is.False);
        Assert.That(encounter.Party[2].StatusExpires.ContainsKey(2976), Is.False);
        Assert.That(encounter.Party[5].Doom, Is.True);
    }

    [Test]
    public void PhaseChangeRebasesAllPartyTimersAgainstTheOldClock()
    {
        var encounter = new DsrEncounter(106);
        encounter.SetPaused(false);
        encounter.Advance(2);
        var member = encounter.Party[1];
        member.MeteorUntil = 3;
        member.MitigationUntil = 4;
        member.InvulnerableUntil = 5;
        member.KnockbackImmuneUntil = 6;
        member.PyreticUntil = 1;
        member.AtonementUntil = 8;
        member.SwapLockedUntil = 9;
        encounter.ObserveStatus(1, 123, 1, 8);
        encounter.ObserveStatus(1, 124, 1, 9);
        encounter.DamageBoss("SerAdelphel", 100);
        encounter.DamageBoss("SerGrinnaux", 100);

        Assert.That(encounter.ContinuePhasePreservingParty(), Is.True);
        Assert.That(encounter.Party[1], Is.SameAs(member));
        Assert.That(new[] { member.MeteorUntil, member.MitigationUntil, member.InvulnerableUntil,
            member.KnockbackImmuneUntil, member.PyreticUntil, member.AtonementUntil, member.SwapLockedUntil,
            member.StatusExpires[123], member.StatusExpires[124] }, Is.EqualTo(new float[] { 1, 2, 3, 4, 0, 6, 7, 8, 9 }));
    }
}
