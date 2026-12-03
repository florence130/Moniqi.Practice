using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private DsrNpcCastPlan? PrepareP1OffensivePath()
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        object?[] args = [source, boss, preset, null];
        var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModel", Private)!.Invoke(runtime, args)!;
        Assert.That(accepted, Is.EqualTo(args[3] != null));
        return (DsrNpcCastPlan?)args[3];
    }
    private void P1OriginalInput(string key, string sequence, double elapsed)
    {
        owned.TryBind(boss, out var target);
        var action = bridge.Actions().Single(a => a.Key == key);
        Assert.That(action.Ready && action.ComboReady, Is.True, action.Availability.GetRawText());
        Assert.That(bridge.Press(key, sequence, [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput(sequence), Is.True);
        AdvanceP6Pet(elapsed);
    }

    [TestCase(false)][TestCase(true)]
    public void P1NpcLucidNeverPreemptsAnOriginalUsableReadyOffensiveGcd(bool supportPath)
    {
        StartP1Source("WHM");
        PreparePreflightLucidMana();
        SetP6Clock(0);
        source.SetPosition(boss.Position + new Vector3(0, 0, 2));
        var before = bridge.Snapshot.GetRawText();
        Assert.That(bridge.Resource("MANA"), Is.InRange(400, 5999));
        Assert.That(bridge.Actions(7562).Single(a => a.Key == "LUCID_DREAMING").Ready, Is.True);
        if (supportPath) Assert.That(ReadPreflightSupport(), Is.Null, "The selected healthy healer leaves the ready GCD for its reference opener.");
        var cast = PrepareP1OffensivePath();
        Assert.That(cast, Is.Not.Null);
        Assert.That(bridge.Resource("BLOOD_LILY"), Is.EqualTo(3));
        Assert.That(cast!.ActionId, Is.EqualTo(25859), "The selected reference opener starts Glare and retains Misery for its scheduled slot.");
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        runtime.CancelPrepared(source, cast);
        Assert.That(bridge.Actions(7562).Single(a => a.Key == "LUCID_DREAMING").Ready, Is.True);
    }

    [TestCase(false)][TestCase(true)]
    public void P1NpcTrueNorthUsesEarlierWeaveAndNeverReplacesTheReadyPositional(bool readyGcd)
    {
        StartP1Source("DRG");
        source.SetPosition(boss.Position + new Vector3(0, 0, 2));
        boss.SetRotation(0);
        P1OriginalInput("TRUE_THRUST", "p1-north-true", 2.5);
        P1OriginalInput("DISEMBOWEL", "p1-north-dis", readyGcd ? 2.5 : .8);
        SetP6Clock(0);
        Assert.That(bridge.Resource("DRG_CHAOS_COMBO_TRACKER"), Is.EqualTo(2));
        Assert.That(bridge.Resource("TRUE_NORTH"), Is.Zero);
        var snapshot = bridge.Snapshot.GetRawText();
        var cast = PrepareP1OffensivePath();
        Assert.That(cast?.ActionId, Is.EqualTo(readyGcd ? 25772u : 7546u));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(snapshot));
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, cast!), Is.True);
        Assert.That(resolver.ResolvePrepared(game.World, source, boss, preset!, Guid.NewGuid(), cast!), Is.True);
        var originalLock = bridge.Actions(3).Single(a => a.Key == "SPRINT").Availability.GetProperty("timeTillAvailable").GetDouble();
        Assert.That(originalLock, Is.EqualTo(.7).Within(.00001));
        if (readyGcd) AdvanceP6Pet(.5);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == cast!.ActionId), Is.True);
        if (!readyGcd)
        {
            var remaining = CombatDragonsongP1Offense.GcdRemaining(bridge);
            Assert.That(remaining, Is.GreaterThan(originalLock));
            AdvanceP6Pet(remaining + .01);
            var next = PrepareP1OffensivePath();
            Assert.That(next?.ActionId, Is.EqualTo(25772));
            runtime.CancelPrepared(source, next!);
        }
    }

    [TestCase(.8, true)][TestCase(2.2, false)]
    public void P1NpcLucidWeavesOnlyWhileItsFullOriginalLockFits(double elapsed, bool fits)
    {
        StartP1Source("WHM");
        PreparePreflightLucidMana();
        source.SetPosition(boss.Position + new Vector3(0, 0, 2));
        P1OriginalInput("DIA", "p1-lucid-dia", elapsed);
        SetP6Clock(5.5f);
        var remaining = CombatDragonsongP1Offense.GcdRemaining(bridge);
        Assert.That(remaining >= .71, Is.EqualTo(fits));
        var support = ReadPreflightSupport();
        if (!fits)
        {
            Assert.That(support, Is.Null, "Scheduled Lucid cannot clip the next offensive GCD.");
            Assert.That(bridge.Actions(7562).Single(a => a.Key == "LUCID_DREAMING").Ready, Is.True);
            return;
        }
        Assert.That(support?.Cast.ActionId, Is.EqualTo(7562));
        Assert.That(BeginP6Support(support!), Is.True);
        Assert.That(ReleaseP6Support(support!), Is.True);
        Assert.That(bridge.Actions(3).Single(a => a.Key == "SPRINT").Availability.GetProperty("timeTillAvailable").GetDouble(), Is.EqualTo(.7).Within(.00001));
        Assert.That(bridge.Actions(7562).Single(a => a.Key == "LUCID_DREAMING").Ready, Is.False);
        Assert.That(bridge.Resource("BLOOD_LILY"), Is.EqualTo(3));
    }
}
