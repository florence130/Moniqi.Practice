using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P2LightRampant;

namespace AnoMech.Tests;

public sealed class FruPartyCombatTests
{
    private sealed class Training : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Recorded party verification";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase { get; set; } = EdenPhase.Fatebreaker;
        public SimEnemy Boss = null!;
        public IReadOnlyList<SimEnemy> DamageTargets => [Boss];
        public readonly List<DamageApplied> Damage = [];
        public bool Admit = true;
        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("eden-fatebreaker-party-test");
            Boss = world.SpawnEnemy(new((uint)EdenActor.Fatebreaker, NameId: 9707, Level: 100, Targetable: true,
                MaxHealth: FruEncounterRules.Maximum(EdenActor.Fatebreaker)))!;
        }
        public void OnDamageApplied(DamageApplied hit) => Damage.Add(hit);
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint action, DamageEventContext context) =>
            Admit && context == world.DamageContext && world.Party.AllMembers().Contains(source) && ReferenceEquals(target, Boss);
    }

    private static void DriveRecordedPlayer(Game game, FruPartyCombat driver)
    {
        ushort testSequence = 0;
        driver.RequestPlayerInput = (action, player, target, cast) =>
        {
            var accepted = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++testSequence);
            driver.AcceptPlayer(accepted);
            void FinishCast() => driver.ReleasePlayer(accepted with { Step = PlayerActionStep.Resolved });
            if (cast > 0) game.Events.AddUnowned(cast, FinishCast); else FinishCast();
            return true;
        };
    }

    [Test]
    public void CountdownFinishersAndManaficationComboHitTheOriginalFatebreaker()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(FruPartyProfile.Instance.TryStats(35, out var stats), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = game.EdenParty!;
            DriveRecordedPlayer(game, driver);
            var receipts = new List<CombatResolutionResult>();
            driver.ObserveSettlement = row => receipts.Add(row);
            for (int i = 0; i < 370; i++) fake.Frame(.04f, game.Tick);
            Assert.That(scenario.DamageTargets, Is.Empty);
            Assert.That(receipts.Any(r => r.ActionId is 16192 or 2271 or 45960), Is.False);
            // Resolution lands at 35.40 s, after the final accepted input and its animation.
            for (int i = 0; i < 540; i++) fake.Frame(.04f, game.Tick);
            var boss = scenario.DamageTargets.Single().GameObjectId.Id;
            var hits = receipts.Where(r => r.TargetEntityId == boss && r.AppliedDelta > 0 && r.HealthBefore - r.HealthAfter == r.AppliedDelta).ToArray();
            foreach (uint action in new uint[] { 16192, 2271, 16492, 36983, 45960, 45961, 45962, 16530, 25858 })
                Assert.That(hits.Count(r => r.ActionId == action), Is.EqualTo(1), $"Original boss hits for {action}");
            Assert.That(hits.Where(r => r.ActionId is >= 45960 and <= 45962).Select(r => r.SourceEntityId).Distinct(),
                Is.EquivalentTo(new[] { game.World.Party.Player!.GameObjectId.Id }));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void StandardFinishRefreshKeepsTheSameNinjaEarningEspritPastTheFirstMinute()
    {
        using var pull = FruOfflineParty.Start(1079);
        var driver = Plugin.Game.EdenParty!;
        CombatJobModelBridge? dancer = null;
        driver.ObserveRecordedInput = (input, model, _) => { if (input.Seat == PartyRole.PhysRangedDps) dancer = model; };
        pull.Advance(76 * 25);
        Assert.That(dancer?.DancePartner?.EntityId, Is.EqualTo(Plugin.Game.World.Party.Get(PartyRole.MeleeDpsA)!.EntityId));
        var earlier = dancer!.ObservedPartyActions;
        pull.Advance(26 * 25);
        var grants = dancer.ConfirmedPartyResourceGrants();
        Assert.That(grants.Any(g => g.Resource == "ESPRIT_TECHNICAL" && g.End > 76 && g.Start < 102), Is.False);
        Assert.That(grants.Where(g => g.Resource == "ESPRIT_PARTNER" && g.End > 102)
            .Any(g => g.Recipients.Count == 1 && g.Recipients[0] == dancer.DancePartner), Is.True);
        Assert.That(dancer.ObservedPartyActions, Is.GreaterThan(earlier));
    }

    [Test]
    public void CountdownHardcastsHitTheSameOriginalAfterEngagement()
    {
        using var pull = FruOfflineParty.Start(1079);
        List<CombatResolutionResult> hits = [];
        Plugin.Game.EdenParty!.ObserveSettlement = hits.Add;
        pull.Advance(350 - pull.Frame);
        var scenario = (FruEncounterScenario)Plugin.Game.ActiveScenario!;
        var original = scenario.CountdownTarget!;
        Assert.That(scenario.DamageTargets, Is.Empty);
        Assert.That(original.Health, Is.EqualTo(original.MaxHealth));
        Assert.That(Plugin.Game.World.Party.Get(PartyRole.ShieldHealer)!.Casting.ActionId, Is.EqualTo(25865));
        Assert.That(Plugin.Game.World.Party.Get(PartyRole.RegenHealer)!.Casting.ActionId, Is.EqualTo(25859));
        pull.Advance(375 - pull.Frame - 1);
        Assert.That(hits.Any(r => r.TargetEntityId == original.EntityId && r.AppliedDelta > 0), Is.False);
        pull.Advance(27);
        Assert.That(scenario.DamageTargets.Single(), Is.SameAs(original));
        var spells = hits.Where(r => r.TargetEntityId == original.EntityId && r.AppliedDelta > 0 &&
            r.ActionId is 25865 or 25859 or 25856).Select(r => r.ActionId);
        Assert.That(spells, Is.EquivalentTo(new uint[] { 25865, 25859, 25856 }));
    }

    [Test]
    public void OpeningEngagementStillHitsWhenTheRedMageMovesAfterRelease()
    {
        using var pull = FruOfflineParty.Start(1079);
        var hits = new List<CombatResolutionResult>();
        Plugin.Game.EdenParty!.ObserveSettlement = hits.Add;
        pull.Advance(700 - pull.Frame);
        var scenario = (FruEncounterScenario)Plugin.Game.ActiveScenario!;
        var target = scenario.DamageTargets.Single();
        var player = Plugin.Game.World.Party.Player!;
        var hit = hits.Single(r => r.SourceEntityId == player.EntityId && r.TargetEntityId == target.EntityId && r.ActionId == 16527);
        Assert.That(hit.AppliedDelta, Is.GreaterThan(0));
    }

    [Test]
    public void RecordedDarkMissionaryReachesNearbyPartyMembersAndExpires()
    {
        using var pull = FruOfflineParty.Start(1079);
        var party = Plugin.Game.World.Party;
        var tank = party.Get(PartyRole.MainTank)!;
        bool Covered(SimCharacter member) => member.FindStatus(1894, tank.GameObjectId) is { IsActive: true };
        pull.Advance(1500);
        Assert.That(party.AllMembers().Any(Covered), Is.False);
        for (int i = 0; i < 75 && !party.AllMembers().Any(m => m != tank && Covered(m)); i++) pull.Advance(1);
        var radius = CombatJobNativeData.LoadEmbedded().Action(16471)!.EffectRange;
        var expected = party.AllMembers().Where(m => System.Numerics.Vector3.Distance(m.Position, tank.Position) <=
            radius + m.HitboxRadius + tank.HitboxRadius).ToArray();
        Assert.That(expected.Length, Is.InRange(2, 7));
        Assert.That(party.AllMembers().Where(Covered), Is.EquivalentTo(expected));
        pull.Advance(390);
        Assert.That(party.AllMembers().Any(Covered), Is.False);
    }

    [TestCase(EdenPhase.Fatebreaker)]
    [TestCase(EdenPhase.Usurper)]
    [TestCase(EdenPhase.Oracle)]
    [TestCase(EdenPhase.Pandora)]
    public void FixedPartySurvivesItsRecordedStageMechanic(EdenPhase stage)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(FruPartyProfile.Instance.TryStats(35, out var redMage), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = stage == EdenPhase.Fatebreaker ? new FruEncounterScenario() : FruEncounterScenario.FromStage(stage);
        game.StartScenario(scenario.CreateRun(1079));
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            DriveRecordedPlayer(game, game.EdenParty!);
            var receipts = new List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += receipts.AddRange;
            int frames = stage == EdenPhase.Fatebreaker ? 4410 : 3000;
            for (int i = 0; i < frames && scenario.CombatPhase == stage; i++) fake.Frame(.04f, game.Tick);
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
            if (stage == EdenPhase.Fatebreaker)
            {
                if (scenario.CombatPhase == EdenPhase.Fatebreaker)
                    Assert.That(receipts.Any(r => r.ActionId == 40169 && r.WorldTime > 160), Is.True);
                Assert.That(receipts.Any(r => r.HealthBefore > 0 && r.HealthAfter == 0), Is.False);
            }
            else if (stage == EdenPhase.Usurper)
            {
                var cones = receipts.Where(r => r.ActionId == 40206 && r.WorldTime > 100).ToArray();
                Assert.That(cones.Length, Is.EqualTo(16));
                Assert.That(cones.Select(r => r.ExecutionId).Distinct().Count(), Is.EqualTo(16));
                Assert.That(cones.GroupBy(r => r.Target.EntityId).Select(g => g.Count()), Is.EquivalentTo(Enumerable.Repeat(2, 8)));
            }
            else if (stage == EdenPhase.Pandora)
            {
                var whiteMage = game.World.Party.Get(PartyRole.RegenHealer)!;
                var misery = fake.Timeline.Rows.First(r => r["kind"] == "ability" && r["id"] == "16535");
                var hit = double.Parse(misery["t"], System.Globalization.CultureInfo.InvariantCulture);
                foreach (var (status, seat) in new[] { ("1822", PartyRole.PhysRangedDps), ("2599", PartyRole.MeleeDpsB) })
                {
                    var owner = game.World.Party.Get(seat)!.GameObjectId.ObjectId.ToString("X8");
                    var changes = fake.Timeline.Rows.Where(r => r["actor"] == whiteMage.GameObjectId.ObjectId.ToString("X8") &&
                        r["id"] == status && r["kind"] is "status_gain" or "status_lose" &&
                        double.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture) <= hit).ToArray();
                    Assert.That(changes, Is.Not.Empty);
                    Assert.That(changes[^1]["kind"], Is.EqualTo("status_gain"));
                    Assert.That(changes[^1]["target"], Is.EqualTo(owner));
                }
                var box = receipts.Where(r => r.ActionId == 40326).ToArray();
                Assert.That(box.Select(r => r.Target.Actor), Is.EquivalentTo(game.World.Party.AllMembers()));
                Assert.That(box.All(r => r.WorldTime is > 114 and < 115 && r.HealthAfter > 0), Is.True);
                Assert.That(game.World.Party.LimitBreak.FilledBars, Is.Zero);
            }
            else
            {
                var buster = receipts.Where(r => r.ActionId == 40290).ToArray();
                Assert.That(buster.Select(r => r.Target.Actor), Is.EquivalentTo(new[]
                    { game.World.Party.Get(PartyRole.MainTank), game.World.Party.Get(PartyRole.OffTank) }));
                Assert.That(buster.Select(r => r.GlobalSequence).Distinct().Count(), Is.EqualTo(1));
                Assert.That(receipts.Count(r => r.ActionId == 40266 && r.HealthAfter > 0), Is.EqualTo(8));
            }
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test, Explicit("Export a full local Eden pull and its actual failure or success.")]
    public void ExportRecordedPartyPull()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(FruPartyProfile.Instance.TryStats(35, out var redMage), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var stage = TestContext.Parameters.Get("Stage", "Full");
        var (scenario, expected) = stage switch
        {
            "Full" => (new FruEncounterScenario(), EdenPhase.Clear),
            "FullThroughIce" => (new FruEncounterScenario(), EdenPhase.Oracle),
            "FullThroughOracle" => (new FruEncounterScenario(), EdenPhase.Both),
            "P2" => (FruEncounterScenario.FromStage(EdenPhase.Usurper), EdenPhase.Oracle),
            "P3" => (FruEncounterScenario.FromStage(EdenPhase.Oracle), EdenPhase.Both),
            "P4" => (FruEncounterScenario.FromStage(EdenPhase.Both), EdenPhase.Pandora),
            "P4ThroughPandora" => (FruEncounterScenario.FromStage(EdenPhase.Both), EdenPhase.StagePracticeComplete),
            "P5" => (FruEncounterScenario.FromStage(EdenPhase.Pandora), EdenPhase.StagePracticeComplete),
            _ => throw new ArgumentException($"Unknown Eden starting stage {stage}")
        };
        var outPath = TestContext.Parameters.Get("Out") ?? throw new ArgumentException("Missing timeline output");
        using var vitals = File.CreateText(Path.ChangeExtension(outPath, ".health.csv"));
        vitals.WriteLine("time,seat,health,shield,x,z");
        var previous = new Dictionary<PartyRole, (uint Health, uint Shield)>();
        var firstDeaths = new Dictionary<PartyRole, float>();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(scenario.CreateRun(TestContext.Parameters.Get("Seed", 1079)));
        var original = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            using var settlements = File.CreateText(Path.ChangeExtension(outPath, ".settlements.csv"));
            settlements.WriteLine("time,phase,action,source,emitter,target,state,formula,nominal,applied,hpBefore,hpAfter");
            var driver = game.EdenParty!;
            using var inputs = File.CreateText(Path.ChangeExtension(outPath, ".inputs.csv"));
            inputs.WriteLine("time,phase,plannedMs,seat,action,requested,modelFault,shroud,soul,executioner,enshrouded,whiteMana,blackMana,manaStack,mudra,lemure,esprit,feathers,partyReactions,lilies,bloodLilies,ninki");
            driver.ObserveRecordedInput = (input, model, requested) =>
            {
                decimal Value(string key) => model?.Resource(key) ?? 0;
                inputs.WriteLine(FormattableString.Invariant($"{game.Events.Elapsed:F3},{scenario.CombatPhase},{input.TimeMs},{input.Seat},{input.Action},{requested},{model?.Faulted},{Value("SHROUD")},{Value("SOUL")},{Value("EXECUTIONER")},{Value("ENSHROUDED")},{Value("WHITE_MANA")},{Value("BLACK_MANA")},{Value("MANA_STACKS")},{Value("MUDRA_TRACKER")},{Value("LEMURE_SHROUD")},{Value("ESPRIT_GAUGE")},{Value("FEATHER_GAUGE")},{model?.ObservedPartyActions},{Value("LILLIES")},{Value("BLOOD_LILY")},{Value("NINKI")}"));
            };
            driver.ObserveSettlement = r => settlements.WriteLine(FormattableString.Invariant(
                $"{game.Events.Elapsed:F3},{scenario.CombatPhase},{r.ActionId},{r.SourceEntityId:X8},{r.NativeEmitterEntityId:X8},{r.TargetEntityId:X8},{r.State},{r.FormulaRevision},{r.NominalAmount},{r.AppliedDelta},{r.HealthBefore},{r.HealthAfter}"));
            DriveRecordedPlayer(game, driver);
            SimEnemy? originalPandora = null;
            for (var i = 0; i < 1400 * 25; i++)
            {
                fake.Frame(.04f, game.Tick);
                if (originalPandora == null && scenario.CombatPhase == EdenPhase.Pandora)
                    originalPandora = scenario.DamageTargets.SingleOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Pandora);
                if (i % 125 == 0) TestContext.Out.WriteLine($"{game.Events.Elapsed:F1} {scenario.CombatPhase} {game.World.Party.ActiveMembers().Count()} alive {string.Join(',', scenario.DamageTargets.Select(e => e.Health))}");
                foreach (var (seat, member) in game.World.Party.FilledSlots())
                {
                    if (member.Health == 0) firstDeaths.TryAdd(seat, game.Events.Elapsed);
                    var latest = (member.Health, member.ConfirmedShieldHp);
                    if (previous.TryGetValue(seat, out var last) && last == latest) continue;
                    previous[seat] = latest;
                    vitals.WriteLine(FormattableString.Invariant($"{game.Events.Elapsed:F3},{seat},{latest.Health},{latest.ConfirmedShieldHp},{member.Position.X:F2},{member.Position.Z:F2}"));
                }
                if (game.Paused || scenario.CombatPhase == expected || scenario.CombatPhase is EdenPhase.Wipe or EdenPhase.Clear or EdenPhase.StagePracticeComplete) break;
            }
            bool victory = scenario.CombatPhase == expected && expected is EdenPhase.Clear or EdenPhase.StagePracticeComplete;
            if (victory)
            {
                Assert.That(originalPandora?.Health, Is.EqualTo(0u));
                var meter = game.World.SimEvents.Meter.Capture(game.Events.Elapsed);
                var partyDamage = meter.rows.Where(row => row.role != 8).Sum(row => (long)row.damage);
                var limitDamage = meter.rows.Where(row => row.role == 8).Sum(row => (long)row.damage);
                TestContext.Out.WriteLine(FormattableString.Invariant($"Pandora defeated at {game.Events.Elapsed:F3}. Party {partyDamage}, limit break {limitDamage}, meter {meter.seconds:F3} seconds."));
                Assert.That(meter.finished, Is.True);
                Assert.That(partyDamage + limitDamage, Is.EqualTo((long)FruEncounterRules.Maximum(EdenActor.Pandora)));
                for (int frame = 0; frame < 1500; frame++)
                {
                    fake.Frame(.04f, game.Tick);
                    if (stage == "Full" ? game.LastRun?.Status == SessionStatus.Succeeded :
                        fake.Timeline.Rows.Any(row => row["kind"] == "bgm" && row["id"] == "18")) break;
                }
            }
            fake.Timeline.Write(outPath);
            foreach (var (seat, time) in firstDeaths) TestContext.Out.WriteLine($"First death for {seat} at world {time:F3}");
            foreach (var line in log.Lines.Where(line => line.Contains("[FruMedicine]"))) TestContext.Out.WriteLine(line);
            foreach (var issue in game.LastRun!.Issues) TestContext.Out.WriteLine(issue);
            foreach (var warning in log.Warnings.Distinct().Take(120)) TestContext.Out.WriteLine(warning);
            Assert.That(scenario.CombatPhase, Is.EqualTo(expected), $"{stage} started at {scenario.StartingPhase}");
            Assert.That(game.GodMode, Is.False);
            Assert.That(firstDeaths, Is.Empty, "Every fixed-party stage must reach its boundary with eight survivors throughout.");
            if (victory)
            {
                Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "bgm" && row["id"] == "18"), Is.EqualTo(1));
                Assert.That(AnoMech.Control.GameRuntimeControlAdapter.DutyComplete(scenario, game.LastRun?.Status),
                    Is.EqualTo(stage == "Full"), "The console must report the actual settled session outcome.");
            }
            if (stage is "FullThroughIce" or "FullThroughOracle")
            {
                Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
                if (stage == "FullThroughIce")
                    Assert.That(scenario.DamageTargets.Single().BNpcBaseId, Is.EqualTo((uint)EdenActor.Oracle));
                else
                {
                    Assert.That(scenario.DamageTargets.Select(enemy => enemy.BNpcBaseId), Does.Contain((uint)EdenActor.JointUsurper));
                    Assert.That(game.World.Children.OfType<SimEnemy>().Count(enemy => enemy.BNpcBaseId == (uint)EdenActor.JointOracle && enemy.IsAlive()), Is.EqualTo(1));
                }
            }
        }
        finally { DebugBotControl.Enabled = original; }
    }

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void LightRampantPartyClearsBothOrbWavesAndBanish(bool northFirst, bool pairs)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var block = new FruP2LightRampantScenario();
        var settings = (FruP2LightRampantStateOverrides)block.SettingsOverrides;
        settings.NorthOrbsFirst = northFirst;
        settings.Pairs = pairs;
        bool previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.StartScenario(new(block, FruRecordedParty.Create(), 0, 0, 1077));
            for (int frame = 0; frame < 1000; frame++) fake.Frame(.04f, game.Tick);
            var hits = fake.Timeline.Rows.Where(row => row["kind"] == "ability").ToArray();
            var orbs = hits.Where(row => row["id"] == "40219").ToArray();
            Assert.That(orbs, Has.Length.EqualTo(6));
            Assert.That(orbs.All(row => row["detail"].StartsWith("hits=0")), Is.True);
            var banish = hits.Where(row => row["id"] == (pairs ? "40222" : "40223")).ToArray();
            Assert.That(banish, Has.Length.EqualTo(pairs ? 4 : 8));
            Assert.That(banish.All(row => row["detail"].StartsWith(pairs ? "hits=2 " : "hits=1 ")), Is.True);
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SaltAndDarknessHitsOnlyInsideTheOriginalField(bool leaveField)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        var boss = scenario.Boss;
        var field = new System.Numerics.Vector3(-8, 0, 0);
        var away = new System.Numerics.Vector3(12, 0, 0);
        player.SetPosition(field);
        boss.SetPosition(field);
        void Advance(int frames) { for (int i = 0; i < frames; i++) fake.Frame(.04f, game.Tick); }
        void Press(uint id, ushort sequence)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                id, player.GameObjectId.Id, SourceSequence: sequence);
            game.EdenParty!.AcceptPlayer(input);
            Assert.That(game.EdenParty.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        }
        Advance(1);
        Press(3639, 411);
        Advance(50);
        player.SetPosition(away);
        if (leaveField) boss.SetPosition(away);
        Advance(1);
        Press(25755, 412);
        Advance(35);
        var hits = scenario.Damage.Where(h => h.ActionId == 25756 && h.Source?.Actor == player && h.Target.Actor == boss && h.ActualDelta > 0);
        Assert.That(hits.Count(), Is.EqualTo(leaveField ? 0 : 1));
    }

    [TestCase(22f, true)]
    [TestCase(27f, false)]
    public void EdenDancerCascadeUsesItsWeaponRange(float gap, bool inRange)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 38;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        var target = scenario.Boss;
        target.SetPosition(new System.Numerics.Vector3(-14, 0, 0));
        player.SetPosition(target.Position + System.Numerics.Vector3.UnitX * (target.HitboxRadius + player.HitboxRadius + gap));
        fake.Frame(.04f, game.Tick);
        var action = new PlayerAction(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 15989, target.GameObjectId.Id, SourceSequence: 411);
        game.EdenParty!.AcceptPlayer(action);
        var response = game.EdenParty.ReleasePlayer(action);
        Assert.That(response, Is.EqualTo(inRange ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain),
            $"caster={player.Position} alive={player.IsAlive()} target={target.Position} alive={target.IsAlive()} warnings={string.Join(" / ", ((TraceLog)(object)Plugin.Log).Warnings)}");
        for (int i = 0; i < 50; ++i) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(hit => ReferenceEquals(hit.Source?.Actor, player) && ReferenceEquals(hit.Target.Actor, target) &&
            hit.ActionId == 15989 && hit.ActualDelta > 0), Is.EqualTo(inRange ? 1 : 0));
    }

    [Test]
    public void PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 19;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = game.EdenParty!;
        var player = game.World.Party.Player!;
        var boss = scenario.Boss;
        player.SetPosition(boss.Position);
        fake.Frame(.04f, game.Tick);
        var hit = new PlayerAction(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 9, boss.GameObjectId.Id, SourceSequence: 451);
        Assert.That(driver.OwnsPlayerAction(hit with { SourceSequence = 0 }), Is.False);
        Assert.That(driver.OwnsPlayerAction(hit), Is.True);
        driver.AcceptPlayer(hit);
        Assert.That(driver.ReleasePlayer(hit), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{player.Position} => {boss.Position}\n{string.Join("\n", ((TraceLog)(object)Plugin.Log).Warnings)}");
        driver.AcceptPlayer(hit);
        Assert.That(driver.ReleasePlayer(hit), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        for (var i = 0; i < 90; i++) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(e => ReferenceEquals(e.Source?.Actor, player) && ReferenceEquals(e.Target.Actor, boss) && e.ActionId == 9 && e.ActualDelta > 0), Is.EqualTo(1));
        var stale = hit with { SourceSequence = 452 };
        driver.AcceptPlayer(stale);
        game.World.SetDamageContext("closed-eden-window");
        Assert.That(driver.ReleasePlayer(stale), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        for (var i = 0; i < 90; i++) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(e => ReferenceEquals(e.Source?.Actor, player) && e.ActionId == 9 && e.ActualDelta > 0), Is.EqualTo(1));
    }

    [Test]
    public void RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits()
    {
        var profile = FruPartyProfile.Instance;
        var doses = Enum.GetValues<EdenPhase>().SelectMany(profile.Inputs).Where(input => input.MedicineItem != 0).ToArray();
        Assert.That(doses, Has.Length.EqualTo(23));
        Assert.That(doses.Select(dose => dose.Seat).Distinct().Count(), Is.EqualTo(8));
        foreach (uint job in new uint[] { 32, 19, 24, 28, 30, 39, 38, 35 })
        {
            Assert.That(profile.TryStats(job, out var stats), Is.True);
            Assert.That(stats.FoodActiveAtCapture && stats.MedicineActiveAtCapture == false, Is.True);
            var numeric = FruPartyProfile.Numeric(stats);
            var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
            var medicine = new CombatMedicineProfile(numeric, attributes, job, stats.MedicineItem);
            var input = new CombatHitInput(CombatHitSettlement.Level100, 1, "direct", 400, 0, 400, [], 1, 0, 0,
                false, false, true, true, false, false, false, 0, 1, 1.6, attributes);
            var formula = job is 24 or 28 or 35 ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
            var rolls = new CombatHitRolls(.99m, .99m, 1);
            var plain = CombatHitSettlement.Direct(numeric, formula, input, rolls, medicine);
            var boosted = CombatHitSettlement.Direct(numeric, formula, input with { TinctureRequiresAttributeProfile = true }, rolls, medicine);
            Assert.That(plain.Steps["medicineMainStatBonus"], Is.Zero);
            Assert.That(boosted.Steps["medicineMainStatBonus"], Is.EqualTo(Math.Min(numeric.MainStat / 10, job == 28 ? 461 : 541)));
            Assert.That(boosted.Amount, Is.GreaterThan(plain.Amount));
        }
    }

    [Test]
    public void OriginalNpcInputsReduceOnlyTheCurrentEncounterTargetsHealth()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        void Advance(float seconds)
        {
            for (int i = 0; i < seconds * 25; i++) fake.Frame(.04f, game.Tick);
        }
        Advance(12);
        Assert.That(log.Lines.Count(line => line.Contains("[FruMedicine] MainTank item=49234")), Is.EqualTo(1));
        foreach (var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(FruPartyProfile.Instance.TryStats(member.ClassJob, out var stats), Is.True);
            Assert.That(member.MaxHealth, Is.EqualTo(stats.Hp));
        }
        var landed = scenario.Damage.Where(hit => ReferenceEquals(hit.Target.Actor, scenario.Boss) && hit.ActualDelta > 0).ToArray();
        Assert.That(landed.Select(hit => hit.Source?.Actor).OfType<SimPartyNpc>().Distinct().Count(), Is.GreaterThanOrEqualTo(3),
            string.Join("\n", log.Warnings.Take(12)));
        Assert.That(landed.Sum(hit => (long)hit.ActualDelta), Is.EqualTo((long)scenario.Boss.MaxHealth - scenario.Boss.Health));
        var remaining = scenario.Boss.Health;
        scenario.Admit = false;
        game.World.SetDamageContext("closed-eden-window");
        Advance(6);
        Assert.That(scenario.Boss.Health, Is.EqualTo(remaining));
    }
}
