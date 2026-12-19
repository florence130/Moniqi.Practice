using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class EightSeatRoomSyncTests
{
    [TestCase("dragonsong.combat90", Category = "InstalledClientIntegration")]
    [TestCase("fru.full")]
    [NonParallelizable]
    public void AllSevenGuestsKeepTheirOwnModelWhenControlChanges(string id)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == id);
        bool eden = id == "fru.full";
        byte[] jobs = [19, 21, 24, 40, 22, 39, 31, 42];
        var guests = Enumerable.Range(1, 7).Select(i => new PlayerSeat((PartyRole)i, i % 2 == 1)).ToArray();
        var models = new CombatJobModelBridge?[8];
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var playerField = typeof(ClientCombatRuntime).GetField("playerModel", flags)!;
        var botsField = typeof(ClientCombatRuntime).GetField("liveJobModels", flags)!;
        CombatJobModelBridge? Model(TestClient c) => eden ? c.Game.PartyCombat?.ExistingPlayerModel(c.Game.Player!) :
            (CombatJobModelBridge?)playerField.GetValue(c.Multiplayer.PeerCombatRuntime);
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        for (int slot = 0; slot < 8; slot++)
        {
            int i = slot;
            for (int tick = 0; tick < 314; tick++)
                inputs.Add((1 + tick * .1, i, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
            if (i == 0) continue;
            inputs.Add((4.15, i, c =>
            {
                models[i] = Model(c);
                Assert.That(models[i], Is.Not.Null, $"{c.Seat} did not start a job");
                Assert.That(c.Multiplayer.PeerOwnsLocalCombat, Is.True);
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.EqualTo(i % 2 == 1));
                Assert.That(c.Multiplayer.SetDebugBotControlled(i % 2 == 0), Is.True);
            }));
            inputs.Add((7.15, i, c =>
            {
                Assert.That(c.Multiplayer.OwnAiConfirmed, Is.True);
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.EqualTo(i % 2 == 0));
                Assert.That(Model(c), Is.SameAs(models[i]));
                Assert.That(models[i]!.Faulted, Is.False, models[i]!.Failure);
                Assert.That(models[i]!.Snapshot.GetProperty("job").GetString(), Is.EqualTo(CombatJobCatalog.Find(jobs[i])!.Key));
                Assert.That(c.Multiplayer.SetDebugBotControlled(i % 2 == 1), Is.True);
            }));
            inputs.Add((9.55, i, c =>
            {
                Assert.That(c.Multiplayer.OwnAiConfirmed, Is.True);
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.EqualTo(i % 2 == 1));
                Assert.That(Model(c), Is.SameAs(models[i]));
            }));
            inputs.Add((31.9, i, c =>
            {
                Assert.That(Model(c), Is.SameAs(models[i]));
                Assert.That(models[i]!.Faulted, Is.False, $"{c.Seat}: {models[i]!.Failure}");
                Assert.That(c.Multiplayer.PeerOwnsLocalCombat, Is.True);
            }));
            inputs.Add((32.5, i, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        }
        inputs.Add((32.1, 0, c =>
        {
            Assert.That(models.Skip(1).Distinct().Count(), Is.EqualTo(7));
            foreach (var guest in guests)
            {
                var actor = (SimPartyNpc)c.Game.World.Party.Get(guest.Role)!;
                Assert.That(c.Multiplayer.RemoteCombatSeat(actor), Is.True);
                Assert.That(actor.AiEnabled, Is.False);
                Assert.That(c.Game.World.Party.IsBotDriven(actor), Is.EqualTo(guest.BotControlled));
                Assert.That(c.Multiplayer.IsManualRoomRole(guest.Role), Is.EqualTo(!guest.BotControlled));
                Assert.That(c.Multiplayer.IsManualRoomSeat(actor), Is.EqualTo(!guest.BotControlled));
                if (eden) Assert.That(c.Game.PartyCombat!.Model(actor), Is.Null);
                var owner = c.Multiplayer.Session.ClaimedBy[guest.Role];
                var damage = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Where(m => m.PeerId == owner && m.Pull == c.Multiplayer.Session.PullId)
                    .SelectMany(m => m.Results).Where(result => !result.Healing).ToArray();
                var meter = c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
                    .Where(row => row.role == (int)guest.Role && row.job == jobs[(int)guest.Role]).Sum(row => row.damage);
                Assert.That(meter, Is.EqualTo(damage.Sum(hit => (long)hit.AppliedDelta)), $"{guest.Role}: one shared result");
                if (guest.BotControlled && guest.Role != PartyRole.ShieldHealer)
                    Assert.That(damage.Any(hit => !hit.Automatic && hit.AppliedDelta > 0), Is.True, guest.Role.ToString());
            }
            Assert.That((System.Collections.IDictionary)botsField.GetValue(c.Multiplayer.PeerCombatRuntime)!, Is.Empty);
            Assert.That(c.Multiplayer.ReceivedSeatChoices, Is.Zero);
        }));
        inputs.Add((32.8, 0, c => { c.Multiplayer.PeerCombatRuntime!.Dispose(); c.Game.Reset(); }));
        var sheets = eden ? null : new DelegatedManualTests();
        try
        {
            sheets?.InstallNativeSheets();
            var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new PlayerSeat(PartyRole.MainTank, false), guests,
                peerLink: TestRelay.Perfect with { UploadLatency = .035, DownloadLatency = .045, DownloadJitter = .01 },
                roomDuty: duty, immortal: true, publishDuty: true, inputs: inputs, timeout: 39,
                configure: c =>
                {
                    c.Fake.BattleCharas.Player.ClassJob = jobs[(int)c.Seat];
                    c.Fake.BattleCharas.Player.MaxMana = c.Fake.BattleCharas.Player.Mana = 10000;
                    if (eden) c.Fake.BattleCharas.Player.Level = 100;
                    c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                    c.Do(() =>
                    {
                        var runtime = new ClientCombatRuntime(c.Game);
                        if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = runtime.ActForAssistedSeat;
                    });
                }, inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(jobs[(int)c.Seat]));
            Assert.That(run.Failure, Is.Null, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(8)));
            Assert.That(run.InputsLeft, Is.Zero);
            Assert.That(run.Relay.Rejected, Is.Empty);
            Assert.That(run.Relay.Sends.Any(s => s.Message is SeatInputsMessage), Is.False);
        }
        finally { sheets?.RestoreNativeSheets(); }
    }

    [Test]
    public void MixedOwnersReplayPrivateJobsAndShareOpeningState()
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.combat90");
        byte[] jobs = [19, 21, 33, 40, 22, 30, 23, 25];
        static bool Assisted(int i) => i is 1 or 4 or 6;
        var guests = Enumerable.Range(1, 7).Select(i => new PlayerSeat((PartyRole)i, Assisted(i))).ToArray();
        var owners = new Guid[8];
        var streams = new Guid[8];
        var ids = new string[8];
        var pull = Guid.Empty;
        var rotation = typeof(MultiplayerManager).GetField("localRotation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        inputs.Add((6, 0, c =>
        {
            var world = c.Game.World;
            pull = c.Multiplayer.Session.PullId;
            using var engine = new EmbeddedJobEngine();
            for (int i = 0; i < 8; i++)
            {
                var role = (PartyRole)i;
                var actor = world.Party.Get(role)!;
                owners[i] = c.Multiplayer.Session.ClaimedBy[role];
                Assert.That(actor.Proxy!.ClassJob, Is.EqualTo(jobs[i]), role.ToString());
                Assert.That(world.Party.IsBotDriven(actor), Is.EqualTo(Assisted(i)), role.ToString());
                if (actor is SimNetworkPuppet puppet)
                {
                    var model = c.Multiplayer.RemoteJobModel(puppet)!;
                    ids[i] = model.Snapshot.GetProperty("id").GetString()!;
                }
                else
                {
                    // Drive only two job operations instead of starting the full NPC combat loop.
                    var id = ids[i] = $"opening-{i}";
                    var dispatch = c.Multiplayer.SeatDispatch(engine, actor, id);
                    dispatch(new { op = "create", id, job = CombatJobCatalog.Find(jobs[i])!.Key, level = 90 });
                    dispatch(new { op = "advance", id, seconds = .25 });
                }
                world.SimEvents.Meter.Add(i, jobs[i], i == 0, false, (uint)(111 + i), world.Events.Elapsed);
                world.Raidboss.Marker(actor, (uint)(0xFF00 + i));
            }
            Assert.That(owners[0], Is.EqualTo(c.PeerId));
        }));
        foreach (int i in Enumerable.Range(1, 7))
        {
            inputs.Add((8, i, c =>
            {
                Assert.That(c.PeerId, Is.EqualTo(owners[i]));
                Assert.That(c.Multiplayer.Session.PullId, Is.EqualTo(pull));
                Assert.That(c.Multiplayer.DelegatedSeat(c.PeerId), Is.EqualTo(Assisted(i)));
                var local = (SeatRotation)rotation.GetValue(c.Multiplayer)!;
                streams[i] = local.Stream;
                Assert.That(local.Snapshot.GetProperty("id").GetString(), Is.EqualTo(ids[i]));
                Assert.That(local.Snapshot.GetProperty("job").GetString(), Is.EqualTo(CombatJobCatalog.Find(jobs[i])!.Key));
                Assert.That(c.Multiplayer.PeerCountdownRemaining(), Is.InRange(.01f, 15f));
                var rows = c.Multiplayer.PeerMeter!.rows;
                Assert.That(rows, Has.Length.EqualTo(8));
                var own = rows.Single(r => r.player);
                Assert.That((own.role, own.job, own.damage), Is.EqualTo((i, (int)jobs[i], 111L + i)));
                var log = c.Game.World.Raidboss;
                log.Request();
                var marker = $"|{c.Game.Player!.EntityId:X8}||||{0xFF00 + i:X4}|";
                Assert.That(log.Read("room", 1)!.lines.Count(s => s.StartsWith("27|") && s.Contains(marker)), Is.EqualTo(1));
            }));
        }
        inputs.Add((8.5, 0, c =>
        {
            Assert.That(c.Multiplayer.ReceivedSeatChoices, Is.GreaterThanOrEqualTo(guests.Count(s => s.BotControlled)));
            c.Game.Reset();
        }));
        var previousActors = Natives.BattleCharas;
        var previousRoom = Plugin.Multiplayer;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), guests, roomDuty: duty, publishDuty: true, timeout: 12, inputs: inputs,
            configure: c => c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(jobs[(int)c.Seat]));
        Assert.That(run.Failure, Is.Null);
        Assert.That(Natives.BattleCharas, Is.SameAs(previousActors));
        Assert.That(Plugin.Multiplayer, Is.SameAs(previousRoom));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(streams.Distinct().Count(), Is.EqualTo(8)); // Slot zero stays local (Guid.Empty).

        // TestRelay fans out host traffic. Check the production routing header and each receiver's actual state.
        var batches = run.Relay.Sends.Where(s => s.From == 0).Select(s => s.Message).OfType<SeatInputsMessage>().ToArray();
        Assert.That(batches.Select(b => b.Owner).Distinct(), Is.EquivalentTo(owners.Skip(1)));
        foreach (var batch in batches)
        {
            var i = Array.IndexOf(owners, batch.Owner);
            Assert.That(batch.Seq, Is.Zero);
            Assert.That((batch.Pull, batch.Stream), Is.EqualTo((pull, streams[i])));
            Assert.That(RelayWire.SeatDestination(RelayClient.Encode(batch, true).Bytes), Is.EqualTo(owners[i]));
            Assert.That(batch.Inputs.All(input => input.GetProperty("id").ValueEquals(ids[i])), Is.True);
        }
        var answers = run.Relay.Sends.Where(s => s.Message is SeatChoicesMessage).ToArray();
        Assert.That(answers.Select(s => s.From).Distinct(), Is.EquivalentTo(Enumerable.Range(1, 7).Where(Assisted)));
        foreach (var sent in answers)
        {
            var answer = (SeatChoicesMessage)sent.Message;
            Assert.That((answer.PeerId, answer.Pull, answer.Stream), Is.EqualTo((owners[sent.From], pull, streams[sent.From])));
            Assert.That(answer.Keys, Is.Not.Empty);
        }
    }
}
