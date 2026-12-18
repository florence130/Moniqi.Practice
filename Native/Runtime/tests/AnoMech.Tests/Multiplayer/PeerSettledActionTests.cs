using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerSettledActionTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void DragonsongPeerManualActionSettlesLocallyAndHostAppliesOnlyTheResult()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        CombatJobModelBridge? model = null;
        long hostBefore = 0, hostAfter = 0, peerBefore = 0, peerAfter = 0, hostMeter = 0;
        int hostActionEffects = 0, localEffects = 0, localHits = 0, resultMessages = 0, resultEntries = 0;
        uint resultTarget = 0, resultInput = 0, resultAction = 0;
        uint resultDelta = 0;
        bool ownerSettledActed = false, hostRoomCombatNull = false, sameHealth = false;
        bool localEffectHasDamage = false, peerOnlySettled = false;
        bool peerSentActed = false, peerSentSettledActed = false, ownsAction = false;
        string modelFailure = "";
        string finalFailure = "";
        bool finalFaulted = false;
        int sourceInputs = 0, declinedInputs = 0, committedInputs = 0;
        bool hasQueuedInput = false, actionReady = false;
        SimEnemy? hostBoss = null;
        SimEnemy? peerBoss = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 22.8; t <= 28.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.5, 1, c =>
        {
            peerBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            c.Game.Player!.SetPosition(peerBoss.Position);
        }));
        inputs.Add((23.9, 0, c =>
        {
            hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            hostBefore = hostBoss.Health;
        }));
        inputs.Add((23.9, 1, c => peerBefore = peerBoss!.Health));
        inputs.Add((24.0, 1, c =>
        {
            runtime!.Tick();
            model = (CombatJobModelBridge?)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime);
            localHits = model?.SettledDirectHits ?? -1;
            ownsAction = runtime!.OwnsAction(new(PlayerActionStep.Resolved, ActionType.Action, 75,
                (ulong)c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null).GameObjectId, 0, 11));
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 75, (ulong)boss.GameObjectId, 0, 11));
            sourceInputs = ((System.Collections.ICollection)typeof(ClientCombatRuntime).GetField("playerSourceInputs", Private)!.GetValue(runtime)!).Count;
            declinedInputs = ((System.Collections.ICollection)typeof(ClientCombatRuntime).GetField("declinedHostileInputs", Private)!.GetValue(runtime)!).Count;
            TestContext.Out.WriteLine($"afterAct: faulted={model!.Faulted} failure={model.Failure} hits={model.SettledDirectHits} boss={boss.Health} effects={c.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 75)} localOwns={((PeerNatives?)typeof(MultiplayerManager).GetField("peerNatives", Private)!.GetValue(c.Multiplayer))?.LocalOwnsCombat}");
        }));
        inputs.Add((24.8, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            peerAfter = boss.Health;
            localEffects = c.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == 75);
            localEffectHasDamage = c.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == 75 &&
                effect.Effect.Targets?.Any(target => target.Effects?.Any(entry => entry.Type == 3) == true) == true);
            peerSentActed = c.StreamSent.Any(s => s.Message is ActedMessage { ActionId: 75 });
            peerSentSettledActed = c.StreamSent.Any(s => s.Message is ActedMessage { ActionId: 75, OwnerSettled: true });
            modelFailure = (string?)typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime) ?? "";
            modelFailure += " | " + (model!.Failure ?? "");
            sourceInputs = ((System.Collections.ICollection)typeof(ClientCombatRuntime).GetField("playerSourceInputs", Private)!.GetValue(runtime)!).Count;
            declinedInputs = ((System.Collections.ICollection)typeof(ClientCombatRuntime).GetField("declinedHostileInputs", Private)!.GetValue(runtime)!).Count;
            committedInputs = ((System.Collections.Generic.IEnumerable<string>)typeof(ClientCombatRuntime).GetField("playerModelCommitted", Private)!.GetValue(runtime)!).Count();
            var queue = typeof(ClientCombatRuntime).GetField("manualQueue", Private)!.GetValue(runtime)!;
            hasQueuedInput = (bool)queue.GetType().GetProperty("HasPending", Private)!.GetValue(queue)!;
            actionReady = model!.Actions().Any(action => action.ActionId == 75 && action.Ready);
        }));
        inputs.Add((25.2, 0, c =>
        {
            hostAfter = hostBoss!.Health;
            hostMeter = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.job == 22 && r.role == (int)PartyRole.MeleeDpsA).Sum(r => r.damage);
            hostActionEffects = c.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == 75);
            hostRoomCombatNull = typeof(MultiplayerManager).GetField("roomCombat", Private)!.GetValue(c.Multiplayer) == null;
            var received = runMessages(c).Where(m => m is PeerCombatResultMessage).Cast<PeerCombatResultMessage>().ToArray();
            resultMessages = received.Length;
            resultEntries = received.Sum(m => m.Results.Count);
            var first = received.FirstOrDefault();
            if (first is { Results.Count: > 0 })
            {
                resultInput = first.Input;
                resultAction = first.ActionId;
                resultTarget = first.Results[0].Target;
                resultDelta = first.Results[0].AppliedDelta;
            }
            ownerSettledActed = c.StreamTaken.Any(t => t.Message is ActedMessage { OwnerSettled: true, ActionId: 75 });
        }));
        inputs.Add((26.2, 1, c =>
        {
            finalFaulted = model!.Faulted;
            finalFailure = (model.Failure ?? "") + " | runtime=" +
                ((string?)typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime) ?? "");
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            peerAfter = boss.Health;
        }));
        inputs.Add((28.1, 1, c => runtime!.Dispose()));
        inputs.Add((28.5, 0, c => c.Game.Reset()));
        TestClient? peer = null;
        static IEnumerable<MpMessage> runMessages(TestClient c) => c.StreamTaken.Select(t => t.Message);
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost)
                {
                    peer = c;
                    c.Do(() => runtime = new ClientCombatRuntime(c.Game));
                }
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22),
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(20)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(model, Is.Not.Null);
        Assert.That(localHits, Is.Zero);
        Assert.That(ownsAction, Is.True);
        Assert.That(model!.SettledDirectHits, Is.EqualTo(1), $"must settle one direct hit; acted={peerSentActed} settledActed={peerSentSettledActed} failure={modelFailure} final={finalFailure} finalFaulted={finalFaulted} unsupported={model.UnsupportedActionReason} inputs={sourceInputs} declined={declinedInputs} committed={committedInputs} queued={hasQueuedInput} ready={actionReady} faulted={model.Faulted}\n{string.Join("\n", peer!.Log.Warnings.TakeLast(4))}");
        Assert.That(peerBefore - peerAfter, Is.GreaterThan(0), $"local HP {peerBefore}->{peerAfter}; effects={localEffects}");
        Assert.That(hostBefore - hostAfter, Is.EqualTo(resultDelta), $"host HP {hostBefore}->{hostAfter}; resultDelta={resultDelta} hostMeter={hostMeter}");
        // The host and peer worlds use different absolute HP scales for the same enemy. The
        // shared result is an absolute amount on the host; the owner's local copy applies the
        // same percentage and is then refreshed from the host's health ratio.
        var hostRatio = (double)(hostBefore - hostAfter) / hostBefore;
        var peerRatio = (double)(peerBefore - peerAfter) / peerBefore;
        Assert.That(peerRatio, Is.EqualTo(hostRatio).Within(0.00001),
            $"host HP {hostBefore}->{hostAfter}, peer HP {peerBefore}->{peerAfter}; resultDelta={resultDelta} hostMeter={hostMeter} hostRoomCombatNull={hostRoomCombatNull} ownerSettled={ownerSettledActed} hostEffects={hostActionEffects} hostFault={model.Faulted}");
        sameHealth = Math.Abs(peerRatio - hostRatio) < 0.00001;
        Assert.That(hostMeter, Is.EqualTo(hostBefore - hostAfter), "Host damage meter must credit the owner-settled delta once.");
        Assert.That(localEffects, Is.EqualTo(1));
        Assert.That(hostActionEffects, Is.EqualTo(1), "The host should only show the action animation for the owner-settled input.");
        Assert.That(ownerSettledActed, Is.True);
        Assert.That(resultMessages, Is.EqualTo(1));
        Assert.That(resultEntries, Is.EqualTo(1));
        Assert.That(resultInput, Is.EqualTo(11));
        Assert.That(resultAction, Is.EqualTo(75));
        Assert.That(resultTarget, Is.Not.Zero);
        Assert.That(hostRoomCombatNull, Is.True, "The host must not create a RoomPlayerCombat model to settle the peer action.");
        Assert.That(peer is not null && peer.StreamSent.Any(s => s.Message is PeerCombatResultMessage), Is.True);
    }
}
