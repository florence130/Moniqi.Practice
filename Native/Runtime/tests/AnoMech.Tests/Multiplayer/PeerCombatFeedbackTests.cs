using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class PeerCombatFeedbackTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void InteractivePullKeepsOneFairyAndGuestDamageReachesTheSelectedBoss(bool eden)
    {
        using var scope = new TestClient.RoomScope();
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        var host = new PlayerSeat(eden ? PartyRole.ShieldHealer : PartyRole.MainTank, false);
        var guest = new PlayerSeat(eden ? PartyRole.MainTank : PartyRole.ShieldHealer, false);
        var room = new MultiplayerRun(633, host, [guest], TestRelay.Perfect, TestRelay.Perfect, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        var scholar = eden ? h : p;
        ClientCombatRuntime? runtime = null;
        ClientCombatRuntime? hostRuntime = null;
        foreach (var c in new[] { h, p })
        {
            c.Game.GodMode = true;
            c.Fake.BattleCharas.Player.Level = eden ? (byte)100 : (byte)90;
            c.Fake.BattleCharas.Player.ClassJob = c == scholar ? (byte)28 : (byte)21;
            c.Fake.BattleCharas.Player.Mana = c.Fake.BattleCharas.Player.MaxMana = 10000;
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        }
        p.Do(() => runtime = new ClientCombatRuntime(p.Game));
        if (eden) h.Do(() => hostRuntime = new ClientCombatRuntime(h.Game));
        void Advance(int ticks)
        {
            for (var i = 0; i < ticks; ++i)
            {
                var until = room.Relay.Now + .1;
                room.RunUntil(() => room.Relay.Now >= until, 1, "room frames");
                p.Do(() => runtime!.Tick());
            }
        }
        try
        {
            room.Lobby(host, [guest]);
            if (!eden)
            {
                h.Do(() => h.Multiplayer.SelectRoomJob(21));
                p.Do(() => p.Multiplayer.SelectRoomJob(28));
                room.RunUntil(() => h.Multiplayer.Session.JobOf(p.PeerId) == 28, 5, "seat job");
            }
            h.Do(() => h.Multiplayer.SelectRoomScenario(duty.Id));
            room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == duty.WireId && p.Multiplayer.OwnAiConfirmed, 5, "duty");
            h.Do(() => h.Multiplayer.StartScenario(new(h.Multiplayer.RoomChoice(duty), 0, 0, 633, null)));
            room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "party seated");
            Advance(2);
            var caster = (eden ? hostRuntime : runtime)!;
            var cast = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 17215,
                scholar.Game.Player!.GameObjectId.Id, 1.5f, 45);
            scholar.Do(() => caster.ObserveAccepted(cast));
            Advance(20);
            scholar.Do(() => Assert.That(caster.Prepare(cast with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit(),
                Is.EqualTo(PlayerActionResponseDisposition.Owned)));
            Advance(6);
            var original = scholar.Fake.BattleCharas.ReadOwnedPets(scholar.Game.Player!.EntityId)!.Single();
            h.Do(() => Assert.That(h.Multiplayer.BeginCountdown(5), Is.True));
            Advance(75);
            foreach (var c in new[] { h, p })
            {
                c.Do(() =>
                {
                    var owner = c.Game.World.Party.Get(PartyRole.ShieldHealer)!;
                    var pets = c.Fake.BattleCharas.ReadOwnedPets(owner.EntityId);
                    Assert.That(pets, Has.Count.EqualTo(1), c == h ? "host" : "guest");
                    if (c == scholar) Assert.That(pets!.Single().EntityId, Is.EqualTo(original!.EntityId));
                });
            }
            var action = eden ? 31u : 17870u;
            var boss = Boss(p);
            var shared = h.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == boss.BNpcBaseId);
            Assert.That(p.NameAt(boss.EntityId, room.Relay.Now), Is.EqualTo(h.NameAt(shared.EntityId, room.Relay.Now)));
            p.Do(() => p.Game.Player!.SetPosition(boss.Position));
            Advance(3);
            p.Do(() => p.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action, boss.GameObjectId.Id, 0, 46)));
            Advance(24);
            var hit = h.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                .Single(m => m.Input == 46 && m.ActionId == action).Results.Single();
            Assert.That(hit.Target, Is.EqualTo(shared.EntityId));
            Assert.That(hit.AppliedDelta, Is.Positive);
            Assert.That(h.Game.World.SimEvents.Meter.Act.Read(null, 0)!.hits
                .Count(r => r.seat == (int)guest.Role && r.action == action && r.amount == hit.AppliedDelta), Is.EqualTo(1));
            h.Do(() => h.Game.Reset());
            room.RunUntil(() => !h.Multiplayer.IsRunning && !p.Multiplayer.IsRunning, 5, "reset");
            Assert.That(room.Relay.Rejected, Is.Empty);
        }
        finally
        {
            h.Do(() => hostRuntime?.Dispose());
            p.Do(() => runtime!.Dispose());
            p.Do(p.Multiplayer.LeaveSession);
            h.Do(h.Multiplayer.LeaveSession);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void GuestRoleResistanceReachesOnlyItsOwnHostSeatAndExpires(bool eden)
    {
        const PartyRole tank = PartyRole.OffTank, healer = PartyRole.ShieldHealer;
        static void Press(TestClient client, uint action) => client.Fake.UserActions.Act(
            new(PlayerActionStep.Resolved, ActionType.Action, action, client.Game.Player!.GameObjectId.Id, 0, 83));
        static void Check(TestClient host, bool active)
        {
            foreach (var (seat, id) in new[] { (tank, (ushort)1209), (healer, (ushort)160) })
            {
                var member = host.Game.World.Party.Get(seat)!;
                Assert.That(member.FindStatus(id, member.GameObjectId) != null, Is.EqualTo(active), $"Status {id}");
                Assert.That(member.HasConfirmedKnockbackImmunity, Is.EqualTo(active), $"Seat {seat}");
            }
            Assert.That(host.Game.Player!.HasConfirmedKnockbackImmunity, Is.False);
        }
        CheckRoom(eden, [(tank, 21), (healer, 28)],
        [
            (22.7, 0, c => Check(c, false)),
            (23, 1, c => Press(c, 7548)),
            (23, 2, c => Press(c, 7559)),
            (25, 1, c => Assert.That(c.Game.Player!.HasConfirmedKnockbackImmunity, Is.True, LocalModel(c).Failure)),
            (25, 2, c => Assert.That(c.Game.Player!.HasConfirmedKnockbackImmunity, Is.True, LocalModel(c).Failure)),
            (25.3, 0, c => Check(c, true)),
            (30.8, 0, c => Check(c, false))
        ], end: 32);
    }

    [Test]
    public void GuestScholarFairyHealsTheHostPartyAndBothActReadersAgree()
    {
        const PartyRole scholar = PartyRole.ShieldHealer;
        uint confirmed = 0;
        Guid first = Guid.Empty;
        CheckRoom(false, [(scholar, 28)],
        [
            (22.5, 1, c =>
            {
                Assert.That(LocalModel(c).Faulted, Is.False);
                c.Fake.UserActions.Act(new(PlayerActionStep.CastStarted, ActionType.Action, 17215,
                    c.Game.Player!.GameObjectId.Id, 1.5f, 123));
            }),
            (24.05, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 17215,
                c.Game.Player!.GameObjectId.Id, 0, 123))),
            (25.1, 0, c =>
            {
                var target = c.Game.World.Party.Get(scholar)!;
                c.Game.GodMode = false;
                try { Assert.That(target.ApplyDamage(target.Health / 2, 40000, source: Boss(c)), Is.Positive); }
                finally { c.Game.GodMode = true; }
            }),
            (27.7, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.Summons.Any(s => s.State == "ready"), Is.True, "Guest should own the summoned fairy. " +
                    string.Join(" / ", model.Summons.Select(s => s.State + " " + s.Reason)) + string.Join(" / ", c.Log.Warnings.TakeLast(4)));
                var heal = c.Multiplayer.PeerCombatRuntime!.Results.FirstOrDefault(r => r.ActionId == 802 && r.AppliedDelta > 0);
                Assert.That(heal, Is.Not.Null, "No delayed guest fairy heal was confirmed.");
                first = heal!.ExecutionId;
            }),
            (28, 0, c =>
            {
                var receipt = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Single(m => m.ActionId == 802 && m.Results.Any(r => r.ExecutionId == first));
                var journal = c.Game.World.SimEvents.Meter.Act;
                var page = journal.Read(null, 0)!;
                var hit = page.hits.First(h => h.seat == (int)scholar && h.action == 802);
                confirmed = hit.amount;
                Assert.That(confirmed, Is.Positive);
                Assert.That(confirmed, Is.LessThanOrEqualTo(receipt.Results.Single().AppliedDelta));
                typeof(MultiplayerManager).GetMethod("ApplyPeerCombatResult", Private)!.Invoke(c.Multiplayer, [receipt]);
                Assert.That(journal.Read(page.pull, page.count)!.count, Is.EqualTo(page.count));
            }),
            (28.6, 1, c =>
            {
                var page = c.Game.World.SimEvents.Meter.Act.Read(null, 0)!;
                Assert.That(page.self, Is.EqualTo((int)scholar));
                Assert.That(page.lost, Is.Zero);
                var heal = page.hits.First(h => h.seat == (int)scholar && h.action == 802);
                Assert.That(heal.amount, Is.EqualTo(confirmed));
                TestContext.Out.WriteLine($"Guest fairy and both ACT journals agreed on {confirmed} HP.");
            })
        ]);
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static CombatJobModelBridge LocalModel(TestClient c) =>
        c.Game.PartyCombat?.ExistingPlayerModel(c.Game.Player!) ??
        (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel", Private)!.GetValue(c.Multiplayer.PeerCombatRuntime)!;

    private static SimEnemy Boss(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
        .First(e => e.IsActive && e.SpawnConfig.IsHostile && e.Targetable && e.IsAlive());

    private static void Replay(TestClient c, RoomCombatFeedbackMessage message) =>
        typeof(MultiplayerManager).GetMethod("ReceiveRoomFeedback", Private)!.Invoke(c.Multiplayer, [message]);

    [TestCase(false)]
    [TestCase(true)]
    public void TheNextPullReusesTheSeatWithoutAnOldJobOrProtectionLease(bool eden)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        const PartyRole tank = PartyRole.OffTank;
        var rule = CombatDeathProtectionRule.ForJob("GNB")!;
        CombatJobModelBridge? first = null;
        PeerStatusResultMessage? old = null;
        var originalHealth = 0u;
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (23.4, 1, c =>
            {
                first = LocalModel(c);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, rule.ActionId,
                    c.Game.Player!.GameObjectId.Id, 0, 171));
            }),
            (25, 0, c =>
            {
                old = c.StreamTaken.Select(m => m.Message).OfType<PeerStatusResultMessage>()
                    .Single(m => m.Changes.Any(e => e.StatusId == rule.LivingStatus && e.Active));
                var actor = c.Game.World.Party.Get(tank)!;
                Assert.That(actor.FindStatus(rule.LivingStatus, actor.GameObjectId)?.ProtectionLease,
                    Is.EqualTo(old.Changes.Single(e => e.StatusId == rule.LivingStatus).ProtectionLease).And.Not.Null);
                c.Game.Reset();
            }),
            (26, 1, c => Assert.That(c.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(originalHealth))),
            (30.5, 1, c =>
            {
                Assert.That(c.Multiplayer.Session.PullId, Is.Not.EqualTo(old!.Pull));
                Assert.That(c.Multiplayer.PeerOwnsLocalCombat, Is.True);
                var next = LocalModel(c);
                Assert.That(next, Is.Not.SameAs(first));
                Assert.That(next.Faulted, Is.False, next.Failure);
                Assert.That(c.Game.Player!.ActiveStatuses.Any(s => s.StatusId == rule.LivingStatus), Is.False);
                Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
            }),
            (31.5, 0, c =>
            {
                var actor = c.Game.World.Party.Get(tank)!;
                Assert.That(c.Multiplayer.RemoteCombatSeat(actor), Is.True);
                var before = actor.Health;
                typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses", Private)!.Invoke(c.Multiplayer, [old]);
                Assert.That(actor.Health, Is.EqualTo(before));
                Assert.That(actor.ActiveStatuses.Any(s => s.StatusId == rule.LivingStatus), Is.False);
            }),
            (32.2, 1, c =>
            {
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.True);
                Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure);
            }),
            (32.8, 0, c => c.Game.Reset())
        ];
        for (int tick = 0; tick < 29; tick++) inputs.Add((22 + tick * .1, 1, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
        for (int tick = 0; tick < 37; tick++) inputs.Add((29 + tick * .1, 1, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new(PartyRole.MainTank, false), [new(tank, false)],
            peerLink: TestRelay.Perfect with { UploadLatency = .035, DownloadLatency = .045, DownloadJitter = .01 },
            timeout: 42, roomDuty: duty, immortal: true, publishDuty: true, runs: 2, inputs: inputs, configure: c =>
            {
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)19 : (byte)37;
                if (eden) c.Fake.BattleCharas.Player.Level = 100;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (c.IsHost) return;
                originalHealth = c.Fake.BattleCharas.Player.MaxHealth;
                c.Do(() => _ = new ClientCombatRuntime(c.Game));
            }, inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 37));
        var guest = run.Peers.Single();
        try
        {
            Assert.That(run.Failure, Is.Null, string.Join("\n", guest.Log.Warnings.TakeLast(6)));
            Assert.That(run.Fights, Has.Count.EqualTo(2));
            Assert.That(run.InputsLeft, Is.Zero);
            Assert.That(run.Relay.Rejected, Is.Empty);
            Assert.That(guest.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(originalHealth));
        }
        finally { guest.Do(() => guest.Multiplayer.PeerCombatRuntime?.Dispose()); }
    }

    [TestCase(false, false, Category = "InstalledClientIntegration")]
    [TestCase(true, true)]
    [NonParallelizable]
    public void SharedMaximumUsesOneLeaseAcrossTwoOwnersAndControlChanges(bool eden, bool expire)
    {
        const PartyRole tank = PartyRole.OffTank, scholar = PartyRole.ShieldHealer;
        var baseline = new Dictionary<PartyRole, uint>();
        CombatJobModelBridge? warrior = null;
        static SimCharacter Target(TestClient c) => c.Game.World.Party.Get(tank)!;
        void Check(TestClient c, int percent)
        {
            var member = Target(c);
            Assert.That(member.MaxHealth, Is.EqualTo((uint)(baseline[c.Seat] * (ulong)percent / 100)),
                $"{c.Seat}: {string.Join(",", member.ActiveStatuses.Select(s => s.StatusId))}");
            Assert.That(member.BaseMaxHealth, Is.EqualTo(baseline[c.Seat]));
            Assert.That(member.Health, Is.LessThanOrEqualTo(member.MaxHealth));
            var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
            Assert.That(transport.TryBind(member, out var target), Is.True);
            var effects = transport.ReadReceivedHealingEffects(target!).Select(s => s.StatusId).ToArray();
            Assert.That(effects.Count(s => s == 87), Is.EqualTo(percent is 120 or 132 ? 1 : 0));
            Assert.That(effects.Count(s => s == 2710), Is.EqualTo(percent is 110 or 132 ? 1 : 0));
        }
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (22.5, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (22.5, 2, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23.3, 1, c =>
            {
                warrior = LocalModel(c);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 40, c.Game.Player!.GameObjectId.Id, 0, 135));
            }),
            (24.5, 1, c =>
            {
                Assert.That(warrior!.Faulted, Is.False, warrior.Failure);
                Assert.That(c.StreamSent.Select(t => t.Message).OfType<ActedMessage>().Count(m => m.ActionId == 40 && m.Vital != null),
                    Is.EqualTo(1), warrior.VitalReason);
            }),
            (25.0, 2, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 25867,
                Target(c).GameObjectId.Id, 0, 136))),
            (26.5, 2, c => Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure)),
            (26.8, 1, c => Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True)),
            (27.9, 1, c =>
            {
                Assert.That(LocalModel(c), Is.SameAs(warrior));
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.True);
                Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
            }),
            (28.5, 0, c =>
            {
                var grants = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>().Where(m => m.Vital != null).ToList();
                Assert.That(grants.Select(m => m.ActionId), Is.EquivalentTo(new uint[] { 40, 25867 }));
                var original = grants[0];
                typeof(MultiplayerManager).GetMethod("OnPeerActed", Private)!.Invoke(c.Multiplayer, [original]);
                Assert.That(c.StreamSent.Select(t => t.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
                    .OfType<StatusListPacket>().Count(p => p.Actor == PacketActor.Seat(tank) && p.Vital != null), Is.EqualTo(2));
            })
        ];
        for (int i = 0; i < 3; i++)
        {
            inputs.Add((23, i, c => baseline.Add(c.Seat, Target(c).MaxHealth)));
            inputs.Add((24.7, i, c => Check(c, 120)));
            inputs.Add((28.8, i, c => Check(c, 132)));
            if (expire)
            {
                inputs.Add((34.6, i, c => Check(c, 110)));
                inputs.Add((37.4, i, c => Check(c, 100)));
            }
        }
        var sheets = eden ? null : new DelegatedManualTests();
        try
        {
            sheets?.InstallNativeSheets();
            var run = CheckRoom(eden, [(tank, 21), (scholar, 28)], inputs, hostRuntime: true, end: expire ? 38 : 30);
            foreach (var peer in run.Peers)
                Assert.That(peer.Fake.BattleCharas.Player.VitalLease.Active, Is.False, peer.Seat.ToString());
        }
        finally { sheets?.RestoreNativeSheets(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MantraIsConfirmedForTheHostAndTheOtherOwnersHealingModel(bool eden)
    {
        const PartyRole monk = PartyRole.MeleeDpsA, healer = PartyRole.RegenHealer;
        var mantra = CombatMantraRules.Embedded.Rule;
        static void Read(TestClient c)
        {
            var world = c.Game.World;
            var transport = (OwnedWorldCombatTransport)world.PrepareEnemyDamageAbsorption!.Target!;
            var recipient = world.Party.Get(healer)!;
            Assert.That(transport.TryBind(recipient, out var token), Is.True);
            var effects = transport.ReadReceivedHealingEffects(token!)
                .Where(s => s.StatusId == CombatMantraRules.Embedded.Rule.StatusId).ToArray();
            Assert.That(effects, Has.Length.EqualTo(1));
            Assert.That(effects.Single().Source.EntityId, Is.EqualTo(world.Party.Get(monk)!.EntityId));
        }
        CheckRoom(eden, [(monk, 20), (healer, 24)],
        [
            (23, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23, 2, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23.55, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, mantra.ActionId,
                c.Game.Player!.GameObjectId.Id, 0, 132))),
            (25.5, 1, c => Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure)),
            (25.6, 0, Read),
            (25.7, 2, Read)
        ]);
    }

    [TestCase(false, 21)]
    [TestCase(true, 19)]
    [TestCase(false, 32)]
    [TestCase(true, 37)]
    public void TankProtectionStaysWithTheOriginalLocalActor(bool eden, byte job)
    {
        const PartyRole tank = PartyRole.OffTank;
        var rule = CombatDeathProtectionRule.ForJob(CombatJobCatalog.Find(job)!.Key)!;
        CheckRoom(eden, [(tank, job)],
        [
            (23.5, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, rule.ActionId,
                c.Game.Player!.GameObjectId.Id, 0, 133))),
            (24.95, 1, c =>
            {
                var player = c.Game.Player!;
                Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure);
                Assert.That(player.Proxy, Is.InstanceOf<ICombatEffectOwnership>());
                Assert.That(c.Game.World.Party.Get(PartyRole.MainTank)!.Proxy, Is.Not.InstanceOf<ICombatEffectOwnership>());
                Assert.That(player.FindStatus(rule.LivingStatus, player.GameObjectId), Is.Not.Null);
            }),
            (25, 0, c =>
            {
                var world = c.Game.World;
                var member = world.Party.Get(tank)!;
                Assert.That(member.FindStatus(rule.LivingStatus, member.GameObjectId), Is.Not.Null);
                if (rule.CapHealthAtHalf)
                {
                    // Subsequent passive regeneration can already have restored HP by this frame.
                    var first = c.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
                        .OfType<StatusListPacket>().First(p => p.Actor == PacketActor.Seat(tank) &&
                            p.Slots.Any(s => s.StatusId == rule.LivingStatus));
                    Assert.That(first.Health, Is.EqualTo(first.MaxHealth - first.MaxHealth / 2));
                }
                var hit = new ConfirmedEnemyDamage(world, Boss(c), member, member.MaxHealth, DamageKind.Physical);
                Assert.That(hit.Immune, Is.EqualTo(rule.Mode == "immune"));
                if (!hit.Immune) Assert.That(hit.DamageAtImpact(member.Health), Is.EqualTo(member.Health - 1));
            })
        ]);
    }

    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    [TestCase(false, true, true)]
    public void WalkingDeadUsesTheOriginalLethalReceiptAndTheSharedRecovery(bool eden, bool recover, bool sameBatch)
    {
        const PartyRole tank = PartyRole.OffTank;
        var rule = CombatDeathProtectionRule.Embedded;
        var execution = Guid.NewGuid();
        ConfirmedEnemyDamage? delayed = null;
        static SimCharacter Member(TestClient c) => c.Game.World.Party.Get(tank)!;
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (22.6, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (22.6, 2, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23.1, 0, c =>
            {
                if (!eden) return;
                var actor = Member(c);
                Assert.That(actor.FindStatus(rule.LivingStatus, actor.GameObjectId), Is.Null);
                delayed = new(c.Game.World, Boss(c), actor, actor.MaxHealth * 2, DamageKind.Physical,
                    resolveProtectionAtImpact: true);
            }),
            (23.4, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action,
                rule.ActionId, c.Game.Player!.GameObjectId.Id, 0, 151))),
            (25.0, 0, c =>
            {
                var world = c.Game.World;
                var actor = Member(c);
                var caster = Boss(c);
                Assert.That(actor.FindStatus(rule.LivingStatus, actor.GameObjectId), Is.Not.Null);
                var transport = (OwnedWorldCombatTransport)world.PrepareEnemyDamageAbsorption!.Target!;
                c.Game.GodMode = false;
                try
                {
                    if (!recover) actor.ApplyDamage(actor.Health - 1, 40001, source: caster);
                    var before = actor.Health;
                    var damage = delayed ?? new ConfirmedEnemyDamage(world, caster, actor, actor.MaxHealth * 2, DamageKind.Physical);
                    Assert.That(damage.TryPrepare(40001) && damage.TryCommit(execution, 40001), Is.True);
                    var applied = damage.ApplyHealth(before, 40001, execution, caster, out _);
                    damage.ConfirmDeathProtection(790, execution);
                    damage.Confirm(execution);
                    Assert.That(actor.Health, Is.EqualTo(1));
                    Assert.That(applied, Is.EqualTo(before - 1));
                    var hit = new EnemyDamageConfirmation(execution, 40001, 790, 0, world.DamageContext, world.Events.Elapsed,
                        new(caster, caster.EntityId, caster.GameObjectId.Id), caster.Proxy!, caster.LifeRevision,
                        new(actor, actor.EntityId, actor.GameObjectId.Id), actor.Proxy!, actor.LifeRevision,
                        before, actor.Health, actor.MaxHealth, damage.HealthDamage, false, DamageKind.Physical);
                    Assert.That(transport.ConfirmEncounterDamage(hit), Is.True);
                    Assert.That(transport.ConfirmEncounterDamage(hit), Is.True);
                    if (sameBatch)
                    {
                        // Neither endpoint has ticked between the confirmed hit and the heal.
                        var healer = world.Party.Get(PartyRole.RegenHealer)!;
                        Assert.That(transport.TryBind(healer, out var source), Is.True);
                        Assert.That(transport.TryBind(actor, out var recipient), Is.True);
                        actor.ApplyHealing(actor.MaxHealth);
                        transport.ConfirmHealing(new(Guid.NewGuid(), "applied", "Same-frame recovery",
                            actor.MaxHealth, actor.Health - 1, 1, actor.Health, 791, true,
                            ActionId: 140, SourceEntityId: healer.EntityId, TargetEntityId: actor.EntityId),
                            source!, recipient!);
                    }
                }
                finally { c.Game.GodMode = true; }
            }),
            (25.8, 1, c =>
            {
                var actor = Member(c);
                var message = c.StreamTaken.Select(t => t.Message).OfType<RoomCombatFeedbackMessage>()
                    .Single(m => m.Protection?.Any(e => e.Execution == execution) == true);
                if (sameBatch) Assert.That(message.Protection, Has.Count.EqualTo(2));
                var expected = sameBatch ? rule.RebirthStatus : rule.WalkingStatus;
                var status = actor.FindStatus(expected, actor.GameObjectId);
                Assert.That(status, Is.Not.Null, LocalModel(c).Failure);
                var health = actor.Health;
                Replay(c, message);
                Assert.That(actor.FindStatus(expected, actor.GameObjectId), Is.SameAs(status));
                Assert.That(actor.Health, Is.EqualTo(health));
            }),
            (26.1, 0, c =>
            {
                var expected = sameBatch ? rule.RebirthStatus : rule.WalkingStatus;
                Assert.That(Member(c).FindStatus(expected, Member(c).GameObjectId), Is.Not.Null);
                var history = c.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                    .SelectMany(m => m.Changes).Where(e => e.Active && e.StatusId == rule.WalkingStatus);
                Assert.That(history.Count(), Is.EqualTo(1));
            })
        ];
        if (recover)
        {
            if (!sameBatch)
                inputs.Add((26.3, 2, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 140,
                    Member(c).GameObjectId.Id, 0, 152))));
            inputs.Add((28.6, 1, c =>
            {
                Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure);
                Assert.That(Member(c).FindStatus(rule.RebirthStatus, Member(c).GameObjectId), Is.Not.Null);
            }));
            inputs.Add((29.0, 0, c =>
            {
                Assert.That(Member(c).FindStatus(rule.RebirthStatus, Member(c).GameObjectId), Is.Not.Null);
                Assert.That(Member(c).Health, Is.EqualTo(Member(c).MaxHealth));
            }));
        }
        else
        {
            inputs.Add((34.9, 0, c => c.Game.GodMode = false));
            inputs.Add((36.3, 0, c =>
            {
                Assert.That(Member(c).Dead, Is.True);
                Assert.That(c.StreamTaken.Select(s => s.Message).OfType<PeerStatusResultMessage>()
                    .SelectMany(s => s.Changes).Count(s => s.ProtectionFailed), Is.EqualTo(1));
                c.Game.GodMode = true;
            }));
        }
        CheckRoom(eden, [(tank, 32), (PartyRole.RegenHealer, 24)], inputs, end: recover ? 30 : 37);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RescueUsesTheOriginalAllyAndTheObservedSpearPenalty(bool tankBot)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.p45");
        var expected = tankBot ? 2977 : 2978;
        uint before = 0, hostId = 0;
        static SimEnemy Ally(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Single(e => e.IsActive && e.SpawnConfig.ProtectWithParty);
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (17.5, 0, c =>
            {
                var ally = Ally(c);
                hostId = ally.EntityId;
                var fight = DragonsongFight.Of(c.Game.World)!;
                Assert.That(fight.RescueRecovery?.Status.StatusId, Is.EqualTo(expected));
                c.Game.GodMode = false;
                try { Assert.That(ally.ApplyDamage(40000, 25368), Is.EqualTo(40000)); }
                finally { c.Game.GodMode = true; }
                before = ally.Health;
            }),
            (18.4, 1, c =>
            {
                var ally = Ally(c);
                Assert.That(ally.EntityId, Is.Not.EqualTo(hostId));
                Assert.That(ally.Health, Is.EqualTo(before));
                var fight = DragonsongFight.Of(c.Game.World)!;
                Assert.That(fight.RescueRecipient?.Actor, Is.SameAs(ally));
                Assert.That(fight.RescueRecovery?.Status.StatusId, Is.EqualTo(expected));
                var transport = (OwnedWorldCombatTransport)c.Game.World.PrepareEnemyDamageAbsorption!.Target!;
                Assert.That(transport.TryBind(ally, out var token), Is.True);
                var observed = transport.ReadReceivedHealingEffects(token!).Single();
                Assert.That(observed.StatusId, Is.EqualTo(expected));
                Assert.That(observed.Source.EntityId, Is.EqualTo(fight.RescueRecovery!.Source.EntityId));
                c.Game.Player!.SetPosition(ally.Position);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 3570, ally.GameObjectId.Id, 0, 155));
            }),
            (20.3, 1, c =>
            {
                Assert.That(LocalModel(c).Faulted, Is.False, LocalModel(c).Failure);
                Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                    e.Effect.ActionId == 3570), Is.EqualTo(1));
            }),
            (21, 0, c =>
            {
                var results = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Where(r => r.ActionId == 3570).SelectMany(r => r.Results).ToArray();
                Assert.That(results, Has.Length.EqualTo(tankBot ? 1 : 0));
                if (tankBot)
                {
                    Assert.That(results[0].RescueRecovery, Is.EqualTo(expected));
                    Assert.That(results[0].Target, Is.EqualTo(hostId));
                    Assert.That(results[0].AppliedDelta, Is.Positive);
                }
                Assert.That(Ally(c).Health, Is.EqualTo(before + (tankBot ? results[0].AppliedDelta : 0u)));
            }),
            (21.2, 1, c => c.Multiplayer.PeerCombatRuntime!.Dispose()),
            (21.5, 0, c => c.Game.Reset())
        ];
        for (int tick = 0; tick < 200; tick++)
            inputs.Add((1 + tick * .1, 1, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
        static byte Job(TestClient c) => c.Seat switch { PartyRole.MainTank => 19, PartyRole.OffTank => 21, _ => 24 };
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new(PartyRole.MainTank, false),
            tankBot ? [new(PartyRole.RegenHealer, false)] : [new(PartyRole.RegenHealer, false), new(PartyRole.OffTank, false)],
            peerLink: TestRelay.Perfect with { DownloadLatency = .045, DownloadJitter = .01 },
            roomDuty: duty, publishDuty: true, immortal: true, configure: c =>
            {
                c.Config.DragonsongRealDamage = true;
                c.Fake.BattleCharas.Player.ClassJob = Job(c);
                c.Fake.BattleCharas.Player.MaxMana = c.Fake.BattleCharas.Player.Mana = 10000;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (c.Seat == PartyRole.RegenHealer) c.Do(() => _ = new ClientCombatRuntime(c.Game));
            }, inLobby: c => c.Multiplayer.SelectRoomJob(Job(c)), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OldEncounterResultsCannotHitAReusedEnemyOrConsumeTheCurrentReceipt(bool eden)
    {
        CheckRoom(eden, [(PartyRole.OffTank, 21)],
        [
            (23, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (24, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 31,
                Boss(c).GameObjectId.Id, 0, 123))),
            (26.5, 0, c =>
            {
                var original = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Single(m => m.ActionId == 31 && m.Input == 123);
                var hit = original.Results.Single();
                var world = c.Game.World;
                var target = world.Children.OfType<SimEnemy>().Single(e => e.EntityId == hit.Target);
                long generation = eden ? world.DamageContext.Generation : DragonsongFight.Of(world)!.PhaseGeneration;
                Assert.That(hit.EncounterGeneration, Is.EqualTo(generation));
                var apply = typeof(MultiplayerManager).GetMethod("ApplyPeerCombatResult", Private)!;
                void Deliver(PeerCombatResultEntry row) =>
                    apply.Invoke(c.Multiplayer, [original with { Results = [row] }]);
                var baseline = target.Health;
                Deliver(hit);
                var next = hit with { ExecutionId = Guid.NewGuid(), PartyAction = null };
                Deliver(next with { EncounterGeneration = generation - 1 });
                Deliver(next with { EncounterGeneration = null });
                Deliver(next with { TargetLife = next.TargetLife + 1 });
                Deliver(next with { SourceLife = next.SourceLife + 1 });
                Deliver(next with { Healing = true });
                Deliver(next with { Amount = next.AppliedDelta - 1 });
                Deliver(next with { HealthAfter = next.HealthBefore });
                Deliver(next with { HealthAfter = next.HealthBefore + 1 });
                Assert.That(target.Health, Is.EqualTo(baseline));
                Deliver(next);
                Deliver(next);
                Assert.That(target.Health, Is.EqualTo(baseline - next.AppliedDelta));
            })
        ]);
    }

    private static MultiplayerRun CheckRoom(bool eden, (PartyRole Seat, byte Job)[] guests,
        List<(double At, int Client, Action<TestClient> Input)> inputs, bool hostRuntime = false, int end = 30)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        for (int i = 1; i <= guests.Length; i++)
        {
            for (int tick = 0; tick < (end - 22) * 10 - 4; tick++)
                inputs.Add((22 + tick * .1, i, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
            inputs.Add((end - .3, i, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        }
        if (hostRuntime)
        {
            for (int tick = 0; tick < (end - 1) * 10 - 4; tick++)
                inputs.Add((1 + tick * .1, 0, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
            inputs.Add((end - .2, 0, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        }
        inputs.Add((end, 0, c => c.Game.Reset()));
        byte Job(TestClient c) => c.IsHost ? (byte)19 : guests.Single(g => g.Seat == c.Seat).Job;
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), guests.Select(g => new PlayerSeat(g.Seat, false)).ToArray(),
            roomDuty: duty, immortal: true, publishDuty: true, configure: c =>
            {
                c.Fake.BattleCharas.Player.ClassJob = Job(c);
                c.Fake.BattleCharas.Player.MaxMana = c.Fake.BattleCharas.Player.Mana = 10000;
                if (eden) c.Fake.BattleCharas.Player.Level = 100;
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost || hostRuntime) c.Do(() =>
                {
                    var runtime = new ClientCombatRuntime(c.Game);
                    if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = runtime.ActForAssistedSeat;
                });
            }, inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(Job(c)), inputs: inputs);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        return run;
    }

    [Test]
    public void ReaperSeesAnotherOwnersConfirmedWeaponskillOnceAndTheWarriorReadsTheActualBuff()
    {
        const PartyRole reaper = PartyRole.MeleeDpsB, warrior = PartyRole.OffTank;
        CheckRoom(false, [(reaper, 39), (warrior, 21)],
        [
            (23, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23, 2, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23.55, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 24405,
                c.Game.Player!.GameObjectId.Id, 0, 121))),
            (24.65, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.ConfirmedPartyResourceGrants().Any(g => g.Resource == "CIRCLE_OF_SACRIFICE"), Is.True);
            }),
            (24.85, 2, c =>
            {
                var from = c.Game.World.Party.Get(reaper)!;
                Assert.That(c.Game.Player!.FindStatus(2599, from.GameObjectId), Is.Not.Null);
                Assert.That(c.Game.Player.ActiveStatuses.Count(s => s.StatusId == 2599 && s.SourceObject == from.GameObjectId), Is.EqualTo(1));
                c.Game.Player.SetPosition(Boss(c).Position);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 31, Boss(c).GameObjectId.Id, 0, 122));
            }),
            (27, 0, c =>
            {
                var result = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Single(r => r.ActionId == 31 && r.Input == 122).Results.Single();
                Assert.That(result.PartyAction, Is.Not.Null);
                Assert.That(result.PartyAction!.Receipt, Is.EqualTo(result.ExecutionId));
                Assert.That(result.PartyAction.Caster, Is.EqualTo(warrior));
                Assert.That(c.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                    .SelectMany(m => m.Changes).Where(s => s.StatusId == 2599).All(s => s.Source == PacketActor.Seat(reaper)), Is.True);
            }),
            (27.1, 1, c =>
            {
                var message = c.StreamTaken.Select(t => t.Message).OfType<RoomCombatFeedbackMessage>()
                    .Single(m => m.Actions.Any(a => a.Caster == warrior && a.Action == 31));
                var model = LocalModel(c);
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.ObservedPartyActions, Is.EqualTo(1), model.PartyResourceReason);
                Assert.That(model.Resource("IMMORTAL_SACRIFICE"), Is.EqualTo(1));
                Replay(c, message);
                Replay(c, message with { Pull = Guid.NewGuid() });
                Assert.That(c.Multiplayer.PeerCombatRuntime!.RoomResources.Pending, Is.Zero);
            }),
            (28.5, 1, c => Assert.That(LocalModel(c).ObservedPartyActions, Is.EqualTo(1)))
        ]);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SamuraiReactsToOneHostConfirmedHitWithoutApplyingTheDamageAgain(bool eden)
    {
        const PartyRole samurai = PartyRole.MeleeDpsA;
        var execution = Guid.NewGuid();
        decimal before = 0;
        CheckRoom(eden, [(samurai, 34)],
        [
            (23.45, 1, c =>
            {
                var model = LocalModel(c);
                before = model.Resource("KENKI");
                var skill = model.Actions().Single(a => a.Key == "TENGENTSU" && a.Ready);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, skill.ActionId,
                    c.Game.Player!.GameObjectId.Id, 0, 131));
            }),
            (24.35, 1, c => Assert.That(LocalModel(c).Resource("TENGENTSU"), Is.GreaterThan(0))),
            (24.5, 0, c =>
            {
                var world = c.Game.World;
                var transport = (OwnedWorldCombatTransport)world.PrepareEnemyDamageAbsorption!.Target!;
                var target = world.Party.Get(samurai)!;
                var enemy = Boss(c);
                var initial = target.Health;
                c.Game.GodMode = false;
                try
                {
                    Assert.That(target.ApplyDamage(777, 40000, source: enemy, executionId: execution), Is.EqualTo(777));
                    var hit = new EnemyDamageConfirmation(execution, 40000, 799, 0, world.DamageContext, world.Events.Elapsed,
                        new(enemy, enemy.EntityId, enemy.GameObjectId.Id), enemy.Proxy!, enemy.LifeRevision,
                        new(target, target.EntityId, target.GameObjectId.Id), target.Proxy!, target.LifeRevision,
                        initial, target.Health, target.MaxHealth, 777, false, DamageKind.Physical);
                    Assert.That(transport.ConfirmEncounterDamage(hit), Is.True);
                    Assert.That(transport.ConfirmEncounterDamage(hit), Is.True);
                }
                finally { c.Game.GodMode = true; }
            }),
            (25.6, 1, c =>
            {
                var model = LocalModel(c);
                var feedback = c.StreamTaken.Select(t => t.Message).OfType<RoomCombatFeedbackMessage>()
                    .Single(m => m.Hits.Any(h => h.Execution == execution));
                Assert.That(feedback.Hits.Count(h => h.Execution == execution), Is.EqualTo(1));
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.Resource("KENKI"), Is.EqualTo(before + 10), model.IncomingDamageFeedbackReason);
                var health = c.Game.Player!.Health;
                Replay(c, feedback);
                Assert.That(c.Game.Player.Health, Is.EqualTo(health));
                Assert.That(model.Resource("KENKI"), Is.EqualTo(before + 10));
            })
        ]);
    }
}
