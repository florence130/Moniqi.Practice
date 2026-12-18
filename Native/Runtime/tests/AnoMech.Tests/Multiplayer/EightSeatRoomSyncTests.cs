using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class EightSeatRoomSyncTests
{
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
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), guests, roomDuty: duty, publishDuty: true, timeout: 12, inputs: inputs,
            configure: c => c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(jobs[(int)c.Seat]));
        Assert.That(run.Failure, Is.Null);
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
