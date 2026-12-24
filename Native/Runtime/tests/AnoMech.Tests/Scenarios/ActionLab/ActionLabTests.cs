using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.ActionLab;
using AnoMech.Windows;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ActionLabTests
{
    internal sealed class Arena(byte job = 22, byte level = 100) : ActionLabHost(job, level)
    {
        internal void Until(Func<bool> check, int frames = 200)
        {
            for (int i = 0; i < frames && !check(); i++) Frames(1);
            Assert.That(check(), Is.True, $"t={Game.Events.Elapsed:F2}, state={Game.Status}, {Game.ActiveScenario?.Name}");
        }
        internal ControlOutcome Execute(string action, string phase = "")
        {
            ControlOutcome? result = null;
            Controls.BeginFromPanel(new ControlCommand { action = action, dutyId = ActionLabDuty.Id, phaseId = phase, seed = 1 },
                done => result = done);
            Until(() => result != null, 90);
            return result!;
        }
        internal void Begin(string mode = ActionLabDuty.Drill)
        {
            if (Game.Zone == null)
            {
                var entered = Execute("enter", mode);
                Assert.That(entered.Succeeded, Is.True, entered.Message);
            }
            var started = Execute("start", mode);
            Assert.That(started.Succeeded, Is.True, started.Message);
            Assert.That(Run.Ready, Is.True);
            Assert.That(Game.Opening, Is.Null);
            Assert.That(Game.PartyCombat, Is.TypeOf<SoloCombat100>());
            Assert.That(Game.World.Party.AllMembers().Count(), Is.EqualTo(1));
            Assert.That(Game.GodMode, Is.False);
        }
        internal void Press(ActionButton button) =>
            Assert.That(Run.Press(button), Is.EqualTo(ActionResponse.Started), $"{button} t={Run.Now} {Run.Note}");
        internal void WaitFor(ActionButton button) => Until(() => Run.Kit.Cooldown(button, Run.Now) <= 0 &&
            Run.Kit.Recovery(Run.Now) <= 0 && !Player.IsForcedMoving, 1600);
        internal LabWarning FirstWarning()
        {
            Press(ActionButton.Light);
            Until(() => Run.Opponents[0].Warning != null);
            var warning = Run.Opponents[0].Warning!;
            Assert.That(warning.Showing(Run.Now), Is.True);
            Assert.That(warning.Area.Covers(Player.Position), Is.True);
            Until(() => warning.End - Run.Now <= .16f);
            return warning;
        }
    }

    [Test]
    public void RegistryProvidesFourModesAndRejectsWrongLevelOrChangedSheet()
    {
        using var arena = new Arena(level: 90);
        Assert.That(arena.Duty.Describe().phases.Select(p => p.id), Is.EqualTo(new[] { "drill", "duel", "crossfire", "rogue" }));
        Assert.That(arena.Execute("enter").Succeeded, Is.False);
        Assert.That(arena.Game.Zone, Is.Null);
        arena.Fake.BattleCharas.Player.Level = 100;
        arena.Fake.BattleCharas.Player.ClassJob = 1;
        Assert.That(arena.Execute("enter").Succeeded, Is.False);
        arena.Fake.BattleCharas.Player.ClassJob = 22;
        var sheets = (DataminingGameData)Natives.Data;
        sheets.ActionOverrides[LabOpponent.Line] = sheets.Action(LabOpponent.Line)! with { XAxisModifier = 7 };
        Assert.That(arena.Execute("enter").Succeeded, Is.False);
        Assert.That(arena.Game.Zone, Is.Null);
        sheets.ActionOverrides.Clear();
        arena.Begin();
        Assert.Throws<InvalidOperationException>(() => arena.Execute("start", "unknown"));
        Assert.Throws<InvalidOperationException>(() => arena.Execute("setPracticeJob"));
        Assert.Throws<InvalidOperationException>(() => arena.Execute("setNpc"));
        Assert.That(arena.Run.Ready, Is.True);
    }

    [Test]
    public void SpawnReadinessMissMultiHitAndPveIsolation()
    {
        using var a = new Arena();
        a.Fake.BattleCharas.PacketSpawnFrames = (5, 5);
        a.Begin();
        var run = a.Run;
        var player = a.Player;
        Assert.That(run.DamageTargets.Count, Is.EqualTo(3));
        a.Frames(90);
        Assert.That(run.Duration, Is.Zero);
        Assert.That(run.PartyEngaged, Is.False);
        run.Aim = LabAim.Facing;
        player.SetPosition(new Placement(new(0, 0, 4), 0));
        a.Press(ActionButton.Heavy);
        player.SetPosition(new Placement(player.Position, MathF.PI));
        a.Frames(19);
        Assert.That(run.Attacks, Is.EqualTo(1));
        Assert.That(run.Landed, Is.Zero, "Heading freezes on startup");
        Assert.That(run.PartyEngaged, Is.False);
        Assert.That(run.Press(ActionButton.Heavy), Is.EqualTo(ActionResponse.Spent));
        a.WaitFor(ActionButton.Heavy);
        a.Press(ActionButton.Heavy);
        a.Frames(20);
        Assert.That(run.Landed, Is.EqualTo(1));
        Assert.That(run.DamageTargets.Count(e => e.Health < e.MaxHealth), Is.EqualTo(2));
        Assert.That(run.ActionDamage, Is.EqualTo(run.DamageTargets.Sum(e => (long)e.MaxHealth - e.Health)));
        Assert.That(a.Meter.Capture(run.Now).rows.Single().damage, Is.EqualTo(run.ActionDamage));
        var dummy = run.DamageTargets[0];
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, dummy.GameObjectId.Id, SourceSequence: 1);
        Assert.That(a.Runtime.OwnsAction(input), Is.False);
        Assert.That(run.OfferAction(75), Is.False);
        Assert.That(run.OfferAction(run.Slot(0).Action), Is.True);
        a.Frames(10);
        Assert.That(run.Landed, Is.EqualTo(2));
        Assert.That(a.Runtime.Capture().profileScope, Does.Contain("735"));
        Assert.That(a.Meter.Capture(run.Now).rows.Single().damage, Is.EqualTo(run.ActionDamage));
        Assert.That(run.State, Is.EqualTo(LabState.Fighting));
        Assert.That(a.Execute("reset").Succeeded, Is.True);
        Assert.That(a.Game.CaptureLastRun()!.logs.Any(l => l.action == Natives.Data.ActionName(29491)), Is.True);
        Assert.That(run.State, Is.EqualTo(LabState.Closed));
        Assert.That(a.Game.PartyCombat, Is.Null);
        Assert.That(a.Game.World.Numbers, Is.Null);
        Assert.That(a.Game.World.PrepareEnemyDamageAbsorption, Is.Null);
        Assert.That(a.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(a.Execute("leave").Succeeded, Is.True);
        Assert.That(a.Game.Zone, Is.Null);
    }

    [Test]
    public void WindupTravelsWithPlayerAndAQueuedGeirskogulUsesNewAim()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        run.Aim = LabAim.Facing;
        a.Press(ActionButton.Light);
        a.Player.SetPosition(new Vector3(0, 0, 13));
        a.Frames(10);
        Assert.That(run.Landed, Is.Zero);
        a.Player.SetPosition(new Placement(new(0, 0, 4), MathF.PI));
        a.WaitFor(ActionButton.Light);
        a.Press(ActionButton.Light);
        a.Until(() => run.Kit.Cooldown(ActionButton.Light, run.Now) <= .25f);
        Assert.That(run.Press(ActionButton.Light), Is.EqualTo(ActionResponse.Buffered));
        a.Until(() => run.Kit.Chain(run.Now) == 2);
        a.Until(() => run.Kit.Recovery(run.Now) <= .14f);
        Assert.That(run.Press(ActionButton.Heavy), Is.EqualTo(ActionResponse.Buffered));
        run.Aim = LabAim.Cursor;
        run.Cursor = new(9, 0, 4);
        a.Until(() => run.Kit.Windup?.Move.SheetId == 29491);
        Assert.That(run.Kit.Windup!.Value.Heading, Is.EqualTo(MathF.PI / 2).Within(.001f));
        a.Frames(8);
        Assert.That(run.Landed, Is.EqualTo(2));
        Assert.That(run.Kit.Chain(run.Now), Is.EqualTo(2));
    }

    [Test]
    public void CustomRulesLearnEvolveHealAndReset()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        Assert.That(run.Kit.Next(false, run.Now).SheetId, Is.EqualTo(29486));
        Assert.That(run.Press(ActionButton.Comet), Is.EqualTo(ActionResponse.Blocked));
        Assert.That(run.Upgrade(ActionBoon.Comet), Is.True);
        Assert.That(run.Upgrade(ActionBoon.Haste), Is.False);
        a.Press(ActionButton.Comet);
        a.Until(() => run.Landed == 1);
        Assert.That(run.Landed, Is.EqualTo(1));
        Assert.That(run.Book.Rules.Progress, Is.EqualTo(1));
        Assert.That(run.Press(ActionButton.Comet), Is.EqualTo(ActionResponse.Spent));
        for (int i = 0; i < 3; i++) { a.WaitFor(ActionButton.Light); a.Press(ActionButton.Light); a.Frames(14); }
        Assert.That(run.Upgrade(ActionBoon.Comet), Is.True);
        Assert.That(run.Kit.Next(ActionButton.Comet, run.Now).SheetId, Is.EqualTo(41640));
        Assert.That(run.Press(ActionButton.Comet), Is.EqualTo(ActionResponse.Spent));
        a.WaitFor(ActionButton.Comet);
        a.Press(ActionButton.Comet);
        a.Frames(14);
        Assert.That(run.Landed, Is.EqualTo(5));
        for (int i = 0; i < 3; i++) { a.WaitFor(ActionButton.Light); a.Press(ActionButton.Light); a.Frames(14); }
        Assert.That(run.Upgrade(ActionBoon.Drain), Is.True);
        a.Fake.BattleCharas.Player.Health = a.Player.MaxHealth - 100;
        a.WaitFor(ActionButton.Light);
        a.Press(ActionButton.Light);
        a.Frames(12);
        Assert.That(run.Drained, Is.EqualTo(100));
        Assert.That(a.Player.Health, Is.EqualTo(a.Player.MaxHealth));
        Assert.That(run.Healing, Is.EqualTo(100));
        Assert.That(a.Execute("reset").Succeeded, Is.True);
        Assert.That(run.Book.Rules.Rank(ActionBoon.Drain), Is.Zero);
        a.Begin();
        Assert.That(a.Run.Kit.Learned(ActionButton.Comet), Is.False);
        Assert.That(a.Run.Book.Rules.Points, Is.EqualTo(1));
    }

    [TestCase("step")]
    [TestCase("walk")]
    [TestCase("hit")]
    [TestCase("late")]
    [TestCase("no-receipt")]
    public void ActualCastFreezesDefenseAtTheBarAndRewardsOnlyAfterRelease(string decision)
    {
        using var a = new Arena();
        a.Begin(ActionLabDuty.Duel);
        var run = a.Run;
        var warning = a.FirstWarning();
        if (decision == "no-receipt")
            ((FakeBattleChara)warning.Enemy.Proxy!).ActionEffectReceiptOverride = _ => 0u;
        if (decision is "step" or "no-receipt") a.Press(ActionButton.Step);
        if (decision == "walk") a.Player.SetPosition(new Vector3(8, 0, 2));
        a.Until(() => run.Now >= warning.End + .05f);
        Assert.That(run.Kit.CounterRemaining(run.Now), Is.Zero);
        if (decision == "late") a.Press(ActionButton.Step);
        a.Frames(14);
        Assert.That(run.Evades, Is.EqualTo(decision == "step" ? 1 : 0));
        Assert.That(run.Avoided, Is.EqualTo(decision == "walk" ? 1 : 0));
        Assert.That(run.Caught, Is.EqualTo(decision is "hit" or "late" ? 1 : 0));
        Assert.That(a.Player.Health < a.Player.MaxHealth, Is.EqualTo(decision is "hit" or "late"));
        Assert.That(run.Kit.CounterRemaining(run.Now) > 0, Is.EqualTo(decision == "step"));
        if (decision == "step")
        {
            a.Press(ActionButton.Heavy);
            Assert.That(run.Kit.Windup!.Value.Move.Riposte, Is.True);
            a.Frames(4);
            Assert.That(run.Counters, Is.EqualTo(1));
            Assert.That(run.Kit.CounterRemaining(run.Now), Is.Zero);
        }
    }

    [Test]
    public void AssistTurnsToSelectedTargetAndCursorDoesNotSteerAWalk()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        var player = a.Player;
        var selected = run.DamageTargets[1];
        selected.SetPosition(new Vector3(-2, 0, 0));
        run.SelectedTarget = selected.GameObjectId.Id;
        var heavy = run.Kit.Next(true, run.Now);
        Assert.That(run.AimAt(player, heavy).Rotation, Is.EqualTo(player.Placement().Face(selected.Position).Rotation).Within(.001f));
        selected.SetPosition(new Vector3(-1, 0, 7));
        Assert.That(run.AimAt(player, heavy).Rotation, Is.EqualTo(player.Placement().Face(selected.Position).Rotation).Within(.001f));
        run.Aim = LabAim.Cursor;
        run.Cursor = new(9, 0, 4);
        a.Press(ActionButton.Heavy);
        Assert.That(player.Rotation, Is.EqualTo(MathF.PI / 2).Within(.001f));
        Assert.That(player.Position, Is.EqualTo(new Vector3(0, 0, 4)));
        a.Frames(20);
        a.WaitFor(ActionButton.Heavy);
        a.Fake.PlayerInput.MovementInputActive = true;
        run.Cursor = new(-9, 0, 4);
        a.Press(ActionButton.Heavy);
        Assert.That(run.Kit.Windup!.Value.Heading, Is.EqualTo(-MathF.PI / 2).Within(.001f));
        Assert.That(player.Rotation, Is.EqualTo(MathF.PI / 2).Within(.001f));
    }

    [TestCase(30)]
    [TestCase(60)]
    [TestCase(120)]
    public void SameInputsAtDifferentFrameRatesReleaseTheSameCombo(int fps)
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        void WaitFrames(double seconds) => a.Frames((int)Math.Round(fps * seconds), 1f / fps);
        a.Press(ActionButton.Light);
        WaitFrames(2.2);
        Assert.That(run.Press(ActionButton.Light), Is.EqualTo(ActionResponse.Buffered));
        WaitFrames(.6);
        Assert.That(run.Press(ActionButton.Heavy), Is.EqualTo(ActionResponse.Buffered));
        WaitFrames(.6);
        Assert.That(run.Attacks, Is.EqualTo(3));
        Assert.That(run.Landed, Is.EqualTo(3));
        Assert.That(run.Kit.Queued, Is.Null);
        Assert.That(run.Kit.Chain(run.Now), Is.EqualTo(2));
        Assert.That(run.Slot(0).Action, Is.EqualTo(41450));
        Assert.That(run.Slot(1).Action, Is.EqualTo(29492));
        Assert.That(a.Meter.Capture(run.Now).rows.Single().damage, Is.EqualTo(run.ActionDamage));
    }

    [Test]
    public void StepFollowsWalkClipsToFloorCancelsWindupAndRetiresWithPull()
    {
        using var a = new Arena();
        a.Begin(ActionLabDuty.Duel);
        var run = a.Run;
        a.Player.SetPosition(new Placement(new(0, 0, 17.35f), MathF.PI));
        Assert.That(run.Press(ActionButton.Step), Is.EqualTo(ActionResponse.Blocked));
        Assert.That(run.Kit.Steps, Is.EqualTo(2));
        a.Player.SetPosition(new Placement(new(14, 0, 0), MathF.PI));
        a.Frames(1);
        a.Fake.PlayerInput.MovementInputActive = true;
        a.Player.SetPosition(new Vector3(14.25f, 0, 0));
        a.Frames(1);
        a.Press(ActionButton.Heavy);
        a.Press(ActionButton.Step);
        Assert.That(run.Step!.Value.To.X, Is.EqualTo(ActionLabScenario.Radius - .05f).Within(.01f));
        Assert.That(run.Kit.Windup, Is.Null);
        a.Frames(8);
        Assert.That(a.Player.Position.X, Is.EqualTo(ActionLabScenario.Radius - .05f).Within(.02f));
        Assert.That(run.Attacks, Is.Zero);
        a.Fake.PlayerInput.MovementInputActive = false;
        a.Player.SetPosition(new Placement(new(0, 0, 4), MathF.PI));
        a.Frames(3);
        a.Press(ActionButton.Step);
        a.Frames(1);
        Assert.That(a.Player.IsForcedMoving, Is.True);
        var enemy = run.DamageTargets[0];
        var context = a.Game.World.DamageContext;
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        a.Frames(10);
        Assert.That(a.Run, Is.Not.SameAs(run));
        Assert.That(run.CanApplyPartyDamage(a.Game.World, a.Player, enemy, 75, context), Is.False);
        Assert.That(run.Press(ActionButton.Heavy), Is.EqualTo(ActionResponse.Blocked));
        Assert.That(a.Player.Position, Is.EqualTo(new Vector3(0, 0, 4)));
        Assert.That(a.Player.IsForcedMoving, Is.False);
        Assert.That(a.Run.Kit.Steps, Is.EqualTo(2));
        Assert.That(a.Run.State, Is.EqualTo(LabState.Ready));
    }

    [Test]
    public void InputDropsAfterRevisionTimeoutControlTransitionOrRetry()
    {
        using var a = new Arena();
        a.Begin();
        var input = new ActionLabInput();
        void Offer(ActionButton button) => input.Offer(a.Game, 1, false, button, 1);
        Offer(ActionButton.Heavy);
        Assert.That(input.Dispatch(a.Game, 2, false, 11), Is.Null);
        Offer(ActionButton.Heavy);
        Assert.That(input.Dispatch(a.Game, 1, true, 11), Is.Null);
        Offer(ActionButton.Heavy);
        Assert.That(input.Dispatch(a.Game, 1, false, 270), Is.Null);
        Offer(ActionButton.Heavy);
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(input.Dispatch(a.Game, 1, false, 11), Is.Null);
        Offer(ActionButton.Heavy);
        Offer(ActionButton.Step);
        Offer(ActionButton.Light);
        Assert.That(input.Dispatch(a.Game, 1, false, 11), Is.EqualTo(ActionResponse.Started));
        Assert.That(a.Run.Kit.Evading(a.Run.Now), Is.True);
        Assert.That(input.Dispatch(a.Game, 1, false, 11), Is.Null);
        Assert.That(ActionLabInput.Floor(new(float.NaN, 0, 0)), Is.Null);
        Assert.That(ActionLabInput.Floor(new(0, 9, 0)), Is.Null);
        Assert.That(ActionLabInput.Floor(new(22, 0, 0)), Is.Null);
        Assert.That(ActionLabInput.Floor(new(1, .2f, 2)), Is.EqualTo(new Vector3(1, 0, 2)));
    }

    [TestCase(ActionLabDuty.Duel)]
    [TestCase(ActionLabDuty.Crossfire)]
    public void PlaysToVictoryWithAimedAttacksAndTimedSteps(string mode)
    {
        using var a = new Arena();
        a.Begin(mode);
        var run = a.Run;
        var enemies = run.DamageTargets.ToArray();
        FightWithAimedAttacks(a);
        TestContext.Out.WriteLine($"{mode} {run.Duration:F2}s {run.ActionDamage} damage, {run.Attacks} strikes, " +
            $"{run.Evades} evades, {run.Counters} counters, {run.Caught} caught, {a.Player.Health} HP.");
        Assert.That(run.State, Is.EqualTo(LabState.Won));
        Assert.That(run.UsedInvincibility, Is.False);
        Assert.That(run.Counters, Is.Positive);
        Assert.That(run.ActionDamage, Is.EqualTo(enemies.Sum(e => (long)e.MaxHealth)));
        Assert.That(a.Meter.Finished, Is.True);
        var finished = run.Duration;
        var health = a.Player.Health;
        a.Frames(100);
        Assert.That(run.Duration, Is.EqualTo(finished));
        Assert.That(a.Player.Health, Is.GreaterThanOrEqualTo(health));
        Assert.That(a.Game.Status, Is.EqualTo(SessionStatus.Succeeded));
        Assert.That(a.Game.CaptureLastRun()!.rows.Single(r => r.player).damage, Is.EqualTo(run.ActionDamage));
        Assert.That(run.Press(ActionButton.Heavy), Is.EqualTo(ActionResponse.Blocked));
    }

    internal static void FightWithAimedAttacks(Arena a)
    {
        var run = a.Run;
        var enemies = run.DamageTargets.ToArray();
        run.Aim = LabAim.Cursor;
        for (int i = 0; i < 3600 && run.Ready; i++)
        {
            var target = enemies.FirstOrDefault(e => !e.Dead);
            if (target != null)
            {
                run.Cursor = target.Position;
                var nearest = run.Opponents.Select(o => o.Warning).OfType<LabWarning>()
                    .Where(w => w.Showing(run.Now) && w.Area.Covers(a.Player.Position)).MinBy(w => w.End);
                float left = nearest?.End - run.Now ?? 100;
                var d = target.Position - a.Player.Position;
                if (!a.Player.IsForcedMoving && d.Length() > 3)
                    a.Player.SetPosition(a.Player.Position + Vector3.Normalize(d) * .28f);
                if (left <= .20f && run.Kit.Steps > 0 && !run.Kit.Evading(run.Now) && run.Kit.Windup == null)
                    run.Press(ActionButton.Step);
                else if (run.Kit.Recovery(run.Now) <= 0 && !a.Player.IsForcedMoving && left > .25f)
                {
                    foreach (int slot in new[] { 1, 3, 5, 2, 0, 8 })
                    {
                        if (!run.Slot(slot).Enabled || d.Length() > run.Kit.Next(run.Book.Cell(slot), run.Now).Reach + target.HitboxRadius) continue;
                        if (run.Press(run.Book.Cell(slot)) == ActionResponse.Started) break;
                    }
                }
            }
            a.Frames(1);
        }
    }

    [Test]
    public void IgnoringAttacksLosesAndRestartRestoresPlayableState()
    {
        using var a = new Arena();
        a.Begin(ActionLabDuty.Duel);
        a.Press(ActionButton.Light);
        a.Until(() => a.Run.State == LabState.Lost, 1600);
        Assert.That(a.Run.Caught, Is.GreaterThanOrEqualTo(4));
        Assert.That(a.Run.Ready, Is.False);
        a.Frames(125);
        Assert.That(a.Game.Paused, Is.True);
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(a.Run.Ready, Is.True);
        Assert.That(a.Player.Health, Is.EqualTo(a.Player.MaxHealth));
        Assert.That(a.Run.ActionDamage, Is.Zero);
        Assert.That(a.Run.Caught, Is.Zero);
        Assert.That(a.Game.Paused, Is.False);
    }

    [TestCase(false, "restart")]
    [TestCase(false, "leave")]
    [TestCase(true, "reset")]
    public void TemporaryInvincibilityDoesNotLeakAcrossRuns(bool original, string exit)
    {
        using var a = new Arena();
        a.Game.GodMode = original;
        Assert.That(a.Execute("enter").Succeeded, Is.True);
        Assert.That(a.Execute("start", ActionLabDuty.Duel).Succeeded, Is.True);
        Assert.That(a.Game.GodMode, Is.EqualTo(original));
        a.Controls.BeginFromPanel(new() { action = "setInvincible", enabled = !original },
            done => Assert.That(done.Succeeded, Is.True, done.Message));
        Assert.That(a.Game.GodMode, Is.EqualTo(!original));
        a.Press(ActionButton.Light);
        a.Frames(10);
        Assert.That(a.Run.UsedInvincibility, Is.EqualTo(!original));
        Assert.That(a.Execute(exit).Succeeded, Is.True);
        Assert.That(a.Game.GodMode, Is.EqualTo(original));
    }
}

