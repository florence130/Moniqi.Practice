using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class LiveSeatAiTests
{
    private const PartyRole Guest = PartyRole.MeleeDpsA;
    private const PartyRole Other = PartyRole.ShieldHealer;

    public class LoggedIn : DalamudServices.NullService
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method?.Name == "get_IsLoggedIn" ? true : base.Invoke(method, args);
    }

    private static void Toggle(TestClient c, bool enabled)
    {
        var previous = Plugin.ClientState;
        var prepare = c.Multiplayer.PrepareCombatJob;
        try
        {
            DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, LoggedIn>());
            var adapter = new GameRuntimeControlAdapter(c.Game, new DutyRegistry(), startRoom: (_, _) => Assert.Fail("Unexpected room start"));
            ControlOutcome? result = null;
            adapter.Begin(new ControlCommand { action = "setPlayerAi", enabled = enabled }, outcome => result = outcome);
            Assert.That(result?.Succeeded, Is.True);
            Assert.That(c.Multiplayer.DebugBotControlled, Is.EqualTo(enabled));
            Assert.That(c.Multiplayer.LobbyLocked, Is.True);
            Assert.Throws<InvalidOperationException>(() => adapter.Begin(new ControlCommand { action = "setNpc" }, _ => { }));
            Assert.Throws<InvalidOperationException>(() => adapter.Begin(new ControlCommand { action = "roomJob", playerJob = 22 }, _ => { }));
            Assert.Throws<InvalidOperationException>(() => adapter.Begin(new ControlCommand { action = "roomSeat" }, _ => { }));
        }
        finally
        {
            c.Multiplayer.PrepareCombatJob = prepare;
            DalamudServices.Install(nameof(Plugin.ClientState), previous!);
        }
    }

    private static void Configure(TestClient c)
    {
        c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => true;
    }

    private static void SelectJob(TestClient c) => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : c.Seat == Guest ? 22 : 28);

    [TestCase("dragonsong.combat90")]
    [TestCase("dragonsong.full")]
    [TestCase("fru.full")]
    public void LiveCommandsKeepActorsAndOtherSeatsAndConfirmLatestChoice(string id)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == id);
        SimPartyNpc? guest = null, other = null, unclaimed = null;
        void CheckHost(TestClient c, bool hostAi, bool guestAi)
        {
            var mp = c.Multiplayer;
            var party = c.Game.World.Party;
            Assert.That(party.Get(Guest), Is.SameAs(guest));
            Assert.That(party.Get(Other), Is.SameAs(other));
            Assert.That(party.Get(PartyRole.OffTank), Is.SameAs(unclaimed));
            Assert.That(mp.IsManualRoomSeat(guest!), Is.EqualTo(!guestAi));
            Assert.That(guest!.AiEnabled, Is.EqualTo(guestAi));
            Assert.That(party.IsBotDriven(guest!), Is.EqualTo(guestAi));
            Assert.That(party.IsBotDriven(other!), Is.True);
            Assert.That(party.IsBotDriven(unclaimed!), Is.True);
            Assert.That(other!.AiEnabled && unclaimed!.AiEnabled, Is.True);
            Assert.That(mp.IsManualRoomSeat(unclaimed!), Is.False);
            Assert.That(mp.Session.DebugBots.Contains(mp.Session.ClaimedBy[Other]), Is.True);
            Assert.That(mp.Session.DebugBots.Contains(mp.Session.ClaimedBy[Guest]), Is.EqualTo(guestAi));
            Assert.That(mp.DebugBotControlled, Is.EqualTo(hostAi));
            Assert.That(DebugBotControl.Enabled, Is.EqualTo(hostAi));
        }
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(Guest, false), new PlayerSeat(Other, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                Configure(c);
                if (id != "fru.full") return;
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = (byte)(c.IsHost ? 19 : c.Seat == Guest ? 22 : 28);
            }, inLobby: id == "fru.full" ? null : SelectJob, inputs: [
                (4, 0, c =>
                {
                    guest = (SimPartyNpc)c.Game.World.Party.Get(Guest)!;
                    other = (SimPartyNpc)c.Game.World.Party.Get(Other)!;
                    unclaimed = (SimPartyNpc)c.Game.World.Party.Get(PartyRole.OffTank)!;
                    CheckHost(c, false, false);
                    Toggle(c, true);
                    CheckHost(c, true, false);
                }),
                (5, 1, c => { Toggle(c, true); Assert.That(c.Multiplayer.OwnAiConfirmed, Is.False); }),
                (6, 0, c => { CheckHost(c, true, true); Toggle(c, false); CheckHost(c, false, true); }),
                (6.5, 1, c =>
                {
                    Assert.That(c.Multiplayer.OwnAiConfirmed, Is.True);
                    Assert.That(DebugBotControl.Enabled, Is.False);
                    Toggle(c, false);
                    Toggle(c, true);
                    Toggle(c, false);
                    Assert.That(c.Multiplayer.OwnAiConfirmed, Is.False);
                    Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null);
                }),
                (7.5, 1, c =>
                {
                    Assert.That(c.Multiplayer.OwnAiConfirmed, Is.True);
                    c.Game.Player!.SetPosition(new Vector3(8, 0, -7));
                }),
                (8, 0, c =>
                {
                    CheckHost(c, false, false);
                    Assert.That(Vector3.Distance(guest!.Position, new Vector3(8, 0, -7)), Is.LessThan(.2f));
                }),
                (8.5, 1, c => Toggle(c, true)),
                (9, 2, c => Assert.That(c.Multiplayer.OwnAiConfirmed && c.Multiplayer.DebugBotControlled, Is.True)),
                (10, 0, c => { CheckHost(c, false, true); c.Game.Reset(); })]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        var requests = run.Peers[0].StreamSent.Select(row => row.Message).OfType<ClaimRoleMessage>().Where(m => m.SeatAi.HasValue).ToArray();
        Assert.That(requests.Select(m => m.SeatAi), Is.EqualTo(new[] { true, false, true, false, true }));
        Assert.That(requests.All(m => m.Seq > 0 && m.Pull != Guid.Empty && m.Role == Guest && m.PeerId == run.Peers[0].PeerId), Is.True);
        Assert.That(requests.Select(m => m.SeatAiRequest).Distinct().Count(), Is.EqualTo(5));
    }

    [Test]
    public void HostRejectsOldPullOtherSeatUnnumberedAndWrongSenderAndIgnoresOldPositions()
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(Guest, false), new PlayerSeat(Other, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: Configure, inLobby: SelectJob, inputs: [
                (4, 0, c =>
                {
                    var mp = c.Multiplayer;
                    var peer = mp.Session.ClaimedBy[Guest];
                    var other = mp.Session.ClaimedBy[Other];
                    Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Null);
                    Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null);
                    c.Fake.PlayerInput.MovementInputActive = false;
                    var actor = (SimPartyNpc)c.Game.World.Party.Get(Guest)!;
                    var dispatch = typeof(MultiplayerManager).GetMethod("DispatchCore", BindingFlags.NonPublic | BindingFlags.Instance)!;
                    void Receive(MpMessage message, Guid sender) => dispatch.Invoke(mp, [message, false, 1u, sender]);
                    var request = new ClaimRoleMessage(peer, Guest)
                    {
                        Seq = 1, Pull = mp.Session.PullId, SeatAiRequest = Guid.NewGuid(), SeatAi = true,
                    };
                    Receive(request with { Pull = Guid.NewGuid() }, peer);
                    Receive(request with { Role = Other }, peer);
                    Receive(request with { Seq = 0 }, peer);
                    Receive(request, other);
                    Assert.That(actor.AiEnabled || mp.Session.DebugBots.Contains(peer), Is.False);
                    Assert.That(mp.Session.ClaimedBy[Other], Is.EqualTo(other));
                    Assert.That(mp.Session.DebugBots.Contains(other), Is.True);
                    var manual = new SelfPoseMessage(peer, 0, 0, 0, 0, 0, 0, false, mp.Session.PullId, 101u);
                    Receive(manual, peer);
                    Assert.That(mp.ManualRoomAutoTarget(actor), Is.EqualTo(101u));
                    Receive(request, peer);
                    Assert.That(mp.ManualRoomAutoTarget(actor), Is.Zero);
                    Assert.That(actor.AiEnabled, Is.True);
                    var before = actor.Position;
                    var pose = new SelfPoseMessage(peer, 8, 0, -7, 0, 0, 0, false, mp.Session.PullId) { SteeringManually = true };
                    Receive(pose, peer);
                    Assert.That(actor.Position, Is.EqualTo(before));
                    Receive(pose with { SeatRevision = request.SeatAiRequest }, peer);
                    Assert.That(actor.Position, Is.EqualTo(new Vector3(8, 0, -7)));
                    var release = request with { Seq = 2, SeatAiRequest = Guid.NewGuid(), SeatAi = false };
                    Receive(release, peer);
                    Receive(manual, peer);
                    Assert.That(mp.ManualRoomAutoTarget(actor), Is.Zero);
                    Receive(manual with { SeatRevision = release.SeatAiRequest }, peer);
                    Assert.That(mp.ManualRoomAutoTarget(actor), Is.EqualTo(101u));
                    Receive(release, peer);
                    Assert.That(mp.ManualRoomAutoTarget(actor), Is.EqualTo(101u));
                    Assert.That(mp.Session.ClaimedBy[Guest], Is.EqualTo(peer));
                    c.Game.Reset();
                })]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
    }

    [Test]
    public void ManualSteeringAndButtonTakePriorityThenNavigationResumes()
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        int presses = 0;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026, new PlayerSeat(PartyRole.MainTank, true),
            [new PlayerSeat(Guest, true)], roomDuty: duty, immortal: true, publishDuty: true, inLobby: SelectJob,
            configure: c =>
            {
                Configure(c);
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (actor, message, _) =>
                {
                    if (actor.Role == Guest && message.Input == 19) presses++;
                    return true;
                };
            }, inputs: [
                (4, 0, c =>
                {
                    c.Fake.PlayerInput.MovementInputActive = true;
                    var player = c.Game.Player!;
                    player.MoveTo(player.Position + new Vector3(15, 0, 0));
                }),
                (4, 1, c => { c.Fake.PlayerInput.MovementInputActive = true; c.Game.Player!.SetPosition(new Vector3(8, 0, -7)); }),
                (4.2, 1, c =>
                {
                    Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 85, c.Game.Player!.GameObjectId.Id, 0, 19));
                }),
                (4.4, 0, c =>
                {
                    Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Null);
                    Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null);
                    c.Fake.PlayerInput.MovementInputActive = false;
                    var actor = (SimPartyNpc)c.Game.World.Party.Get(Guest)!;
                    Assert.That(actor.ManualActionUntil, Is.GreaterThan(c.Game.World.Events.Elapsed));
                    Assert.That(actor.AiEnabled, Is.True);
                }),
                (4.5, 1, c => c.Fake.PlayerInput.MovementInputActive = false),
                (4.6, 1, c => Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null)),
                (5.3, 0, c =>
                {
                    var player = c.Game.Player!;
                    player.MoveTo(player.Position + new Vector3(15, 0, 0));
                }),
                (5.5, 0, c => Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Not.Null)),
                (5.5, 1, c => c.Game.Player!.SetPosition(new Vector3(-10, 0, 9))),
                (5.8, 1, c => Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Not.Null)),
                (6, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(presses, Is.EqualTo(1));
        Assert.That(run.Relay.Sends.Any(row => row.Message is SelfPoseMessage { SteeringManually: true }), Is.True);
    }
}
