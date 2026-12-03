using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Uwu;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Tests;

public sealed class UwuGarudaSeatTests
{
    // East and west are independent assignments. Exercise each ordered pair at least once.
    private static readonly int[,] TetherSeeds =
    {
        { 0, 49, 59, 102, 9, 19, 29, 39 }, { 12, 0, 22, 32, 42, 85, 95, 2 },
        { 68, 8, 0, 18, 28, 5, 15, 58 }, { 21, 31, 41, 0, 51, 61, 1, 11 },
        { 54, 64, 4, 14, 0, 24, 34, 44 }, { 7, 17, 27, 37, 80, 0, 20, 30 },
        { 63, 3, 13, 23, 10, 43, 0, 53 }, { 26, 36, 46, 56, 66, 6, 16, 0 },
    };

    private static IEnumerable<TestCaseData> PartyCases()
    {
        var assignments = (from east in Enumerable.Range(0, 8) from west in Enumerable.Range(0, 8)
                           where east != west select (east, west, seed: TetherSeeds[east, west])).ToArray();
        int index = 0;
        foreach (var job in CombatJobCatalog.Jobs)
        {
            int[] seats = job.Role is "tank" or "healer" ? [-1] : [4, 5, 6, 7];
            foreach (int seat in seats)
            {
                var (east, west, seed) = assignments[index++ % assignments.Length];
                yield return new TestCaseData((byte)job.JobId, seat, seed, (PartyRole)east, (PartyRole)west)
                    .SetName($"Garuda_{job.Key}_{(seat < 0 ? "Auto" : $"D{seat - 3}")}_seed{seed}_E{east}_W{west}");
            }
        }
    }

    [TestCaseSource(nameof(PartyCases))]
    public void GarudaPracticeClearsFromConsoleSeat(byte job, int seat, int seed, PartyRole east, PartyRole west)
    {
        var fake = FakeGame.Install();
        fake.UserActions.Enabled = true;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var stream = typeof(UwuGarudaSeatTests).Assembly.GetManifestResourceStream("Moniqi.Tests.UwuStats70.json")!;
        using var profiles = JsonDocument.Parse(stream);
        var jobProfile = profiles.RootElement.GetProperty("jobs").GetProperty(((JobId)job).ToString());
        uint mainHp = jobProfile.GetProperty("openingMaximumHp").GetUInt32();
        Assert.That(mainHp, Is.Positive);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = mainHp;
        var duty = new UwuControlDuty(game);
        void Invoke(Action<Action<ControlOutcome>> command)
        {
            ControlOutcome? outcome = null;
            command(r => outcome = r);
            fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            Assert.That(outcome?.Succeeded, Is.True, outcome?.Message);
        }
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            Invoke(duty.Enter);
            NpcControlService.For(game).ConfigurePlayerRole(seat);
            Invoke(done => duty.Start(nameof(UwuGarudaOpening), seed, done));
            var party = game.World.Party;
            Assert.That(game.GodMode, Is.False);
            var expectedSeat = seat >= 0 ? (PartyRole)seat : SupportSeat(job);
            Assert.That(party.PlayerRole, Is.EqualTo(expectedSeat));
            Assert.That(party.Player?.Proxy?.ClassJob, Is.EqualTo(job));
            var jobs = party.AllMembers().Select(m => (uint)m.Proxy!.ClassJob).ToArray();
            Assert.That(jobs.Distinct().Count(), Is.EqualTo(8));
            Assert.That(jobs.Select(j => CombatJobCatalog.Find(j)?.Role),
                Is.EquivalentTo(new[] { "tank", "tank", "healer", "healer", "melee", "melee", "ranged", "caster" }));
            Assert.That(party.ActionLevelCap, Is.EqualTo(70));

            SimEnemy Boss() => game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
            var opening = Boss();
            SimEnemy? plume = null;
            float kill = 0, burst = 0, charge = 0;
            ulong plumeId = 0;
            SimEnemy[] birds = [];
            ulong[] birdIds = [];
            float[] satinKills = new float[4];
            int maxStacks = 0;
            bool offTankTether = false;
            var chargeTimes = new List<float>();
            uint hpAtWoken = 0;
            void AdvanceTo(float time)
            {
                for (int frame = 0; frame < 2700 && game.Events.Elapsed < time && game.Status == SessionStatus.Running; frame++)
                {
                    fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
                    float now = game.Events.Elapsed;
                    if (game.ActiveScenario is not UwuGarudaOpening || now < 20.4f) continue;
                    plume ??= game.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                    if (plume == null) continue;
                    if (plumeId == 0)
                    {
                        plumeId = plume.GameObjectId.Id;
                        birds = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.SatinPlume).ToArray();
                        Assert.That(birds.Select(b => b.Health), Is.EqualTo(new uint[] { 35827, 35827, 35827, 35827 }));
                        birdIds = birds.Select(b => b.GameObjectId.Id).ToArray();
                        Assert.That(birdIds.Distinct().Count(), Is.EqualTo(4));
                        var marks = birds.Select(b => fake.Timeline.Rows.First(r => r["kind"] == "ac_target" && r["id"] == "0x32" &&
                            r["actor"] == b.EntityId.ToString("X8"))["target"]);
                        Assert.That(marks, Is.EquivalentTo(party.FilledSlots().Where(slot => slot.Item1.IsDps()).Select(slot => slot.Item2.EntityId.ToString("X8"))));
                    }
                    for (int i = 0; i < birds.Length; i++)
                        if (satinKills[i] == 0 && birds[i].Health == 0) satinKills[i] = now;
                    var tank = party.Get(PartyRole.OffTank)!;
                    if (!offTankTether) offTankTether = game.World.Children.OfType<SimTether>().Any(t => t.IsActive && t.TetherId == 17 && t.A == plume && t.B == tank);
                    maxStacks = Math.Max(maxStacks, tank.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0);
                    if (kill == 0 && plume.Health == 0)
                    {
                        Assert.That(tank.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(2));
                        kill = now;
                    }
                    if (burst == 0 && plume.Dead) burst = now;
                    int count = opening.HasStatus(StatusId.Woken) ? 4 : opening.FindStatus(StatusId.AetheriallyCharged)?.Stacks ?? 0;
                    if (count > chargeTimes.Count)
                    {
                        Assert.That(count, Is.EqualTo(chargeTimes.Count + 1));
                        chargeTimes.Add(now);
                        if (count == 1) charge = now;
                        if (count == 4) hpAtWoken = opening.Health;
                    }
                }
                Assert.That(game.LastRun!.Issues, Is.Empty, $"t={game.Events.Elapsed:F2}; satin HP {string.Join(',', birds.Select(b => b.Health))}; spiny {plume?.Health}; {string.Join('|', ((TraceLog)(object)Plugin.Log).Warnings.TakeLast(6))}");
            }
            PartyRole[] Holders() => game.World.Children.OfType<SimTether>()
                .Where(t => t.IsActive && t.TetherId == TetherId.Mesohigh).OrderByDescending(t => t.A!.Position.X)
                .Select(t => ((ISimPartyMember)t.B!).Role).ToArray();
            if (expectedSeat == PartyRole.OffTank)
            {
                AdvanceTo(21.5f);
                var add = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                Assert.That(add.Health, Is.EqualTo(71878));
                ((FakeUserActions)Natives.UserActions).Act(new(PlayerActionStep.Resolved,
                    FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 7533, add.GameObjectId.Id));
            }
            AdvanceTo(35f);
            Assert.That(opening.Targetable, Is.False);
            AdvanceTo(40f);
            Assert.That(opening.Targetable, Is.True);
            var spinyAt40 = game.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
            TestContext.Out.WriteLine($"Opening at 40s: plume HP {spinyAt40?.Health}, Garuda charges {opening.FindStatus(StatusId.AetheriallyCharged)?.Stacks ?? 0}");
            var hp = party.AllMembers().ToDictionary(m => m, m => m.Health);
            AdvanceTo(48f);
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == UwuConstants.ActionId.FeatherRain), Is.EqualTo(5));
            foreach (var (member, before) in hp)
            {
                bool tank = ((ISimPartyMember)member).Role.IsTank();
                Assert.That(member.Health, Is.Positive);
                Assert.That(before - member.Health, Is.InRange(tank ? 9057u : 14214u, tank ? 10011u : 15712u));
            }
            var originalParty = party.AllMembers().ToArray();
            uint hpAt48 = opening.Health;
            AdvanceTo(68f);
            Assert.That(opening.FindStatus(StatusId.AetheriallyCharged)?.Stacks, Is.EqualTo(3));
            Assert.That(party.Get(PartyRole.OffTank)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(2));
            uint hpAt68 = opening.Health;
            AdvanceTo(70f);
            Assert.That(opening.Targetable, Is.False);
            AdvanceTo(74.2f);
            Assert.That(opening.Targetable, Is.True);
            AdvanceTo(105f);
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == ActionId.FeatherRain), Is.EqualTo(20));
            Assert.That(opening.Health, Is.LessThan(hpAt48));
            uint hpAt105 = opening.Health;
            AdvanceTo(125.3f);
            Assert.That(Holders(), Is.EqualTo(new[] {PartyRole.OffTank, PartyRole.CasterDps}));
            Assert.That(opening.HasStatus(StatusId.Woken), Is.False);
            Assert.That(party.Get(PartyRole.OffTank)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(2));
            Assert.That(party.Get(PartyRole.CasterDps)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(1));
            AdvanceTo(143f);
            Assert.That(chargeTimes.Count, Is.EqualTo(4));
            Assert.That(chargeTimes[3], Is.InRange(126.8f, 127.5f));
            Assert.That(opening.HasStatus(StatusId.Woken), Is.True);
            Assert.That(opening.HasStatus(StatusId.AetheriallyCharged), Is.False);
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == 11080), Is.EqualTo(2));
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == ActionId.Mesohigh), Is.EqualTo(2));
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == ActionId.SuperCyclone2), Is.EqualTo(4));
            Assert.That(Boss(), Is.SameAs(opening));
            Assert.That(party.AllMembers(), Is.EqualTo(originalParty));
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded));
            TestContext.Out.WriteLine($"Original Garuda HP 48s={hpAt48} 68s={hpAt68} 105s={hpAt105} Woken={hpAtWoken}");
            TestContext.Out.WriteLine($"Continuous charges={string.Join(',', chargeTimes.Select(t => t.ToString("F3")))}");
            Assert.That(party.AllMembers().Count(m => m.IsAlive()), Is.EqualTo(8));
            Assert.That(offTankTether, Is.True);
            Assert.That(maxStacks, Is.EqualTo(2));
            Assert.That(kill, Is.Positive);
            Assert.That(burst - kill, Is.InRange(2.95f, 3.1f));
            Assert.That(charge, Is.GreaterThan(burst));
            var rows = game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows;
            Assert.That(satinKills, Is.All.InRange(20.4f, 40.36f));
            var garudaLoss = opening.MaxHealth - opening.Health;
            Assert.That(rows.Sum(r => (long)r.damage), Is.EqualTo(71878 + 4 * 35827 + garudaLoss));
            TestContext.Out.WriteLine($"Satin kills={string.Join(',', satinKills.Select(t => t.ToString("F3")))} Garuda damage={garudaLoss}");
            Assert.That(rows.Count(), Is.EqualTo(7));
            Assert.That(rows.Any(r => r.player), Is.False);
            var inputs = fake.BattleCharas.ActionEffects.Where(r => r.Effect.Targets?.Any(t => (t.Id.Id == plumeId || birdIds.Contains(t.Id.Id)) &&
                t.Effects?.Any(e => e.Type == 3 && e.Value > 0) == true) == true).ToArray();
            TestContext.Out.WriteLine($"Plume kill={kill:F3} burst={burst:F3} charge={charge:F3} hits={inputs.Length} " +
                string.Join(" ", rows.Select(r => $"{r.job}={r.damage}[{string.Join(',', inputs.Where(i => i.Source == party.Get(r.role)!.EntityId).Select(i => i.Effect.ActionId).Distinct())}]")));
            Assert.That(inputs.Any(h => (h.Effect.Targets ?? []).Where(t => birdIds.Contains(t.Id.Id) &&
                t.Effects?.Any(e => e.Type == 3 && e.Value > 0) == true).Select(t => t.Id.Id).Distinct().Count() >= 2), Is.True);
            if (party.AllMembers().OfType<SimPartyNpc>().Any(n => n.ClassJob == 22))
            {
                var dive = inputs.FirstOrDefault(r => r.Effect.ActionId == 96);
                Assert.That(dive.Effect.Targets?.Count(t => birdIds.Contains(t.Id.Id) && t.Effects?.Any(e => e.Type == 3 && e.Value > 0) == true), Is.GreaterThanOrEqualTo(3));
            }
            foreach (var row in rows) Assert.That(inputs.Any(i => i.Source == party.Get(row.role)!.EntityId), Is.True, $"Missing cast for job {row.job}");
            int thermalStart = fake.Timeline.Rows.Count;
            Invoke(done => duty.Jump(nameof(UwuGarudaThermal), seed, done));
            var boss = Boss();
            Assert.That(boss, Is.Not.SameAs(opening));
            Assert.That(party.Player!.Health, Is.EqualTo(mainHp));
            Assert.That(party.AllMembers().All(m => m.Health == m.MaxHealth), Is.True, "Fresh checkpoint HP");
            AdvanceTo(30f);
            Assert.That(boss.FindStatus(StatusId.AetheriallyCharged)?.Stacks, Is.EqualTo(3));
            Assert.That(boss.HasStatus(StatusId.Woken), Is.False);
            AdvanceTo(33.1f);
            var sisters = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.SuparnaChirada)
                .OrderByDescending(e => e.Position.X).ToArray();
            Assert.That(sisters, Has.Length.EqualTo(2));
            var expectedHolders = new[] { east, west };
            for (int i = 0; i < sisters.Length; i++)
            {
                var firstTether = fake.Timeline.Rows.Skip(thermalStart).First(r => r["kind"] == "ac" && r["id"] == "0x23" &&
                    r["actor"] == sisters[i].EntityId.ToString("X8"));
                var expected = party.Get(expectedHolders[i])!;
                Assert.That(firstTether["p"], Is.EqualTo(SimTimeline.Params(0, TetherId.Mesohigh, expected.GameObjectId.ObjectId, 15)),
                    $"First emitted tether from {sisters[i].DisplayName} should select {expectedHolders[i]}");
            }
            AdvanceTo(37.9f);
            Assert.That(Holders(), Is.EqualTo(new[] {PartyRole.OffTank, PartyRole.CasterDps}), "intercepts before snapshot");
            Assert.That(party.Get(PartyRole.OffTank)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(2));
            Assert.That(party.Get(PartyRole.CasterDps)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(1));
            AdvanceTo(45f);
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(boss.HasStatus(StatusId.Woken), Is.True);
            Assert.That(party.AllMembers().Count(m => m.IsAlive()), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void RejectedEasternMesohighLeavesOriginalGarudaAtThreeCharges()
    {
        WithControlledOpening((fake, game, advance) =>
        {
            advance(21.5f);
            var plume = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
            ((FakeUserActions)Natives.UserActions).Enabled = true;
            ((FakeUserActions)Natives.UserActions).Act(new(PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 7533, plume.GameObjectId.Id));
            advance(62f);
            advance(98f);
            advance(121f);
            var sister = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SuparnaChirada && e.Position.X > 0);
            int rejected = 0;
            ((FakeBattleChara)sister.Proxy!).ActionEffectReceiptOverride = a =>
            {
                if (a.ActionId != ActionId.Mesohigh) return null;
                rejected++;
                return 0u;
            };
            advance(128f);
            var garuda = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
            Assert.That(rejected, Is.EqualTo(1));
            Assert.That(garuda.HasStatus(StatusId.Woken), Is.False);
            Assert.That(garuda.FindStatus(StatusId.AetheriallyCharged)?.Stacks, Is.EqualTo(3));
            Assert.That(game.World.Party.Get(PartyRole.OffTank)!.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(2));
            Assert.That(game.LastRun!.Issues.Select(i => i.Description), Has.One.Contains("未觉醒"));
        });
    }

    [Test]
    public void ManualOffTankMustAcquireThePlume()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 37;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 26068;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var duty = new UwuControlDuty(game);
            duty.Enter(result => Assert.That(result.Succeeded));
            fake.Frame(.02f, game.Tick);
            duty.Start(nameof(UwuGarudaOpening), 777, result => Assert.That(result.Succeeded));
            for (int i = 0; i < 4800; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            var plume = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
            Assert.That(plume.Health, Is.EqualTo(71878));
            Assert.That(fake.BattleCharas.ActionEffects.Any(r => r.Effect.Targets?.Any(t => t.Id == plume.GameObjectId && t.Effects?.Any(e => e.Type == 3) == true) == true), Is.False);
            var garuda = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
            Assert.That(garuda.HasStatus(StatusId.AetheriallyCharged), Is.False);
            Assert.That(game.LastRun!.Issues.Select(x => x.Description), Is.EquivalentTo(new[] { "刺羽未在本次开场练习中被击倒。" }));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void OneSurvivingSatinSleepsNearbyPlayersAndRepeats()
    {
        WithControlledOpening((fake, game, advance) =>
        {
            advance(20.1f);
            var party = game.World.Party;
            foreach (var npc in party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
            advance(36.7f);
            foreach (var member in party.AllMembers()) member.SetPosition(new Vector3(-10, 0, -3));
            advance(39.7f);
            var birds = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.SatinPlume).ToArray();
            Assert.That(birds, Has.Length.EqualTo(4));
            var near = party.Get(PartyRole.ShieldHealer)!;
            var far = party.Get(PartyRole.RegenHealer)!;
            var survivor = birds[3];
            survivor.Follow(null);
            survivor.SetPosition(new Vector3(-12, 0, 0));
            near.SetPosition(new Vector3(-11, 0, 0));
            far.SetPosition(new Vector3(13, 0, 0));
            foreach (var bird in birds) bird.ApplyDamage(bird.Health - (bird == survivor ? 1u : 0u), 16143, source: party.Player);
            Assert.That(survivor.Health, Is.EqualTo(1));
            var sourceId = survivor.EntityId;
            uint[] Releases() => fake.BattleCharas.ActionEffects.Where(a => a.Effect.ActionId == ActionId.ThermalTumult).Select(a => a.Source).ToArray();
            advance(40.6f);
            Assert.That(Releases(), Is.EqualTo(new[] { sourceId }));
            Assert.That(near.FindStatus(StatusId.Sleep, survivor.GameObjectId) != null, Is.False);
            advance(41.05f);
            Assert.That(near.FindStatus(StatusId.Sleep, survivor.GameObjectId) != null, Is.True);
            Assert.That(near.FindStatus(StatusId.Sleep, survivor.GameObjectId)?.RemainingTime, Is.InRange(29.8f, 30f));
            Assert.That(near.ActionsLocked && near.MovementLocked, Is.True);
            Assert.That(far.ActionsLocked || far.ActiveStatuses.Any(s => s.StatusId == StatusId.Sleep), Is.False);
            advance(47.7f);
            Assert.That(Releases(), Is.EqualTo(new[] { sourceId, sourceId }));
            Assert.That(game.LastRun!.Issues.Count(i => i.Description.Contains("热流")), Is.EqualTo(1));
            survivor.ApplyDamage(1, 16143, source: party.Player);
            advance(55f);
            Assert.That(Releases(), Has.Length.EqualTo(2));
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Failed));
        });
    }

    [Test]
    public void HolyHitsTheBirdsInsideItsAreaAtRelease()
    {
        WithControlledOpening((fake, game, advance) =>
        {
            advance(20.1f);
            var party = game.World.Party;
            foreach (var npc in party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
            advance(25.1f);
            var healer = (SimPartyNpc)party.Get(PartyRole.RegenHealer)!;
            var birds = game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.SatinPlume).ToArray();
            var inside = new Vector3(10, 0, 0);
            var outside = new Vector3(-7, 0, 0);
            healer.SetPosition(inside);
            for (int i = 0; i < birds.Length; i++)
            {
                birds[i].Follow(null);
                birds[i].SetPosition(i < 2 ? inside : outside);
            }
            birds[1].ApplyDamage(1, 16143, source: party.Player);
            healer.AiEnabled = true;
            for (int i = 0; i < 60 && healer.Casting.ActionId != 139; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            Assert.That(healer.Casting.ActionId, Is.EqualTo(139));
            birds[1].SetPosition(outside);
            birds[2].SetPosition(inside);
            advance(game.Events.Elapsed + 3.2f);
            var hits = fake.BattleCharas.ActionEffects.Where(r => r.Source == healer.EntityId && r.Effect.ActionId == 139)
                .SelectMany(r => r.Effect.Targets ?? []).Where(t => t.Effects?.Any(e => e.Type == 3 && e.Value > 0) == true)
                .Select(t => t.Id.Id).Distinct().ToArray();
            Assert.That(hits, Does.Contain(birds[0].GameObjectId.Id));
            Assert.That(hits, Does.Contain(birds[2].GameObjectId.Id));
            Assert.That(hits, Does.Not.Contain(birds[1].GameObjectId.Id));
            Assert.That(hits, Does.Not.Contain(birds[3].GameObjectId.Id));
        });
    }

    private static void WithControlledOpening(Action<FakeGame, Game, Action<float>> exercise)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 37;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 26068;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var duty = new UwuControlDuty(game);
            duty.Enter(result => Assert.That(result.Succeeded));
            fake.Frame(.02f, game.Tick);
            duty.Start(nameof(UwuGarudaOpening), 777, result => Assert.That(result.Succeeded));
            void Advance(float until)
            {
                for (int i = 0; i < 3000 && game.Events.Elapsed < until; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
                Assert.That(game.Events.Elapsed, Is.InRange(until, until + .03f));
            }
            exercise(fake, game, Advance);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void RestartDuringPlumeCastDiscardsOldTargetAndInputs()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 19343;
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var duty = new UwuControlDuty(game);
            duty.Enter(result => Assert.That(result.Succeeded));
            fake.Frame(.02f, game.Tick);
            duty.Start(nameof(UwuGarudaOpening), 777, result => Assert.That(result.Succeeded));
            SimEnemy Plume() => game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
            var casting = false;
            for (int i = 0; i < 2100 && !casting; i++)
            {
                fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
                casting = game.World.Party.Get(PartyRole.RegenHealer)?.Casting.ActionId is 139 or 7431;
            }
            Assert.That(casting, Is.True);
            var original = Plume();
            duty.Restart(777, result => Assert.That(result.Succeeded));
            fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            for (int i = 0; i < 1200 && game.Events.Elapsed < 19f; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            Assert.That(game.Events.Elapsed, Is.InRange(19f, 19.1f));
            Assert.That(game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows, Is.Empty);
            for (int i = 0; i < 150 && game.Events.Elapsed < 20.45f; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            var fresh = Plume();
            Assert.That(fresh, Is.Not.SameAs(original));
            Assert.That(fresh.Health, Is.EqualTo(71878));
            for (int i = 0; i < 7200 && game.Status == SessionStatus.Running; i++) fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(game.LastRun!.Issues, Is.Empty);
            Assert.That(fresh.Health == 0 || !fresh.IsActive, Is.True);
            var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
            Assert.That(game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows.Sum(r => (long)r.damage), Is.EqualTo(215186 + boss.MaxHealth - boss.Health));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    private static PartyRole SupportSeat(byte job) => job switch
    {
        19 or 37 => PartyRole.OffTank,
        21 or 32 => PartyRole.MainTank,
        24 or 33 => PartyRole.RegenHealer,
        28 or 40 => PartyRole.ShieldHealer,
        _ => throw new ArgumentOutOfRangeException(nameof(job)),
    };

    [Test]
    public void RestartBetweenCycloneReleaseAndChargeDiscardsPendingCharge()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new UwuControlDuty(game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            duty.Enter(_ => { });
            fake.Frame(.02f, game.Tick);
            duty.Start(nameof(UwuGarudaThermal), 777, _ => { });
            const float step = ScenarioRun.FrameSeconds;
            for (int i = 0; i < 720 && !fake.BattleCharas.ActionEffects.Any(r => r.Effect.ActionId == ActionId.SuperCyclone2); i++)
                fake.Frame(step, game.Tick);
            Assert.That(fake.BattleCharas.ActionEffects.Count(r => r.Effect.ActionId == ActionId.SuperCyclone2), Is.EqualTo(1));
            SimEnemy Boss() => game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
            var original = Boss();
            Assert.That(original.HasStatus(StatusId.AetheriallyCharged), Is.False);
            ControlOutcome? restarted = null;
            duty.Restart(777, r => restarted = r);
            for (int i = 0; i < 60; i++) fake.Frame(step, game.Tick);
            Assert.That(restarted?.Succeeded, Is.True, restarted?.Message);
            var fresh = Boss();
            Assert.That(fresh, Is.Not.SameAs(original));
            Assert.That(fresh.HasStatus(StatusId.AetheriallyCharged) || fresh.HasStatus(StatusId.Woken), Is.False);
            for (int i = 0; i < 2700 && game.Status == SessionStatus.Running; i++) fake.Frame(step, game.Tick);
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(fresh.HasStatus(StatusId.Woken), Is.True);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void MissingFinalCycloneReleaseLeavesThreeCharges()
    {
        int rejected = 0;
        ushort finalStacks = 0;
        bool woken = false;
        var run = ScenarioRun.Execute(typeof(UwuGarudaThermal), 0, 777, new ScenarioRunOptions
        {
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Time < 38f) return;
                foreach (var enemy in p.World.Children.OfType<SimEnemy>())
                {
                    if (enemy.BNpcBaseId == BNpcBaseId.Garuda)
                    {
                        finalStacks = enemy.FindStatus(StatusId.AetheriallyCharged)?.Stacks ?? 0;
                        woken |= enemy.HasStatus(StatusId.Woken);
                    }
                    else if (enemy.BNpcBaseId == BNpcBaseId.Dummy && enemy.Proxy is FakeBattleChara { ActionEffectReceiptOverride: null } proxy)
                        proxy.ActionEffectReceiptOverride = action =>
                        {
                            if (action.ActionId != ActionId.SuperCyclone2) return null;
                            rejected++;
                            return 0u;
                        };
                }
            }
        });
        Assert.That(rejected, Is.EqualTo(1));
        Assert.That(woken, Is.False);
        Assert.That(finalStacks, Is.EqualTo(3));
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("未觉醒")), Is.True, run.ToString());
    }

    [Test]
    public void EachChargeFollowsTheTwoStackCycloneImpact()
    {
        var cleanses = new List<float>();
        var charges = new List<float>();
        var previousStacks = new ushort[8];
        var cycloneSnapshots = new List<float>();
        bool previousVulnerability = false;
        var run = ScenarioRun.Execute(typeof(UwuGarudaThermal), 0, 777, new ScenarioRunOptions
        {
            Probe = p =>
            {
                bool vulnerability = p.Member(PartyRole.MainTank)?.HasStatus(StatusId.SuperCycloneVuln) == true;
                if (vulnerability && !previousVulnerability) cycloneSnapshots.Add(p.Time);
                previousVulnerability = vulnerability;
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    ushort low = p.Member(role)?.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0;
                    if (previousStacks[(int)role] == 2 && low == 0) cleanses.Add(p.Time);
                    previousStacks[(int)role] = low;
                }
                var boss = p.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Garuda);
                int count = boss.HasStatus(StatusId.Woken) ? 4 : boss.FindStatus(StatusId.AetheriallyCharged)?.Stacks ?? 0;
                if (count > charges.Count) charges.Add(p.Time);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(cleanses, Has.Count.EqualTo(4));
        Assert.That(charges, Has.Count.EqualTo(4));
        Assert.That(cycloneSnapshots, Has.Count.EqualTo(4));
        var delays = charges.Zip(cleanses, (charge, cleanse) => charge - cleanse).ToArray();
        TestContext.Out.WriteLine("Cleanse to charge (ms): " + string.Join(", ", delays.Select(d => MathF.Round(d * 1000))));
        Assert.That(delays, Is.All.InRange(.45f, .75f));
        Assert.That(charges.Zip(cycloneSnapshots, (charge, snapshot) => charge - snapshot), Is.All.InRange(.48f, .54f));
    }
}
