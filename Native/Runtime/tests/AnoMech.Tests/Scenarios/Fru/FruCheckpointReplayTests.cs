using AnoMech.Core.Combat;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class FruCheckpointReplayTests
{
    [Test]
    public void ScholarInputReplayRestoresAetherflowCooldownAndAnUnfinishedAdloquium()
    {
        const string id = "eden-sch";
        object Press(string action, string sequence) => new { op = "press", id, action, sequence };
        object Advance(double seconds) => new { op = "advance", id, seconds };
        var create = new { op = "create", id, level = 100, job = "SCH", seed = "1079" };
        var snapshot = new { op = "snapshot", id };
        object[] prefix = [create, Press("BROIL_IV", "1"), Advance(3), Press("AETHERFLOW", "2"), Advance(1),
            Press("ADLOQUIUM", "3"), Advance(.5)];
        object[] continuation = [Advance(2.6), Press("ENERGY_DRAIN", "4"), Advance(1)];
        static double Resource(JsonElement state, string key) => state.GetProperty("resources").EnumerateArray()
            .Single(r => r.GetProperty("key").GetString() == key).GetProperty("value").GetDouble();
        static JsonElement Dispatch(EmbeddedJobEngine engine, object command)
        {
            var reply = engine.Dispatch(command);
            if (reply.TryGetProperty("accepted", out var accepted)) Assert.That(accepted.GetBoolean(), Is.True, reply.GetRawText());
            return reply;
        }

        var path = Path.GetTempFileName();
        try
        {
            JsonElement saved;
            JsonElement[] expected;
            using (var original = new EmbeddedJobEngine())
            {
                foreach (var command in prefix) Dispatch(original, command);
                saved = original.Dispatch(snapshot);
                Assert.That(Resource(saved, "AETHERFLOW"), Is.EqualTo(3));
                Assert.That(saved.GetProperty("cooldowns").EnumerateArray().Single(r => r.GetProperty("key").GetString() == "cd_AETHERFLOW")
                    .GetProperty("nextStack").GetDouble(), Is.EqualTo(58.5));
                File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(prefix));
                expected = continuation.Select(command => Dispatch(original, command)).ToArray();
            }
            using var replay = new EmbeddedJobEngine();
            var commands = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllBytes(path))!;
            Assert.That(Resource(Dispatch(replay, commands[0]), "AETHERFLOW"), Is.Zero);
            foreach (var command in commands.Skip(1)) Dispatch(replay, command);
            Assert.That(JsonElement.DeepEquals(replay.Dispatch(snapshot), saved), Is.True, "Checkpoint state differs");
            var actual = continuation.Select(command => Dispatch(replay, command)).ToArray();
            for (var i = 0; i < actual.Length; i++)
                Assert.That(JsonElement.DeepEquals(actual[i], expected[i]), Is.True, $"Continuation command {i}");
            Assert.That(actual[0].GetProperty("events").EnumerateArray().Count(e => e.GetProperty("kind").GetString() == "healing"), Is.EqualTo(1));
            Assert.That(Resource(actual[0], "MANA"), Is.EqualTo(9100));
            Assert.That(Resource(actual[^1], "AETHERFLOW"), Is.EqualTo(2));
        }
        finally { File.Delete(path); }
    }

    // The only external input in this fixture is the RDM's movement. The seven other seats run
    // their normal job models. A fresh headless client receives the recorded frames in order.
    private sealed record InputFrame(float Seconds, bool WalkNorth);
    private sealed record OpeningInputs(int Seed, InputFrame[] Frames);

    private sealed class Opening : IDisposable
    {
        private readonly FakeGame fake = FakeGame.Install();
        private readonly Game game = new();
        private readonly FruEncounterScenario scenario = new();
        internal Opening(int seed, int slotOffset)
        {
            fake.BattleCharas.SlotOffset = slotOffset;
            fake.BattleCharas.Player.ClassJob = 35;
            fake.BattleCharas.Player.Level = 100;
            Assert.That(CombatGear100.TryStats(35, out var redMage), Is.True);
            fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
            fake.Timeline.Clock = () => game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), game);
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(scenario.CreateRun(seed));
        }

        internal void Frame(InputFrame input)
        {
            fake.PlayerInput.MovementInputActive = input.WalkNorth;
            fake.PlayerInput.Steer(input.WalkNorth ? -System.Numerics.Vector2.UnitY : null, 6f);
            fake.Frame(input.Seconds, game.Tick);
        }

        internal Guid RunEpoch => game.World.DamageContext.RunEpoch;
        internal SimCharacter Scholar => game.World.Party.Get(PartyRole.ShieldHealer)!;
        internal int RowCount => fake.Timeline.Rows.Count;
        internal string[] EventsSince(int row) => fake.Timeline.Rows.Skip(row)
            .Where(r => r["kind"] is "cast" or "ability" or "impact" or "status_gain" or "status_lose")
            .Select(r => string.Join("|", r["t"], r["kind"], r["actor_name"], r["id"], r["target_name"], r["detail"])).ToArray();

        private string ActorName(ulong id) => fake.BattleCharas.Find((uint)id)?.Name ?? id.ToString("X");

        internal string Snapshot() => JsonSerializer.Serialize(new
        {
            game.Events.Elapsed, scenario.CombatPhase, scenario.PartyPreparation,
            party = game.World.Party.FilledSlots().Select(s => new
            {
                s.role, s.member.Health, s.member.ConfirmedShieldHp, s.member.Proxy!.Mana,
                s.member.Position.X, s.member.Position.Z, s.member.Rotation,
                cast = s.member.Casting.IsCasting ? s.member.Casting.ActionId : 0u,
                progress = s.member.Casting.Progress,
                castTarget = s.member.Casting.IsCasting ? ActorName(s.member.Casting.TargetId?.Id ?? 0) : null,
                statuses = s.member.ActiveStatuses.OrderBy(v => v.StatusId).ThenBy(v => ActorName(v.SourceObject.Id)).Select(v => new
                { v.StatusId, source = ActorName(v.SourceObject.Id), v.Stacks, v.RemainingTime })
            }),
            enemies = scenario.DamageTargets.Select(b => new { b.BNpcBaseId, b.Health })
        });

        internal void CheckFrame(int frame)
        {
            var party = game.World.Party;
            if (frame == 150)
            {
                Assert.That(Scholar.Casting.IsCasting && Scholar.Casting.ActionId == 185, Is.True);
                Assert.That(Scholar.Casting.TargetId?.Id, Is.EqualTo(party.Get(PartyRole.OffTank)!.GameObjectId.Id));
                // The ordinary initial player position is 15 yalms south. The recorded one-second walk matters.
                Assert.That(party.Player!.Position.Z, Is.EqualTo(9f).Within(.05f));
            }
            if (frame == 225)
            {
                Assert.That(party.FilledSlots().Count(s => s.member.ConfirmedShieldHp > 0), Is.EqualTo(8));
                var statuses = party.Get(PartyRole.OffTank)!.ActiveStatuses;
                foreach (var id in new[] { 297, 1918 })
                    Assert.That(statuses.Count(s => s.StatusId == id && s.SourceObject.Id == Scholar.GameObjectId.Id), Is.EqualTo(1));
            }
            if (frame == 420)
            {
                Assert.That(Scholar.ConfirmedShieldHp, Is.Zero);
                Assert.That(Scholar.Health, Is.InRange(1u, Scholar.MaxHealth - 1));
            }
        }

        public void Dispose() => game.Dispose();
    }

    [TestCase(150)] // Six seconds, during Adloquium.
    [TestCase(225)] // Nine seconds, after Deployment Tactics.
    public void OpeningReplayRebuildsPartyResourcesAndTheirNextDamageInNewActorSlots(int checkpointFrame)
    {
        var path = Path.GetTempFileName();
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = false;
            var inputs = new OpeningInputs(1079, Enumerable.Range(0, checkpointFrame)
                .Select(i => new InputFrame(.04f, i is >= 50 and < 75)).ToArray());
            static void Advance(Opening pull, int start, IEnumerable<InputFrame> frames)
            {
                foreach (var frame in frames) { pull.Frame(frame); pull.CheckFrame(++start); }
            }
            string[] Continue(Opening pull)
            {
                var row = pull.RowCount;
                var observations = new List<string>();
                for (var frame = checkpointFrame + 1; frame <= 500; frame++)
                {
                    pull.Frame(new(.04f, false));
                    pull.CheckFrame(frame);
                    if (frame % 5 == 0) observations.Add(pull.Snapshot());
                }
                var events = pull.EventsSince(row);
                Assert.That(events.Any(r => r.Contains("|impact|Fatebreaker|40116|Scholar|")), Is.True);
                Assert.That(events.Any(r => r.Contains("|impact|Fatebreaker|40116|Paladin|")), Is.True);
                observations.AddRange(events);
                return observations.ToArray();
            }
            Guid originalEpoch;
            uint originalScholar;
            string snapshot;
            string[] future;
            using (var original = new Opening(inputs.Seed, 0))
            {
                Advance(original, 0, inputs.Frames);
                originalEpoch = original.RunEpoch;
                originalScholar = original.Scholar.EntityId;
                snapshot = original.Snapshot();
                File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(inputs));
                future = Continue(original);
            }
            var saved = JsonSerializer.Deserialize<OpeningInputs>(File.ReadAllBytes(path))!;
            using var replay = new Opening(saved.Seed, 13);
            Advance(replay, 0, saved.Frames);
            Assert.That(replay.RunEpoch, Is.Not.EqualTo(originalEpoch));
            Assert.That(replay.Scholar.EntityId, Is.Not.EqualTo(originalScholar));
            Assert.That(replay.Snapshot(), Is.EqualTo(snapshot), "State at the saved frame");
            Assert.That(Continue(replay), Is.EqualTo(future), "Party resources and combat packets after resume");
        }
        finally { DebugBotControl.Enabled = previous; File.Delete(path); }
    }

    [TestCase(150)]
    [TestCase(225)]
    [TestCase(400)]
    public void AutomaticFullEntryLoadsClosedWorldAndContinuesItsActualParty(int frame)
    {
        var path = Path.GetTempFileName();
        try
        {
            Guid oldEpoch;
            FruCheckpointData future;
            using (var original = FruOfflineParty.Start(1079))
            {
                oldEpoch = original.Epoch;
                original.Advance(frame - original.Frame);
                original.Save(path);
                var saved = FruCheckpointData.Read(path);
                var party = saved.World.GetProperty("party").EnumerateArray().ToArray();
                Assert.That(party, Has.Length.EqualTo(8));
                var scholar = party.Single(s => s.GetProperty("job").GetInt32() == 28).GetProperty("actor");
                var paladin = party.Single(s => s.GetProperty("job").GetInt32() == 19).GetProperty("actor");
                if (frame == 150) Assert.That(scholar.GetProperty("cast").GetProperty("ActionId").GetUInt32(), Is.EqualTo(185));
                if (frame == 225)
                {
                    Assert.That(party.All(s => s.GetProperty("actor").GetProperty("ConfirmedShieldHp").GetUInt32() > 0), Is.True);
                    var layers = saved.World.GetProperty("layers").EnumerateArray().Where(l =>
                        l.GetProperty("target").GetUInt32() == paladin.GetProperty("EntityId").GetUInt32() &&
                        l.GetProperty("source").GetUInt32() == scholar.GetProperty("EntityId").GetUInt32() && l.GetProperty("remaining").GetInt64() > 0);
                    Assert.That(layers.Select(l => l.GetProperty("status").GetInt32()), Is.SupersetOf(new[] { 297, 1918 }));
                }
                if (frame == 400)
                {
                    Assert.That(scholar.GetProperty("ConfirmedShieldHp").GetUInt32(), Is.Zero);
                    Assert.That(scholar.GetProperty("Health").GetUInt32(), Is.EqualTo(scholar.GetProperty("MaxHealth").GetUInt32()));
                }
                Assert.Throws<InvalidOperationException>(() => FruOfflineParty.Load(path));
                original.Advance(555 - original.Frame);
                future = original.Capture();
            }
            using var resumed = FruOfflineParty.Load(path);
            Assert.That(resumed.Epoch, Is.Not.EqualTo(oldEpoch));
            Assert.That(resumed.Frame, Is.EqualTo(frame));
            resumed.Advance(555 - resumed.Frame);
            var actual = resumed.Capture();
            Assert.That(actual.Inputs, Is.EqualTo(future.Inputs));
            Assert.That(actual.Inputs.Any(i => i.Step == "Owned" && i.Action == 25856), Is.True, "Automatic RDM Veraero III did not release");
            Assert.That(actual.TraceHash, Is.EqualTo(future.TraceHash));
            Assert.That(JsonElement.DeepEquals(actual.World, future.World), Is.True);
            var after = actual.World.GetProperty("party").EnumerateArray().Single(s => s.GetProperty("job").GetInt32() == 28).GetProperty("actor");
            Assert.That(after.GetProperty("Health").GetUInt32(), Is.LessThan(after.GetProperty("MaxHealth").GetUInt32()));
        }
        finally { File.Delete(path); }
    }

    [TestCase("action")]
    [TestCase("movement")]
    [TestCase("steering")]
    public void ManualHistoryPermanentlyRefusesSaveAndPreservesExistingFile(string input)
    {
        var path = Path.GetTempFileName();
        try
        {
            using var session = FruOfflineParty.Start(1079);
            session.Save(path);
            var before = File.ReadAllBytes(path);
            if (input == "steering")
            {
                AnoMech.Core.Native.Interfaces.Natives.PlayerInput.Steer(System.Numerics.Vector2.UnitY, 6);
                Assert.Throws<InvalidOperationException>(() => session.Advance(1));
            }
            else if (input == "movement")
            {
                var player = (FakeLocalPlayerInput)AnoMech.Core.Native.Interfaces.Natives.PlayerInput;
                player.MovementInputActive = true;
                Assert.Throws<InvalidOperationException>(() => session.Advance(1));
                player.MovementInputActive = false;
            }
            else
            {
                var actions = (FakeUserActions)AnoMech.Core.Native.Interfaces.Natives.UserActions;
                actions.Act(new(AnoMech.Core.Native.Interfaces.PlayerActionStep.Resolved,
                    FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 7517, 0, SourceSequence: 100));
            }
            Assert.That(Assert.Throws<InvalidOperationException>(() => session.Save(path))!.Message, Does.Contain("Manual"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void LoaderRefusesCorruptionStageAndDivergentResourcesReceiptsOrBuild()
    {
        var path = Path.GetTempFileName();
        try
        {
            FruCheckpointData good;
            using (var original = FruOfflineParty.Start(1079)) good = original.Capture();
            void Reject(FruCheckpointData bad, string message)
            {
                bad.Write(path);
                Assert.That(Assert.Throws<InvalidDataException>(() => FruOfflineParty.Load(path))!.Message, Does.Contain(message));
            }
            Reject(good with { Entry = "FruEncounterScenario.P5" }, "full-entry");
            Reject(good with { Build = good.Build with { Sheets = "different" } }, "sheets");
            Reject(good with { Inputs = [new(1, "Owned", 7517, "Fatebreaker", 1, 0)] }, "receipts");
            Reject(good with { TraceHash = new string('A', 64) }, "event history");
            Reject(good with { World = JsonSerializer.SerializeToElement(new { health = 1 }) }, "shield state");
            good.Write(path);
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"Seed\":1079", "\"Seed\":1080", StringComparison.Ordinal));
            Assert.That(Assert.Throws<InvalidDataException>(() => FruOfflineParty.Load(path))!.Message, Does.Contain("checksum"));
            good.Write(path);
            using var retry = FruOfflineParty.Load(path);
            Assert.That(retry.Frame, Is.EqualTo(1));
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void OfflineConsoleStartsSavesClosesAndResumesTheSamePullTwice()
    {
        var path = Path.GetTempFileName();
        try
        {
            JsonElement Call(params string[] args)
            {
                using var output = new StringWriter();
                using var error = new StringWriter();
                var code = FruCheckpointConsole.Run(args, output, error);
                Assert.That(code, Is.Zero, error.ToString());
                using var json = JsonDocument.Parse(output.ToString());
                return json.RootElement.Clone();
            }
            var first = Call("start", "1079", "150", path);
            Assert.That(first.GetProperty("restoredFrame").ValueKind, Is.EqualTo(JsonValueKind.Null));
            var next = Call("resume", path, "75", path);
            Assert.That(next.GetProperty("restoredFrame").GetInt32(), Is.EqualTo(150));
            Assert.That(next.GetProperty("Frame").GetInt32(), Is.EqualTo(225));
            var last = Call("resume", path, "0");
            Assert.That(last.GetProperty("restoredFrame").GetInt32(), Is.EqualTo(225));
            Assert.That(JsonElement.DeepEquals(next.GetProperty("World"), last.GetProperty("World")), Is.True);
            Assert.That(FruCheckpointConsole.Run(["start", "1079", "1", path, "--manual"], TextWriter.Null, TextWriter.Null), Is.EqualTo(2));
        }
        finally { File.Delete(path); }
    }
}
