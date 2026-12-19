using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerSeatMedicineTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void DragonsongPeerOwnsLocalSeatModelAndConsumesOneManualTincture()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        CombatJobModelBridge? model = null;
        bool modelBound = false, hadNoTincture = false, applied = false, repeatedRejected = false;
        bool noItemActed = false, hostBossUnchanged = false, hostSeatTinctureSynced = false;
        decimal resourceBefore = -1, resourceAfter = -1;
        int tinctureCount = 0;
        int localReleases = 0;
        double cooldownNext = 0;
        uint item = 0;
        long hostHealthBefore = 0, hostHealthAfter = 0;
        SimPlayer? peerPlayer = null;
        SimEnemy? hostBoss = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        // TestClient.Frame does not run the plugin's combat runtime tick; drive the peer's own runtime.
        for (double t = 22.8; t <= 28.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.9, 0, c =>
        {
            hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            hostHealthBefore = hostBoss.Health;
        }));
        Action<TestClient> pressItem = c =>
        {
            runtime!.Tick();
            peerPlayer = c.Game.Player!;
            model = (CombatJobModelBridge?)typeof(ClientCombatRuntime)
                .GetField("playerModel", Private)!.GetValue(runtime);
            var actor = typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.GetValue(runtime);
            modelBound = model != null && ReferenceEquals(actor, peerPlayer) && model.Snapshot.GetProperty("level").GetInt32() == 90;
            hadNoTincture = model != null && model.Resource("TINCTURE") == 0 &&
                peerPlayer.ActiveStatuses.All(status => status.StatusId != 49);
            item = 39727; // Level 90 melee tincture selected by the shared medicine profile for DRG.
            resourceBefore = model?.Resource("TINCTURE") ?? -1;
            runtime!.ObserveAccepted(new PlayerAction(PlayerActionStep.Resolved, ActionType.Item, item, 0, 0, 70));
            noItemActed = c.StreamSent.All(entry => entry.Message is not ActedMessage { ActionType: ActionType.Item });
        };
        inputs.Add((24.0, 1, pressItem));
        inputs.Add((24.8, 1, c =>
        {
            var player = c.Game.Player!;
            resourceAfter = model!.Resource("TINCTURE");
            applied = model!.Resource("TINCTURE") == 1 && player.ActiveStatuses.Any(status => status.StatusId == 49);
            tinctureCount = player.ActiveStatuses.Count(status => status.StatusId == 49);
            var cooldown = model.Snapshot.GetProperty("cooldowns").EnumerateArray()
                .Single(row => row.GetProperty("key").GetString() == "cd_TINCTURE");
            cooldownNext = cooldown.GetProperty("nextStack").GetDouble();
            var beforeRepeated = model.Snapshot.GetRawText();
            runtime!.ObserveAccepted(new PlayerAction(PlayerActionStep.Resolved, ActionType.Item, item, 0, 0, 71));
            repeatedRejected = model.Snapshot.GetRawText() == beforeRepeated &&
                player.ActiveStatuses.Count(status => status.StatusId == 49) == 1;
            localReleases = c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId &&
                e.Effect.ActionId == 846 && e.Effect.AnimationTarget == player.GameObjectId);
        }));
        inputs.Add((26.0, 0, c =>
        {
            hostHealthAfter = hostBoss!.Health;
            hostBossUnchanged = hostHealthAfter == hostHealthBefore;
            hostSeatTinctureSynced = c.Game.World.Party.Get(PartyRole.MeleeDpsA) is { } seat &&
                seat.ActiveStatuses.Any(status => status.StatusId == 49 && status.SourceObject == seat.GameObjectId &&
                    CombatAttributeReader.DecodeConsumable(49, status.Stacks) == new CombatConsumableSelection(item, true));
        }));
        inputs.Add((28.1, 1, c => runtime!.Dispose()));
        inputs.Add((28.5, 0, c => c.Game.Reset()));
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
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(20)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(modelBound, Is.True);
        Assert.That(hadNoTincture, Is.True);
        Assert.That(resourceBefore, Is.Zero);
        Assert.That(resourceAfter, Is.EqualTo(1));
        Assert.That(applied, Is.True);
        Assert.That(tinctureCount, Is.EqualTo(1));
        Assert.That(localReleases, Is.EqualTo(1));
        Assert.That(cooldownNext, Is.GreaterThan(0));
        Assert.That(repeatedRejected, Is.True);
        Assert.That(noItemActed, Is.True);
        Assert.That(hostBossUnchanged, Is.True);
        Assert.That(hostSeatTinctureSynced, Is.True, "The host applies the owner's Tincture status result once.");
    }
}
