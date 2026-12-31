using System.Reflection;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class PeerLocalAiTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [TestCase(PartyRole.MeleeDpsA, 22, 7548u, true)]
    [TestCase(PartyRole.MeleeDpsA, 22, 7548u, false)]
    [TestCase(PartyRole.RegenHealer, 24, 7559u, true)]
    public void SanctityPeerUsesItsOwnResistanceOnlyForAnOuterTower(PartyRole seat, int jobId, uint actionId, bool outer)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i <= 64; i++) inputs.Add((3 + i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((4.2, 0, c =>
        {
            var world = c.Game.World;
            world.Numbers = DragonsongNumbers.For("P2", DragonsongFight.Of(world));
            DragonsongFight.WatchKnockback(world, DragonsongConstants.BNpcBaseId.SerGrinnaux,
                DragonsongConstants.ActionId.FaithUnmoving, role => outer && role == seat);
            var caster = world.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,
                NameId: DragonsongConstants.BNpcNameId.SerGrinnaux, Level: 90))!;
            world.Events.Add(.2f, () => caster.Cast(DragonsongActions.FaithUnmoving));
        }));
        inputs.Add((6.5, 1, c =>
        {
            Assert.That(runtime!.PlayerAiEnabled, Is.True);
            var view = DragonsongFight.Of(c.Game.World)!;
            Assert.That(view.RoomProjection, Is.True);
            Assert.That(view.RoomPlan(c.Game.World).ShouldResist(seat), Is.EqualTo(outer));
            var knight = c.Game.World.Children.OfType<SimEnemy>().Single(e => e.Proxy?.CastActionId == DragonsongConstants.ActionId.FaithUnmoving);
            Assert.That(knight.Casting.ActionId, Is.EqualTo(DragonsongConstants.ActionId.FaithUnmoving));
            Assert.That(knight.Casting.Revision, Is.Positive);
        }));
        inputs.Add((7.95, 0, c =>
        {
            var actor = c.Game.World.Party.Get(seat)!;
            var requests = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>()
                .Where(a => a.Step == PlayerActionStep.Resolved && a.ActionId == actionId).ToArray();
            Assert.That(requests, Has.Length.EqualTo(outer ? 1 : 0));
            Assert.That(requests.All(r => r.OwnerSettled), Is.True);
            Assert.That(actor.HasConfirmedKnockbackImmunity, Is.EqualTo(outer));
        }));
        inputs.Add((9.5, 1, _ => runtime!.Dispose()));
        inputs.Add((9.7, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(seat, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => false;
                else c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : jobId), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ClaimedSeatUsesEncounterVitalsUntilTheRunActuallyEnds(int level)
    {
        // The final guest.Do below reactivates its services after Play has restored the caller.
        using var services = new TestClient.RoomScope();
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == (level == 90 ? "dragonsong.combat90" : "fru.full"));
        ClientCombatRuntime? runtime = null;
        uint original = 0, expected = 0, atTeardown = 0;
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(PartyRole.MeleeDpsA, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = (byte)level;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)19 : (byte)22;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (c.IsHost) return;
                original = c.Fake.BattleCharas.Player.MaxHealth;
                c.Do(() => runtime = new ClientCombatRuntime(c.Game));
                c.Game.RunEnding += _ => atTeardown = c.Fake.BattleCharas.Player.MaxHealth;
            }, inLobby: level == 90 ? c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22) : null,
            inputs: [
                (2, 1, _ => runtime!.Tick()),
                (3, 1, c =>
                {
                    var player = c.Game.Player!;
                    if (level == 90)
                    {
                        var roster = c.Game.World.Party.AllMembers().Select(p => (uint)p.Proxy!.ClassJob).ToArray();
                        Assert.That(roster, Has.Length.EqualTo(8));
                        Assert.That(NpcCombatPresets.TryGet(22, out var preset), Is.True);
                        var composed = CombatConfiguredPartyAttributes.ComposeNpc(preset!, roster);
                        var model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime)!;
                        Assert.That(model.BaseNumericProfile, Is.EqualTo(composed.Profile));
                        expected = CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!, composed);
                    }
                    else expected = CombatGear100.For(22).Hp;
                    Assert.That(expected, Is.Not.EqualTo(original));
                    Assert.That(player.MaxHealth, Is.EqualTo(expected));
                    Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
                }),
                (3.6, 1, c =>
                {
                    runtime!.Tick();
                    Assert.That(c.Game.Player!.MaxHealth, Is.EqualTo(expected));
                }),
                (4, 0, c => c.Game.Reset()),
            ]);
        var guest = run.Peers.Single();
        try
        {
            Assert.That(run.Failure, Is.Null);
            Assert.That(run.InputsLeft, Is.Zero);
            Assert.That(run.Relay.Rejected, Is.Empty);
            Assert.That(atTeardown, Is.EqualTo(original));
            Assert.That(guest.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(original));
            Assert.That(runtime!.OwnsJobState, Is.False);
        }
        finally { guest.Do(() => runtime?.Dispose()); }
    }

    [Test]
    public void DelegatedNavigationUsesLocalInputAndTheHostOnlyFollowsReportedPositions()
    {
        const PartyRole seat = PartyRole.MeleeDpsA;
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        var goal = new Vector3(11, 0, 6);
        var manual = new Vector3(-7, 0, -3);
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (var i = 0; i < 55; i++) inputs.Add((3 + i * .1, 1, _ => runtime!.Tick()));
        inputs.Add((4.1, 0, c =>
        {
            var bot = (SimPartyNpc)c.Game.World.Party.Get(seat)!;
            Assert.That(c.Multiplayer.RemoteCombatSeat(bot), Is.True);
            Assert.That(bot.AiEnabled, Is.False);
            Assert.That(bot.SimulatedWalk!.AssignToOwner, Is.True);
            bot.UseSprint(10);
            Assert.That(bot.HasStatus(50), Is.False, "A direct host request cannot spend the owner's Sprint.");
            var speed = AiManager.TravelSpeed(c.Game.World, bot, 12, sprint: true);
            Assert.That(bot.HasStatus(50), Is.False, "The host cannot grant a guest's Sprint.");
            bot.MovePreciselyTo(goal, speed, .1f);
            bot.CastMoveDeadline = c.Game.Events.Elapsed + 4;
        }));
        inputs.Add((4.5, 1, c =>
        {
            Assert.That(runtime!.PlayerAiEnabled, Is.True);
            Assert.That(c.Game.Player!.HasStatus(50), Is.True, "The owning model releases Sprint.");
            Assert.That(c.Game.Player.CastMoveDeadline, Is.GreaterThan(c.Game.Events.Elapsed));
            Assert.That(c.Game.Player!.MoveDestination, Is.EqualTo(goal));
            Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Not.Null);
            c.Fake.PlayerInput.MovementInputActive = true;
        }));
        inputs.Add((4.7, 1, c =>
        {
            Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Null);
            Assert.That(c.Game.Player!.MoveDestination, Is.Null);
            c.Game.Player.SetPosition(manual);
        }));
        inputs.Add((5.1, 0, c =>
        {
            var bot = (SimPartyNpc)c.Game.World.Party.Get(seat)!;
            Assert.That(bot.HasStatus(50), Is.True, "Only the owner's confirmed Sprint is mirrored.");
            Assert.That(Vector3.Distance(bot.Position, manual), Is.LessThan(.01f));
            Assert.That(bot.MoveDestination, Is.EqualTo(goal));
            Assert.That(bot.SimulatedWalk!.WalkVelocity, Is.EqualTo(Vector3.Zero));
            var stale = new SelfPoseMessage(c.Multiplayer.Session.ClaimedBy[seat], 14, 0, -9, 0, 0, 0, false,
                c.Multiplayer.Session.PullId) { Life = bot.LifeRevision, Frame = 1 };
            var receivePose = typeof(MultiplayerManager).GetMethod("OnSelfPoseReceived", Private)!;
            receivePose.Invoke(c.Multiplayer, [stale]);
            receivePose.Invoke(c.Multiplayer, [stale with { Life = bot.LifeRevision - 1, Frame = long.MaxValue }]);
            Assert.That(Vector3.Distance(bot.Position, manual), Is.LessThan(.01f), "An old frame or life cannot move the seat.");
        }));
        inputs.Add((5.2, 1, c => c.Fake.PlayerInput.MovementInputActive = false));
        inputs.Add((5.9, 1, c =>
        {
            Assert.That(c.Game.Player!.MoveDestination, Is.EqualTo(goal));
            Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
        }));
        inputs.Add((6.4, 0, c =>
        {
            var bot = (SimPartyNpc)c.Game.World.Party.Get(seat)!;
            Assert.That(bot.AiEnabled || bot.SimulatedWalk!.AssignToOwner, Is.False);
            Assert.That(bot.MoveDestination, Is.Null);
            c.Game.World.Numbers = DragonsongNumbers.For("P1.5", DragonsongFight.Of(c.Game.World));
        }));
        inputs.Add((6.85, 1, c =>
        {
            Assert.That(c.Game.Player!.MoveDestination, Is.Null);
            Assert.That(DragonsongFight.Of(c.Game.World) is { Phase: "P1.5", RoomProjection: true }, Is.True);
        }));
        inputs.Add((7.0, 0, c =>
        {
            c.Game.World.Numbers = DragonsongNumbers.For("P2", DragonsongFight.Of(c.Game.World));
            DragonsongFight.Clock(c.Game.World, 15);
        }));
        inputs.Add((7.8, 1, c =>
        {
            var projection = DragonsongFight.Of(c.Game.World)!;
            Assert.That(projection.Phase, Is.EqualTo("P2"));
            Assert.That(projection.LogTime(c.Game.World), Is.InRange(15f, 16.5f));
            Assert.That(projection.ThordanOpeningPending, Is.False);
            Assert.That(c.Multiplayer.PeerOwnsLocalCombat, Is.True);
            var plan = projection.RoomPlan(c.Game.World);
            DragonsongFight.FollowRoomPlan(c.Game.World, plan with { Phase = "P1.5", Generation = plan.Generation - 1 }, _ => null);
            Assert.That(projection.Phase, Is.EqualTo("P2"));
            DragonsongFight.FollowRoomPlan(c.Game.World, plan, _ => null);
            Assert.That(projection.ThordanOpeningPending, Is.False, "A repeated plan must not reset cooldowns twice.");
        }));
        inputs.Add((8.55, 1, _ => runtime!.Dispose()));
        inputs.Add((8.7, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(seat, true)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = (_, _, _) => false;
                else c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(6)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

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
    public void DragonsongDelegatedPeerChoosesAndSettlesItsOwnRotation()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        long hostBotDamage = 0, peerDamage = 0;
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
        inputs.Add((25.0, 1, c =>
        {
            peerLocalAi = runtime!.PlayerAiEnabled;
            Assert.That(runtime.RoomPlayerModel!.BonusForInput(null), Is.EqualTo(new CombatAiBonus(11, 26)));
            Assert.That(c.Config.AiDamageBonusPercent, Is.EqualTo(88));
        }));
        inputs.Add((29.5, 1, c =>
        {
            var hits = runtime!.Results.Where(r => r.AppliedDelta > 0 && r.SourceEntityId == c.Game.Player!.EntityId &&
                r.CalculationSteps?.ContainsKey("variance") == true && r.HealthBefore > r.HealthAfter).ToArray();
            Assert.That(hits, Is.Not.Empty);
            foreach (var hit in hits)
            {
                Assert.That(hit.CalculationSteps!["aiDamageBonusPercent"], Is.EqualTo(11));
                Assert.That(hit.NominalAmount, Is.EqualTo(decimal.Floor(hit.CalculationSteps["beforeAiBonus"] * 1.11m)));
            }
        }));
        inputs.Add((30.0, 0, c =>
        {
            hostBotDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                .Where(r => r.job == 22 && r.role == (int)PartyRole.MeleeDpsA).Sum(r => r.damage);
            ownerAiMessage = c.StreamTaken.Any(t => t.Message is PeerCombatOwnershipMessage { OwnsJob: true, OwnsAi: true });
            var messages = c.StreamTaken.Select(t => t.Message).ToArray();
            var releases = messages.OfType<ActedMessage>().Where(m => m.Step == PlayerActionStep.Resolved).ToArray();
            Assert.That(releases, Is.Not.Empty);
            Assert.That(releases.All(m => m.OwnerSettled), Is.True);
            var results = messages.OfType<PeerCombatResultMessage>().ToArray();
            Assert.That(results.Any(m => !AutoAttackHandler.IsAutoAttack(m.ActionId) && m.Results.Any(r => r.AppliedDelta > 0)), Is.True);
            peerDamage = results.SelectMany(m => m.Results).Sum(r => (long)r.AppliedDelta);
        }));
        inputs.Add((32.1, 1, c => runtime!.Dispose()));
        inputs.Add((32.5, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, true)], roomDuty: duty,
            immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Config.SaveAiBonuses(c.IsHost ? new() { damagePercent = 11, healingPercent = 26 }
                    : new() { damagePercent = 88, healingPercent = 99 });
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) c.Do(() => runtime = new ClientCombatRuntime(c.Game));
            },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22),
            inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(12)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(hostBotWasNpc, Is.True);
        Assert.That(hostBotAiEnabled, Is.False);
        Assert.That(ownerAiMessage, Is.True);
        Assert.That(peerLocalAi, Is.True);
        Assert.That(hostBotDamage, Is.Positive.And.EqualTo(peerDamage));
    }

    [Test]
    public void DragonsongHandoverFinishesAnAcceptedCastOnItsOriginalOwner()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        PlayerAction? cast = null;
        var hostPresses = 0;
        var health = new Dictionary<uint, uint>();
        var resultOffset = 0;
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
            resultOffset = c.StreamTaken.Count(t => t.Message is PeerCombatResultMessage);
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
            var damage = messages.OfType<PeerCombatResultMessage>().Skip(resultOffset).SelectMany(m => m.Results)
                .Where(r => r.Target == hit.Target).Sum(r => (long)r.AppliedDelta);
            Assert.That(damage, Is.GreaterThanOrEqualTo(hit.AppliedDelta));
            Assert.That(health[hit.Target] - boss.Health, Is.EqualTo(damage), "Each guest hit applied exactly once.");
            Assert.That(c.Game.World.Party.Get(PartyRole.CasterDps) is SimPartyNpc { AiEnabled: false }, Is.True);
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
    public void DragonsongManualAndDelegatedInputKeepOneLocalJobAcrossBothSwitches()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        ClientCombatRuntime? runtime = null;
        bool toggleAccepted = false, hostPuppetDriven = false, peerAi = false;
        CombatJobModelBridge? model = null;
        CombatJobModelBridge? Current() => (CombatJobModelBridge?)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(runtime);
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (double t = 22.8; t <= 28.0; t += 0.1)
            inputs.Add((t, 1, c => runtime!.Tick()));
        inputs.Add((23.5, 1, c =>
        {
            model = Current();
            Assert.That(model, Is.Not.Null);
            Assert.That(model!.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
            toggleAccepted = c.Multiplayer.SetDebugBotControlled(true);
        }));
        inputs.Add((26.0, 0, c =>
        {
            var ownership = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatOwnershipMessage>().ToArray();
            Assert.That(ownership.Select(m => m.OwnsAi), Does.Contain(true).And.Contain(false));
            Assert.That(ownership.All(m => m.OwnsJob), Is.True);
            hostPuppetDriven = c.Game.World.Party.Get(PartyRole.MeleeDpsA) is SimPartyNpc { AiEnabled: true };
        }));
        inputs.Add((26.0, 1, c =>
        {
            peerAi = runtime!.PlayerAiEnabled;
            Assert.That(Current(), Is.SameAs(model));
            Assert.That(model!.BonusForInput(null), Is.EqualTo(
                new CombatAiBonus(AiBonusSettings.DefaultDamage, AiBonusSettings.DefaultHealing)));
            Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
        }));
        inputs.Add((27.9, 1, c =>
        {
            Assert.That(runtime!.PlayerAiEnabled, Is.False);
            Assert.That(Current(), Is.SameAs(model));
            Assert.That(model!.BonusForInput(null), Is.EqualTo(default(CombatAiBonus)));
            Assert.That(model!.Faulted, Is.False, model.Failure);
        }));
        inputs.Add((28, 0, c =>
        {
            var messages = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatOwnershipMessage>().ToArray();
            Assert.That(messages.Last().OwnsAi, Is.False);
            Assert.That(messages.All(m => m.OwnsJob), Is.True);
        }));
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
        Assert.That(hostPuppetDriven, Is.False);
        Assert.That(peerAi, Is.True);
    }
}
