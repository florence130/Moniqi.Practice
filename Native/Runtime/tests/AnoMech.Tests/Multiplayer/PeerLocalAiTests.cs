using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerLocalAiTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void DragonsongPeerManualAutoAttackSettlesLocallyAndHostDoesNotRunRoomCombat()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        CombatJobModelBridge? model = null;
        long hostBefore = 0, hostAfter = 0, hostMeter = 0, resultDelta = 0;
        int autoMessages = 0, localEffects = 0;
        bool hostRoomCombatNull = false, ownerMessage = false, applied = false;
        SimEnemy? hostBoss = null;
        SimEnemy? peerBoss = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 22.8; t <= 34.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.5, 1, c =>
        {
            peerBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            c.Game.Player!.SetPosition(peerBoss.Position);
            c.Fake.PlayerInput.AutoAttackTargetId = (ulong)peerBoss.GameObjectId;
        }));
        inputs.Add((23.9, 0, c =>
        {
            hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            hostBefore = hostBoss.Health;
        }));
        inputs.Add((24.4, 1, c =>
        {
            model = (CombatJobModelBridge?)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime);
        }));
        inputs.Add((33.0, 0, c =>
        {
            hostAfter = hostBoss!.Health;
            hostMeter = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.job == 22 && r.role == (int)PartyRole.MeleeDpsA).Sum(r => r.damage);
            var received = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>().ToArray();
            autoMessages = received.Count(m => AutoAttackHandler.IsAutoAttack(m.ActionId));
            resultDelta = received.Where(m => AutoAttackHandler.IsAutoAttack(m.ActionId))
                .SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
            hostRoomCombatNull = typeof(MultiplayerManager).GetField("roomCombat", Private)!.GetValue(c.Multiplayer) == null;
            ownerMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true, OwnsAi: false });
        }));
        inputs.Add((33.0, 1, c =>
        {
            applied = model!.SettledAutoHits > 0;
            localEffects = c.Fake.BattleCharas.ActionEffects.Count(effect => AutoAttackHandler.IsAutoAttack(effect.Effect.ActionId));
        }));
        inputs.Add((34.1, 1, c => { c.Fake.PlayerInput.AutoAttackTargetId = 0; runtime!.Dispose(); }));
        inputs.Add((34.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22),
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(12)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(model, Is.Not.Null);
        Assert.That(applied, Is.True, $"local auto hits={model!.SettledAutoHits} faulted={model.Faulted} failure={model.Failure}");
        Assert.That(localEffects, Is.GreaterThan(0));
        Assert.That(autoMessages, Is.GreaterThan(0));
        Assert.That(resultDelta, Is.GreaterThan(0));
        Assert.That(hostBefore - hostAfter, Is.EqualTo(resultDelta), $"host HP {hostBefore}->{hostAfter}, resultDelta={resultDelta}, hostMeter={hostMeter}");
        Assert.That(hostMeter, Is.EqualTo(hostBefore - hostAfter));
        Assert.That(hostRoomCombatNull, Is.True);
        Assert.That(ownerMessage, Is.True);
    }

    [Test]
    public void DragonsongDelegatedPeerKeepsHostBotAiAndDoesNotClaimLocalAi()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        long hostBotDamage = 0;
        bool hostBotWasNpc = false, hostBotAiEnabled = false, ownerAiMessage = false, peerLocalAi = false;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 22.8; t <= 32.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.5, 1, c =>
        {
            var peerBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            c.Game.Player!.SetPosition(peerBoss.Position);
        }));
        inputs.Add((25.0, 0, c =>
        {
            hostBotWasNpc = c.Game.World.Party.Get(PartyRole.MeleeDpsA) is SimPartyNpc;
            hostBotAiEnabled = c.Game.World.Party.Get(PartyRole.MeleeDpsA) is SimPartyNpc { AiEnabled: true };
        }));
        inputs.Add((25.0, 1, c => peerLocalAi = runtime!.PlayerAiEnabled));
        inputs.Add((30.0, 0, c =>
        {
            hostBotDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.job == 22 && r.role == (int)PartyRole.MeleeDpsA).Sum(r => r.damage);
            ownerAiMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true, OwnsAi: true });
        }));
        inputs.Add((32.1, 1, c => runtime!.Dispose()));
        inputs.Add((32.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, true)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22),
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(12)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(hostBotWasNpc, Is.True);
        Assert.That(hostBotAiEnabled, Is.True, "The host bot must stay active for a delegated DSR seat until local AI is complete.");
        Assert.That(ownerAiMessage, Is.False, "The delegated DSR peer must not claim local AI ownership.");
        Assert.That(peerLocalAi, Is.False);
        Assert.That(hostBotDamage, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void DragonsongHandoverFinishesAnAcceptedCastOnItsOriginalOwner()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        PlayerAction? cast = null;
        var hostPresses = 0;
        var health = new Dictionary<uint, uint>();
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i < 75; i++) inputs.Add((22.8 + i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((24.01, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.Targetable && e.SpawnConfig.IsHostile);
            c.Game.Player!.SetPosition(boss.Position);
            cast = new(PlayerActionStep.CastStarted, ActionType.Action, 152, boss.GameObjectId.Id, 2.5f, 41);
            c.Fake.UserActions.Act(cast);
            Assert.That(runtime!.AwaitingSeatRelease, Is.True);
            Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
        }));
        inputs.Add((25.6, 0, c =>
        {
            Assert.That(c.Game.World.Party.Get(PartyRole.CasterDps) is SimPartyNpc { AiEnabled: false }, Is.True);
            foreach (var enemy in c.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive))
                health[enemy.EntityId] = enemy.Health;
        }));
        inputs.Add((26.55, 1, c => c.Fake.UserActions.Act(cast! with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })));
        inputs.Add((29.6, 1, c =>
        {
            var hits = runtime!.Results.Where(r => r.ActionId == 152).ToArray();
            Assert.That(hits.Count(r => r is { IssuedSequence: 41, State: "applied", AppliedDelta: > 0 }), Is.EqualTo(1),
                string.Join(" | ", hits.Select(r => $"{r.IssuedSequence} {r.State} {r.Reason} {r.AppliedDelta}")) +
                " " + string.Join(" | ", c.Log.Warnings.TakeLast(3)));
        }));
        inputs.Add((29.8, 0, c =>
        {
            var messages = c.StreamTaken.Select(row => row.Message).ToArray();
            Assert.That(messages.OfType<ActedMessage>().Count(a => a is { Input: 41, Step: PlayerActionStep.Resolved, OwnerSettled: true }), Is.EqualTo(1));
            var hit = messages.OfType<PeerCombatResultMessage>().Single(m => m is { Input: 41, ActionId: 152 }).Results.Single();
            var boss = c.Game.World.Children.OfType<SimEnemy>().Single(e => e.EntityId == hit.Target);
            Assert.That(health[hit.Target] - boss.Health, Is.EqualTo(hit.AppliedDelta), "One settled hit on the host.");
            Assert.That(c.Game.World.Party.Get(PartyRole.CasterDps) is SimPartyNpc { AiEnabled: true }, Is.True);
        }));
        inputs.Add((30.4, 1, _ => runtime!.Dispose()));
        inputs.Add((30.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)],
            roomDuty: duty, immortal: true, publishDuty: true, configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => { hostPresses++; return false; };
                else c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 25), inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(hostPresses, Is.Zero);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [Test]
    public void DragonsongManualPeerTogglingAiOnRevokesLocalOwnershipForHostBot()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        bool toggleAccepted = false, hostPuppetDriven = false, hostSawOwnerRevocation = false, peerAi = true;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 22.8; t <= 28.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.5, 1, c => toggleAccepted = c.Multiplayer.SetDebugBotControlled(true)));
        inputs.Add((26.0, 0, c =>
        {
            var ownership = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatOwnershipMessage>().ToArray();
            hostSawOwnerRevocation = ownership.Any(m => m.OwnsJob) && ownership.Any(m => !m.OwnsJob);
            hostPuppetDriven = c.Game.World.Party.Get(PartyRole.MeleeDpsA) is SimPartyNpc { AiEnabled: true };
        }));
        inputs.Add((26.0, 1, c => peerAi = runtime!.PlayerAiEnabled));
        inputs.Add((28.1, 1, c => runtime!.Dispose()));
        inputs.Add((28.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => false;
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22),
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(12)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(toggleAccepted, Is.True, "The live AI toggle must be accepted by CanChangeLiveSeatAi.");
        Assert.That(hostSawOwnerRevocation, Is.True, "The peer must revoke local ownership after the host accepts AI driving.");
        Assert.That(hostPuppetDriven, Is.True, "The host must drive the delegated seat again.");
        Assert.That(peerAi, Is.False, "DSR keeps the old host-bot path until full local AI parity exists.");
    }
}
