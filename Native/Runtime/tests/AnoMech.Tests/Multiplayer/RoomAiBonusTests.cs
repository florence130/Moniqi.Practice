using System.Reflection;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru.Encounter;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class RoomAiBonusTests
{
    private static AiBonusSettings Settings(int damage, int healing) =>
        new() { damagePercent = damage, healingPercent = healing };

    [Test]
    public void LobbyWirePreservesZeroAndDropsIncompleteOrInvalidPairs()
    {
        var session = new MultiplayerSession { HostId = Guid.NewGuid(), AiBonuses = Settings(0, 100) };
        var wire = JsonSerializer.Serialize<MpMessage>(session.ToMessage());
        var message = (LobbyStateMessage)JsonSerializer.Deserialize<MpMessage>(wire)!;
        var guest = new MultiplayerSession();
        guest.ApplyLobbyState(message);
        Assert.That(guest.AiBonuses, Is.Not.Null);
        Assert.That(guest.AiBonuses!.damagePercent, Is.Zero);
        Assert.That(guest.AiBonuses.healingPercent, Is.EqualTo(100));
        foreach (var invalid in new[]
        {
            message with { AiDamageBonusPercent = null }, message with { AiHealingBonusPercent = null },
            message with { AiDamageBonusPercent = -1 }, message with { AiHealingBonusPercent = 101 },
            message with { AiHealingPriority = -1 }, message with { AiHealingPriority = 5 },
            message with { AiDamageBonusPercent = null, AiHealingBonusPercent = null },
        })
        {
            guest.ApplyLobbyState(message);
            guest.ApplyLobbyState(invalid);
            Assert.That(guest.AiBonuses, Is.Null, "Do not reuse a stale or partial room override.");
        }
        Assert.That(JsonSerializer.Serialize<MpMessage>(guest.ToMessage()), Does.Not.Contain("BonusPercent"));
    }

    [Test]
    public void AssistWireDistinguishesDisabledFromMissingAndInvalidSettings()
    {
        var host = new MultiplayerSession { HostId = Guid.NewGuid(), AutomaticMarks = false,
            AiBonuses = new() { damagePercent = 15, healingPercent = 0, tankReductionPercent = 0 } };
        var wire = JsonSerializer.Serialize<MpMessage>(host.ToMessage());
        var message = (LobbyStateMessage)JsonSerializer.Deserialize<MpMessage>(wire)!;
        var guest = new MultiplayerSession();
        guest.ApplyLobbyState(message);
        Assert.That(guest.AutomaticMarks, Is.False);
        Assert.That(guest.AiBonuses?.tankReductionPercent, Is.Zero);
        foreach (var invalid in new int?[] { null, -1, 101 })
        {
            guest.ApplyLobbyState(message with { AutomaticMarks = null, AiTankReductionPercent = invalid });
            Assert.That(guest.AutomaticMarks, Is.True);
            Assert.That(guest.AiBonuses?.tankReductionPercent, Is.EqualTo(10));
            Assert.That(guest.AiBonuses?.healingPercent, Is.Zero);
        }
    }

    [Test]
    public void OnlyHostCanChangeAssistsAndReconnectionKeepsGuestPreferencesSeparate()
    {
        using var scope = new TestClient.RoomScope();
        var run = Lobby();
        var peer = run.Peers.Single();
        static void Marking(GameRuntimeControlAdapter adapter, bool enabled)
        {
            ControlOutcome? result = null;
            adapter.Begin(new() { action = "setAutomaticMarks", enabled = enabled }, value => result = value);
            Assert.That(result?.Succeeded, Is.True, result?.Message);
        }
        static void Reduction(GameRuntimeControlAdapter adapter, int percent)
        {
            ControlOutcome? result = null;
            adapter.Begin(new() { action = "setAiBonuses", aiBonuses = new()
                { damagePercent = 7, healingPercent = 31, tankReductionPercent = percent } }, value => result = value);
            Assert.That(result?.Succeeded, Is.True, result?.Message);
        }
        peer.Do(() => WithConsole(peer, adapter =>
        {
            Assert.Throws<InvalidOperationException>(() => Marking(adapter, false));
            Assert.Throws<InvalidOperationException>(() => Reduction(adapter, 80));
        }));
        run.Host.Do(() => WithConsole(run.Host, adapter =>
        {
            Assert.Throws<InvalidOperationException>(() => Reduction(adapter, 101));
            Marking(adapter, false);
            Reduction(adapter, 0);
            Save(adapter, 7, 31); // A v2 client omits the reduction field.
        }));
        var room = peer.Multiplayer;
        run.RunUntil(() => !room.Session.AutomaticMarks && room.Session.AiBonuses?.tankReductionPercent == 0, 3, "assists off");
        run.Relay.Schedule(1, run.Relay.Now + .1, new LinkDrops(.3));
        run.RunUntil(() => room.IsReconnecting, 3, "disconnect");
        run.Host.Do(() => WithConsole(run.Host, adapter =>
        {
            Marking(adapter, true);
            Reduction(adapter, 37);
        }));
        run.RunUntil(() => !room.IsReconnecting && room.IsConnected && room.Session.AutomaticMarks &&
            room.Session.AiBonuses?.tankReductionPercent == 37, 10, "assists restored");
        run.Host.Do(() => WithConsole(run.Host, adapter => Marking(adapter, false)));
        run.RunUntil(() => !room.Session.AutomaticMarks, 3, "host disabled signs");
        peer.Do(room.LeaveSession);
        Assert.That(peer.Config.AutomaticMarks, Is.True);
        Assert.That(peer.Config.AiTankReductionPercent, Is.EqualTo(10));
        Assert.That(run.Host.Config.AutomaticMarks, Is.False);
        Assert.That(run.Host.Config.AiTankReductionPercent, Is.EqualTo(37));
        run.Host.Do(run.Host.Multiplayer.LeaveSession);
    }

    private static void WithConsole(TestClient client, Action<GameRuntimeControlAdapter> verify)
    {
        var previous = Plugin.ClientState;
        var prepare = client.Multiplayer.PrepareCombatJob;
        try
        {
            DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, LiveSeatAiTests.LoggedIn>());
            verify(new GameRuntimeControlAdapter(client.Game, new DutyRegistry(), startRoom: (_, _) => Assert.Fail("Unexpected start")));
        }
        finally
        {
            client.Multiplayer.PrepareCombatJob = prepare;
            DalamudServices.Install(nameof(Plugin.ClientState), previous!);
        }
    }

    private static void Save(GameRuntimeControlAdapter adapter, int damage, int healing)
    {
        ControlOutcome? outcome = null;
        adapter.Begin(new() { action = "setAiBonuses", aiBonuses = Settings(damage, healing) }, result => outcome = result);
        Assert.That(outcome?.Succeeded, Is.True);
    }

    [Test, Category("InstalledClientIntegration")]
    public void RoomConsoleAdvertisesTheSameBonusesAndOnlyTheHostCanEdit()
    {
        var sheets = new DelegatedManualTests();
        sheets.InstallNativeSheets();
        try
        {
            using var scope = new TestClient.RoomScope();
            var run = Lobby();
            foreach (var client in run.Peers.Prepend(run.Host))
                client.Do(() => WithConsole(client, adapter =>
                {
                    var state = adapter.Capture();
                    Assert.That(state.capabilities, Does.Contain(ControlContract.AiBonusesFeature));
                    Assert.That(state.capabilities, Does.Contain(ControlContract.PartyAssistsFeature));
                    Assert.That(state.capabilities, Does.Contain(ControlContract.GlobalReductionFeature));
                    Assert.That(state.capabilities.Contains("command.setAutomaticMarks"), Is.EqualTo(client.IsHost));
                    Assert.That(state.automaticMarks, Is.True);
                    Assert.That(state.aiBonuses?.tankReductionPercent, Is.EqualTo(10));
                    Assert.That(state.capabilities.Contains("command.setAiBonuses"), Is.EqualTo(client.IsHost));
                    Assert.That(state.aiBonuses is { damagePercent: 7, healingPercent: 31 }, Is.True);
                    state.aiBonuses.damagePercent = 77;
                    Assert.That(client.Multiplayer.Session.AiBonuses!.damagePercent, Is.EqualTo(7));
                }));
        }
        finally { sheets.RestoreNativeSheets(); }
    }

    private static MultiplayerRun Lobby()
    {
        var host = new PlayerSeat(PartyRole.MainTank, false);
        var guest = new PlayerSeat(PartyRole.MeleeDpsA, true);
        var run = new MultiplayerRun(2026, host, [guest], TestRelay.Perfect, TestRelay.Perfect);
        var peer = run.Peers.Single();
        run.Host.Config.SaveAiBonuses(Settings(7, 31));
        peer.Config.SaveAiBonuses(Settings(86, 93));
        run.Lobby(host, [guest]);
        return run;
    }

    [Test, Category("InstalledClientIntegration")]
    public void HostChangesSharedPolicyAndGuestsKeepTheirOwnLookAndVoiceOnReconnect()
    {
        var sheets = new DelegatedManualTests();
        sheets.InstallNativeSheets();
        try { CheckSharedPolicy(); }
        finally { sheets.RestoreNativeSheets(); }
    }

    private static void CheckSharedPolicy()
    {
        using var scope = new TestClient.RoomScope();
        var run = Lobby();
        var peer = run.Peers.Single();
        static void SettingsCommand(TestClient client, string action, AiBonusSettings settings) => WithConsole(client, adapter =>
        {
            Assert.That(adapter.Capture().capabilities, Does.Contain(ControlContract.AiSettingsFeature));
            ControlOutcome? result = null;
            adapter.Begin(new() { action = action, aiBonuses = settings }, value => result = value);
            Assert.That(result?.Succeeded, Is.True);
        });
        peer.Do(() => SettingsCommand(peer, "setAiPresentation", new()
            { damagePercent = 8, healingPercent = 4, model = 2, muteVoices = true, healingPriority = 1, autoStop = true }));
        Assert.That(peer.Config.ReadAiBonuses() is
            { damagePercent: 86, healingPercent: 93, model: 2, muteVoices: true, autoStop: false, healingPriority: 0 }, Is.True);
        run.Host.Do(() => SettingsCommand(run.Host, "setAiBonuses", new()
            { damagePercent = 4, healingPercent = 17, healingPriority = 4, autoStop = true, model = 1 }));
        run.RunUntil(() => peer.Multiplayer.Session.AiBonuses is
            { damagePercent: 4, healingPercent: 17, healingPriority: 4, autoStop: true }, 3, "shared policy");
        Assert.That(peer.Multiplayer.Session.AiBonuses!.model, Is.Zero, "Local cosmetics are absent from room policy.");
        peer.Do(() => WithConsole(peer, adapter => Assert.That(adapter.Capture().aiBonuses is
            { healingPriority: 4, autoStop: true, model: 2, muteVoices: true }, Is.True)));
        run.Relay.Schedule(1, run.Relay.Now + .1, new LinkDrops(.3));
        run.RunUntil(() => peer.Multiplayer.IsReconnecting, 3, "disconnect");
        run.Host.Do(() => SettingsCommand(run.Host, "setAiBonuses", new()
            { damagePercent = 4, healingPercent = 17, healingPriority = 0, autoStop = false, model = 1 }));
        run.RunUntil(() => !peer.Multiplayer.IsReconnecting && peer.Multiplayer.IsConnected &&
            peer.Multiplayer.Session.AiBonuses is { healingPriority: 0, autoStop: false }, 10, "restored policy");
        peer.Do(() => WithConsole(peer, adapter => Assert.That(adapter.Capture().aiBonuses is
            { healingPriority: 0, autoStop: false, model: 2, muteVoices: true }, Is.True)));
        Assert.That(run.Host.Config.ReadAiBonuses() is { model: 1, muteVoices: false }, Is.True);
        peer.Do(peer.Multiplayer.LeaveSession);
        run.Host.Do(run.Host.Multiplayer.LeaveSession);
    }

    [Test]
    public void OnlyHostCanEditAndAReconnectingGuestNeverOverwritesPersonalSettings()
    {
        using var scope = new TestClient.RoomScope();
        var run = Lobby();
        var peer = run.Peers.Single();
        peer.Do(() => WithConsole(peer, adapter => Assert.Throws<InvalidOperationException>(() => Save(adapter, 66, 67))));
        run.Host.Do(() => WithConsole(run.Host, adapter => Assert.Throws<InvalidOperationException>(() => Save(adapter, -1, 1))));
        Assert.That(run.Host.Multiplayer.Session.AiBonuses is { damagePercent: 7, healingPercent: 31 }, Is.True);
        run.Host.Do(() => WithConsole(run.Host, adapter => Save(adapter, 0, 28)));
        run.RunUntil(() => peer.Multiplayer.Session.AiBonuses is { damagePercent: 0, healingPercent: 28 }, 3, "host update");
        run.Relay.Schedule(1, run.Relay.Now + .1, new LinkDrops(.3));
        run.RunUntil(() => peer.Multiplayer.IsReconnecting, 3, "guest disconnected");
        run.Host.Do(() => WithConsole(run.Host, adapter => Save(adapter, 12, 0)));
        run.RunUntil(() => !peer.Multiplayer.IsReconnecting && peer.Multiplayer.IsConnected &&
            peer.Multiplayer.Session.AiBonuses is { damagePercent: 12, healingPercent: 0 }, 10, "resynced bonuses");
        Assert.That(run.Host.Config.ReadAiBonuses() is { damagePercent: 12, healingPercent: 0 }, Is.True);
        Assert.That(peer.Config.ReadAiBonuses() is { damagePercent: 86, healingPercent: 93 }, Is.True);
        peer.Do(peer.Multiplayer.LeaveSession);
        Assert.That(peer.Multiplayer.Session.AiBonuses, Is.Null);
        Assert.That(peer.Config.ReadAiBonuses() is { damagePercent: 86, healingPercent: 93 }, Is.True);
        run.Host.Do(run.Host.Multiplayer.LeaveSession);
    }

    [Test]
    public void EdenGuestDelegationUsesHostValuesOnceAndHostBotsUseTheSamePair()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        ClientCombatRuntime? runtime = null, hostRuntime = null;
        var localHits = new List<CombatResolutionResult>();
        var hostHits = new List<CombatResolutionResult>();
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        static void CheckPartyReduction(TestClient client)
        {
            var hit = new IncomingHit(10000, 10000, 10000, 10000);
            var members = client.Game.World.Party.AllMembers().ToArray();
            Assert.That(members, Has.Length.EqualTo(8));
            foreach (var member in members)
                Assert.That(GlobalDamageReduction.Adjust(member, hit, 10000), Is.EqualTo(7300).Within(.01));
        }
        for (var i = 10; i < 270; ++i) inputs.Add((i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((8.05, 0, c =>
        {
            c.Game.PartyCombat!.ObserveSettlement += hostHits.Add;
            WithConsole(c, adapter =>
            {
                ControlOutcome? result = null;
                adapter.Begin(new() { action = "setAiBonuses", aiBonuses = new()
                    { damagePercent = 17, healingPercent = 32, tankReductionPercent = 27 } }, value => result = value);
                Assert.That(result?.Succeeded, Is.True, result?.Message);
            });
            CheckPartyReduction(c);
            var model = c.Game.PartyCombat.Model(c.Game.Player!)!;
            Assert.That(hostRuntime!.PlayerAiEnabled, Is.False);
            Assert.That(model.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
            Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
            Assert.That(hostRuntime.PlayerAiEnabled, Is.True);
            Assert.That(model.BonusForInput(null), Is.EqualTo(new CombatAiBonus(17, 32)));
            Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
            Assert.That(model.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
        }));
        inputs.Add((10.05, 1, c =>
        {
            Assert.That(c.Multiplayer.Session.AiBonuses is { damagePercent: 17, healingPercent: 32 }, Is.True);
            Assert.That(c.Config.AiDamageBonusPercent, Is.EqualTo(86));
            Assert.That(c.Config.AiTankReductionPercent, Is.EqualTo(10));
            CheckPartyReduction(c);
            Assert.That(runtime!.PlayerAiEnabled, Is.True);
            var model = c.Game.PartyCombat!.Model(c.Game.Player!)!;
            Assert.That(model.BonusForInput(null), Is.EqualTo(new CombatAiBonus(17, 32)));
            c.Game.PartyCombat.ObserveSettlement += localHits.Add;
        }));
        inputs.Add((23.05, 1, c => Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True)));
        inputs.Add((25.05, 1, c =>
        {
            Assert.That(runtime!.PlayerAiEnabled, Is.False);
            Assert.That(c.Game.PartyCombat!.Model(c.Game.Player!)!.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
        }));
        inputs.Add((26.5, 0, c =>
        {
            var damage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(row => row.role == (int)PartyRole.PhysRangedDps && row.job == 31).Sum(row => row.damage);
            var sent = c.StreamTaken.Select(s => s.Message).OfType<PeerCombatResultMessage>()
                .SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
            Assert.That(damage, Is.Positive);
            Assert.That(damage, Is.EqualTo(sent), "Replaying the owner's settled damage must not apply a second multiplier.");
        }));
        inputs.Add((27.05, 1, _ => runtime!.Dispose()));
        inputs.Add((27.25, 0, c =>
        {
            c.Game.Reset();
            hostRuntime!.Dispose();
        }));
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(PartyRole.PhysRangedDps, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (c.IsHost)
                {
                    c.Do(() => hostRuntime = new ClientCombatRuntime(c.Game));
                    c.Multiplayer.AssistedDragonsongInput = (_, _, _) => false;
                }
                else
                {
                    c.Config.SaveAiBonuses(Settings(86, 93));
                    c.Do(() => runtime = new ClientCombatRuntime(c.Game));
                }
            }, inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        foreach (var hits in new[] { hostHits, localHits })
        {
            var scaled = hits.Where(hit => hit.CalculationSteps?.GetValueOrDefault("aiDamageBonusPercent") == 17).ToArray();
            Assert.That(scaled, Is.Not.Empty);
            foreach (var hit in scaled)
                Assert.That(hit.NominalAmount, Is.EqualTo(decimal.Floor(hit.CalculationSteps!["beforeAiBonus"] * 1.17m)));
        }
        Assert.That(localHits.Any(h => h.CalculationSteps?.GetValueOrDefault("aiDamageBonusPercent") == 86), Is.False);
        Assert.That(hostHits.Any(h => h.CalculationSteps?.GetValueOrDefault("aiHealingBonusPercent") == 32), Is.True);
    }
}
