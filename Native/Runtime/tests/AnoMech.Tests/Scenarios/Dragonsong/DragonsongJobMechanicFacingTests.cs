using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;

namespace AnoMech.Tests;

public class DragonsongJobMechanicFacingTests
{
    [Test]
    public void AllJobsUseActualJobForReachAndExcludeRemoteFacing()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        var coordinates = new Coordinates(() => Vector3.Zero);
        var jobs = CombatJobCatalog.Jobs;
        Assert.That(jobs.Select(j => j.JobId).Distinct().Count(), Is.EqualTo(21));
        foreach (var job in jobs)
        {
            var id = (byte)job.JobId;
            Assert.That(NpcCombatPresets.TryGet(id, out _), Is.True, job.Key);
            var melee = job.Key is "PLD" or "WAR" or "DRK" or "GNB" or "MNK" or "DRG" or "NIN" or "SAM" or "RPR" or "VPR";
            var seat = melee ? PartyRole.CasterDps : PartyRole.MainTank;
            var npc = new SimPartyNpc(fake.BattleCharas.LocalPlayer, coordinates, seat, id, job.Key, ObstacleField.Empty);
            Assert.That(DragonsongPartyCombat.MeleeOrTank(npc), Is.EqualTo(melee), job.Key);
            Assert.That(DragonsongHelpers.CanRefreshFacing(npc), Is.True, job.Key);
            var remote = new SimNetworkPuppet(fake.BattleCharas.LocalPlayer, coordinates, seat, id, job.Key) { BotDriven = true };
            Assert.That(DragonsongHelpers.CanRefreshFacing(remote), Is.False, job.Key);
            remote.ApplyNetworkPose(Vector3.Zero, .7f, Vector3.Zero, false);
            var before = remote.Rotation;
            remote.TurnTo(before + 1f);
            Assert.That(remote.Rotation, Is.EqualTo(before), job.Key);
        }
    }

    private sealed class Recorder(IWorldEventListener? inner) : IWorldEventListener
    {
        internal readonly List<ActionResolved> Events = [];
        public void OnActionResolved(ActionResolved e) { Events.Add(e); inner?.OnActionResolved(e); }
        public void OnActionReleased(ActionReleased e) => inner?.OnActionReleased(e);
        public void OnDamageApplied(DamageApplied e) => inner?.OnDamageApplied(e);
        public void OnStatusAdded(StatusAdded e) => inner?.OnStatusAdded(e);
        public void OnStatusLost(StatusLost e) => inner?.OnStatusLost(e);
        public void OnTetherEnded(TetherEnded e) => inner?.OnTetherEnded(e);
    }

    // Setup runs before the scenario queues its own callbacks. At equal time the injected
    // turn runs first, with no AI tick between the overwrite and the real mechanic.
    private static Recorder Inject(SimWorld world, string phase, bool owned, bool manual, bool disabled,
        SimCharacter player, SimPartyNpc npc, float playerAngle, float npcAngle)
    {
        var recorder = new Recorder(world.SimEvents.Listener);
        world.SimEvents.Listener = recorder;
        var previous = world.Numbers;
        world.Numbers = owned ? new DragonsongFight(phase, new(), new())
            { SourceOwnsActions = true, SourceOwnsP1Support = true } : null;
        player.TurnTo(playerAngle);
        npc.TurnTo(npcAngle);
        DebugBotControl.Enabled = !manual;
        npc.AiEnabled = !disabled;
        world.Events.Add(0f, () => world.Numbers = previous);
        return recorder;
    }

    [TestCase(true, false, false)] [TestCase(true, true, false)]
    [TestCase(true, false, true)] [TestCase(false, false, false)]
    public void P2SanctityGazeAfterLateTurn(bool owned, bool manual, bool disabled)
        => Gaze(false, owned, manual, disabled);

    [TestCase(true, false, false)] [TestCase(true, true, false)]
    [TestCase(true, false, true)] [TestCase(false, false, false)]
    public void P5DeathGazeAfterLateTurn(bool owned, bool manual, bool disabled)
        => Gaze(true, owned, manual, disabled);

    private static void Gaze(bool death, bool owned, bool manual, bool disabled)
    {
        var at = death ? DragonsongP5DeathOfTheHeavensState.GazeAt : DragonsongP2SanctityOfTheWardState.GazeAt;
        var target = death ? DragonsongConstants.Bearing(0, DragonsongP5DeathOfTheHeavensState.ThordanRadius) : Vector3.Zero;
        Recorder? recorder = null;
        SimCharacter? player = null, healer = null;
        var run = ScenarioRun.Execute(death ? typeof(DragonsongP5DeathOfTheHeavensScenario) : typeof(DragonsongP2SanctityOfTheWardScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps, StopAt = at + .1f,
            Overrides = death ? o => ((DragonsongP5DeathOfTheHeavensStateOverrides)o).ThordanBearing = 0 : null,
            BeforeScenario = world => world.Events.Add(at, () =>
            {
                player = world.Party.Player!;
                var npc = (SimPartyNpc)world.Party.Get(PartyRole.ShieldHealer)!;
                healer = npc;
                recorder = Inject(world, death ? "P5" : "P2", owned, manual, disabled, player, npc,
                    player.Placement().Face(target).Rotation, npc.Placement().Face(target).Rotation);
            }),
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(recorder, Is.Not.Null);
        var eye = recorder!.Events.Single(e => e.Action.ActionId == DragonsongActions.DragonsGazeAoe.ActionId);
        var king = recorder.Events.Single(e => e.Action.ActionId == DragonsongActions.DragonsGlory.ActionId);
        foreach (var (actor, protectedSeat) in new[] { (player!, owned && !manual), (healer!, owned && !disabled) })
        {
            Assert.That(king.Hits, Does.Contain(actor));
            Assert.That(eye.Hits, Does.Contain(actor));
            Assert.That(king.Killed.Contains(actor), Is.EqualTo(!protectedSeat));
            if (protectedSeat) Assert.That(eye.Killed, Does.Not.Contain(actor));
        }
    }

    [TestCase(true, false, false)] [TestCase(true, true, false)]
    [TestCase(true, false, true)] [TestCase(false, false, false)]
    public void P3DiveSnapshotsBothArrowsAfterLateTurn(bool owned, bool manual, bool disabled)
    {
        var at = DragonsongP3DiveFromGraceState.JumpAt[0];
        Recorder? recorder = null;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = at + .1f,
            Overrides = o =>
            {
                var state = (DragonsongP3DiveFromGraceStateOverrides)o;
                state.JumpOrder = Enum.GetValues<PartyRole>();
                state.ArrowGroups = 1;
                state.LashFirst = true;
            },
            BeforeScenario = world => world.Events.Add(at, () =>
            {
                world.Party.Get(PartyRole.MainTank)!.TurnTo(.6f);
                recorder = Inject(world, "P3", owned, manual, disabled, world.Party.Player!,
                    (SimPartyNpc)world.Party.Get(PartyRole.RegenHealer)!, 0, 0);
            }),
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(recorder, Is.Not.Null);
        float Facing(int kind) => recorder!.Events.Single(e => e.Action.ActionId == DragonsongActions.DarkJumps[kind].ActionId).Origin.Rotation;
        Assert.That(Facing(0), Is.EqualTo(.6f).Within(.001f));
        Assert.That(Facing(1), Is.EqualTo(owned && !manual ? -MathF.PI / 2 : 0).Within(.001f));
        Assert.That(Facing(2), Is.EqualTo(owned && !disabled ? -MathF.PI / 2 : 0).Within(.001f));
    }
}
