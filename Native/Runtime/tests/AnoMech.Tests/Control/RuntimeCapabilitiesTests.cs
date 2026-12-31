using System;
using System.Linq;
using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class RuntimeCapabilitiesTests
{
    private static readonly PracticeFeatures Features = new()
    {
        AiSettings = true,
        CanAdjustLimitBreak = true,
        Raidboss = true,
        HasOpening = true,
    };

    private static readonly RoomControls Lobby = new() { InSession = true, CanManage = true, LobbyReady = true, LobbySeatAi = true };

    private static string[] RoomCommands(RoomControls room) => RuntimeCapabilities.Build(Features, room,
        _ => throw new AssertionException("A room must never probe local runtime controls."))
        .Where(item => item.StartsWith("command.", StringComparison.Ordinal)).ToArray();

    [Test]
    public void LocalSnapshotProbesOnceAndRetainsCommandOrder()
    {
        var calls = 0;
        var capabilities = RuntimeCapabilities.Build(Features, new() { CanManage = true }, items =>
        {
            ++calls;
            items.AddRange(["command.leave", "npc.move"]);
        });
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(capabilities.Take(3), Is.EqualTo(new[] { "command.leave", "npc.move", ControlContract.WaitingForPull }));
        Assert.That(capabilities.TakeLast(2), Is.EqualTo(new[] { "command.createRoom", "command.joinRoom" }));
        Assert.That(capabilities, Does.Contain(ControlContract.PartyAssistsFeature));
        Assert.That(capabilities, Does.Contain("command.setAiBonuses"));
        Assert.That(capabilities, Is.Unique);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CardRoomHasOnlyFeaturesAndNeverProbesLocalActions(bool inRoom)
    {
        var items = RuntimeCapabilities.Build(Features with { PlayingCards = true, CountingDown = true },
            Lobby with { InSession = inRoom, Host = true, CanProtect = true },
            _ => throw new AssertionException("Card rooms own the roster."));
        Assert.That(items, Does.Contain(ControlContract.CountingDown));
        Assert.That(items, Does.Not.Contain(ControlContract.WaitingForPull));
        Assert.That(items, Does.Contain(PracticeActPage.Feature));
        Assert.That(items, Does.Contain(ControlContract.RoomSelectionFeature));
        Assert.That(items, Does.Contain(ControlContract.AiSettingsFeature));
        Assert.That(items.Any(item => item.StartsWith("command.") || item.StartsWith("npc.")), Is.False);
    }

    [Test]
    public void PeerCanChangeOnlyItsLobbySeatAndPersonalSettings()
    {
        Assert.That(RoomCommands(Lobby), Is.EqualTo(new[]
        {
            "command.setBriefing", "command.setLimitBreak", "command.setAiPresentation", "command.leaveRoom",
            "command.setPracticeOptions", "command.roomAlias", "command.roomJob", "command.roomSeat", "command.setPlayerAi",
        }));
    }

    [Test]
    public void HostCanSelectAndStartAndOnlySeesOneSeatToggleDuringHandoff()
    {
        var room = Lobby with { Host = true, CanProtect = true, CanSetAi = true, CanTeach = true, LiveSeatAi = true };
        Assert.That(RoomCommands(room), Is.EqualTo(new[]
        {
            "command.setBriefing", "command.setLimitBreak", "command.setAiPresentation", "command.setAiBonuses",
            "command.leaveRoom", "command.setPracticeOptions", "command.setInvincible", "command.setCasterMobileCast",
            "command.setAutomaticMarks", "command.setTeaching", "command.setPlayerAi", "command.roomAlias", "command.roomJob", "command.roomSeat",
            "command.roomSelect", "command.roomStart",
        }));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void OnlyASeatAllowedToEditRoomAiCanPublishPartyAssists(bool host, bool canEdit)
    {
        var commands = RoomCommands(Lobby with { Host = host, CanSetAi = canEdit });
        Assert.That(commands.Contains("command.setAutomaticMarks"), Is.EqualTo(canEdit));
        Assert.That(commands.Contains("command.setAiBonuses"), Is.EqualTo(canEdit));
    }

    [Test]
    public void DisconnectedOrMismatchedPeersCannotUseLobbyAi()
    {
        Assert.That(RoomCommands(Lobby with { LobbyReady = false }), Does.Not.Contain("command.setPlayerAi"));
        Assert.That(RoomCommands(Lobby with { LobbySeatAi = false }), Does.Not.Contain("command.setPlayerAi"));
        Assert.That(RoomCommands(Lobby with { CanManage = false }), Is.EqualTo(new[]
        {
            "command.setBriefing", "command.setLimitBreak", "command.setAiPresentation",
        }));
    }

    [Test]
    public void LiveHostMayStopAndReopenButCannotSelectOrStartALockedLobby()
    {
        var commands = RoomCommands(Lobby with { Host = true, LobbyReady = false, LiveSeatAi = true, CanStop = true, CanReopen = true });
        Assert.That(commands.TakeLast(3), Is.EqualTo(new[] { "command.setPlayerAi", "command.roomStop", "command.roomSetup" }));
        Assert.That(commands, Does.Not.Contain("command.roomSelect"));
        Assert.That(commands, Does.Not.Contain("command.roomStart"));
    }

    [Test]
    public void NoOpeningOrOptionalSupportDoesNotPublishOptionalCommands()
    {
        var items = RuntimeCapabilities.Build(default, default, _ => { });
        Assert.That(items.Where(item => item.StartsWith("command.")), Is.EqualTo(new[] { "command.setBriefing" }));
        Assert.That(items, Does.Not.Contain(ControlContract.WaitingForPull));
        Assert.That(items, Does.Not.Contain(ControlContract.AiSettingsFeature));
        Assert.That(items, Does.Not.Contain(ControlContract.RaidbossFeature));
    }
}
