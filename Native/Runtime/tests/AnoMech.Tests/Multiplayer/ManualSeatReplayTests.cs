using System.Reflection;
using AnoMech.Control;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public class ManualSeatReplayTests
{
    [Test]
    public void CastReceiptMustMatchTheIssuedPeerPullTargetAndPoint()
    {
        var request = new ActedMessage(Guid.NewGuid(), PlayerActionStep.CastStarted, ActionType.Action,
            25859, 0x40001000, 1.5f, Guid.NewGuid(), 17, 5, 0, 7);
        var cast = new PeerCast(request, new(Guid.NewGuid(), 1, "P1"), 3.5f);
        var response = request with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
        foreach (var step in new[] { PlayerActionStep.Resolved, PlayerActionStep.Interrupted })
        {
            var receipt = response with { Step = step };
            Assert.That(cast.Matches(receipt), Is.True);
            Assert.That(cast.Matches(receipt with { GroundX = null, GroundY = null, GroundZ = null }), Is.True);
            Assert.That(cast.Matches(receipt with { PeerId = Guid.NewGuid() }), Is.False);
            Assert.That(cast.Matches(receipt with { Pull = Guid.NewGuid() }), Is.False);
            Assert.That(cast.Matches(receipt with { Input = 18 }), Is.False);
            Assert.That(cast.Matches(receipt with { ActionId = 190 }), Is.False);
            Assert.That(cast.Matches(receipt with { Target = PacketActor.None }), Is.False);
            Assert.That(cast.Matches(receipt with { GroundZ = 8 }), Is.False);
            Assert.That(cast.Matches(receipt with { GroundZ = null }), Is.False);
            Assert.That(cast.Matches(receipt with { GroundZ = float.NaN }), Is.False);
        }
        Assert.That(cast.Matches(request), Is.False);
    }

    private static IEnumerable<GamePacket> GuestPackets(MultiplayerRun run) => run.Host.StreamSent
        .Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets)
        .Where(p => p.ShownBy == PartyRole.CasterDps);

    private static void AssertOneRelease(MultiplayerRun run, PartyRole seat, uint action)
    {
        var sent = run.Host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets);
        var effects = sent.OfType<EffectPacket>().Where(p => p.Actor == PacketActor.Seat(seat) && p.ActionId == action).ToArray();
        Assert.That(effects, Has.Length.EqualTo(1), string.Join("\n", effects.Select(e => e.ToString())));
    }

    private static void Press(TestClient client, uint action, PlayerActionStep step, ushort input)
    {
        var boss = client.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
        client.Fake.UserActions.Act(new(step, ActionType.Action, action, (ulong)boss.GameObjectId,
            step == PlayerActionStep.CastStarted ? 1.5f : 0, input));
    }

    // Both player proxies and switchable seats must send the same input through the host job model.
    private sealed class GuestRoom(int level, PartyRole role, byte job, bool live)
    {
        private ClientCombatRuntime? runtime;
        private TestClient? host;

        internal CombatJobModelBridge Model(TestClient client)
        {
            var actor = (SimCharacter)client.Game.World.Party.Get(role)!;
            Assert.That(actor.Proxy!.ClassJob, Is.EqualTo(job));
            if (!live) return client.Multiplayer.RemoteJobModel((SimNetworkPuppet)actor)!;
            var seat = (SimPartyNpc)actor;
            Assert.That(seat.AiEnabled, Is.False);
            if (level == 100) return client.Game.PartyCombat!.Model(seat)!;
            var models = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!;
            return models[seat];
        }

        internal MultiplayerRun Play(double end, List<(double At, int Client, Action<TestClient> Input)> inputs)
        {
            var duty = ProjectRoomDuty.All.Single(d => d.Id == (level == 90 ? "dragonsong.combat90" : "fru.full"));
            var hostJob = job == 21 ? (byte)19 : (byte)21;
            var sheets = live && level == 90 ? new DelegatedManualTests() : null;
            try
            {
                sheets?.InstallNativeSheets();
                if (sheets != null)
                    for (var i = 1; i < end * 20; i++) inputs.Add((i / 20d, 0, _ => runtime!.Tick()));
                inputs.Add((end, 0, c =>
                {
                    c.Multiplayer.AssistedDragonsongInput = null;
                    runtime?.Dispose();
                    runtime = null;
                    c.Game.Reset();
                }));
                var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026,
                    new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(role, false)], roomDuty: duty, immortal: true,
                    publishDuty: live, configure: c =>
                    {
                        c.Multiplayer.PrepareCombatJob = (chosen, ready) => { c.Fake.BattleCharas.Player.ClassJob = chosen; ready(null); };
                        c.Fake.BattleCharas.Player.Level = (byte)level;
                        c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? hostJob : job;
                        if (!live || !c.IsHost) return;
                        host = c;
                        c.Do(() =>
                        {
                            runtime = new ClientCombatRuntime(c.Game);
                            c.Multiplayer.AssistedDragonsongInput = runtime.ActForAssistedSeat;
                        });
                    }, inLobby: level == 90 ? c => c.Multiplayer.SelectRoomJob(c.IsHost ? hostJob : job) : null, inputs: inputs);
                Assert.That(run.Failure, Is.Null, string.Join("\n", run.Host.Log.Warnings.TakeLast(5)));
                Assert.That(run.InputsLeft, Is.Zero);
                Assert.That(run.Relay.Rejected, Is.Empty);
                return run;
            }
            finally
            {
                try { if (runtime is { } remaining) host?.Do(remaining.Dispose); }
                finally { sheets?.RestoreNativeSheets(); }
            }
        }
    }

    private static IEnumerable<TestCaseData> GuestOpeners()
    {
        foreach (var level in new[] { 90, 100 })
        foreach (var job in CombatJobCatalog.Jobs)
        foreach (var live in new[] { false, true })
        {
            var name = live ? "LiveGuest" : "ManualGuest";
            var test = new TestCaseData(level, (byte)job.JobId, job.Key, live).SetName($"{name}_{level}_{job.Key}");
            if (live && level == 90) test.SetCategory("InstalledClientIntegration");
            yield return test;
        }
    }

    [TestCase(90, false)] [TestCase(90, true)]
    [TestCase(100, false)] [TestCase(100, true)]
    public void GuestPhysickReleasesOnceOnTheSelectedHost(int level, bool live)
    {
        const PartyRole seat = PartyRole.CasterDps;
        const uint button = 16230;
        var room = new GuestRoom(level, seat, 27, live);
        var time = level == 90 ? 24d : 18d;
        float cast = 0;
        static SimCharacter Tank(TestClient client) => (SimCharacter)client.Game.World.Party.Get(PartyRole.MainTank)!;
        void Send(TestClient c, PlayerActionStep step) => c.Fake.UserActions.Act(new(step, ActionType.Action,
            button, Tank(c).GameObjectId.Id, step == PlayerActionStep.CastStarted ? cast : 0, 47));
        var run = room.Play(time + 5, [
            (time, 1, c => c.Game.Player!.SetPosition(Tank(c).Position)),
            (time + .3, 0, c =>
            {
                cast = room.Model(c).SelectManualAction(button, allowQueue: false)!.CastSeconds;
                Assert.That(cast, Is.Positive);
            }),
            (time + .5, 1, c => Send(c, PlayerActionStep.CastStarted)),
            (time + 2.1, 1, c => Send(c, PlayerActionStep.Resolved)),
            (time + 2.2, 1, c => Send(c, PlayerActionStep.Resolved)),
            (time + 4.9, 1, c =>
            {
                var release = c.Fake.BattleCharas.ActionEffects.Single(e => e.Source == c.Game.Player!.EntityId && e.Effect.ActionId == button).Effect;
                Assert.That(release.SourceSequence, Is.EqualTo(47));
                Assert.That(release.AnimationTarget?.Id, Is.EqualTo(Tank(c).GameObjectId.Id));
            })]);
        AssertOneRelease(run, seat, button);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void GuestMachinistSeesOneDrillReleaseThenOneHitAndDismantlesTheBoss(int level)
    {
        const PartyRole seat = PartyRole.PhysRangedDps;
        var room = new GuestRoom(level, seat, 31, false);
        double t = level == 90 ? 24 : 18;
        var run = room.Play(t + 4, [
            (t, 1, c => Press(c, 16498, PlayerActionStep.Resolved, 37)),
            (t + .5, 1, c =>
            {
                Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                    e.Effect.ActionId == 16498 && e.Effect.SourceSequence == 37), Is.EqualTo(1));
                Assert.That(c.Fake.BattleCharas.DirectDamageText.Any(e => e.Action == 16498), Is.False);
            }),
            (t + 1, 1, c => Press(c, 2887, PlayerActionStep.Resolved, 38)),
            (t + 2.5, 0, c =>
            {
                var grant = room.Model(c).ConfirmedGrants().Single(g => g.ActionId == 2887);
                var boss = c.Game.World.Children.OfType<SimEnemy>().Single(e => e.EntityId == grant.Recipients.Single().EntityId);
                Assert.That(boss.FindStatus(860, ((SimCharacter)c.Game.World.Party.Get(seat)!).GameObjectId), Is.Not.Null);
            }),
            (t + 3, 1, c =>
            {
                var text = c.Fake.BattleCharas.DirectDamageText.Single(e => e.Source == c.Game.Player!.EntityId && e.Action == 16498);
                Assert.That(text.Amount, Is.Positive);
                Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                    e.Effect.ActionId == 2887 && e.Effect.SourceSequence == 38), Is.EqualTo(1));
            })]);
        AssertOneRelease(run, seat, 16498);
        AssertOneRelease(run, seat, 2887);
        Assert.That(run.Host.Log.Lines.Count(line => line.Contains($"[PartyHit] seat={(int)seat} job=31 action=16498 ")), Is.EqualTo(1));
    }

    [Test]
    public void GuestMachinistCanCommandOnlyTheReadyLocalQueenUntilOverdrive()
    {
        const PartyRole seat = PartyRole.PhysRangedDps;
        var room = new GuestRoom(100, seat, 31, false);
        static void Self(TestClient c, uint action, ushort sequence) => c.Fake.UserActions.Act(
            new(PlayerActionStep.Resolved, ActionType.Action, action, c.Game.Player!.GameObjectId.Id, 0, sequence));
        static CombatCommandPet? Ready(TestClient c, uint owner, IEnumerable<SimEnemy> actors)
        {
            var rotation = (SeatRotation)typeof(MultiplayerManager).GetField("localRotation",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Multiplayer)!;
            return AnoMech.Core.UserActions.UserActions.PeerQueen(owner, rotation.Snapshot, actors);
        }
        var run = room.Play(36, [
            (18, 1, c => Press(c, 16500, PlayerActionStep.Resolved, 41)),
            (21, 1, c => Press(c, 25788, PlayerActionStep.Resolved, 42)),
            (24, 1, c => Press(c, 7411, PlayerActionStep.Resolved, 43)),
            (27, 1, c => Press(c, 7412, PlayerActionStep.Resolved, 44)),
            (30, 1, c => Press(c, 7413, PlayerActionStep.Resolved, 45)),
            (32, 1, c => Self(c, 16501, 46)),
            (33.5, 1, c =>
            {
                var owner = c.Game.Player!.EntityId;
                var actors = c.Game.World.Children.OfType<SimEnemy>().ToArray();
                var pet = c.Fake.BattleCharas.ReadOwnedPets(owner)!.Single();
                Assert.That(Ready(c, owner, actors), Is.EqualTo(new CombatCommandPet("QUEEN", 18, 2618, pet.EntityId)));
                Assert.That(Ready(c, owner + 1, actors), Is.Null);
                Assert.That(Ready(c, owner, actors.Concat(actors)), Is.Null);
                Self(c, 16502, 47);
            }),
            (35, 1, c =>
            {
                var owner = c.Game.Player!.EntityId;
                Assert.That(c.Fake.BattleCharas.ReadOwnedPets(owner), Has.Count.EqualTo(1));
                Assert.That(Ready(c, owner, c.Game.World.Children.OfType<SimEnemy>()), Is.Null);
            })]);
        AssertOneRelease(run, seat, 16501);
        AssertOneRelease(run, seat, 16502);
    }

    [TestCaseSource(nameof(GuestOpeners))]
    public void EveryGuestJobReleasesAnOpeningAttackOnce(int level, byte job, string key, bool live)
    {
        bool sync = level == 90;
        uint button = key switch
        {
            "PLD" => 9, "WAR" => 31, "DRK" => 3617, "GNB" => 16137,
            "WHM" => 25859, "SCH" => 25865, "AST" => 25871, "SGE" => 24312,
            "MNK" => sync ? 53u : 36945u, "DRG" => 75, "NIN" => 2240, "SAM" => sync ? 7477u : 36963u,
            "RPR" => 24373, "VPR" => 34606, "BRD" => 16495, "MCH" => 7411, "DNC" => 15989,
            "BLM" => 141, "SMN" => 3579, "RDM" => 37004, "PCT" => 34650,
            _ => throw new AssertionException(key)
        };
        var role = key switch
        {
            "PLD" or "WAR" or "DRK" or "GNB" => PartyRole.OffTank,
            "WHM" or "AST" => PartyRole.RegenHealer,
            "SCH" or "SGE" => PartyRole.ShieldHealer,
            "BRD" or "MCH" or "DNC" => PartyRole.PhysRangedDps,
            "BLM" or "SMN" or "RDM" or "PCT" => PartyRole.CasterDps,
            _ => PartyRole.MeleeDpsA
        };
        var time = sync ? 24d : 18d;
        var room = new GuestRoom(level, role, job, live);
        float cast = 0;
        var observed = new HashSet<ulong>();
        void CaptureHost(TestClient client)
        {
            var state = room.Model(client).Snapshot;
            observed.Add(SeatRotation.Fingerprint(state));
        }
        var run = room.Play(time + 5, [
                (time, 1, c =>
                {
                    Assert.That(c.Multiplayer.PeerJobActive, Is.True);
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
                    c.Game.Player!.SetPosition(boss.Position);
                }),
                (time + .3, 0, c =>
                {
                    var model = room.Model(c);
                    var skill = model.SelectManualAction(button, allowQueue: false)!;
                    Assert.That(skill, Is.Not.Null, model.Failure);
                    cast = skill.CastSeconds;
                }),
                (time + .5, 1, c =>
                {
                    if (cast <= 0) return;
                    var boss = c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
                    c.Fake.UserActions.Act(new(PlayerActionStep.CastStarted, ActionType.Action, button, (ulong)boss.GameObjectId, cast, 17));
                }),
                (time + 3.05, 1, c => Press(c, button, PlayerActionStep.Resolved, 17)),
                (time + 3.15, 1, c => Press(c, button, PlayerActionStep.Resolved, 17)),
                // Compare the last delivered owner snapshot with the host through the feed's 100 ms batching window.
                (time + 4.55, 0, CaptureHost), (time + 4.65, 0, CaptureHost), (time + 4.75, 0, CaptureHost), (time + 4.85, 0, CaptureHost),
                (time + 4.9, 1, c =>
                {
                    var effects = c.Fake.BattleCharas.ActionEffects.Where(e => e.Source == c.Game.Player!.EntityId &&
                        (e.Effect.ActionId == button || e.Effect.SourceSequence == 17)).Select(e => e.Effect).ToArray();
                    Assert.That(effects, Has.Length.EqualTo(1), key);
                    Assert.That(effects[0].SourceSequence, Is.EqualTo(17));
                    Assert.That(effects[0].ActionId, Is.EqualTo(button));
                    var rotation = (SeatRotation)typeof(MultiplayerManager).GetField("localRotation",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Multiplayer)!;
                    var snapshot = rotation.Snapshot;
                    Assert.That(snapshot.ValueKind, Is.EqualTo(System.Text.Json.JsonValueKind.Object), key);
                    Assert.That(snapshot.GetProperty("job").GetString(), Is.EqualTo(key));
                    Assert.That(snapshot.GetProperty("level").GetInt32(), Is.EqualTo(level));
                    var owner = c.Game.Player!.Proxy!;
                    Assert.That(AnoMech.Core.UserActions.UserActions.PresentationJob(owner.ClassJob, owner.Level, snapshot)?.Key, Is.EqualTo(key));
                    Assert.That(AnoMech.Core.UserActions.UserActions.PresentationJob(job == 21 ? 19u : 21u, level, snapshot), Is.Null);
                    Assert.That(AnoMech.Core.UserActions.UserActions.PresentationJob(job, level == 90 ? 100 : 90, snapshot), Is.Null);
                    Assert.That(observed, Does.Contain(SeatRotation.Fingerprint(snapshot)), $"{key} guest resources, charges and action lock");
                })]);
        AssertOneRelease(run, role, button);
        var hit = $"[PartyHit] seat={(int)role} job={job} action={button} ";
        Assert.That(run.Host.Log.Lines.Count(line => line.Contains(hit, StringComparison.Ordinal)), Is.EqualTo(1),
            $"{key} expected one confirmed host HP deduction for the guest action");
    }

    [Test]
    public void DragonsongBroadcastsOnlyAcceptedCastSteps()
    {
        const uint glare = 25859;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)],
            roomDuty: ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.combat90"), immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 24), inputs: [
                (24, 1, c => Press(c, glare, PlayerActionStep.CastStarted, 7)),
                (24.2, 1, c => Press(c, glare, PlayerActionStep.CastStarted, 7)),
                (25.55, 1, c => Press(c, glare, PlayerActionStep.Resolved, 7)),
                (26, 1, c => Press(c, glare, PlayerActionStep.Resolved, 7)),
                (27, 1, c =>
                {
                    Assert.That(c.Multiplayer.PeerJobActive, Is.True);
                    Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                        e.Effect.ActionId == glare && e.Effect.SourceSequence == 7), Is.EqualTo(1));
                }),
                (30, 1, c => Press(c, glare, PlayerActionStep.CastStarted, 8)),
                (30.5, 1, c => Press(c, glare, PlayerActionStep.Interrupted, 8)),
                (32, 1, c => Press(c, glare, PlayerActionStep.Resolved, 8)),
                (33, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        AssertOneRelease(run, PartyRole.CasterDps, glare);
        var packets = GuestPackets(run).ToArray();
        Assert.That(packets.OfType<CastPacket>().Count(p => p.ActionId == glare), Is.EqualTo(2));
        Assert.That(packets.OfType<EffectPacket>().Single(p => p.ActionId == glare).OwnerInput, Is.EqualTo(7));
        Assert.That(packets.OfType<ControlPacket>().Count(p => p.Category == 0x0F), Is.EqualTo(1));
    }

    [Test]
    public void EdenRejectedProvokeCannotTakeAggroOrProduceAnEffect()
    {
        const uint fire = 34650, provoke = 7533;
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.CasterDps, false)],
            roomDuty: ProjectRoomDuty.All.Single(d => d.Id == "fru.full"), immortal: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)42;
            }, inputs: [
                (18, 1, c => Press(c, fire, PlayerActionStep.CastStarted, 21)),
                (19.6, 1, c => Press(c, fire, PlayerActionStep.Resolved, 21)),
                (20, 1, c => Press(c, fire, PlayerActionStep.Resolved, 21)),
                (20.6, 1, c =>
                {
                    Assert.That(c.Multiplayer.PeerJobActive, Is.True);
                    Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == c.Game.Player!.EntityId &&
                        e.Effect.ActionId == fire && e.Effect.SourceSequence == 21), Is.EqualTo(1));
                }),
                (21, 1, c => Press(c, provoke, PlayerActionStep.Resolved, 0)),
                (21.5, 0, c =>
                {
                    var encounter = (IFruPandoraWingEnmity)c.Game.ActiveScenario!;
                    Assert.That(encounter.CurrentEnmityTarget, Is.Not.SameAs(c.Game.World.Party.Get(PartyRole.CasterDps)));
                }),
                // The exact same hotbar button now resolves to Aero in Green.
                (22, 1, c => Press(c, fire, PlayerActionStep.CastStarted, 22)),
                (23.6, 1, c => Press(c, fire, PlayerActionStep.Resolved, 22)),
                (23.7, 1, c => Press(c, fire, PlayerActionStep.Resolved, 22)),
                (25, 1, c =>
                {
                    var second = c.Fake.BattleCharas.ActionEffects.Where(e => e.Source == c.Game.Player!.EntityId &&
                        (e.Effect.ActionId == 34651 || e.Effect.SourceSequence == 22)).Single();
                    Assert.That(second.Effect.ActionId, Is.EqualTo(34651));
                    Assert.That(second.Effect.SourceSequence, Is.EqualTo(22));
                }),
                (25.5, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        var replacement = GuestPackets(run).OfType<EffectPacket>().Single(p => p.ActionId == 34651);
        Assert.That(replacement.IssuedAction, Is.EqualTo(fire));
        Assert.That(replacement.OwnerInput, Is.EqualTo(22));
        Assert.That(run.Host.StreamTaken.Any(s => s.Message is ActedMessage { ActionId: provoke }), Is.True);
        AssertOneRelease(run, PartyRole.CasterDps, fire);
        var effects = GuestPackets(run).OfType<EffectPacket>().Select(p => p.ActionId).ToArray();
        Assert.That(effects.Count(id => id == fire), Is.EqualTo(1));
        Assert.That(effects, Does.Not.Contain(provoke));
    }

    [TestCase(90, false, false)]
    [TestCase(100, false, false)]
    [TestCase(90, true, false)]
    [TestCase(100, true, false)]
    [TestCase(90, false, true, Category = "InstalledClientIntegration")]
    [TestCase(100, false, true)]
    [TestCase(90, true, true, Category = "InstalledClientIntegration")]
    [TestCase(100, true, true)]
    public void GuestSummonAndItsHelperHaveSeparateOwners(int level, bool scholar, bool live)
    {
        var seat = scholar ? PartyRole.ShieldHealer : PartyRole.CasterDps;
        byte job = scholar ? (byte)28 : (byte)27;
        uint summon = scholar ? 17215u : 25798u;
        uint command = scholar ? 16537u : level == 90 ? 7427u : 36992u;
        uint helper = scholar ? 803u : level == 90 ? 7428u : 36993u;
        uint modelId = scholar ? 407u : level == 90 ? 1930u : 4038u;
        var room = new GuestRoom(level, seat, job, live);
        double t = level == 90 ? 24 : 18;
        void Self(TestClient c, uint action, PlayerActionStep step, ushort request) =>
            c.Fake.UserActions.Act(new(step, ActionType.Action, action, c.Game.Player!.GameObjectId.Id,
                step == PlayerActionStep.CastStarted ? 1.5f : 0, request));
        var run = room.Play(t + 10.2, [
                (t, 1, c => Self(c, summon, PlayerActionStep.CastStarted, 60)),
                (t + 1.55, 1, c => Self(c, summon, PlayerActionStep.Resolved, 60)),
                (t + 4, 1, c =>
                {
                    var id = c.Game.Player!.EntityId;
                    Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e => e.Source == id && e.Effect.ActionId == summon &&
                        e.Effect.SourceSequence == 60), Is.EqualTo(1));
                    Assert.That(c.Fake.BattleCharas.ReadOwnedPets(id)!.Single().ModelCharaId, Is.EqualTo(scholar ? 407 : 411));
                    if (scholar) Self(c, command, PlayerActionStep.Resolved, 61);
                    else Press(c, command, PlayerActionStep.Resolved, 61);
                }),
                (t + 10, 1, c =>
                {
                    var id = c.Game.Player!.EntityId;
                    var pet = c.Fake.BattleCharas.ReadOwnedPets(id)!.Single();
                    Assert.That(pet.ModelCharaId, Is.EqualTo(modelId));
                    var effects = c.Fake.BattleCharas.ActionEffects;
                    Assert.That(effects.Count(e => e.Source == id && e.Effect.ActionId == command && e.Effect.SourceSequence == 61), Is.EqualTo(1));
                    var children = effects.Where(e => e.Source == pet.EntityId && e.Effect.ActionId == helper).ToArray();
                    Assert.That(children, Is.Not.Empty, $"Expected pet action {helper}");
                    Assert.That(children.All(e => e.Effect.SourceSequence == 0), Is.True);
                })]);
        AssertOneRelease(run, seat, summon);
        AssertOneRelease(run, seat, command);
        if (!scholar) Assert.That(run.Host.Log.Lines.Any(line => line.Contains(
            $"[PartyHit] seat={(int)seat} job={job} action={helper} ", StringComparison.Ordinal)), Is.True);
    }

    [Test]
    public void RoomCopiesPersistentFieldsAndOwnedPawnAndRetiresBoth()
    {
        const PartyRole seat = PartyRole.CasterDps;
        var rule = CombatJobModelBridge.SummonIdentities.First(r => r.PetRow == 23);
        var point = new Vector3(99, 0, 101);
        uint[] rows = [1770, 1771, 377, 379, 380, 194, 691, 1219, 1759];
        var fields = new List<IDisposable>();
        var props = new List<GroundPresentation>();
        SimEnemy? pawn = null;
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(seat, false)],
            roomDuty: ProjectRoomDuty.All.Single(d => d.Id == "fru.full"), immortal: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)27;
            }, inputs: [
                (15, 0, c =>
                {
                    Assert.That(Natives.BattleCharas.PetRetirement, Is.SameAs(c.Fake.BattleCharas));
                    foreach (var row in rows) fields.Add(Natives.GroundVfx.Place(row, point)!);
                    var owner = c.Game.World.Party.Get(seat)!;
                    foreach (var prop in new[] { CombatGroundEffectRules.Embedded.Rules.Single(r => r.Kind == "bell"), CombatGroundEffectRules.Star })
                    {
                        var view = new GroundPresentation(c.Game.World, owner, prop, point, reason => Assert.Fail(reason));
                        view.Start(100);
                        props.Add(view);
                    }
                    pawn = c.Game.World.SpawnEnemy(new EnemySpawnConfig(rule.BNpcBaseId, NameId: rule.NameId, Level: 100,
                        Targetable: false, EnemyList: EnemyListMode.Never, Placement: new(owner.Position, 0),
                        ModelCharaId: rule.ModelCharaId, IsHostile: false, PetOwnership: new(owner.EntityId, rule.PetRow)));
                    Assert.That(pawn, Is.Not.Null);
                }),
                (16, 1, c =>
                {
                    Assert.That(Natives.BattleCharas.PetRetirement, Is.SameAs(c.Fake.BattleCharas));
                    foreach (var row in rows)
                        Assert.That(c.Fake.GroundVfx.Instances.Single(e => e.Row == row && e.Position == point).Releases, Is.Zero);
                    foreach (var prop in new[] { GroundPresentation.Bell, GroundPresentation.Star })
                        Assert.That(c.Game.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.SpawnConfig.BNpcBaseId == prop.Base), Is.EqualTo(1));
                    Assert.That(c.Fake.BattleCharas.ReadOwnedPets(c.Game.Player!.EntityId)!.Single().ModelCharaId, Is.EqualTo(rule.ModelCharaId));
                }),
                (17, 0, c =>
                {
                    foreach (var field in fields) { field.Dispose(); field.Dispose(); }
                    foreach (var prop in props) prop.Dispose();
                    pawn!.Despawn();
                }),
                (18, 1, c =>
                {
                    foreach (var row in rows)
                        Assert.That(c.Fake.GroundVfx.Instances.Single(e => e.Row == row && e.Position == point).Releases, Is.EqualTo(1));
                    foreach (var prop in new[] { GroundPresentation.Bell, GroundPresentation.Star })
                        Assert.That(c.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.SpawnConfig.BNpcBaseId == prop.Base), Is.False);
                    Assert.That(c.Fake.BattleCharas.ReadOwnedPets(c.Game.Player!.EntityId), Is.Empty);
                    c.Fake.BattleCharas.PacketSpawnFrames = (5, 5);
                }),
                (18.2, 0, c =>
                {
                    var late = c.Game.World.SpawnEnemy(pawn!.SpawnConfig);
                    late!.Despawn();
                }),
                (18.7, 1, c =>
                {
                    c.Fake.BattleCharas.TickPetRetirements();
                    Assert.That(c.Fake.BattleCharas.ReadOwnedPets(c.Game.Player!.EntityId), Is.Empty);
                    Assert.That(c.Fake.BattleCharas.PendingPetRetirements, Is.Zero);
                }),
                (19, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        var sent = run.Host.StreamSent.Select(s => s.Message).OfType<GamePacketsMessage>().SelectMany(m => m.Packets).ToArray();
        Assert.That(sent.OfType<SpawnNpcPacket>().Any(p => p.PetRow == 23 && p.PetOwner == PacketActor.Seat(seat)), Is.True);
        var placed = sent.OfType<GroundFieldPacket>().Single(p => p.Row == 1770 && p.X == point.X && p.Z == point.Z);
        Assert.That(sent.OfType<GroundFieldPacket>().Count(p => p.Id == placed.Id && p.Row == 0), Is.EqualTo(1));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void HostKeepsAQueuedGuestLeyLinesAtItsOriginalPosition(int level)
    {
        const PartyRole seat = PartyRole.CasterDps;
        var room = new GuestRoom(level, seat, 25, false);
        var start = level == 90 ? 24d : 18d;
        Vector3 point = default;
        var run = room.Play(start + 3, [
            (start, 1, c => Press(c, 7560, PlayerActionStep.Resolved, 40)),
            (start + .27, 0, c => Assert.That(room.Model(c).Actions(3573).Any(a => a.Ready), Is.False)),
            (start + .3, 1, c =>
            {
                point = c.Game.Player!.Proxy!.Position;
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 3573,
                    CombatDsrLeyLinesRules.GroundTarget, 0, 41, point));
            }),
            (start + .4, 1, c => c.Game.Player!.SetPosition(c.Game.Player.Position + Vector3.UnitX * 8)),
            (start + 2, 0, c =>
            {
                var caster = c.Game.World.Party.Get(seat)!;
                Assert.That(Vector3.Distance(caster.Proxy!.Position, point), Is.GreaterThan(4));
                Assert.That(caster.FindStatus(737, caster.GameObjectId), Is.Not.Null, room.Model(c).Failure);
                Assert.That(caster.FindStatus(738, caster.GameObjectId), Is.Null);
            }),
            (start + 2.1, 1, c =>
            {
                var effect = c.Fake.BattleCharas.ActionEffects.Single(e => e.Source == c.Game.Player!.EntityId &&
                    e.Effect.ActionId == 3573 && e.Effect.SourceSequence == 41).Effect;
                Assert.That(effect.Position, Is.EqualTo(point));
            })
        ]);
        AssertOneRelease(run, seat, 3573);
    }

    [Test]
    public void GuestAsylumKeepsTheRequestedGroundAndOneRelease()
    {
        const PartyRole seat = PartyRole.CasterDps;
        Vector3 point = default;
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(seat, false)],
            roomDuty: ProjectRoomDuty.All.Single(d => d.Id == "fru.full"), immortal: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)24;
            }, inputs: [
                (16, 1, c =>
                {
                    point = c.Game.Player!.Proxy!.Position + Vector3.UnitX * 3;
                    c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 3569,
                        CombatDsrLeyLinesRules.GroundTarget, 0, 41, point));
                }),
                (18, 1, c =>
                {
                    Assert.That(c.Fake.GroundVfx.Instances.Count(e => e.Row == 1771 && e.Position == point && e.Releases == 0), Is.EqualTo(1));
                    var effect = c.Fake.BattleCharas.ActionEffects.Single(e => e.Source == c.Game.Player!.EntityId && e.Effect.SourceSequence == 41).Effect;
                    Assert.That(effect.ActionId, Is.EqualTo(3569));
                    Assert.That(effect.Position, Is.EqualTo(point));
                }),
                (19, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        AssertOneRelease(run, seat, 3569);
    }

    [Test]
    public void ReplayMatchesOneResponseAndRejectsDuplicateOrUnknownFields()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        const PartyRole role = PartyRole.MeleeDpsA;
        var peer = PeerNatives.Install();
        var replay = new PacketReplay(peer, game.World, role);
        try
        {
            var seat = PacketActor.Seat(role);
            var reply = new EffectPacket(seat, 100, 9, ActionType.Action, .6f, 9, 0, 0, 0, 0, 0, 0, seat, null, 0, 42) { ShownBy = role };
            replay.ExpectResponse(42, 9);
            replay.Apply(reply with { ActionId = 15 });
            replay.Apply(reply with { OwnerInput = 43 });
            replay.Apply(reply with { Actor = PacketActor.Self });
            Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
            replay.Apply(reply);
            replay.ExpectResponse(42, 9);
            replay.Apply(reply);
            Assert.That(fake.BattleCharas.ActionEffects.Single().Effect.SourceSequence, Is.EqualTo(42));
            var field = new GroundFieldPacket(1, 194, 5, 0, 3);
            replay.Apply(field with { Row = uint.MaxValue });
            replay.Apply(field with { X = float.NaN });
            replay.Apply(field);
            replay.Apply(field);
            replay.Apply(field with { Row = 0 });
            replay.Apply(field);
            replay.Apply(field with { Id = 2, Row = 1759 });
            replay.Clear();
            Assert.That(fake.GroundVfx.Instances.Select(e => e.Row), Is.EqualTo(new uint[] { 194, 1759 }));
            Assert.That(fake.GroundVfx.Instances.All(e => e.Releases == 1), Is.True);
        }
        finally { replay.Clear(); peer.Uninstall(); }
    }

    [Test]
    public void SameStayReentryMapsOnlyTheNewSeatToTheLocalPlayer()
    {
        const PartyRole oldSeat = PartyRole.MeleeDpsA, newSeat = PartyRole.MeleeDpsB;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(oldSeat, false)], runs: 2,
            roomDuty: ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.full"), inputs: [
                (3, 0, c => c.Game.Reset()),
                // The harness drains the first pull for two seconds before starting the next.
                (3.5, 1, c => c.Multiplayer.ClaimRole(newSeat)),
                (12, 1, c =>
                {
                    Assert.That(c.Multiplayer.PeerJobActive, Is.False);
                    Assert.That(c.Multiplayer.MyClaimedRole, Is.EqualTo(newSeat));
                    var replay = (PacketReplay)typeof(MultiplayerManager).GetField("replay",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Multiplayer)!;
                    Assert.That(replay.MirrorOfHost(PacketActor.Self), Is.SameAs(c.Game.Player));
                    Assert.That(replay.EntityOf(PacketActor.Seat(newSeat)), Is.EqualTo(c.Game.Player!.EntityId));
                    Assert.That(replay.EntityOf(PacketActor.Seat(oldSeat)), Is.EqualTo(c.Game.World.Party.Get(oldSeat)!.EntityId));
                }),
                (13, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Fights, Has.Count.EqualTo(2));
        Assert.That(run.InputsLeft, Is.Zero);
    }
}
