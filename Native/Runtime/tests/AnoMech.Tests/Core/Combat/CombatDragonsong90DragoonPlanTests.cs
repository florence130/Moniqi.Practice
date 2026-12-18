using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(true,90,22u,90u,true)] [TestCase(false,90,22u,90u,false)]
    [TestCase(true,70,22u,90u,false)] [TestCase(true,80,22u,90u,false)] [TestCase(true,100,22u,90u,false)]
    [TestCase(true,90,34u,90u,false)] [TestCase(true,90,22u,75u,false)]
    public void DsrTalonSubmissionPreservesOtherLevelsAndJobs(bool selected,int level,uint job,uint action,bool expected)
        =>Assert.That(ClientCombatRuntime.DsrDragoonTalonBlocked(selected,level,job,action),Is.EqualTo(expected));

    [TestCase(0,true)] [TestCase(72,true)] [TestCase(90,true)] [TestCase(110,true)]
    [TestCase(43,false)] [TestCase(58,false)] [TestCase(81,false)] [TestCase(87,false)] [TestCase(102,false)]
    public void P1ReturnJumpUsesOnlyReviewedReturnWindows(double time,bool expected)
    {
        Assert.That(ClientCombatRuntime.P1DragoonReturnJump(new(0,0,16),System.Numerics.Vector3.Zero,
            System.Numerics.Vector3.Zero,4,time,out var landing),Is.EqualTo(expected));
        if(expected)Assert.That(landing,Is.EqualTo(new System.Numerics.Vector3(0,0,1)));
    }

    [TestCase(3,0,0)] [TestCase(16,30,30)] [TestCase(16,0,10)]
    public void P1ReturnJumpRejectsMeleeOvershootAndWrongTarget(float start,float destination,float targetPosition)
        =>Assert.That(ClientCombatRuntime.P1DragoonReturnJump(new(0,0,start),new(0,0,destination),new(0,0,targetPosition),4,72,out _),Is.False);

    [TestCase(12f)] [TestCase(14f)] [TestCase(16f)]
    public void P1ReturnJumpCanPassTheContactPointWhenTheActualLandingIsInMelee(float start)
    {
        Assert.That(ClientCombatRuntime.P1DragoonReturnJump(new(0,0,start),new(0,0,4),
            System.Numerics.Vector3.Zero,4,72,out var landing),Is.True);
        Assert.That(landing.Z,Is.EqualTo(start-15).Within(.001));
    }

    private static CombatDragonsong90DragoonPlan P1FixedObservedPlan(CombatJobModelBridge model, Func<bool>? current = null)
    {
        var plan = new CombatDragonsong90DragoonPlan(model, current ?? (() => true));
        model.ActionConfirmed += receipt => plan.ObserveMeleeReceipt(receipt, model.Snapshot.GetProperty("time").GetDouble());
        return plan;
    }

    private CombatJobModelAction? P1FixedDragoonChoice(CombatJobModelBridge model, CombatDragonsong90DragoonPlan plan,
        double pullTime, out CombatDragonsong90DragoonPlan.Entry? entry, bool future = true, bool raidBuff = true,
        bool movementRequired = false)
    {
        CombatDragonsong90DragoonPlan.Entry? selected = null;
        var action = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), a => a.Kind == "ability" || a.Ready && P1LifeFutureGeometry(model, a, target),
            moving: false, movementRequired: movementRequired,
            futureGcdAdmission: future ? a => P1LifeFutureGeometry(model, a, target) : null,
            fixedDragoonPlan: plan, pullTime: pullTime, openingRaidBuffReady: raidBuff, plannedChoice: e => selected = e);
        entry = selected;
        return action;
    }

    [TestCase("P1", true, true, true, 90, 22u, true, true)]
    [TestCase("P1.5", true, true, true, 90, 22u, true, true)]
    [TestCase("P1.5", true, true, true, 90, 22u, false, false)]
    [TestCase("P2", true, true, true, 90, 22u, true, false)]
    [TestCase("P1", true, true, false, 90, 22u, true, false)]
    [TestCase("P1", false, true, true, 90, 22u, true, false)]
    [TestCase("P1", true, false, true, 90, 22u, true, false)]
    [TestCase("P1", true, true, true, 70, 22u, true, false)]
    [TestCase("P1", true, true, true, 80, 22u, true, false)]
    [TestCase("P1", true, true, true, 100, 22u, true, false)]
    [TestCase("P1", true, true, true, 90, 25u, true, false)]
    public void P1FixedDragoonScopeRequiresActualPullAndSelectedEnabledOriginalSource(string phase, bool selected,
        bool owned, bool enabled, int level, uint job, bool actualPull, bool expected)
        => Assert.That(ClientCombatRuntime.FixedDragoonScope(phase, selected, owned, enabled, level, job,
            actualPull ? 150f : null), Is.EqualTo(expected));

    [Test]
    public void P1FixedDragoonOpeningNeverStealsAReadyGcdOrSubmitsAnUnscheduledGenericAbility()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        var before = model.Snapshot.GetRawText();
        Assert.That(P1FixedDragoonChoice(model, plan, 0, out var entry)?.Key, Is.EqualTo("TRUE_THRUST"));
        Assert.That(entry, Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        P1LifeInput(model, "TRUE_THRUST", 900);
        model.Advance(.8, false);
        Assert.That(P1FixedDragoonChoice(model, plan, .8, out entry), Is.Null);
        Assert.That(entry, Is.Null);
        Assert.That(model.Actions(85).Single(a => a.Key == "LANCE_CHARGE").Ready, Is.True,
            "The original ability is available, but its fixed opportunity has not begun.");
    }

    [TestCase(false)] [TestCase(true)]
    public void P1FixedLifeSurgeUsesFutureComboGeometryWhileCurrentNativeGcdReadinessIsFalse(bool future)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        Assert.That(model.Actions(25771).Single(a => a.Key == "HEAVENS_THRUST").Ready, Is.False);
        var before = model.Snapshot.GetRawText();
        var entry = plan.Entries.Single(e => e.Step.Id == "life_surge-1");
        var chosen = plan.Eligible(entry, 9, target, id => P1Metadata(model, id), a => a.Kind == "ability" || a.Ready,
            null, future ? a => P1LifeFutureGeometry(model, a, target) : null, false, true);
        Assert.That(chosen?.Key, Is.EqualTo(future ? "LIFE_SURGE" : null));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void P1LifeSurgeRetainsAnUnusedChargeOpportunityAfterReferenceDrift()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var before = model.Snapshot.GetRawText();
        var first = plan.Entries.Single(e => e.Step.Id == "life_surge-1");
        var chosen = plan.Choose(17.2, target, id => P1Metadata(model, id), a => true,
            a => a.Kind == "ability" && a.Key != "LIFE_SURGE", a => P1LifeFutureGeometry(model, a, target), false, true, out var entry);
        Assert.That(chosen?.Key, Is.EqualTo("LIFE_SURGE"));
        Assert.That(entry, Is.SameAs(first), "A delayed high-potency combo must retain the oldest unused charge opportunity.");
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(plan.Eligible(first, 17.3, target, id => P1Metadata(model, id), a => true,
            null, a => false, false, true), Is.Null, "Never spend a charge without a reachable combo.");
        plan.Refresh(152);
        Assert.That(first.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Missed));
    }

    [Test]
    public void P1BurstEnablerPrecedesLifeSurgeWhenTheyCompeteForTheSameWeave()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        PrepareP1LifeNext(model, "DRAKESBANE");
        Assert.That(plan.Choose(9, target, id => P1Metadata(model, id), a => true, null,
            a => P1LifeFutureGeometry(model, a, target), false, true, out _)?.Key, Is.EqualTo("LANCE_CHARGE"));
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(2));
    }

    [Test]
    public void P1FixedPlanNativeRejectionConsumesNoSuccessfulCommandAndCannotReplayTheSameSlot()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        var plan = P1FixedObservedPlan(model);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var entry = plan.Entries.Single(e => e.Step.Id == "life_surge-1");
        Assert.That(plan.Reserve(entry, 9), Is.True);
        observed.FailConfirm = true;
        var sequence = P1LifeInput(model, "LIFE_SURGE", 910, complete: false);
        var accepted = model.CompleteInput(sequence);
        plan.Submitted(entry, sequence, accepted, () => model.HasConfirmedPlannedInput(sequence), () => model.Faulted);
        plan.Refresh(9.1);
        Assert.That(accepted, Is.False);
        Assert.That(entry.State, Is.Not.EqualTo(CombatDragonsong90DragoonPlan.State.CommandConfirmed));
        Assert.That(plan.Reserve(entry, 9.2), Is.False);
        Assert.That(model.HasConfirmedPlannedInput(sequence), Is.False);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(observed.Emitted.Count(e => e.ActionId == 83 && e.SourceSequence == 910), Is.EqualTo(1));
    }

    [TestCase("run")][TestCase("source-life")][TestCase("clock-rewind")]
    public void P1FixedPlanInvalidatesUnsubmittedAndPendingSlotsWithoutGrantingOrRefunding(string reason)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var life = ActionActorSnapshot.Capture(game.Player!)!;
        var currentRun = true;
        var plan = P1FixedObservedPlan(model, () => currentRun && life.IsCurrent);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var entry = plan.Entries.Single(e => e.Step.Id == "life_surge-1");
        Assert.That(plan.Reserve(entry, 9), Is.True);
        var priorStates = plan.Entries.ToDictionary(e => e.Step.Id, e => e.State);
        if (reason == "run") currentRun = false;
        if (reason == "source-life") game.Player!.Die(0, "Fixed plan lifecycle fixture");
        plan.Refresh(reason == "clock-rewind" ? 8 : 9.1);
        Assert.That(entry.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Invalidated));
        foreach (var slot in plan.Entries)
            Assert.That(slot.State, Is.EqualTo(priorStates[slot.Step.Id] is CombatDragonsong90DragoonPlan.State.Planned or CombatDragonsong90DragoonPlan.State.Pending
                ? CombatDragonsong90DragoonPlan.State.Invalidated : priorStates[slot.Step.Id]), slot.Step.Id);
        Assert.That(model.Resource("LIFE_SURGE"), Is.Zero);
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(2));
    }

    [Test]
    public void P1FixedPlanPreservesOriginalChargesAcrossANaturalPhaseBoundaryAndSkipsExpiredWindows()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        var entry = plan.Entries.Single(e => e.Step.Id == "life_surge-1");
        Assert.That(plan.Reserve(entry, 9), Is.True);
        var sequence = P1LifeInput(model, "LIFE_SURGE", 920);
        plan.Submitted(entry, sequence, true, () => model.HasConfirmedPlannedInput(sequence), () => model.Faulted);
        plan.Refresh(9.1);
        Assert.That(entry.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.CommandConfirmed));
        var state = model.Snapshot.GetRawText();
        Assert.That(ClientCombatRuntime.FixedDragoonScope("P1.5", true, true, true, 90, 22, 100), Is.True);
        plan.Refresh(124);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(state), "Changing phase/plan clock cannot change original cooldowns or resources.");
        Assert.That(entry.SourceSequence, Is.EqualTo(sequence));
        Assert.That(plan.Entries.Single(e => e.Step.Id == "life_surge-2").State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Planned));
        Assert.That(plan.Entries.Single(e => e.Step.Id == "life_surge-4").State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Planned));
    }

    [TestCase("STARDIVER", 52.4, true)] [TestCase("DRAGONFIRE_DIVE", 69.9, true)]
    [TestCase("HIGH_JUMP", 70, false)] [TestCase("STARDIVER", 81.2, true)]
    [TestCase("STARDIVER", 85.9, true)] [TestCase("STARDIVER", 88.62, true)]
    [TestCase("STARDIVER", 89, false)] [TestCase("LANCE_CHARGE", 85.9, false)]
    [TestCase("GEIRSKOGUL", 85.9, false)] [TestCase("NASTROND", 85.9, false)]
    public void P1RecoveryDoesNotGapCloseOutOfKnockbackAndSpread(string key, double time, bool expected)
        => Assert.That(ClientCombatRuntime.P1DragoonJumpDisplacesRequiredPosition(key, time), Is.EqualTo(expected));

    [TestCase(0f, false)] [TestCase(.4f, false)] [TestCase(.6f, true)]
    public void P1RecoveryJumpTravelUsesRemainingDistance(float distance, bool expected)
    {
        var player = game.Player!;
        var previous = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        try
        {
            player.MoveTo(player.Position + new System.Numerics.Vector3(distance, 0, 0));
            Assert.That(ClientCombatRuntime.PlayerMustTravel(player), Is.EqualTo(expected));
        }
        finally { player.StopMoving(); DebugBotControl.Enabled = previous; }
    }

    [TestCase(66, 15, false)] [TestCase(68, 2, true)] [TestCase(68, 15, false)] [TestCase(68, 40, false)]
    public void P1RecoveryMinuteLanceRequiresReachableMeleeDamage(double time, float distance, bool expected)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        P1LifeInput(model, "TRUE_THRUST", 980);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DISEMBOWEL", 981); model.Advance(1.70, false);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "CHAOTIC_SPRING", 982); model.Advance(.8, false);
        game.Player!.SetPosition(enemy.Position + new System.Numerics.Vector3(distance, 0, 0));
        var entry = plan.Entries.Single(e => e.Step.Id == "lance_charge-2");
        var before = model.Snapshot.GetRawText();
        var action = plan.Eligible(entry, time, target, id => P1Metadata(model, id), a => true,
            null, a => P1LifeFutureGeometry(model, a, target), true, false);
        Assert.That(action?.Key, Is.EqualTo(expected ? "LANCE_CHARGE" : null));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void P1RecoveryConfirmationDeadlineStartsAtActualLateSubmission()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        P1LifeInput(model, "TRUE_THRUST", 990); model.Advance(.8, false);
        var entry = plan.Entries.Single(e => e.Step.Id == "lance_charge-1");
        Assert.That(plan.Reserve(entry, 20), Is.True);
        var origin = P1LifeInput(model, "LANCE_CHARGE", 991, complete: false);
        plan.Submitted(entry, origin, true, () => model.HasConfirmedPlannedInput(origin), () => model.Faulted);
        plan.Refresh(20.1);
        Assert.That(entry.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Pending));
        Assert.That(model.CompleteInput(origin), Is.True);
        plan.Refresh(20.2);
        Assert.That(entry.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.CommandConfirmed));
        Assert.That(plan.Reserve(entry, 20.3), Is.False);
    }

    [Test]
    public void P1RecoveryKeepsMissedBurstAvailableAtCoarseCadenceWithoutReplayingCommands()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        var inputs = new List<P1RotationInput>();
        ushort sequence = 2000;
        while (model.Snapshot.GetProperty("time").GetDouble() < 124)
        {
            var now = model.Snapshot.GetProperty("time").GetDouble();
            var remaining = P1OriginalGcdRemaining(model);
            var action = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90,
                model, target, id => P1Metadata(model, id),
                a => a.Kind == "ability" ? now >= 20 && (now < 64 || now >= 76) : a.Ready && P1LifeFutureGeometry(model, a, target),
                movementRequired: now < 20 || now >= 64 && now < 76,
                futureGcdAdmission: a => P1LifeFutureGeometry(model, a, target),
                fixedDragoonPlan: plan, pullTime: now, openingRaidBuffReady: false,
                plannedChoice: entry =>
                {
                    Assert.That(plan.Reserve(entry, now), Is.True);
                    var origin = P1LifeInput(model, entry.Step.Key, sequence++);
                    plan.Submitted(entry, origin, true, () => model.HasConfirmedPlannedInput(origin), () => model.Faulted);
                });
            if (action != null)
            {
                inputs.Add(new(now, action.Key, action.ActionId, action.Kind, remaining, sequence));
                if (action.Kind != "ability") P1LifeInput(model, action.Key, sequence++);
                else Assert.That(CombatDragonsong90DragoonPlan.FitsPlannedWeave(action.Key, remaining), Is.True);
            }
            model.Advance(.125, false);
        }
        plan.Refresh(124);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(inputs));
        Assert.That(model.Faulted, Is.False, model.Failure);
        foreach (var key in new[] { "LANCE_CHARGE", "GEIRSKOGUL" })
        {
            var uses = inputs.Where(i => i.Key == key).ToArray();
            Assert.That(uses.Length, Is.EqualTo(2), key);
            Assert.That(uses[1].At - uses[0].At, Is.InRange(60, 65), key);
        }
        Assert.That(inputs.Count(i => i.Key == "DRAGONFIRE_DIVE"), Is.EqualTo(1));
        Assert.That(inputs.Count(i => i.Kind != "ability"), Is.GreaterThanOrEqualTo(48));
        Assert.That(plan.Entries.Where(e => e.State == CombatDragonsong90DragoonPlan.State.CommandConfirmed)
            .All(e => e.SourceSequence != null && model.HasConfirmedPlannedInput(e.SourceSequence)), Is.True);
    }

    [Test]
    public void P1FixedOriginalLongTracePreservesGcdCadenceAndReceiptsThroughTheTwoMinuteCycle()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        var plan = P1FixedObservedPlan(model);
        var inputs = new List<P1RotationInput>();
        var consumers = new List<(double At, string Weapon)>();
        ushort sequence = 1000;
        double due = 0;
        var litany = false;
        while (model.Snapshot.GetProperty("time").GetDouble() < 152)
        {
            var now = model.Snapshot.GetProperty("time").GetDouble();
            var remaining = P1OriginalGcdRemaining(model);
            if (!litany && now >= 6 && remaining >= .75 && model.Actions(3557).Single(a => a.Key == "BATTLE_LITANY") is { Ready: true })
            {
                P1LifeInput(model, "BATTLE_LITANY", sequence++); litany = true;
            }
            else
            {
                var action = P1FixedDragoonChoice(model, plan, now, out var entry,
                    raidBuff: model.Resource("BATTLE_LITANY") > 0);
                if (action != null)
                {
                    var consumes = action.Kind != "ability" && model.Resource("LIFE_SURGE") > 0;
                    inputs.Add(new(now, action.Key, action.ActionId, action.Kind, remaining, sequence));
                    if (action.Kind != "ability") Assert.That(now, Is.InRange(due - .00001, due + .05001));
                    if (entry != null) Assert.That(plan.Reserve(entry, now), Is.True);
                    var origin = P1LifeInput(model, action.Key, sequence++);
                    if (entry != null) plan.Submitted(entry, origin, true, () => model.HasConfirmedPlannedInput(origin), () => model.Faulted);
                    if (consumes)
                    {
                        Assert.That(action.Key, Is.EqualTo("HEAVENS_THRUST").Or.EqualTo("DRAKESBANE"));
                        consumers.Add((now, action.Key));
                    }
                    if (action.Kind != "ability") due = now + P1OriginalGcdRemaining(model);
                    else if (action.Key == "STARDIVER")
                    {
                        Assert.That(Math.Max(0, now + 1.5 - due), Is.LessThanOrEqualTo(.30001));
                        due = Math.Max(due, now + 1.5);
                    }
                }
            }
            model.Advance(.05, false);
        }
        model.Advance(3, false); plan.Refresh(155);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Inputs = inputs, Consumers = consumers.Select(c => new { c.At, c.Weapon }),
            Plan = plan.Entries.Select(e => new { e.Step.Id, State = e.State.ToString(), e.SourceSequence, e.SubmittedAt, e.ConfirmedAt, e.Reason, e.LastSlot }) }));
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(inputs.Count(i => i.Kind != "ability"), Is.GreaterThanOrEqualTo(60));
        Assert.That(consumers.Count, Is.EqualTo(5));
        Assert.That(consumers.Any(c => c.At > 120), Is.True, "Original charges and valid consumers continue into the two-minute intent group.");
        Assert.That(plan.Entries.Where(e => e.State == CombatDragonsong90DragoonPlan.State.CommandConfirmed)
            .All(e => e.SourceSequence != null && model.HasConfirmedPlannedInput(e.SourceSequence)), Is.True);
        foreach (var id in new[] { "lance_charge-1", "lance_charge-2", "lance_charge-3", "geirskogul-1", "geirskogul-2", "geirskogul-3",
            "life_surge-1", "life_surge-2", "life_surge-3", "life_surge-4", "life_surge-5" })
            Assert.That(plan.Entries.Single(e => e.Step.Id == id).State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.CommandConfirmed), id);
    }

    [TestCase(false)][TestCase(true)]
    public void P1FixedOpeningNeverSpendsLanceDuringRangedFillersOrBeforePowerSurge(bool distant)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        if (distant) game.Player!.SetPosition(enemy.Position + new System.Numerics.Vector3(15, 0, 0));
        P1LifeInput(model, distant ? "PIERCING_TALON" : "TRUE_THRUST", 930);
        model.Advance(.8, false);
        var entry = plan.Entries.Single(e => e.Step.Id == "lance_charge-1");
        var before = model.Snapshot.GetRawText();
        var chosen = plan.Eligible(entry, 4, target, id => P1Metadata(model, id), a => true,
            null, a => P1LifeFutureGeometry(model, a, target), false, true);
        Assert.That(chosen, Is.Null);
        Assert.That(model.Resource("POWER_SURGE"), Is.Zero);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(P1FixedDragoonChoice(model, plan, 4.5, out _)?.Key, Is.EqualTo(distant ? null : "DISEMBOWEL"),
            "The fixed burst window must never idle a usable original GCD.");
        if (distant)
        {
            plan.Refresh(7);
            Assert.That(plan.FirstMeleeInputAt, Is.Null);
            Assert.That(entry.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.Planned));
            Assert.That(entry.Reason, Does.Contain("Awaiting first original melee"));
        }
        else
        {
            P1LifeInput(model, "DISEMBOWEL", 931); model.Advance(1.70, false);
            Assert.That(model.Resource("POWER_SURGE"), Is.GreaterThan(0));
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
            P1LifeInput(model, "CHAOTIC_SPRING", 932); model.Advance(.8, false);
            Assert.That(plan.Eligible(entry, model.Snapshot.GetProperty("time").GetDouble(), target, id => P1Metadata(model, id), a => true,
                null, a => P1LifeFutureGeometry(model, a, target), false, true)?.Key, Is.EqualTo("LANCE_CHARGE"));
        }
    }

    [Test]
    public void P1FixedReferenceExhaustionReturnsToOriginalLegalWeavesWithoutReplayingMissedSlots()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        var plan = P1FixedObservedPlan(model);
        P1LifeInput(model, "TRUE_THRUST", 940);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DISEMBOWEL", 941); model.Advance(1.70, false);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "CHAOTIC_SPRING", 943); model.Advance(.8, false);
        var chosen = P1FixedDragoonChoice(model, plan, 152, out var entry);
        Assert.That(plan.ReferenceEnded(152), Is.True);
        Assert.That(chosen?.Key, Is.EqualTo("LANCE_CHARGE"));
        Assert.That(entry, Is.Null);
        Assert.That(plan.Entries.All(e => e.State == CombatDragonsong90DragoonPlan.State.Missed), Is.True);
        var origin = P1LifeInput(model, chosen!.Key, 942);
        Assert.That(model.HasConfirmedPlannedInput(origin), Is.True);
        plan.Refresh(152.1);
        Assert.That(plan.Entries.All(e => e.State == CombatDragonsong90DragoonPlan.State.Missed && e.SourceSequence == null), Is.True,
            "An ordinary later native command cannot be relabeled as a successful earlier planned slot.");
        Assert.That(P1OriginalInputLock(model), Is.EqualTo(.7).Within(.00001));
    }

    [Test]
    public void P1FixedLateMeleeReceiptOffsetsTheWholeTableOnceAndWaitsForOriginalPowerSurge()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        model.Advance(.982, false);
        P1LifeInput(model, "PIERCING_TALON", 950);
        model.Advance(3.554 - model.Snapshot.GetProperty("time").GetDouble(), false);
        plan.Refresh(3.554);
        Assert.That(plan.FirstMeleeInputAt, Is.Null, "A real ranged filler must not anchor the melee reference.");
        var first = P1LifeInput(model, "TRUE_THRUST", 951);
        model.Advance(.8, false);
        plan.Refresh(model.Snapshot.GetProperty("time").GetDouble());
        Assert.That(plan.FirstMeleeInputAt, Is.EqualTo(3.554).Within(.00001));
        Assert.That(plan.FirstMeleeSourceSequence, Is.EqualTo(first));
        var lance = plan.Entries.Single(e => e.Step.Id == "lance_charge-1");
        Assert.That(plan.Eligible(lance, 7, target, id => P1Metadata(model, id), a => true, null,
            a => P1LifeFutureGeometry(model, a, target), false, true), Is.Null);
        Assert.That(model.Resource("POWER_SURGE"), Is.Zero);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DISEMBOWEL", 952);
        model.Advance(1.70, false);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "CHAOTIC_SPRING", 954); model.Advance(.8, false);
        var now = model.Snapshot.GetProperty("time").GetDouble();
        var chosen = P1FixedDragoonChoice(model, plan, now, out var entry);
        Assert.That(model.Resource("POWER_SURGE"), Is.GreaterThan(0));
        Assert.That(chosen?.Key, Is.EqualTo("LANCE_CHARGE"));
        Assert.That(entry, Is.SameAs(lance));
        Assert.That(plan.FirstMeleeInputAt, Is.EqualTo(3.554).Within(.00001));
        Assert.That(plan.PlanTime(130), Is.EqualTo(126.446).Within(.00001),
            "The same one-time entry offset carries to 120s; no phase or individual-skill rebase is allowed.");
        Assert.That(plan.Reserve(lance, now), Is.True);
        var sequence = P1LifeInput(model, chosen!.Key, 953);
        plan.Submitted(lance, sequence, true, () => model.HasConfirmedPlannedInput(sequence), () => model.Faulted);
        plan.Refresh(now);
        Assert.That(lance.State, Is.EqualTo(CombatDragonsong90DragoonPlan.State.CommandConfirmed));
        Assert.That(lance.SubmittedAt, Is.EqualTo(now), "Telemetry keeps actual pull time rather than relabeling it as the reference clock.");
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(P1FixedDragoonChoice(model, plan, model.Snapshot.GetProperty("time").GetDouble(), out _)?.Key,
            Is.EqualTo("WHEELING_THRUST"));
    }

    [Test]
    public void P1FixedFirstMeleeAnchorRequiresMatchingOriginalReceiptAndDoesNotChangeAfterAnotherGcd()
    {
        var observed = new ObserveTransport(transport);
        var model = P1LifeSurgeModel(observed);
        var plan = P1FixedObservedPlan(model);
        var sequence = P1LifeInput(model, "TRUE_THRUST", 960, complete: false);
        plan.Refresh(0);
        Assert.That(plan.FirstMeleeInputAt, Is.Null);
        Assert.That(model.HasConfirmedPlannedInput(sequence), Is.False);
        Assert.That(model.CompleteInput(sequence), Is.True);
        model.Advance(.8, false); plan.Refresh(.8);
        Assert.That(plan.FirstMeleeSourceSequence, Is.EqualTo(sequence));
        Assert.That(plan.FirstMeleeInputAt, Is.EqualTo(0).Within(.00001));
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DISEMBOWEL", 961);
        model.Advance(1.70, false); plan.Refresh(model.Snapshot.GetProperty("time").GetDouble());
        Assert.That(plan.FirstMeleeInputAt, Is.EqualTo(0).Within(.00001));
        Assert.That(plan.FirstMeleeSourceSequence, Is.EqualTo(sequence));
    }

    [TestCase(false)] [TestCase(true)]
    public void P1FixedStardiverBoundsItsClipToThreeTenthsAndPreservesRequiredTravel(bool moving)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        P1LifeInput(model, "TRUE_THRUST", 970);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "DISEMBOWEL", 971); model.Advance(1.70, false);
        P1LifeInput(model, "LANCE_CHARGE", 972); model.Advance(.701, false);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "CHAOTIC_SPRING", 973); model.Advance(.701, false);
        P1LifeInput(model, "GEIRSKOGUL", 974); model.Advance(.701, false);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        P1LifeInput(model, "WHEELING_THRUST", 975); model.Advance(.701, false);
        var entry = plan.Entries.Single(e => e.Step.Id == "stardiver-1");
        var before = model.Snapshot.GetRawText();
        if (!moving)
            Assert.That(plan.Choose(10, target, id => P1Metadata(model, id), a => true, null,
                a => P1LifeFutureGeometry(model, a, target), false, true, out _)?.Key, Is.EqualTo("HIGH_JUMP"),
                "Start the thirty-second jump cooldown before consuming the longer burst lock.");
        Assert.That(model.Resource("LIFE_OF_THE_DRAGON"), Is.GreaterThan(0));
        Assert.That(plan.Eligible(entry, 10, target, id => P1Metadata(model, id), a => true, null,
            a => P1LifeFutureGeometry(model, a, target), moving, true)?.Key, Is.EqualTo(moving ? null : "STARDIVER"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        model.Advance(.3, false);
        Assert.That(P1OriginalGcdRemaining(model), Is.LessThan(1.55));
        Assert.That(plan.Eligible(entry, 10.3, target, id => P1Metadata(model, id), a => true, null,
            a => P1LifeFutureGeometry(model, a, target), false, true)?.Key, Is.EqualTo("STARDIVER"));
        Assert.That(CombatDragonsong90DragoonPlan.FitsPlannedWeave("STARDIVER", 1.19), Is.False);
        Assert.That(CombatDragonsong90DragoonPlan.FitsPlannedWeave("STARDIVER", 0), Is.False);
        P1LifeInput(model, "STARDIVER", 977);
        model.Advance(1.0, false);
        Assert.That(model.Actions(75).Single(a => a.Key == "TRUE_THRUST").Ready, Is.False);
        model.Advance(.51, false);
        Assert.That(model.Actions(75).Single(a => a.Key == "TRUE_THRUST").Ready, Is.True);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void P1FixedPersonalFallbackCannotStealThePartyBattleLitanyOwner()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        var plan = P1FixedObservedPlan(model);
        P1LifeInput(model, "TRUE_THRUST", 980); model.Advance(.8, false);
        var before = model.Snapshot.GetRawText();
        var selected = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), a => true, held: a => a.Kind == "ability" && a.Key != "BATTLE_LITANY",
            futureGcdAdmission: a => P1LifeFutureGeometry(model, a, target), fixedDragoonPlan: plan, pullTime: 152);
        Assert.That(model.Actions(3557).Single(a => a.Key == "BATTLE_LITANY").Ready, Is.True);
        Assert.That(selected, Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}
