using System.Reflection;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerEdenOwnershipTests
{
    [Test]
    public void UsurperStartKeepsTheOpeningActorAndLocalClockThroughTheCountdown()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.p2");
        ClientCombatRuntime? runtime = null;
        SimEnemy? opening = null;
        CombatJobModelBridge? model = null;
        float pullAt = 0;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (int i = 0; i < 190; i++) inputs.Add((1 + i * .1, 1, _ => runtime!.Tick()));
        var destination = new Vector3(7, 0, -9);
        inputs.Add((3.05, 0, c =>
        {
            var world = c.Game.World;
            var seat = (SimPartyNpc)world.Party.Get(PartyRole.CasterDps)!;
            Assert.That(seat.AiEnabled, Is.False);
            Assert.That(FruPositioning.CanTimePartyCast(world, seat), Is.True);
            new FruPositioning(world).Move(_ => destination, role => role == seat.Role, world.Events.Elapsed + 4);
        }));
        inputs.Add((3.35, 1, c =>
        {
            Assert.That(c.Game.Player!.MoveDestination, Is.EqualTo(destination));
            Assert.That(c.Game.Player.CastMoveDeadline, Is.GreaterThan(c.Game.Events.Elapsed));
        }));
        inputs.Add((5.15, 0, c =>
        {
            var world = c.Game.World;
            world.Party.Get(PartyRole.CasterDps)!.StopMoving();
            new FruPositioning(world).HoldDiamondDustFacing(new(0, 0, -15),
                AnoMech.Scenarios.Fru.P2DiamondDust.FruP2DiamondDustState.IceStart - 1.5f);
        }));
        inputs.Add((5.5, 1, c => Assert.That(c.Game.Player!.HoldingAiFacing, Is.True)));
        inputs.Add((7.25, 1, c => Assert.That(c.Game.Player!.HoldingAiFacing, Is.False)));
        inputs.Add((8.05, 1, c =>
        {
            var timeline = new PeerFruPartyEncounter(c.Game.World);
            Assert.That(timeline.StartingPhase, Is.EqualTo(EdenPhase.Usurper));
            Assert.That(timeline.PartyPreparation, Is.True);
            Assert.That(timeline.CountdownRemaining, Is.InRange(5f, 10f));
            pullAt = c.Game.Events.Elapsed + timeline.CountdownRemaining!.Value;
            opening = timeline.CountdownTarget;
            Assert.That(opening?.BNpcBaseId, Is.EqualTo((uint)EdenActor.Usurper));
            model = c.Game.PartyCombat!.Model(c.Game.Player!);
            Assert.That(model, Is.Not.Null);
        }));
        inputs.Add((19.05, 1, c =>
        {
            var timeline = new PeerFruPartyEncounter(c.Game.World);
            var plan = c.Multiplayer.EdenPlan!;
            Assert.That(timeline.PartyPreparation, Is.False);
            Assert.That(timeline.CombatPhase, Is.EqualTo(EdenPhase.Usurper));
            Assert.That(timeline.PhaseStartedAt, Is.EqualTo(pullAt).Within(.1));
            Assert.That(timeline.CountdownTarget, Is.Null);
            Assert.That(timeline.DamageTargets.Single(), Is.SameAs(opening));
            var interval = timeline.NextIntermission(opening!);
            Assert.That(interval?.TargetableFor, Is.GreaterThan(0));
            Assert.That(interval?.HiddenFor, Is.GreaterThan(0));
            var receive = typeof(MultiplayerManager).GetMethod("ReceiveRoomFeedback", Private)!;
            foreach (var (pull, generation) in new[] { (Guid.NewGuid(), plan.Generation + 1),
                (c.Multiplayer.Session.PullId, plan.Generation - 1) })
                receive.Invoke(c.Multiplayer, [new RoomCombatFeedbackMessage(pull, [], [])
                    { Eden = plan with { Generation = generation, Phase = EdenPhase.Fatebreaker } }]);
            receive.Invoke(c.Multiplayer, [new RoomCombatFeedbackMessage(c.Multiplayer.Session.PullId, [], [])
                { Eden = plan with { Preparing = true, PullAt = pullAt } }]);
            Assert.That(c.Multiplayer.EdenPlan, Is.SameAs(plan));
            Assert.That(c.Game.PartyCombat!.Model(c.Game.Player!), Is.SameAs(model));
        }));
        inputs.Add((20.05, 1, _ => runtime!.Dispose()));
        inputs.Add((20.25, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(PartyRole.CasterDps, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42;
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [Test]
    public void EdenControlTransferPreservesTheSeatAndMedicineCooldown()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        ClientCombatRuntime? runtime = null;
        CombatJobModelBridge? initial = null;
        Delegate? firstBinding = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 17; t < 27; t += .1) inputs.Add((t, 1, _ => runtime!.Tick()));
        inputs.Add((19.02, 1, c =>
        {
            initial = c.Game.PartyCombat!.Model(c.Game.Player!);
            runtime!.ObserveAccepted(new(PlayerActionStep.Resolved, ActionType.Item, CombatGear100.For(31).MedicineItem, 0, 0, 71));
        }));
        inputs.Add((20.02, 1, c =>
        {
            Assert.That(initial!.Resource("TINCTURE"), Is.EqualTo(1));
            Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
        }));
        inputs.Add((21.52, 1, c =>
        {
            firstBinding = c.Game.PartyCombat!.RequestPlayerInput;
            Assert.That(firstBinding, Is.Not.Null);
        }));
        inputs.Add((22.02, 1, c =>
        {
            Assert.That(runtime!.PlayerAiEnabled, Is.True);
            Assert.That(c.Game.PartyCombat!.RequestPlayerInput, Is.SameAs(firstBinding));
            Assert.That(c.Game.PartyCombat.RequestPlayerField, Is.Not.Null);
            Assert.That(c.Game.PartyCombat!.ExistingPlayerModel(c.Game.Player!), Is.SameAs(initial));
            Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
        }));
        inputs.Add((25.02, 1, c =>
        {
            Assert.That(c.Multiplayer.OwnAiConfirmed && !runtime!.PlayerAiEnabled, Is.True);
            Assert.That(c.Game.PartyCombat!.RequestPlayerInput, Is.Null);
            Assert.That(c.Game.PartyCombat.RequestPlayerField, Is.Null);
            Assert.That(c.Game.PartyCombat!.ExistingPlayerModel(c.Game.Player!), Is.SameAs(initial));
            Assert.That(initial!.Resource("TINCTURE"), Is.EqualTo(1));
            var remaining = initial.Snapshot.GetProperty("cooldowns").EnumerateArray()
                .Single(row => row.GetProperty("key").ValueEquals("cd_TINCTURE")).GetProperty("nextStack").GetDouble();
            Assert.That(remaining, Is.InRange(263, 265));
            Assert.That(runtime!.TryUseQuickMedicine(out _), Is.False);
        }));
        inputs.Add((27.1, 1, _ => runtime!.Dispose()));
        inputs.Add((27.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.PhysRangedDps, false)],
            roomDuty: duty, immortal: true, publishDuty: true, configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => false;
                else c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inputs: inputs);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void EdenPeerOwnsLocalPlayerPartyAndHostAppliesOnlyTheResult()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        ClientCombatRuntime? runtime = null;
        CombatParty100? party = null;
        CombatJobModelBridge? model = null;
        long hostPeerDamage = 0, resultDelta = 0;
        int resultMessages = 0, localEffects = 0;
        bool peerPartyPresent = false, ownerMessage = false, localHits = false, hostRoomCombat = false;
        uint resultInput = 0, resultAction = 0;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 17.0; t <= 25.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((17.8, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
            c.Game.Player!.SetPosition(boss.Position);
        }));
        inputs.Add((18.0, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
            c.Fake.UserActions.Act(new(PlayerActionStep.CastStarted, ActionType.Action, 34650, (ulong)boss.GameObjectId, 1.5f, 21));
        }));
        inputs.Add((19.6, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 34650, (ulong)boss.GameObjectId, 0f, 21));
        }));
        inputs.Add((24.0, 0, c =>
        {
            hostPeerDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.role == (int)PartyRole.CasterDps && r.job == 42).Sum(r => r.damage);
            var messages = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>().ToArray();
            resultMessages = messages.Length;
            resultDelta = messages.SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
            var first = messages.FirstOrDefault();
            if (first != null)
            {
                resultInput = first.Input;
                resultAction = first.ActionId;
            }
            ownerMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true });
            hostRoomCombat = typeof(MultiplayerManager).GetField("roomCombat", Private)!.GetValue(c.Multiplayer) != null;
        }));
        inputs.Add((24.0, 1, c =>
        {
            peerPartyPresent = c.Game.PartyCombat is not null;
            party = c.Game.PartyCombat;
            model = party?.Model(c.Game.Player!);
            localHits = model != null && (model.SettledDirectHits > 0 || !model.Faulted);
            localEffects = c.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == 34650);
        }));
        inputs.Add((24.5, 1, c => runtime!.Dispose()));
        inputs.Add((25.0, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42;
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(15)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(peerPartyPresent, Is.True, "Eden peer must own a local CombatParty100.");
        Assert.That(party, Is.Not.Null);
        Assert.That(model, Is.Not.Null);
        Assert.That(localHits, Is.True, $"local Eden model missing settlement; faulted={model!.Faulted} failure={model.Failure}");
        Assert.That(localEffects, Is.GreaterThan(0));
        Assert.That(ownerMessage, Is.True);
        Assert.That(resultMessages, Is.GreaterThan(0));
        Assert.That(resultAction, Is.EqualTo(34650));
        Assert.That(resultInput, Is.EqualTo(21));
        Assert.That(resultDelta, Is.GreaterThan(0));
        Assert.That(hostPeerDamage, Is.EqualTo(resultDelta), $"host meter CasterDps/42={hostPeerDamage}, owner resultDelta={resultDelta}");
        Assert.That(hostRoomCombat, Is.False);
    }

    [Test]
    public void EdenPeerManualItemAndAutoAttackSettleLocallyAndReachHost()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        ClientCombatRuntime? runtime = null;
        CombatParty100? party = null;
        CombatJobModelBridge? model = null;
        long hostPeerDamage = 0, resultDelta = 0;
        int resultMessages = 0, autoMessages = 0;
        bool hostTincture = false, localTincture = false, localAuto = false, ownerMessage = false;
        uint medicine = CombatGear100.For(42).MedicineItem;
        int localReleases = 0;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 17.0; t <= 27.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((17.8, 1, c =>
        {
            var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
            c.Game.Player!.SetPosition(boss.Position);
            c.Fake.PlayerInput.AutoAttackTargetId = (ulong)boss.GameObjectId;
        }));
        inputs.Add((19.0, 1, c =>
        {
            party = c.Game.PartyCombat;
            model = party?.Model(c.Game.Player!);
            runtime!.ObserveAccepted(new PlayerAction(PlayerActionStep.Resolved, ActionType.Item, medicine, 0, 0, 71));
        }));
        inputs.Add((26.0, 0, c =>
        {
            hostPeerDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.role == (int)PartyRole.CasterDps && r.job == 42).Sum(r => r.damage);
            var messages = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>().ToArray();
            resultMessages = messages.Length;
            autoMessages = messages.Count(m => m.Results.Any(e => e.Automatic));
            resultDelta = messages.SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
            hostTincture = c.Game.World.Party.Get(PartyRole.CasterDps) is { } seat &&
                seat.ActiveStatuses.Any(status => status.StatusId == 49 && status.SourceObject == seat.GameObjectId &&
                    CombatAttributeReader.DecodeConsumable(49, status.Stacks) ==
                    new CombatConsumableSelection(medicine, true));
            ownerMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true });
        }));
        inputs.Add((26.0, 1, c =>
        {
            localTincture = c.Game.Player!.ActiveStatuses.Any(status => status.StatusId == 49) &&
                model?.Resource("TINCTURE") > 0;
            localReleases = c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player.EntityId &&
                e.Effect.ActionId == 846 && e.Effect.AnimationTarget == c.Game.Player.GameObjectId);
            localAuto = model?.SettledAutoHits > 0;
        }));
        inputs.Add((27.1, 1, c => { c.Fake.PlayerInput.AutoAttackTargetId = 0; runtime!.Dispose(); }));
        inputs.Add((27.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42;
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(15)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(party, Is.Not.Null);
        Assert.That(model, Is.Not.Null);
        Assert.That(ownerMessage, Is.True);
        Assert.That(localTincture, Is.True, $"local Eden Tincture missing; faulted={model!.Faulted} failure={model.Failure}");
        Assert.That(localAuto, Is.True, $"local Eden auto attack missing; faulted={model.Faulted} failure={model.Failure}");
        Assert.That(hostTincture, Is.True, "Host Eden actor must receive the owner Tincture status.");
        Assert.That(localReleases, Is.EqualTo(1));
        Assert.That(resultMessages, Is.GreaterThan(0));
        Assert.That(autoMessages, Is.GreaterThan(0));
        Assert.That(resultDelta, Is.GreaterThan(0));
        Assert.That(hostPeerDamage, Is.EqualTo(resultDelta), $"host meter={hostPeerDamage}, owner resultDelta={resultDelta}");
    }

    [Test]
    public void EdenDelegatedPeerRunsExistingFruAiLocallyAndHostStopsBot()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        ClientCombatRuntime? runtime = null;
        long hostPeerDamage = 0, resultDelta = 0, priorHostPeerDamage = 0, priorResultDelta = 0;
        int resultMessages = 0;
        bool ownerMessage = false, hostBotWasAi = false, hostBotAiDisabled = false, localAi = false;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 17.0; t <= 44.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((18.0, 0, c =>
        {
            hostBotWasAi = c.Game.World.Party.Get(PartyRole.CasterDps) is SimPartyNpc;
        }));
        inputs.Add((30.0, 0, c =>
        {
            priorHostPeerDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.role == (int)PartyRole.CasterDps && r.job == 31).Sum(r => r.damage);
            priorResultDelta = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                .SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
        }));
        inputs.Add((43.0, 0, c =>
        {
            hostPeerDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.role == (int)PartyRole.CasterDps && r.job == 31).Sum(r => r.damage);
            var messages = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>().ToArray();
            resultMessages = messages.Length;
            resultDelta = messages.SelectMany(m => m.Results).Sum(entry => (long)entry.AppliedDelta);
            ownerMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true, OwnsAi: true });
            hostBotAiDisabled = c.Game.World.Party.Get(PartyRole.CasterDps) is SimPartyNpc { AiEnabled: false };
        }));
        inputs.Add((43.0, 1, c =>
        {
            localAi = c.Game.PartyCombat is AnoMech.Scenarios.Fru.Encounter.FruPartyCombat &&
                c.Multiplayer.DebugBotControlled && c.Multiplayer.OwnAiConfirmed;
        }));
        inputs.Add((44.1, 1, c => runtime!.Dispose()));
        inputs.Add((44.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, true)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(15)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(localAi, Is.True);
        Assert.That(ownerMessage, Is.True, "The delegated peer must announce that it owns its local AI seat.");
        Assert.That(hostBotWasAi, Is.True);
        Assert.That(hostBotAiDisabled, Is.True, "The host bot AI for the owner-driven Eden seat must stop.");
        Assert.That(resultMessages, Is.GreaterThan(0), string.Join("\n", run.Peers.SelectMany(c => c.Log.Warnings).TakeLast(15)));
        Assert.That(resultDelta, Is.GreaterThan(0));
        Assert.That(hostPeerDamage - priorHostPeerDamage, Is.EqualTo(resultDelta - priorResultDelta),
            $"host meter {priorHostPeerDamage}->{hostPeerDamage}, owner resultDelta {priorResultDelta}->{resultDelta}");
    }
}
