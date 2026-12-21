using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

namespace AnoMech.Tests;

public sealed class PracticeOpeningTests
{
    [TestCase(nameof(FruEncounterScenario), PartyRole.MeleeDpsA)]
    [TestCase(nameof(FruEncounterScenario) + ".P2", PartyRole.MeleeDpsB)]
    [TestCase(nameof(DragonsongRun), PartyRole.MeleeDpsA)]
    [TestCase(nameof(DragonsongRun), PartyRole.MeleeDpsB)]
    public void BlackMageKeepsSelectedDpsSeatThroughPullAndRetry(string phase, PartyRole seat)
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 25;
        bool eden = phase.StartsWith(nameof(FruEncounterScenario), StringComparison.Ordinal);
        fake.BattleCharas.Player.Level = eden ? (byte)100 : (byte)90;
        IControlDuty duty = eden ? new FruControlDuty(game, developmentEntry: true) : new DragonsongControlDuty(game, null);
        void Frames(int count) { for (var i = 0; i < count; ++i) fake.Frame(.05f, game.Tick); }
        duty.Enter(phase, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(3);
        var controls = NpcControlService.For(game);
        var original = controls.PartySetup().Select(s => s.job).ToArray();
        controls.ConfigurePlayerRole((int)seat);
        duty.Start(phase, 1079, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(3);

        void CheckParty()
        {
            var party = game.World.Party;
            Assert.That(party.PlayerRole, Is.EqualTo(seat));
            Assert.That(party.Player!.Proxy!.ClassJob, Is.EqualTo(25));
            Assert.That(party.GetByJobSeat(PartyRole.CasterDps), Is.SameAs(party.Player));
            Assert.That(party.Get(PartyRole.CasterDps)!.Proxy!.ClassJob, Is.EqualTo(original[(int)seat]));
            Assert.That(party.AllMembers().Select(m => (int)m.Proxy!.ClassJob), Is.EquivalentTo(original));
        }
        CheckParty();
        Assert.That(controls.PartySetup()[(int)seat].player, Is.True);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Frames(305);
        Assert.That(game.ActiveScenario, Is.Not.Null);
        CheckParty();
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Frames(3);
        CheckParty();
        controls.ConfigurePlayerRole(-1);
        game.RefreshPreparedParty();
        Frames(3);
        Assert.That(game.World.Party.PlayerRole, Is.EqualTo(PartyRole.CasterDps));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LockingAnEditedSeedChangesOnlyTheNextRetryAndSurvivesARefresh(bool eden)
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 25;
        fake.BattleCharas.Player.Level = eden ? (byte)100 : (byte)90;
        IControlDuty duty = eden ? new FruControlDuty(game, developmentEntry: true) : new DragonsongControlDuty(game, null);
        var phase = eden ? nameof(FruEncounterScenario) : nameof(DragonsongRun);
        void Frames() { for (var i = 0; i < 3; ++i) fake.Frame(.05f, game.Tick); }
        Assert.That(game.SetRetrySeed(300), Is.False);
        duty.Enter(phase, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames();
        duty.Start(phase, 100, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames();
        Assert.That(game.SetRetrySeed(300), Is.True);
        game.RefreshPreparedParty();
        Assert.That(game.World.Rng.Seed, Is.EqualTo(100));
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(300));
        game.RefreshPreparedParty();
        Assert.That(game.World.Rng.Seed, Is.EqualTo(300));
        Assert.That(game.SetRetrySeed(0), Is.True);
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        var random = game.World.Rng.Seed;
        Assert.That(random, Is.Not.EqualTo(300));
        Assert.That(game.SetRetrySeed(random), Is.True);
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(game.World.Rng.Seed, Is.EqualTo(random));
        game.Reset();
        Frames();
        Assert.That(game.CanSetRetrySeed, Is.False);
    }

    [Test]
    public void LocalWipeRecreatesTheChosenPhaseAndWaitsForAnotherClick()
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Advance(int frames) { for (int i = 0; i < frames; ++i) fake.Frame(.05f, game.Tick); }
        var duty = new DragonsongControlDuty(game, null);
        var phase = nameof(DragonsongP3DiveFromGraceScenario);
        duty.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        Advance(3);
        duty.Start(phase, 1234, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Advance(500);
        var original = game.Opening!.Parameters;
        var spawn = game.Player!.Position;
        Assert.That(duty.CurrentPhaseId, Is.EqualTo(phase));
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(game.CanPull, Is.True);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Assert.That(game.BeginCountdown(_ => Assert.Fail()), Is.False);
        Advance(298);
        Assert.That(game.ActiveScenario, Is.Null);
        Advance(5);
        Assert.That(game.ActiveScenario, Is.SameAs(original.Scenario));
        Assert.That(game.Events.Elapsed, Is.LessThan(.3f));
        var ended = game.LastRun!;
        game.Player.SetPosition(Vector3.Zero);
        game.World.Party.WipeAllPlayers(1, "wipe");
        Advance(120);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(ended.Ended, Is.True);
        Assert.That(game.CanPull, Is.True);
        Assert.That(game.Opening!.Parameters.Scenario, Is.Not.SameAs(original.Scenario));
        Assert.That(game.Opening.Parameters.Scenario.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(game.Opening.Parameters.Seed, Is.EqualTo(1234));
        Assert.That(game.World.Party.AllMembers().All(m => !m.Dead && m.Health > 0), Is.True);
        Assert.That(game.Player.Position, Is.EqualTo(spawn));
        Advance(400);
        Assert.That(game.CanPull, Is.True);
        game.Reset();
        Advance(2);
        Assert.That(game.Opening, Is.Null);
        Assert.That(game.ReturnToLocalOpening(), Is.False);
    }

    [Test]
    public void ColdStartQueuesOneFullCountdownAndResetForgetsIt()
    {
        var fake = FakeGame.Install();
        var preparing = true;
        using var game = new Game { ManualPulls = true, PreparingCombatEngine = () => preparing };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new DragonsongControlDuty(game, null);
        duty.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        fake.Frame(.05f, game.Tick);
        duty.Start(nameof(DragonsongRun), 13, result => Assert.That(result.Succeeded, Is.True, result.Message));
        fake.Frame(.05f, game.Tick);
        Assert.That(game.BeginCountdown(_ => Assert.Fail("Cancelled request launched"), 30), Is.True);
        fake.Frame(.05f, game.Tick);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null), 5), Is.True);
        Assert.That(game.BeginCountdown(_ => Assert.Fail()), Is.False);
        fake.Frame(.05f, game.Tick);
        Assert.That(game.ActiveScenario, Is.Null);
        preparing = false;
        fake.Frame(.05f, game.Tick);
        Assert.That(PullCountdown.Remaining(game), Is.EqualTo(5).Within(.01));
    }

    [TestCase(5)]
    [TestCase(15)]
    [TestCase(30)]
    public void MissingOpeningShieldCannotDelayTheCountdownOrCreateFakeEffects(int seconds)
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new DragonsongControlDuty(game, null);
        duty.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        fake.Frame(.05f, game.Tick);
        duty.Start(nameof(DragonsongRun), 13, result => Assert.That(result.Succeeded, Is.True, result.Message));
        fake.Frame(.05f, game.Tick);
        var opening = (DragonsongP1KnightsScenario)((DragonsongRun)game.Opening!.Parameters.Scenario).Opening;
        opening.ConfigurePreparation(_ => false, precast: true);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null), seconds), Is.True);
        Assert.That(game.LastRun!.OpeningCountdownDue, Is.EqualTo(seconds));
        for (int i = 0; i < seconds * 20 + 6; i++) fake.Frame(.05f, game.Tick);
        Assert.That(opening.StartedAt, Is.InRange((float)seconds, seconds + .2f));
        Assert.That(opening.PreparationFailed || opening.PreparationPending || game.Paused, Is.False);
        Assert.That(game.LastRun.Issues, Is.Empty);
    }

    [Test]
    public void EdenCancellationRestoresTheSelectedArenaAndASecondCountdownUsesRealSeconds()
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true, EventTimeScale = .5f };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        void Frames(int count) { for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick); }
        var duty = new FruControlDuty(game, developmentEntry: true);
        duty.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(3);
        duty.Start(nameof(FruEncounterScenario) + ".P4", 912, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(3);
        Assert.That(game.Opening!.Parameters.Scenario.PreparationPhase, Is.SameAs(FruZone.P4));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        var first = game.LastRun;
        Frames(80);
        Assert.That(PullCountdown.Remaining(game), Is.EqualTo(11).Within(.1));
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Frames(360);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(first!.Ended, Is.True);
        Assert.That(game.Opening!.Parameters.Scenario.PreparationPhase, Is.SameAs(FruZone.P4));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Frames(302);
        Assert.That(game.ActiveScenario, Is.InstanceOf<FruEncounterScenario>());
        Assert.That(game.LastRun, Is.Not.SameAs(first));
        Assert.That(((FruEncounterScenario)game.ActiveScenario!).PartyPreparation, Is.False);
        Assert.That(game.Events.Elapsed, Is.InRange(15f, 15.15f));
    }

    [Test]
    public void ClientCountdownClockNeverOverwritesAnExistingOrReplacedTimer()
    {
        var agent = new AgentCountDownSettingDialog { InitiatorId = 11, PrevTimeRemaining = -1, Active = true };
        Assert.That(NativePullCountdown.TimerState.TryStart(ref agent, 99, 15, out _), Is.False);
        agent.Active = false;
        agent.ConfirmAddonId = 12;
        Assert.That(NativePullCountdown.TimerState.TryStart(ref agent, 99, 15, out _), Is.False);
        agent.ConfirmAddonId = 0;
        Assert.That(NativePullCountdown.TimerState.TryStart(ref agent, 99, 9.3f, out var saved), Is.True);
        Assert.That((agent.TimeRemaining, agent.Active, agent.InitiatorId), Is.EqualTo((9.3f, true, 99u)));
        agent.InitiatorId = 88;
        saved.Restore(ref agent, 99);
        Assert.That((agent.Active, agent.InitiatorId), Is.EqualTo((true, 88u)));
        agent.InitiatorId = 99;
        saved.Restore(ref agent, 99);
        Assert.That((agent.Active, agent.TimeRemaining, agent.PrevTimeRemaining, agent.InitiatorId), Is.EqualTo((false, 0f, -1f, 11u)));
    }

    [TestCase("dragonsong.p3", false, 5)]
    [TestCase("dragonsong.combat90", true, 30)]
    public void OnlyHostCanPullAndWipeRearmsBothSeats(string id, bool scriptedCountdown, int seconds)
    {
        var entry = ProjectRoomDuty.All.Single(x => x.Id == id);
        var host = new PlayerSeat(PartyRole.MeleeDpsA, false);
        var guest = new PlayerSeat(PartyRole.ShieldHealer, false);
        using var scope = new TestClient.RoomScope();
        var room = new MultiplayerRun(633, host, [guest], TestRelay.Perfect, TestRelay.Perfect, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        foreach (var c in new[] { h, p })
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        room.Lobby(host, [guest]);
        h.Do(() => h.Multiplayer.SelectRoomJob(30));
        p.Do(() => p.Multiplayer.SelectRoomJob(28));
        room.RunUntil(() => h.Multiplayer.Session.JobOf(p.PeerId) == 28, 5, "seat job");
        h.Do(() => h.Multiplayer.SelectRoomScenario(id));
        room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == entry.WireId && p.Multiplayer.OwnAiConfirmed, 5, "duty");
        h.Do(() => h.Multiplayer.StartScenario(new ScenarioSelection(h.Multiplayer.RoomChoice(entry), 0, 0, 633, null)));
        room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "party seated");
        var pull = h.Multiplayer.Session.PullId;
        void Advance(double seconds)
        {
            var end = room.Relay.Now + seconds;
            room.RunUntil(() => room.Relay.Now >= end, seconds + 1, "advance");
        }
        Advance(18);
        Assert.That(h.Game.ActiveScenario ?? p.Game.ActiveScenario, Is.Null);
        p.Do(() => Assert.That(p.Multiplayer.BeginCountdown(), Is.False));
        h.Do(() =>
        {
            Assert.That(h.Multiplayer.BeginCountdown(seconds), Is.True);
            Assert.That(h.Multiplayer.BeginCountdown(), Is.False);
        });
        Advance(2);
        Assert.That(h.Game.ActiveScenario != null, Is.EqualTo(scriptedCountdown));
        Assert.That(p.Game.ActiveScenario != null, Is.EqualTo(scriptedCountdown));
        p.Do(() => Assert.That(p.Game.Opening?.Remaining ?? p.Multiplayer.PeerCountdownRemaining(), Is.InRange(seconds - 3f, seconds - 1f)));
        Advance(seconds - 1.5);
        Assert.That(p.Game.ActiveScenario, Is.Not.Null);
        h.Do(() => h.Game.World.Party.WipeAllPlayers(1, "wipe"));
        room.RunUntil(() => h.Multiplayer.Session.PullId != pull && h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "wipe reset");
        Assert.That(p.Multiplayer.Session.PullId, Is.EqualTo(h.Multiplayer.Session.PullId));
        Assert.That(p.Multiplayer.Session.ScenarioIndex, Is.EqualTo(entry.WireId));
        Assert.That(h.Game.Opening!.Parameters.Scenario.Phase, Is.SameAs(entry.Create().Phase));
        Assert.That(p.Game.ActiveScenario ?? h.Game.ActiveScenario, Is.Null);
        Advance(16);
        Assert.That(h.Game.CanPull, Is.True);
        Assert.That(p.Game.CanPull, Is.False);
        h.Do(() => h.Game.Reset());
        room.RunUntil(() => !h.Multiplayer.IsRunning && !p.Multiplayer.IsRunning && p.Game.Opening == null, 5, "stop while waiting");
        Assert.That(h.Game.Opening, Is.Null);
    }
}
