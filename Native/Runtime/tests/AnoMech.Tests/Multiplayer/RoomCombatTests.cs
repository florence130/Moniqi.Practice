using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public class RoomCombatTests
{
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void RoomOpeningRecognizesDelegatedScholarAndKeepsEffectOwnershipOnHost(bool hostBot, bool scholarBot)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.combat90");
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MeleeDpsA, hostBot), [new PlayerSeat(PartyRole.ShieldHealer, scholarBot)],
            roomDuty: duty, publishDuty: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 30 : 28), inputs: [
                (4, 0, c =>
                {
                    var party = c.Game.World.Party;
                    var roster = new LobbyPartyProvider(c.Multiplayer, false).Roster(30);
                    Assert.That(AnoMech.Control.ClientCombatRuntime.RoomOpeningHealer(roster, 30, hostBot), Is.EqualTo(scholarBot));
                    Assert.That(party.Get(PartyRole.ShieldHealer)!.Proxy!.ClassJob, Is.EqualTo(28));
                    Assert.That(party.IsBotDriven(party.Get(PartyRole.ShieldHealer)!), Is.EqualTo(scholarBot));
                    var manual = party.AllMembers().Where(m => !party.IsBotDriven(m)).Select(m => (Member: m, Before: m.MoveDestination)).ToArray();
                    AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1KnightsMoguAi.Prepare(c.Game.World, mixedRoom: true);
                    foreach (var seat in manual) Assert.That(seat.Member.MoveDestination, Is.EqualTo(seat.Before));
                    foreach (var role in new[] { PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.ShieldHealer })
                    {
                        var proxy = party.Get(role)!.Proxy!;
                        Assert.That(proxy, Is.InstanceOf<ICombatVitalState>());
                        Assert.That(proxy, Is.InstanceOf<ICombatEffectOwnership>());
                        var effects = (ICombatEffectOwnership)proxy;
                        var key = new CombatEffectLeaseIdentity(System.Guid.NewGuid(), 1, System.Guid.NewGuid(),
                            System.Guid.NewGuid(), proxy.EntityId, proxy.GameObjectId.Id, "death-protection");
                        var other = key with { LeaseId = System.Guid.NewGuid() };
                        Assert.That(effects.AcquireEffectOwnership(key, 42, out var reason), Is.True, reason);
                        Assert.That(effects.EffectOwnershipCurrent(key, out _), Is.True);
                        Assert.That(effects.BeginEffectMutation(other, out _), Is.False);
                        Assert.That(effects.BeginEffectMutation(key, out _), Is.True);
                        Assert.That(effects.ReleaseEffectOwnership(other, out _), Is.False);
                        Assert.That(effects.ReleaseEffectOwnership(key, out _), Is.True);
                        Assert.That(effects.AcquirePendingInputOwnership(other, 43, out _), Is.True);
                        Assert.That(effects.BeginEffectMutation(other, out _), Is.False);
                        Assert.That(effects.ReleaseEffectOwnership(other, out _), Is.True);
                    }
                }),
                (5, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
    }

    [Test]
    public void EdenStartReportsTheLevelMismatchToHostAndPeer()
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "fru.full");
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MeleeDpsA), [new PlayerSeat(PartyRole.ShieldHealer)], roomDuty: duty, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = c.IsHost ? (byte)100 : (byte)90;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)30 : (byte)28;
            });
        Assert.That(run.Failure, Does.Contain("无法开始"));
        foreach (var client in run.Peers.Prepend(run.Host))
            Assert.That(client.Multiplayer.StartCheckFailureReason, Does.Contain("伊甸").And.Contain("100 级").And.Contain("90 级"));
    }

    [TestCase("dragonsong.combat90")]
    [TestCase("dragonsong.full")]
    public void DragonsongHostAndOnePeerOptInWhileAnotherPeerKeepsManualMovement(string id)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == id);
        var ai = PartyRole.MeleeDpsA;
        var manual = PartyRole.PhysRangedDps;
        var offset = new System.Numerics.Vector3(8, 0, -7);
        System.Numerics.Vector3 hostPosition = default, peerPosition = default, manualPosition = default;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, true), [new PlayerSeat(ai, true), new PlayerSeat(manual, false)],
            roomDuty: duty, immortal: true, publishDuty: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : c.Seat == ai ? 22 : 23), inputs: [
                (4, 0, c =>
                {
                    var party = c.Game.World.Party;
                    Assert.That(party.IsBotDriven(c.Game.Player!), Is.True);
                    Assert.That(party.Get(ai), Is.TypeOf<SimPartyNpc>());
                    Assert.That(party.Get(ai)!.Proxy!.ClassJob, Is.EqualTo(22));
                    Assert.That(party.Get(manual), Is.TypeOf<SimNetworkPuppet>());
                    Assert.That(party.IsBotDriven(party.Get(manual)!), Is.False);
                }),
                (5, 1, c => c.Game.Player!.SetPosition(offset)),
                (5, 2, c => c.Game.Player!.SetPosition(offset)),
                (5.5f, 1, c =>
                {
                    Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Not.Null);
                    Assert.That(System.Numerics.Vector3.Distance(c.Game.Player!.Position, offset), Is.InRange(.1f, 4.5f));
                }),
                (5.5f, 2, c => Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null)),
                (9, 0, c => hostPosition = c.Game.World.Party.Get(ai)!.Position),
                (9, 1, c => peerPosition = c.Game.Player!.Position),
                (9, 2, c => manualPosition = c.Game.Player!.Position),
                (10, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(System.Numerics.Vector3.Distance(peerPosition, hostPosition), Is.LessThan(1f));
        Assert.That(System.Numerics.Vector3.Distance(peerPosition, offset), Is.GreaterThan(1f));
        Assert.That(System.Numerics.Vector3.Distance(manualPosition, offset), Is.LessThan(0.1f));
    }

    [Test]
    public void HostSwitchesToEdenBeforeStartAndConsentingPeerFollowsOneCombatSeat()
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(entry => entry.Id == "fru.full");
        var role = PartyRole.CasterDps;
        long damage = 0, reported = 0;
        System.Numerics.Vector3 hostPosition = default, peerPosition = default;
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(role, false)], roomDuty: duty, immortal: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42;
            }, inLobby: c =>
            {
                if (c.IsHost)
                {
                    Assert.Throws<System.InvalidOperationException>(() => c.Multiplayer.SelectRoomScenario("missing"));
                    c.Multiplayer.SelectRoomScenario("dragonsong.p5");
                    Assert.That(c.Multiplayer.Session.ToMessage().ScenarioIndex, Is.EqualTo(ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.p5").WireId));
                }
                else
                {
                    Assert.Throws<System.InvalidOperationException>(() => c.Multiplayer.SelectRoomScenario("dragonsong.p2"));
                    Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
                }
                c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 25);
            }, publishDuty: true, inputs: [
                (18, 0, c =>
                {
                    Assert.That(c.Multiplayer.RoomJob, Is.Zero);
                    Assert.That(c.Multiplayer.DebugBotControlled, Is.False);
                    Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.False);
                    Assert.Throws<System.InvalidOperationException>(() => c.Multiplayer.SelectRoomScenario("dragonsong.p5"));
                    Assert.That(c.Game.World.Party.Get(role), Is.TypeOf<SimPartyNpc>());
                }),
                (18, 1, c =>
                {
                    Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.False);
                    c.Game.Player!.SetPosition(new System.Numerics.Vector3(13, 0, 12));
                }),
                (32, 0, c =>
                {
                    hostPosition = c.Game.World.Party.Get(role)!.Position;
                    damage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(r => r.role == (int)role && r.job == 42).Sum(r => r.damage);
                }),
                (32, 1, c =>
                {
                    peerPosition = c.Game.Player!.Position;
                    reported = c.Multiplayer.PeerMeter?.rows.Where(r => r.role == (int)role && r.player && r.job == 42).Sum(r => r.damage) ?? 0;
                }),
                (33, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(damage, Is.Positive);
        Assert.That(reported, Is.Positive);
        Assert.That(System.Numerics.Vector3.Distance(hostPosition, peerPosition), Is.LessThan(1f));
    }

    [Test]
    public void EightClientRoomSettlesEachManualGuestOnce()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        (int Job, uint Action, float Cast)[] party = [(19, 0, 0), (21, 31, 0), (33, 25871, 1.5f), (40, 24312, 1.5f),
            (22, 75, 0), (37, 16137, 0), (23, 16495, 0), (19, 9, 0)];
        var guests = Enumerable.Range(1, 7).Select(i => new PlayerSeat((PartyRole)i, false)).ToArray();
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        static SimEnemy Boss(TestClient c) => c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
        long[] damage = new long[8];
        int skippedFrames = 0;
        long delta = 0;
        foreach (int i in Enumerable.Range(1, 7))
        {
            var skill = party[i];
            inputs.Add((23, i, c => c.Game.Player!.SetPosition(Boss(c).Position)));
            inputs.Add((24, i, c => c.Fake.UserActions.Act(new(skill.Cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, skill.Action, (ulong)Boss(c).GameObjectId, skill.Cast, 11))));
            if (skill.Cast > 0) inputs.Add((25.55, i, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved,
                ActionType.Action, skill.Action, (ulong)Boss(c).GameObjectId, 0, 11))));
        }
        inputs.Add((23, 0, c => delta = Boss(c).Health));
        inputs.Add((28, 0, c => {
            delta -= Boss(c).Health;
            var combat = (RoomPlayerCombat)c.Multiplayer.GetType().GetField("roomCombat",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(c.Multiplayer)!;
            skippedFrames = c.Game.World.Party.AllMembers().OfType<SimNetworkPuppet>().Sum(seat => combat.Model(seat)!.CoalescedRemoteFrames);
            foreach (var row in c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows)
                if (row.role is > 0 and < 8 && row.job == party[row.role].Job) damage[row.role] += row.damage;
        }));
        inputs.Add((29, 0, c => c.Game.Reset()));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), guests, roomDuty: duty, immortal: true, inputs: inputs,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(party[(int)c.Seat].Job));
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(damage.Skip(1), Is.All.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(8)));
        Assert.That(damage.Sum(), Is.EqualTo(delta));
        Assert.That(skippedFrames, Is.Positive);
        TestContext.Out.WriteLine($"{skippedFrames} model advances coalesced. Seven guests: {string.Join(',',damage.Skip(1))}. Host HP delta: {delta}.");
    }

    [Test]
    public void ManualGuestNinjaUsesAdjustedMudrasAndResolvesSuitonOnce()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        static SimEnemy Boss(TestClient c) => c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
        static void Sign(TestClient c, uint id, ushort seq) => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved,
            ActionType.Action, id, c.Game.Player!.GameObjectId.Id, SourceSequence: seq));
        static void Suiton(TestClient c) => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved,
            ActionType.Action, 2271, Boss(c).GameObjectId.Id, SourceSequence: 15));
        var hits = 0;
        uint displayed = 0;
        long delta = 0, damage = 0;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 30), inputs: [
                (23, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
                (23, 0, c => delta = Boss(c).Health),
                (23.25, 1, c => Sign(c, 18806, 11)), // No opening sign yet.
                (24, 1, c => Sign(c, 2259, 12)),
                (24.75, 1, c => Sign(c, 18806, 13)),
                (25.5, 1, c => Sign(c, 18807, 14)),
                (26.25, 1, Suiton), (26.4, 1, Suiton),
                (28, 0, c =>
                {
                    var target = Boss(c);
                    delta -= target.Health;
                    damage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                        .Where(row => row.job == 30 && row.role == (int)PartyRole.MeleeDpsA).Sum(row => row.damage);
                    hits = c.Fake.BattleCharas.ActionEffects.Count(hit => hit.Effect.ActionId == 2271 &&
                        hit.Source == c.Game.World.Party.Get(PartyRole.MeleeDpsA)!.EntityId &&
                        hit.Effect.AnimationTarget?.Id == target.GameObjectId.Id);
                }),
                (28.5, 1, c =>
                {
                    // The original request carries the hit on the same enemy, without a second text packet.
                    var owner = c.Game.Player!.EntityId;
                    var target = Boss(c).EntityId;
                    var release = c.Fake.BattleCharas.ActionEffects.Single(e => e.Source == owner && e.Effect.ActionId == 2271);
                    Assert.That(release.Effect.SourceSequence, Is.EqualTo(15));
                    var hit = release.Effect.Targets!.Single(t => t.Id.Id == Boss(c).GameObjectId.Id).Effects!.Single(e => e.Type == 3);
                    displayed = (uint)(hit.Value | hit.Param3 << 16);
                    Assert.That(c.Fake.BattleCharas.DirectDamageText.Any(e => e.Source == owner && e.Target == target && e.Action == 2271), Is.False);
                }),
                (29, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(hits, Is.EqualTo(1), string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
        Assert.That(displayed, Is.EqualTo(damage));
        Assert.That(damage, Is.Positive);
        Assert.That(delta, Is.EqualTo(damage));
    }

    [TestCase(23, 16495u)] // Bard, Burst Shot
    [TestCase(21, 31u)] // Warrior, Heavy Swing
    [TestCase(37, 16137u)]
    [TestCase(19, 9u)]
    [TestCase(33, 25871u, 1.5f)]
    [TestCase(40, 24312u, 1.5f)]
    [TestCase(19, 7381u)]
    [TestCase(37, 16141u)]
    public void SelectedGuestInstantAttackDamagesHostTarget(int job, uint action, float cast = 0)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        long before = 0, after = 0, damage = 0;
        SimEnemy? hostBoss = null;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? (job == 19 ? 21 : 19) : job), inputs: [
                (23, 0, c => { hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null); before = hostBoss.Health; }),
                (23, 1, c => c.Game.Player!.SetPosition(c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null).Position)),
                (24, 1, c => { var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
                    var target = action is 7381 or 16141 ? c.Game.Player!.GameObjectId : boss.GameObjectId;
                    c.Fake.UserActions.Act(new(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved, ActionType.Action, action, (ulong)target, cast, 11)); }),
                (25.55, 1, c => { if (cast <= 0) return;
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action, (ulong)boss.GameObjectId, SourceSequence: 11)); }),
                (28, 0, c => { after = hostBoss!.Health; damage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(row => row.job == job && row.role == (int)PartyRole.MeleeDpsA).Sum(row => row.damage); }),
                (29, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(damage, Is.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(15)));
        Assert.That(before - after, Is.EqualTo(damage));
        TestContext.Out.WriteLine($"Job {job}, action {action}, host HP {before} -> {after}, guest damage {damage}.");
    }

    [TestCase(40, 24284u)]
    [TestCase(33, 3594u)]
    public void SelectedHealerGuestRestoresHostHealth(int job, uint action)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        uint injured = 0, healed = 0;
        void Press(TestClient c, PlayerActionStep step)
        {
            var target = c.Game.World.Party.Get(PartyRole.MainTank)!;
            c.Fake.UserActions.Act(new(step, ActionType.Action, action, target.GameObjectId.Id, step == PlayerActionStep.CastStarted ? 1.5f : 0, 13));
        }
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.ShieldHealer, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : job), inputs: [
                (23.9, 0, c => { c.Fake.BattleCharas.Player.Health = c.Game.Player!.MaxHealth / 2; injured = c.Game.Player.Health; }),
                (24, 1, c => Press(c, PlayerActionStep.CastStarted)),
                (25.55, 1, c => Press(c, PlayerActionStep.Resolved)),
                (27, 0, c => healed = c.Game.Player!.Health),
                (28, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(injured, Is.Positive);
        Assert.That(healed, Is.GreaterThan(injured), string.Join("\n", run.Host.Log.Warnings.TakeLast(8)));
        Assert.That(run.Host.Fake.BattleCharas.ActionEffects.Any(hit => hit.Effect.ActionId == action), Is.True);
    }

    [Test]
    public void UpgradedPlayerEffectsAreRegistered()
    {
        FakeGame.Install();
        foreach (var action in new[] { 24314u, 3545u, 16465u, 18805u, 18806u, 18807u, 25756u, 37037u, 45960u, 45961u, 45962u })
            Assert.That(SimAssets.AllowAction(action, "test"), Is.True, $"Action {action}");
        Assert.That(SimAssets.AllowAction(uint.MaxValue, "test"), Is.False);
    }

    [Test]
    public void SelectedGuestJobHitsTheHostBossAndBothMetersAgree()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        var applied = new List<int>();
        long hostDamage = 0, peerDamage = 0, beforeCancelled = 0;
        SimEnemy? hostBoss = null;
        long healthBefore = 0, healthAfter = 0, autos = 0, afterStop = 0;
        static long Damage(TestClient c) => c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(r => r.role == (int)PartyRole.CasterDps).Sum(r => r.damage);
        static void Press(TestClient client, PlayerActionStep step, ushort input)
        {
            var boss = client.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
            client.Fake.UserActions.Act(new(step, ActionType.Action, 25859, (ulong)boss.GameObjectId, step == PlayerActionStep.CastStarted ? 1.5f : 0, input));
        }
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (job, ready) =>
            {
                c.Fake.BattleCharas.Player.ClassJob = job;
                applied.Add(job);
                ready(null);
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 24), inputs: [
                (23.9, 0, c => { hostBoss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null); healthBefore = hostBoss.Health; }),
                (24, 1, c => Press(c, PlayerActionStep.CastStarted, 7)),
                (25.55, 1, c => Press(c, PlayerActionStep.Resolved, 7)),
                (29, 0, c => { healthAfter = hostBoss!.Health; beforeCancelled = Damage(c); }),
                (30, 1, c => Press(c, PlayerActionStep.CastStarted, 8)),
                (30.5, 1, c => Press(c, PlayerActionStep.Interrupted, 8)),
                (32, 1, c => Press(c, PlayerActionStep.Resolved, 8)),
                (33, 1, c => Press(c, PlayerActionStep.Resolved, 7)),
                (36, 0, c => hostDamage = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows.Where(r => r.job == 24 && r.role == (int)PartyRole.CasterDps).Sum(r => r.damage)),
                (36, 1, c => peerDamage = c.Multiplayer.PeerMeter?.rows.Where(r => r.job == 24 && r.player).Sum(r => r.damage) ?? 0),
                (36.5, 1, c => {
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null);
                    c.Game.Player!.SetPosition(boss.Position);
                    c.Fake.PlayerInput.AutoAttackTargetId = (ulong)boss.GameObjectId;
                }),
                (42, 1, c => c.Fake.PlayerInput.AutoAttackTargetId = 0),
                (44, 0, c => autos = Damage(c)),
                (48, 0, c => afterStop = Damage(c)),
                (49, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(applied, Is.EquivalentTo(new[]{19, 24}));
        Assert.That(hostDamage, Is.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(15)));
        Assert.That(hostDamage, Is.EqualTo(beforeCancelled), "Cancelled and repeated inputs must not deal damage.");
        TestContext.Out.WriteLine($"Boss HP {healthBefore} -> {healthAfter}; guest spell {hostDamage}; after auto {autos}; after stop {afterStop}.");
        Assert.That(healthBefore - healthAfter, Is.EqualTo(hostDamage));
        Assert.That(peerDamage, Is.EqualTo(hostDamage));
        Assert.That(autos, Is.GreaterThan(hostDamage));
        Assert.That(afterStop, Is.EqualTo(autos));
    }

    [Test]
    public void FruRoomFillsUnclaimedSeatsWithLevel100AiBotsAndSettlesRemotePeerCombat()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.full");
        long hostPeerDamage = 0, peerReportedDamage = 0, botTotalDamage = 0;
        uint hostBotMinHp = uint.MaxValue, hostPuppetMaxHp = 0;
        int botSeatCount = 0;
        var run = MultiplayerRun.Play(typeof(AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)], roomDuty: duty, immortal: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42; // Host WAR (MT), Peer PCT (D4)
            },
            inputs: [
                (17.5, 0, c =>
                {
                    var bots = c.Game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
                    botSeatCount = bots.Length;
                    foreach (var b in bots) hostBotMinHp = System.Math.Min(hostBotMinHp, b.MaxHealth);
                    hostPuppetMaxHp = c.Game.World.Party.Get(PartyRole.CasterDps)?.MaxHealth ?? 0;
                }),
                (18.0, 1, c =>
                {
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.CastStarted, ActionType.Action, 34650, (ulong)boss.GameObjectId, 1.5f, 21));
                }),
                (19.6, 1, c =>
                {
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 34650, (ulong)boss.GameObjectId, 0f, 21));
                }),
                (23.5, 0, c =>
                {
                    var rows = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows;
                    hostPeerDamage = rows.Where(r => r.role == (int)PartyRole.CasterDps && r.job == 42).Sum(r => r.damage);
                    botTotalDamage = rows.Where(r => r.role != (int)PartyRole.MainTank && r.role != (int)PartyRole.CasterDps).Sum(r => r.damage);
                }),
                (23.5, 1, c => peerReportedDamage = c.Multiplayer.PeerMeter?.rows.Where(r => r.role == (int)PartyRole.CasterDps && r.player).Sum(r => r.damage) ?? 0),
                (24.5, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(botSeatCount, Is.EqualTo(6), "All 6 unclaimed seats must be filled by AI bots.");
        Assert.That(hostBotMinHp, Is.GreaterThan(140_000u), "FRU AI bots must spawn with Lv.100 i735 synced MaxHP.");
        Assert.That(hostPuppetMaxHp, Is.GreaterThan(140_000u), "FRU remote peer puppet must spawn with Lv.100 i735 synced MaxHP.");
        Assert.That(hostPeerDamage, Is.Positive, string.Join("\n", run.Host.Log.Warnings.TakeLast(15)));
        Assert.That(peerReportedDamage, Is.EqualTo(hostPeerDamage));
        Assert.That(botTotalDamage, Is.Positive, "Unclaimed AI bot seats must actively deal Lv.100 combat damage.");
    }
}
