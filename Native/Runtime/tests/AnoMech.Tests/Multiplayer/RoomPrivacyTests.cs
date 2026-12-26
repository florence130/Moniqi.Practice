using System;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public class RoomPrivacyTests
{
    [Test]
    public void ANewClientReusesTheSavedAliasUntilAnExplicitRenameOrClear()
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(634, _ => TestRelay.Perfect);
        var first = new TestClient("Host", PartyRole.MainTank, 634, clock, true, 0, (0, 0));
        first.Do(() => first.Multiplayer.SetRoomAlias("  青叶  "));
        var saved = JsonSerializer.Serialize(first.Config);
        var second = new TestClient("Guest", PartyRole.OffTank, 634, clock, false, 19, (0, 0));
        second.Do(() =>
        {
            var config = JsonSerializer.Deserialize<Configuration>(saved)!;
            DalamudServices.Install(nameof(Plugin.Config), config);
            var mp = second.Multiplayer;
            mp.SetRoomAlias(null);
            Assert.That(mp.DisplayName, Is.EqualTo("青叶"));
            Assert.Throws<ArgumentException>(() => mp.SetRoomAlias("甲|乙"));
            Assert.That(config.SavedRoomAlias, Is.EqualTo("青叶"));
            Assert.That(mp.DisplayName, Is.EqualTo("青叶"));
            mp.SetRoomAlias("");
            var anonymous = config.SavedRoomAlias;
            Assert.That(anonymous, Does.Match("^冒险者[0-9a-f]{6}$"));
            mp.SetRoomAlias(null);
            Assert.That(mp.DisplayName, Is.EqualTo(anonymous));
        });
    }

    [Test]
    public void EmptyAliasesAreAnonymousAndWireNamesHaveAStableFallback()
    {
        Assert.That(RoomAlias.ForLocal(null), Does.Match("^冒险者[0-9a-f]{6}$"));
        Assert.That(RoomAlias.ForLocal("  "), Does.Match("^冒险者[0-9a-f]{6}$"));
        var limit = new string('甲', 10) + "A";
        Assert.That(RoomAlias.ForLocal(" " + limit + " "), Is.EqualTo(limit));
        Assert.Throws<ArgumentException>(() => RoomAlias.ForLocal(limit + "B"));
        Assert.Throws<ArgumentException>(() => RoomAlias.ForLocal("甲|乙"));
        var lobby = new MultiplayerSession().ToMessage();
        var owner = Guid.NewGuid();
        var guest = Guid.NewGuid();
        lobby.Names[owner] = limit;
        lobby.Names[guest] = "甲\n乙";
        var peer = new MultiplayerSession();
        peer.ApplyLobbyState(lobby);
        Assert.That(peer.NameOf(owner), Is.EqualTo(limit));
        Assert.That(peer.NameOf(guest), Is.EqualTo("冒险者"));
        Assert.That(RoomAlias.FromPeer(limit + "B"), Is.EqualTo("冒险者"));
        Assert.That(lobby.Checking, Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RenamesReachTheRosterAndCharactersWithoutChangingSeatControl(bool delegated)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        bool checkedAfterReply = false;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MeleeDpsA, false), [new PlayerSeat(PartyRole.ShieldHealer, delegated)],
            roomDuty: duty, publishDuty: true, configure: c =>
            {
                var mp = c.Multiplayer;
                mp.SetRoomAlias(c.IsHost ? "初始甲" : "初始乙");
                mp.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) mp.LobbyChanged += () =>
                {
                    if (checkedAfterReply || mp.Session.Started || !c.StreamSent.Any(s => s.Message is StartCheckResponseMessage { Ready: true })) return;
                    checkedAfterReply = true;
                    Assert.That(mp.LobbyLocked, Is.True);
                    Assert.That(mp.SetDebugBotControlled(!delegated), Is.False);
                    Assert.Throws<InvalidOperationException>(() => mp.SetRoomAlias("迟到的改名"));
                };
            }, inLobby: c =>
            {
                c.Multiplayer.SetRoomAlias(c.IsHost ? "房主甲" : "队员乙");
                c.Multiplayer.SelectRoomJob(c.IsHost ? 30 : 28);
            }, inputs: [
                (4, 0, c =>
                {
                    var party = c.Game.World.Party;
                    var guest = party.Get(PartyRole.ShieldHealer)!;
                    Assert.That(party.IsBotDriven(guest), Is.EqualTo(delegated));
                    Assert.That(guest switch { SimPartyNpc bot => bot.DisplayName, SimNetworkPuppet peer => peer.DisplayName, _ => "" }, Is.EqualTo("队员乙"));
                    Assert.That(c.Multiplayer.OwnRoomName, Is.EqualTo("房主甲"));
                }),
                (4, 1, c =>
                {
                    var host = c.Game.World.Party.Get(PartyRole.MeleeDpsA) as SimNetworkPuppet;
                    Assert.That(host?.DisplayName, Is.EqualTo("房主甲"));
                    Assert.That(c.Multiplayer.OwnRoomName, Is.EqualTo("队员乙"));
                    Assert.That(c.Multiplayer.LobbyLocked, Is.True);
                }),
                (5, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(checkedAfterReply, Is.True);
        var hellos = run.Relay.Sends.Select(s => s.Message).OfType<HelloMessage>().ToArray();
        Assert.That(hellos.Select(h => h.DisplayName).Distinct(), Is.EquivalentTo(new[] { "初始乙", "队员乙" }));
        Assert.That(hellos.Last(h => h.DisplayName == "队员乙").DebugBot, Is.EqualTo(delegated));
        var states = run.Host.StreamSent.Select(s => s.Message).OfType<LobbyStateMessage>().ToArray();
        Assert.That(states.SelectMany(s => s.Names.Values).Any(name => name is "Host" or "Peer1"), Is.False);
        Assert.That(states.Any(s => s.Checking && !s.Started), Is.True);
        Assert.That(states.Any(s => s.Started && !s.Checking), Is.True);
    }

    [Test]
    public void FailedReadinessUnlocksPeerOnlyAfterHostBroadcast()
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "fru.full");
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MeleeDpsA, false), [new PlayerSeat(PartyRole.ShieldHealer, false)],
            roomDuty: duty, publishDuty: true, configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = c.IsHost ? (byte)100 : (byte)90;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)30 : (byte)28;
            });
        Assert.That(run.Failure, Does.Contain("无法开始"));
        var states = run.Host.StreamSent.Select(s => s.Message).OfType<LobbyStateMessage>().ToArray();
        Assert.That(states.Any(s => s.Checking), Is.True);
        Assert.That(states.Last().Checking || states.Last().Started, Is.False);
        var peer = run.Peers.Single();
        run.Relay.AdvanceTo(run.Relay.Now + 0.1);
        peer.Frame(0.1f);
        Assert.That(peer.Multiplayer.LobbyLocked, Is.False);
        peer.Do(() => Assert.That(peer.Multiplayer.SetDebugBotControlled(true), Is.True));
    }
}
