using System.Globalization;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Tests;

// Produces the current selected-90 source-model trace across the continuous P2-P7 run. The local
// player cannot use the native ActionManager in the fake host, so this evidence covers the seven
// simulated NPC seats and records that limitation in the artifact instead of inventing an eighth log.
public sealed partial class DragonsongRotationTraceTests
{
    private Lumina.GameData? sheets;
    private object? previousDataManager;
    [SetUp]
    public void InstallNativeSheets()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) Assert.Ignore("Installed CN sheets required for cast and weapon ranges.");
        sheets = new(path!, new Lumina.LuminaOptions { DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified });
        previousDataManager = typeof(Plugin).GetProperty(nameof(Plugin.DataManager), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null);
        DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(sheets));
    }
    [TearDown]
    public void RestoreNativeSheets()
    {
        if (sheets == null) return;
        typeof(Plugin).GetProperty(nameof(Plugin.DataManager), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, previousDataManager);
        sheets.Dispose(); sheets = null;
    }

    [Test]
    public void ExportCurrentCandidateP2ToP7RotationTrace() => ExportTrace("P2", 1500);

    [TestCase("P2", 70, 10)]
    [TestCase("P3", 60, 10)]
    [TestCase("P4", 60, 10)]
    [TestCase("P4.5", 60, 10)]
    [TestCase("P5", 60, 10)]
    [TestCase("P6", 60, 10)]
    [TestCase("P7", 210, 10)]
    [TestCase("P7", 60, 10)]
    [TestCase("P7", 60, 15)]
    [TestCase("P7", 60, 30)]
    public void ExportSelectedPhaseOpening(string phase, int duration, int fps) => ExportTrace(phase, duration, fps);

    [TestCase("nin-605")]
    [TestCase("sam-605")]
    public void ExportAlternativeMeleeP7(string preset) => ExportTrace("P7", 210, 10, preset);

    [TestCase("P2", 70)]
    [TestCase("P3", 60)]
    [TestCase("P4", 60)]
    [TestCase("P4.5", 60)]
    [TestCase("P5", 60)]
    [TestCase("P6", 60)]
    public void ExportSamuraiPhaseOpening(string phase, int duration) => ExportTrace(phase, duration, 10, "sam-605");

    private sealed class AlternativeMelee(string preset) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint job)
        {
            var roster = new LocalPartyProvider().Roster(job).ToArray();
            roster[(int)PartyRole.MeleeDpsA] = new BotSlot(AllJobPartyPresets.All.Single(p => p.Id == preset).Member);
            return roster;
        }
    }

    private void ExportTrace(string phase, int duration, int fps = 10, string? melee = null)
    {
        var fake = FakeGame.Install();
        fake.UserActions.Enabled = true;
        // The party composition reader includes the local native player when composing the
        // seven NPC presets. Give the fake host a valid level-90 job/mana identity so that one
        // unavailable native player does not make every NPC vitals initialization wait forever.
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.MaxMana = 10000;
        fake.BattleCharas.Player.Mana = 10000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.GodMode = true;
        // Start at the P2 Strength block so the first 0-32 s targetable window is present;
        // DragonsongRunFrom then carries the same run through the later phase blocks.
        var opening = ScenarioCatalog.Create().Scenarios.First(s => s.Phase.Zone == DragonsongZone.Instance && s.Phase.Name == phase);
        var run = new DragonsongRunFrom(opening);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, melee == null ? new LocalPartyProvider() : new AlternativeMelee(melee), 0, 0, 20261115));
        DebugBotControl.Enabled = true;
        PerRole.ForceSeats = true;

        // The source models advance on elapsed world time, so a 100 ms deterministic host
        // frame preserves the action clock while keeping the full P2-P7 export tractable.
        var frame = 1f / fps;
        var maxFrames = duration * fps;
        var spans = new List<PhaseSpan>();
        var previousBlock = -1;
        var started = 0f;
        var enemyHealth = new Dictionary<uint, ulong>();
        ulong observedEnemyHpLoss = 0;
        var outputSeconds = new Dictionary<uint, float>();
        var readyGcdSeconds = new Dictionary<uint, float>();
        var clocks = new List<(string Phase, float World, float Log)>();
        var coverage = new List<object>();
        var settlements = new List<CombatResolutionResult>();
        var seenResults = new HashSet<CombatResolutionResult>();
        var coveredActions = 0;
        var openingReadiness = new List<object>();
        try
        {
            for (var tick = 0; tick < maxFrames; tick++)
            {
                fake.Frame(frame, game.Tick);
                if (tick == 0) PrepareFakeNpcVitals(fake, game);
                foreach (var actor in game.World.Children.OfType<SimCharacter>().Concat(game.World.Party.AllMembers()))
                    if (actor.Proxy is { } proxy && fake.BattleCharas.ActorAt(proxy.Slot) is { } native)
                    { native.HasDrawObject = true; native.IsModelReady = true; }
                runtime.Tick();
                if (phase == "P7" && tick < 200 && melee != null)
                {
                    var live = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(runtime)!;
                    foreach (var (actor, model) in live.Where(p => p.Key.ClassJob == 23))
                        openingReadiness.Add(new { At = game.Events.Elapsed, Gcd = runtime.GcdRemaining(actor),
                            CanAct = model.Snapshot.GetProperty("sourceCanAct").GetBoolean(),
                            Actions = model.Actions().Where(a => a.Key is "BATTLE_VOICE" or "RADIANT_FINALE").Select(a => new {
                                a.Key, a.Ready, a.Availability, Hold = DragonsongFight.Of(game.World)?.PartyPlanHolds(game.World,actor,actor.ClassJob,a,model)
                            }).ToArray() });
                }
                foreach (var result in runtime.Results)
                    if (seenResults.Add(result) && result.State == "applied" && result.AppliedDelta > 0 && result.HealthAfter < result.HealthBefore)
                        settlements.Add(result);
                if (DragonsongFight.Of(game.World) is { } fight && fight.LogTime(game.World) is { } log &&
                    (clocks.Count == 0 || clocks[^1].Phase != fight.Phase || Math.Abs((game.Events.Elapsed - log) - (clocks[^1].World - clocks[^1].Log)) > .2))
                    clocks.Add((fight.Phase, game.Events.Elapsed, log));
                foreach (var enemy in game.World.Children.OfType<SimEnemy>().Where(e => e.SpawnConfig.IsHostile))
                {
                    if (enemyHealth.TryGetValue(enemy.EntityId, out var before) && before > enemy.Health)
                        observedEnemyHpLoss += before - enemy.Health;
                    enemyHealth[enemy.EntityId] = enemy.Health;
                }
                foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
                    if (!bot.Dead && DragonsongPartyCombat.Target(game.World, bot) != null)
                    {
                        outputSeconds[bot.EntityId] = outputSeconds.GetValueOrDefault(bot.EntityId) + frame;
                        if (runtime.GcdRemaining(bot) is <= .05)
                            readyGcdSeconds[bot.EntityId] = readyGcdSeconds.GetValueOrDefault(bot.EntityId) + frame;
                    }
                var knownBuffs = (HashSet<uint>?)typeof(ClientCombatRuntime).GetField("partyBuffStatusIds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(runtime);
                while (coveredActions < runtime.RotationTrace.Count)
                {
                    var action = runtime.RotationTrace[coveredActions++];
                    var bot = game.World.Party.AllMembers().OfType<SimPartyNpc>().FirstOrDefault(b => b.EntityId == action.Actor);
                    var enemy = bot == null ? null : DragonsongPartyCombat.Target(game.World, bot);
                    var active = bot?.ActiveStatuses.Concat(enemy?.ActiveStatuses ?? []).Where(s => s.IsActive && s.RemainingTime > 0 && knownBuffs?.Contains(s.StatusId) == true).Select(s => s.StatusId).Distinct().Order().ToArray() ?? [];
                    coverage.Add(new { action.At, action.Actor, action.Key, action.ActionId, action.Healing, RaidBuffStatusIds = active });
                }
                var block = run.BlockIndex;
                if (block == previousBlock) continue;
                if (previousBlock >= 0) spans[^1] = spans[^1] with { End = game.Events.Elapsed };
                previousBlock = block;
                started = game.Events.Elapsed;
                spans.Add(new(Label(run.Current.Phase.Name), started, started));
                if (block == 14 && game.Events.IsEmpty) break;
            }
            if (spans.Count > 0) spans[^1] = spans[^1] with { End = game.Events.Elapsed };
        }
        finally
        {
            DebugBotControl.Enabled = false;
            PerRole.ForceSeats = false;
        }

        var actors = game.World.Party.AllMembers().Select(member =>
        {
            uint job = member switch
            {
                SimPartyNpc memberNpc => memberNpc.ClassJob,
                SimPlayer player => player.Proxy?.ClassJob ?? 0,
                _ => 0u,
            };
            var role = member is SimPartyNpc ? ((SimPartyNpc)member).Role.ToString() : "Player";
            return new ActorInfo(member.EntityId.ToString("X8", CultureInfo.InvariantCulture), role,
                CombatJobCatalog.Find(job)?.Key ?? job.ToString(CultureInfo.InvariantCulture), job,
                member is SimPlayer ? "native-player-unavailable" : "source-model");
        }).ToArray();
        var actorIds = actors.Select(actor => actor.EntityId).ToHashSet(StringComparer.Ordinal);
        var actions = runtime.RotationTrace.Select(action => new
        {
            action.At, action.Phase, Actor = action.Actor.ToString("X8", CultureInfo.InvariantCulture),
            action.Job, action.Key, action.ActionId, action.Kind, action.Gcd, action.Healing,
        }).ToArray();
        var rows = fake.Timeline.Rows.Where(row => row["kind"] == "ability" && actorIds.Contains(row["actor"]))
            .Select(row => new
            {
                At = float.Parse(row["t"], CultureInfo.InvariantCulture), Actor = row["actor"],
                Action = uint.Parse(row["id"], CultureInfo.InvariantCulture), Name = row["name"], Target = row["target"],
            }).ToArray();
        var models = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(runtime)!;
        var faults = models.Where(p => p.Value.Faulted).Select(p => new { p.Key.ClassJob, p.Value.Failure }).ToArray();
        var report = new
        {
            Schema = "moniqi-selected90-dsr-p2-p7-trace-v1",
            Candidate = typeof(ClientCombatRuntime).Assembly.ManifestModule.ModuleVersionId.ToString(),
            RequestedOpening = phase, RequestedDuration = duration, FrameSeconds = frame,
            OpeningReadiness = openingReadiness,
            ObservedBuffCoverage = coverage,
            BuffCoverageBoundary = "Confirmed statuses observed at the completion frame, with up to one model tick of observation lag; not exact damage snapshot multipliers.",
            Seed = 20261115,
            SimulationSeconds = game.Events.Elapsed,
            BlocksVisited = spans.Select((span, index) => new { Index = index, span.Phase, span.Start, span.End }).ToArray(),
            Actors = actors,
            ObservedEnemyHpLoss = observedEnemyHpLoss,
            SettledNpcDamage = settlements.Where(r => actors.Any(a => a.Control == "source-model" && a.EntityId == r.SourceEntityId.ToString("X8", CultureInfo.InvariantCulture)) && !actorIds.Contains(r.TargetEntityId.ToString("X8", CultureInfo.InvariantCulture)))
                .GroupBy(r => r.SourceEntityId).Select(g => new { Actor = g.Key.ToString("X8", CultureInfo.InvariantCulture), Amount = g.Sum(r => (long)r.AppliedDelta), Actions = g.GroupBy(r => r.ActionId).Select(a => new { Action = a.Key, Count = a.Count(), Amount = a.Sum(r => (long)r.AppliedDelta) }) }).ToArray(),
            Cadence = actors.Where(a => a.Control == "source-model").Select(a => new
            {
                a.EntityId, a.Role, a.Job,
                OutputSeconds = outputSeconds.GetValueOrDefault(uint.Parse(a.EntityId, NumberStyles.HexNumber)),
                ReadyGcdSeconds = readyGcdSeconds.GetValueOrDefault(uint.Parse(a.EntityId, NumberStyles.HexNumber)),
            }).ToArray(),
            CadenceBoundary = "Ready-GCD time includes animation/cast/movement/required-support constraints; it is not automatically avoidable idle. HP loss includes NPC autos and scenario effects, excludes the unmeasured native player, and has no post-window settlement tail.",
            ModelActions = actions,
            PhaseClocks = clocks.Select(c => new { c.Phase, c.World, c.Log }).ToArray(),
            ModelFaults = faults,
            ReleasedAbilityRows = rows,
            TraceStatus = new
            {
                CurrentPhases = spans.Select(span => span.Phase).Distinct().ToArray(),
                MissingCurrentPhases = new[] { "P4.5", "P5", "P6", "P7" }.Except(spans.Select(span => span.Phase)).ToArray(),
                CompleteP2ToP7 = new[] { "P2", "P3", "P4", "P4.5", "P5", "P6", "P7" }.All(phase => spans.Any(span => span.Phase == phase)),
                Limitation = "Fresh phase entry does not establish prior-phase cooldown/resource carry. Missing phases are unmeasured. Seven NPCs; native player actions are unavailable. The fake host acknowledges loaded actor models; original soul effects/status confirmation still decide P4 damage admission.",
            },
            RuntimeDiagnostics = new
            {
                ActiveScenario = game.ActiveScenario?.GetType().FullName,
                Zone = game.Zone?.Name,
                Mode = game.Mode.ToString(),
                ConfigDamage = Plugin.Config.DragonsongRealDamage,
                LastRunEnded = game.LastRun?.Ended,
                Owner = typeof(ClientCombatRuntime).GetField("owner", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(runtime)?.GetType().FullName,
                PendingVitals = CountEnumerable(typeof(ClientCombatRuntime).GetField("pendingVitals", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(runtime)),
                LiveModels = CountEnumerable(typeof(ClientCombatRuntime).GetField("liveJobModels", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(runtime)),
                CombatController = typeof(ClientCombatRuntime).GetField("dragonsongCombat", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(runtime)?.GetType().FullName,
                Party = game.World.Party.AllMembers().OfType<SimPartyNpc>().Select(bot => new
                {
                    bot.ClassJob, Exists = bot.Proxy?.Exists, bot.Proxy?.MaxHealth, bot.Proxy?.Health, bot.Proxy?.MaxMana,
                }).ToArray(),
                AllMembers = game.World.Party.AllMembers().Select(member => new
                {
                    Type = member.GetType().Name, member.Proxy?.ClassJob, member.Proxy?.Exists,
                }).ToArray(),
                PresetChecks = game.World.Party.AllMembers().OfType<SimPartyNpc>().Select(bot =>
                {
                    try
                    {
                        var baseline = NpcCombatPresets.TryGet(bot.ClassJob, out var p) ? p : null;
                        var method = typeof(ClientCombatRuntime).GetMethod("CurrentNpcPartyPreset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        return new { bot.ClassJob, HasBaseline = baseline is not null, Composed = method?.Invoke(runtime, [baseline]) is not null, Error = "" };
                    }
                    catch (Exception e) { return new { bot.ClassJob, HasBaseline = false, Composed = false, Error = e.GetBaseException().Message }; }
                }).ToArray(),
            },
            EvidenceBoundary = "Seven NPC seats are source-model traced. The local player's native ActionManager is unavailable in the fake host and is retained as an explicit unmeasured seat.",
        };
        var folder = Environment.GetEnvironmentVariable("MONIQI_ROTATION_REPORT_DIR") ?? TestContext.CurrentContext.WorkDirectory;
        if (melee != null) folder = Path.Combine(folder, melee);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "current-dsr-" + phase + "-" + duration + "-" + fps + "fps-rotation-trace.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        fake.Timeline.Write(Path.Combine(folder, "current-dsr-" + phase + "-" + duration + "-" + fps + "fps-sim-timeline.csv"));
        TestContext.AddTestAttachment(path, "Current DSR P2-P7 rotation trace");
        TestContext.AddTestAttachment(Path.Combine(folder, "current-dsr-" + phase + "-" + duration + "-" + fps + "fps-sim-timeline.csv"), "Current DSR simulator timeline");

        if (phase == "P7")
        {
            var firstTeamBuffs = new[] { "CHAIN_STRATAGEM", "BATTLE_VOICE", "RADIANT_FINALE" }.Concat(melee == null ? ["BATTLE_LITANY"] : Array.Empty<string>())
                .Select(key => actions.Where(a => a.Key == key).Select(a => a.At).DefaultIfEmpty(float.PositiveInfinity).Min()).ToArray();
            Assert.That(firstTeamBuffs.Max(), Is.LessThan(10), "Fresh P7 raid buffs must not inherit unrelated 33/72s reference carry.");
            Assert.That(firstTeamBuffs.Max() - firstTeamBuffs.Min(), Is.LessThan(6), "The shared burst must survive source casting and weave admission.");
        }
        if (melee == "sam-605" && phase == "P7" && duration >= 210)
        {
            var samurai = actions.Where(a => a.Job == 34).ToArray();
            foreach (var key in new[] { "GEKKO", "KASHA", "YUKIKAZE", "MIDARE_SETSUGEKKA", "KAESHI_SETSUGEKKA", "SHOHA" })
                Assert.That(samurai.Any(a => a.Key == key), Is.True, key);
            Assert.That(samurai.First(a => a.Key == "HIGANBANA").At, Is.LessThan(15));
            Assert.That(samurai.Count(a => a.Key == "MIDARE_SETSUGEKKA"), Is.GreaterThanOrEqualTo(8));
            Assert.That(samurai.Count(a => a.Key == "HISSATSU_SENEI"), Is.EqualTo(2));
        }
        if (melee == "nin-605")
        {
            var ninja = actions.Where(a => a.Job == 30).ToArray();
            Assert.That(ninja.Count(a => a.Key == "DOKUMORI"), Is.EqualTo(2));
            Assert.That(ninja.First(a => a.Key == "DOKUMORI").At, Is.LessThan(10));
            Assert.That(ninja.First(a => a.Key == "TRICK_ATTACK").At, Is.LessThan(8));
            Assert.That(ninja.First(a => a.Key == "HYOSHO_RANRYU").At, Is.LessThan(15));
            Assert.That(ninja.Count(a => a.Key == "HYOSHO_RANRYU"), Is.GreaterThanOrEqualTo(3));
            Assert.That(ninja.Any(a => a.Key is "HYOTON" or "RABBIT_MEDIUM"), Is.False);
        }
        if (phase == "P7" && duration >= 210)
        {
            Assert.That(actions.Count(a => a.Key == "AMPLIFIER"), Is.GreaterThanOrEqualTo(2), "A missed last reference slot must not strand a ready resource cooldown.");
            Assert.That(actions.Count(a => a.Key == "BARRAGE"), Is.GreaterThanOrEqualTo(2));
            Assert.That(actions.Count(a => a.Key == "SIDEWINDER"), Is.GreaterThanOrEqualTo(4));
        }
        Assert.That(spans.Select(span => span.Phase), Does.Contain(phase));
        if (duration == 1500) Assert.That(spans.Select(span => span.Phase), Does.Contain("P3"));
        Assert.That(faults, Is.Empty, JsonSerializer.Serialize(faults));
        Assert.That(models.Count, Is.EqualTo(7), "All NPC models must initialize.");
        Assert.That(actions, Is.Not.Empty, "The current selected-90 source models must produce trace actions.");
    }

    private static string Label(string phase) => phase switch
    {
        "P1.5" => "P1.5",
        "P4.5" => "P4.5",
        _ => phase,
    };

    private static int CountEnumerable(object? value) => value is System.Collections.IEnumerable sequence
        ? sequence.Cast<object>().Count()
        : -1;

    private static void PrepareFakeNpcVitals(FakeGame fake, Game game)
    {
        var jobs = game.World.Party.AllMembers().Select(member => member.Proxy?.ClassJob ?? 0u).ToArray();
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            if (!NpcCombatPresets.TryGet(bot.ClassJob, out var baseline) || baseline is null) continue;
            var composed = CombatConfiguredPartyAttributes.ComposeNpc(baseline, jobs);
            if (fake.BattleCharas.Find(bot.Proxy?.EntityId ?? 0) is { } native)
            {
                native.MaxHealth = composed.MaxHealth;
                native.Health = composed.MaxHealth;
            }
        }
    }

    private sealed record PhaseSpan(string Phase, float Start, float End);
    private sealed record ActorInfo(string EntityId, string Role, string Job, uint JobId, string Control);
}
