using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class TeaCombatTests
{
    private sealed class Session : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly TraceLog Log;
        internal readonly ClientCombatRuntime Runtime;
        internal readonly TeaControlDuty Duty;
        internal readonly List<Death> Deaths = [];
        internal TeaP3AlexanderPrimeScenario Run => (TeaP3AlexanderPrimeScenario)Game.ActiveScenario!;
        internal Session(byte job, string phase = TeaControlDuty.P3Cn, bool delegated = false, bool manual = false,
            int seed = 178, int[]? roster = null, int spawnFrames = 0)
        {
            Game = new() { ManualPulls = manual };
            Fake.BattleCharas.Player.ClassJob = job;
            Fake.BattleCharas.Player.Level = 80;
            Fake.BattleCharas.Player.MaxHealth = Fake.BattleCharas.Player.Health = 150000;
            Fake.BattleCharas.Player.MaxMana = Fake.BattleCharas.Player.Mana = 10000;
            Log = TraceLog.Create(() => Game.Events.Elapsed);
            DalamudServices.Install(nameof(Plugin.Log), Log);
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Runtime = new(Game);
            Duty = new(Game);
            Game.PartyMemberKilled += (role, cause, action, status) => Deaths.Add(new(role, cause, action, status, Game.Events.Elapsed, ""));
            Duty.Enter(phase, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Frames(5);
            if (roster != null)
            {
                var controls = NpcControlService.For(Game);
                var seat = Array.IndexOf(roster, (int)job);
                controls.ConfigurePlayerRole(seat);
                controls.SetPartySetup(new() { dutyId = "tea", playerJob = job, role = seat, partyJobs = roster });
                Assert.That(TeaControlDuty.PartyJobs(Game, job).Select(j => (int)j), Is.EqualTo(roster));
            }
            Fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
            Duty.Start(phase, seed, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Frames(6);
            if (delegated) Runtime.ConfigurePlayerAi(true);
            if (manual)
            {
                Assert.That(Game.CanPull, Is.True, Trace());
                Assert.That(Game.BeginCountdown(error => Assert.That(error, Is.Null), 5), Is.True);
                Frames(104);
            }
        }
        internal void Frames(int count)
        {
            for (var i = 0; i < count; ++i) Fake.Frame(.05f, dt => { Game.Tick(dt); Runtime.Tick(); });
        }
        internal string Trace() => $"{Game.Status} {Game.Events.Elapsed:F2} {Runtime.Capture().reason} " +
            string.Join(", ", Deaths.Select(d => $"{d.Time:F2} {d.Role} {d.ActionId} {d.Cause}")) + "\n" +
            string.Join("\n", Log.Warnings.Distinct().Take(10));
        public void Dispose()
        {
            Game.Leave();
            Frames(3);
            Runtime.Dispose();
            Game.Dispose();
        }
    }

    [TestCase(TeaControlDuty.P1, (uint)TeaSkill.FluidSwing)]
    [TestCase(TeaControlDuty.P2, (uint)TeaSkill.Kick)]
    public void DelayedPacketActorsReleaseTheOpeningHit(string phase, uint action)
    {
        using var session = new Session(34, phase, delegated: true, manual: true, spawnFrames: 3);
        var game = session.Game;
        var recipients = new List<SimCharacter>();
        game.World.EnemyDamageConfirmed += hits =>
            recipients.AddRange(hits.Where(hit => hit.ActionId == action).Select(hit => hit.Target.Actor));
        if (phase == TeaControlDuty.P2)
        {
            session.Frames(5);
            var encounter = (ICombatEncounter90)game.ActiveScenario!;
            Assert.That(encounter.TargetsFor(game.Player!), Is.Empty);
            Assert.That(game.World.Children.OfType<SimEnemy>().Count(e => e.Proxy?.Exists == true &&
                e.BNpcBaseId is TeaConstants.BNpcBaseId.BruteJustice or TeaConstants.BNpcBaseId.CruiseChaser), Is.EqualTo(2));
            session.Frames(65);
            var targets = encounter.TargetsFor(game.Player!);
            Assert.That(targets.Select(enemy => enemy.BNpcBaseId), Is.EquivalentTo(new[]
                { TeaConstants.BNpcBaseId.BruteJustice, TeaConstants.BNpcBaseId.CruiseChaser }), session.Trace());
        }
        session.Frames(phase == TeaControlDuty.P2 ? 80 : 275);
        Assert.That(recipients, Does.Contain(game.World.Party.Get(0)), session.Trace());
        Assert.That(session.Deaths, Is.Empty, session.Trace());
    }

    [TestCase((byte)22)]
    [TestCase((byte)27)]
    [TestCase((byte)40)]
    public void ModelBinds(byte job)
    {
        using var session = new Session(job);
        session.Frames(16);
        var model = session.Runtime.RoomPlayerModel;
        var models = session.Runtime.Capture().jobModels;
        Assert.That(model, Is.Not.Null, session.Trace());
        Assert.That(model!.BaseNumericProfile.Level, Is.EqualTo(80));
        Assert.That(model.NumericProfileId, Is.EqualTo(CombatHitSettlement.Level80));
        Assert.That(models, Has.Length.EqualTo(8), session.Trace());
        Assert.That(models.Where(m => m.faulted), Is.Empty, session.Trace());
        foreach (var member in session.Game.World.Party.AllMembers())
            Assert.That(member.MaxHealth, Is.EqualTo(CombatGear475.For(member.Proxy!.ClassJob, TeaControlDuty.PartyJobs(session.Game, job)).Practice.MaxHealth));
    }

    [TestCase(TeaControlDuty.P1)]
    [TestCase(TeaControlDuty.P2)]
    [TestCase(TeaControlDuty.P4)]
    public void OpeningEntersItsNumericalPhaseAndCanJumpToPrime(string phase)
    {
        using var session = new Session(22, phase);
        session.Frames(240);
        Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(phase));
        Assert.That(session.Game.Status, Is.EqualTo(SessionStatus.Running));
        Assert.That(session.Game.ActiveScenario!.AiStrats.Single().Name, Is.EqualTo("CN 鱼子酱"));
        Assert.That(session.Game.ActiveScenario, Is.InstanceOf<TeaRun>());
        Assert.That(session.Game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable), Is.True, session.Trace());
        Assert.That(session.Runtime.RoomPlayerModel?.BaseNumericProfile.Level, Is.EqualTo(80));
        Assert.That(session.Duty.Describe().phases.Single(p => p.id == phase).strategy, Is.EqualTo("CN 鱼子酱"));
        session.Duty.Jump(TeaControlDuty.P3Cn, 147, result => Assert.That(result.Succeeded, Is.True, result.Message));
        session.Frames(20);
        Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(TeaControlDuty.P3Cn));
        Assert.That(session.Runtime.RoomPlayerModel?.BaseNumericProfile.Level, Is.EqualTo(80));
    }

    [Test]
    public void RestartAndSwitchRetireThePriorModelsAndDamageOwner()
    {
        using var session = new Session(22);
        session.Frames(20);
        var first = session.Run;
        var original = session.Runtime.RoomPlayerModel;
        var numbers = session.Game.World.Numbers;
        Assert.That(numbers, Is.TypeOf<TeaEncounterNumbers>());
        session.Duty.Restart(473, result => Assert.That(result.Succeeded, Is.True, result.Message));
        session.Frames(20);
        Assert.That(session.Run, Is.Not.SameAs(first));
        Assert.That(session.Run.OpeningId, Is.EqualTo(TeaControlDuty.P3Cn));
        Assert.That(session.Game.World.Numbers, Is.Not.SameAs(numbers));
        Assert.That(session.Runtime.RoomPlayerModel, Is.Not.SameAs(original));
        Assert.That(session.Runtime.RoomPlayerModel, Is.Not.Null);
        session.Duty.Jump(TeaControlDuty.P3Na, 300, result => Assert.That(result.Succeeded, Is.True, result.Message));
        session.Frames(20);
        Assert.That(session.Run.OpeningId, Is.EqualTo(TeaControlDuty.P3Na));
        Assert.That(session.Run.StasisState, Is.Not.Null);
        session.Duty.Jump(TeaControlDuty.P4, 300, result => Assert.That(result.Succeeded, Is.True, result.Message));
        session.Frames(60);
        Assert.That(session.Game.World.Numbers, Is.TypeOf<TeaDutyNumbers>());
        Assert.That(session.Runtime.RoomPlayerModel?.BaseNumericProfile.Level, Is.EqualTo(80));
        Assert.That(session.Runtime.OwnsJobState, Is.True);
    }

    [TestCase(12)]
    [TestCase(31)]
    [TestCase(56)]
    [TestCase(271)]
    public void NisiSurvivesChakramAndFirstTransfers(int seed)
    {
        var result = ScenarioRun.Execute(typeof(TeaP2OpeningScenario), 0, seed, new() { FrameSeconds = .05f, StopAt = 52 });
        Assert.That(result.Passed, Is.True, result.ToString());
    }

    [Test]
    public void DelegatedRobotsBreakTheShieldAndReachGavelThenTransition()
    {
        using var session = new Session(34, TeaControlDuty.P2, delegated: true, manual: true, seed: 178);
        var game = session.Game;
        var seen = false;
        var broken = false;
        uint remaining = 0;
        var samples = new List<string>();
        var shieldId = "";
        var atGavel = false;
        var lastRobots = "";
        for (var frame = 0; frame < 4100 && session.Deaths.Count == 0; frame++)
        {
            session.Frames(1);
            if (game.ActiveScenario is not TeaRun { Stage: { } stage }) break;
            if (stage.Time > 131) atGavel = true;
            if (stage.Time > 132 && frame % 10 == 0)
                lastRobots = $"{stage.Time:F1}s " + string.Join(", ", game.World.Children.OfType<SimEnemy>()
                    .Where(e => e.BNpcBaseId is TeaConstants.BNpcBaseId.BruteJustice or TeaConstants.BNpcBaseId.CruiseChaser)
                    .Select(e => $"{e.BNpcBaseId} {e.Health}/{e.MaxHealth}"));
            if (stage.Time is < 88 or >= 94.2f) continue;
            var shield = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e =>
                e.IsActive && e.BNpcBaseId == TeaConstants.BNpcBaseId.PlasmaShield);
            if (shield != null)
            {
                seen = true;
                remaining = shield.Health;
                shieldId = $"target={shield.EntityId:X8}";
                if (frame % 20 == 0) samples.Add($"{stage.Time:F1}s {remaining}");
            }
            else if (seen) broken = true;
        }
        var hits = session.Log.Lines.Where(line => line.Contains("[PartyHit]") && line.Contains(shieldId)).ToArray();
        var trace = $"Robots {lastRobots}. Shield HP {string.Join(", ", samples)}. Last {remaining}.\n{session.Trace()}\n{string.Join("\n", hits)}";
        Assert.That(session.Deaths, Is.Empty, trace);
        Assert.That(seen && broken, Is.True, trace);
        Assert.That(game.ActiveScenario, Is.InstanceOf<TeaRun>(), session.Trace());
        Assert.That(atGavel, Is.True, trace);
        Assert.That(((TeaRun)game.ActiveScenario!).Prime, Is.Not.Null, trace);
    }

    [TestCase(178)]
    [TestCase(12)]
    [TestCase(22)] // Two carriers previously crossed on the way to the ice.
    [TestCase(31)]
    [TestCase(56)]
    [TestCase(271)]
    public void CnNisiSecondTransferAndCompressions(int seed)
    {
        var guide = new TeaRobotGuideProbe(seed);
        ushort[] decrees = [2222, 2223, 2137, 2138];
        ushort[] verdicts = [2224, 2225, 2139, 2140];
        var rounds = 0;
        var transfers = 0;
        var gavelCleared = false;
        var result = ScenarioRun.Execute(typeof(TeaP2OpeningScenario), 0, seed, new()
        {
            FrameSeconds = .05f, StopAt = 165,
            Probe = probe =>
            {
                if (probe.World.Party.AllMembers().Any(member => !member.IsAlive())) return;
                guide.Sample(probe);
                int Count(ushort status) => probe.World.Party.AllMembers().Count(member => member.HasStatus(status));
                if (probe.Crossed(49) || probe.Crossed(79) || probe.Crossed(109))
                {
                    Assert.That(Count(2142), Is.EqualTo(1), $"Water at {probe.Time}");
                    Assert.That(Count(2143), Is.EqualTo(1), $"Lightning at {probe.Time}");
                    rounds++;
                }
                if (probe.Crossed(49) || probe.Crossed(72.85f) || probe.Crossed(100) || probe.Crossed(127.8f))
                {
                    foreach (var status in decrees)
                        Assert.That(Count(status), Is.EqualTo(2), $"Decree {status} at {probe.Time}");
                    transfers++;
                }
                if (!probe.Crossed(131)) return;
                gavelCleared = decrees.All(status => Count(status) == 0) && verdicts.All(status => Count(status) == 0);
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That((rounds, transfers, gavelCleared), Is.EqualTo((3, 4, true)));
        Assert.That(guide.Checks, Is.EqualTo(16));
        Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(164.95f));
    }

    [TestCase(typeof(TeaP1OpeningScenario), 81f)]
    [TestCase(typeof(TeaP2OpeningScenario), 52f)]
    [TestCase(typeof(TeaP4OpeningScenario), 50f)]
    public void CnRouteResolvesTheOpeningMechanics(Type scenario, float until)
    {
        var run = ScenarioRun.Execute(scenario, 0, 178, new() { FrameSeconds = .05f, StopAt = until });
        Assert.That(run.Passed, Is.True, $"{run.Elapsed} {run.Failure} {run.ArtifactDirectory}\n" +
            string.Join("\n", run.Deaths.Select(d => $"{d.Time:F2} {d.Role} {d.Cause} {d.ActionId}")) +
            string.Join("\n", run.MechanicFailures) + string.Join("\n", run.Warnings.Take(4)));
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(until - .05f));
    }

    [Test]
    public void DelegatedStillnessReleasesResidualAutoAttack()
    {
        using var s = new Session(34, TeaControlDuty.P4, delegated: true, manual: true, seed: 2,
            roster: [21, 19, 24, 28, 22, 34, 23, 25]);
        var boss = s.Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.PerfectAlexander);
        s.Frames(480);
        s.Fake.PlayerInput.AutoAttackTargetId = boss.GameObjectId.Id;
        s.Frames(80);
        Assert.That(s.Fake.PlayerInput.AutoAttackTargetId, Is.Zero, s.Trace());
        Assert.That(s.Deaths, Is.Empty, s.Trace());
        Assert.That(s.Game.Events.Elapsed, Is.GreaterThan(27), s.Trace());
    }

    [Test]
    public void DelegatedPerfectResolvesTheCalibrationsAndDefeatsTheBossBeforePrisonEnrage()
    {
        using var session = new Session(34, TeaControlDuty.P4, delegated: true, manual: true,
            roster: [21, 19, 24, 28, 22, 34, 23, 25], spawnFrames: 3);
        var game = session.Game;
        var run = (TeaRun)game.ActiveScenario!;
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.PerfectAlexander);
        var samples = new Queue<string>();
        var second = 1;
        var hits = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += results => hits.AddRange(results.Where(h =>
            h.ActionId is (uint)TeaSkill.CapitalHit or (uint)TeaSkill.Punishment or (uint)TeaSkill.Grace or (uint)TeaSkill.Jump));
        while (game.Status == SessionStatus.Running && game.Events.Elapsed < 358 && session.Deaths.Count == 0)
        {
            session.Frames(1);
            if (game.Events.Elapsed < second || run.CanComplete) continue;
            samples.Enqueue($"{second++} {boss.Health} " + string.Join(" ", game.World.Party.AllMembers()
                .Select(m => $"{m.Health / 1000}+{m.ConfirmedShieldHp / 1000}/{m.Casting.ActionId}")));
            if (samples.Count > 16) samples.Dequeue();
        }
        var trace = session.Trace() + "\n" + string.Join("\n", samples);
        Assert.That(session.Deaths, Is.Empty, trace);
        Assert.That(run.CanComplete, Is.True, trace);
        Assert.That(hits.Count(h => h.ActionId == (uint)TeaSkill.Jump), Is.EqualTo(3), trace);
        Assert.That(hits.Count(h => h.ActionId == (uint)TeaSkill.CapitalHit), Is.GreaterThanOrEqualTo(9), trace);
    }

    [Test]
    public void FirstPerfectSwapExecutesBothTankActionsAgainstTheLiveCast()
    {
        using var session = new Session(22, TeaControlDuty.P4, delegated: true, manual: true);
        var game = session.Game;
        var stage = ((TeaRun)game.ActiveScenario!).Stage!;
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.PerfectAlexander);
        var main = game.World.Party.Get(0)!;
        var off = game.World.Party.Get(1)!;
        Assert.That(stage.Tank(boss), Is.SameAs(main));
        while (game.Status == SessionStatus.Running && game.Events.Elapsed < 119 && session.Deaths.Count == 0)
            session.Frames(1);
        Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(119), session.Trace());
        Assert.That(session.Deaths, Is.Empty, session.Trace());
        Assert.That(stage.Tank(boss), Is.SameAs(off));
        Assert.That(main.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
        Assert.That(off.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp), Is.False);
        var casts = session.Log.Lines.Where(line => line.Contains("[EnemyAction] Cast:")).ToList();
        int CastIndex(uint id, string role) => casts.FindIndex(line => line.Contains($"({id}) by {role} "));
        var punish = CastIndex((uint)TeaSkill.Punishment, "Perfect Alexander");
        var provoke = CastIndex(7533, "OffTank");
        var shirk = CastIndex(7537, "MainTank");
        Assert.That(punish, Is.GreaterThanOrEqualTo(0));
        Assert.That(provoke, Is.GreaterThan(punish));
        Assert.That(shirk, Is.GreaterThan(provoke));
        Assert.That(casts.Count(line => line.Contains("(7537) by MainTank ")), Is.EqualTo(1));
        Assert.That(session.Log.Warnings.Any(line => line.Contains(" idle ") && line.Contains("locked=True")), Is.False);
    }

    [TestCase((byte)22, 178)]
    [TestCase((byte)34, 178)]
    [TestCase((byte)34, 1)]
    [TestCase((byte)34, 5)]
    public void DelegatedLivingLiquidResolvesFirstHandOfPain(byte job, int seed)
    {
        using var s = new Session(job, TeaControlDuty.P1, delegated: true, manual: true, seed: seed,
            roster: job == 34 ? [21, 19, 24, 28, 22, 34, 23, 25] : null, spawnFrames: job == 34 ? 3 : 0);
        var run = (TeaRun)s.Game.ActiveScenario!;
        var initial = s.Runtime.RoomPlayerModel;
        s.Frames(735);
        var encounter = (ICombatEncounter90)run;
        var player = s.Game.Player!;
        var liquid = encounter.TargetsFor(player).Single(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.LivingLiquid);
        var assigned = ClientCombatRuntime.EncounterAutoTarget(encounter, player, liquid.GameObjectId.Id);
        Assert.That(assigned?.BNpcBaseId, Is.EqualTo(TeaConstants.BNpcBaseId.JagdDoll), s.Trace());
        while (s.Game.Status == SessionStatus.Running && s.Game.Events.Elapsed < 67 && s.Deaths.Count == 0) s.Frames(1);
        Assert.That(s.Deaths, Is.Empty, s.Trace() + "\n" + string.Join("; ",
            s.Game.World.Children.OfType<SimEnemy>().Where(e => e.Targetable).Select(e => $"{e.BNpcBaseId} {e.Health}/{e.MaxHealth}")));
        Assert.That(run.Step, Is.EqualTo(TeaStep.Liquid));
        Assert.That(s.Game.Events.Elapsed, Is.GreaterThanOrEqualTo(67));
        Assert.That(s.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
            e.BNpcBaseId is TeaConstants.BNpcBaseId.JagdDoll or TeaConstants.BNpcBaseId.Embolus), Is.Empty,
            "All four dolls must reach the bosses before the first Protean spread, with no active orb left.");
        Assert.That(s.Runtime.RoomPlayerModel, Is.SameAs(initial));
    }

    [Test]
    public void DelegatedLiquidAdvancesToLimitCutWithAllEightAlive()
    {
        using var session = new Session(34, TeaControlDuty.P1, delegated: true, manual: true, seed: 178,
            roster: [21, 19, 24, 28, 22, 34, 23, 25], spawnFrames: 3);
        var game = session.Game;
        var run = (TeaRun)game.ActiveScenario!;
        var model = session.Runtime.RoomPlayerModel;
        var samples = new Queue<string>();
        var second = 75;
        while (game.Status == SessionStatus.Running && run.Step == TeaStep.Liquid &&
               game.Events.Elapsed < 144 && session.Deaths.Count == 0)
        {
            session.Frames(1);
            if (game.Events.Elapsed < second) continue;
            samples.Enqueue($"{second++} " + string.Join(" ", game.World.Party.AllMembers()
                .Select(m => $"{m.Health / 1000}+{m.ConfirmedShieldHp / 1000}/{m.Casting.ActionId}")));
            if (samples.Count > 15) samples.Dequeue();
        }
        var trace = session.Trace() + "\n" + string.Join(", ", game.World.Children.OfType<SimEnemy>()
            .Where(e => e.Targetable).Select(e => $"{e.BNpcBaseId} {e.Health}/{e.MaxHealth}")) +
            "\n" + string.Join("\n", samples);
        Assert.That(session.Deaths, Is.Empty, trace);
        Assert.That(run.Step, Is.EqualTo(TeaStep.LimitCut), trace);
        Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
            e.BNpcBaseId is TeaConstants.BNpcBaseId.JagdDoll or TeaConstants.BNpcBaseId.Embolus or
                TeaConstants.BNpcBaseId.LivingLiquid or TeaConstants.BNpcBaseId.LiquidHand), Is.Empty);
        var resisted = new HashSet<SimCharacter>();
        game.World.EnemyDamageConfirmed += hits =>
        {
            foreach (var hit in hits)
                if (hit.ActionId == (uint)TeaSkill.Charge && hit.Target.Actor.HasConfirmedKnockbackImmunity)
                    resisted.Add(hit.Target.Actor);
        };
        for (var frame = 0; frame < 720 && game.Status == SessionStatus.Running && session.Deaths.Count == 0; frame++)
        {
            session.Frames(1);
            if (run.Step == TeaStep.Robots && run.Stage is { Time: > 4 }) break;
        }
        Assert.That(session.Deaths, Is.Empty, session.Trace());
        Assert.That(run.Step, Is.EqualTo(TeaStep.Robots), session.Trace());
        Assert.That(run.Stage?.Time, Is.GreaterThan(4), session.Trace());
        Assert.That(resisted, Has.Count.EqualTo(4), session.Trace());
        Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Level80RaiseHonorsTheCurrentDeathAndDecline(bool declined)
    {
        using var session = new Session(22, TeaControlDuty.P1, manual: true);
        Plugin.Config.AiHealingPriority = 3;
        var corpse = (SimPartyNpc)session.Game.World.Party.Get(PartyRole.CasterDps)!;
        corpse.OnKilled(false);
        var life = corpse.LifeRevision;
        if (declined) corpse.DeclinedAutoRaiseLife = life;
        for (var i = 0; i < 160 && corpse.ConfirmedResurrectionLife == null; ++i) session.Frames(1);
        Assert.That(session.Runtime.RaiseEncounter90?.Sync, Is.EqualTo(CombatJobSync.Level80Item475V1), session.Trace());
        if (declined)
        {
            Assert.That(corpse.LifeRevision, Is.EqualTo(life));
            Assert.That(corpse.ResurrectionPending, Is.False);
            Assert.That(corpse.ConfirmedResurrectionLife, Is.Null);
        }
        else Assert.That(corpse.ConfirmedResurrectionLife, Is.EqualTo(life + 1), session.Trace());
    }

    [Test]
    public void AlternateRosterOpenerIncludesLinkedHealing()
    {
        using var session = new Session(22, delegated: true, manual: true, seed: 271,
            roster: [32, 37, 33, 40, 22, 30, 31, 27]);
        session.Frames(692);
        var models = session.Runtime.Capture().jobModels;
        Assert.That(models.Where(m => m.faulted).Select(m => m.job + " " + m.failure), Is.Empty, session.Trace());
        Assert.That(session.Runtime.RotationTrace.Any(r => r.Key == "KARDIA"), Is.True);
        Assert.That(session.Runtime.RotationTrace.Count(r => r.Job == 40 && r.Gcd), Is.GreaterThan(1));
        var sage = (SimPartyNpc)session.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        while (session.Run.Elapsed < 55 && session.Game.Status == SessionStatus.Running) session.Frames(1);
        Assert.That(session.Runtime.RotationTrace.Any(r => r.Key == "KERACHOLE"), Is.True, session.Trace());
        Assert.That(sage.HasStatusFromAnySource(2618), Is.True, session.Trace());
    }

    [Test]
    public void StasisPausesTheExistingMedicineAndItsRecastThenResumesBoth()
    {
        using var session = new Session(22, delegated: true, manual: true);
        var game = session.Game;
        var model = session.Runtime.RoomPlayerModel!;
        for (var tick = 0; tick < 300 && game.Events.Elapsed < 14; ++tick) session.Frames(1);
        session.Runtime.ConfigurePlayerAi(false);
        Assert.That(session.Runtime.QuickMedicineItem, Is.Positive, session.Trace());
        Assert.That(model.TryUseMedicineItem(session.Runtime.QuickMedicineItem + 1), Is.False);
        Assert.That(session.Runtime.TryUseQuickMedicine(out var reason), Is.True, reason);
        double MedicineLeft() => model.Snapshot.GetProperty("resources").EnumerateArray()
            .Single(r => r.GetProperty("key").ValueEquals("TINCTURE")).GetProperty("remaining").GetDouble();
        session.Frames(68);
        Assert.That(game.Player!.TimersHeld, Is.True, session.Trace());
        var buff = MedicineLeft();
        var cooldown = session.Runtime.QuickMedicineCooldown;
        Assert.That(buff, Is.InRange(26, 30));
        Assert.That(cooldown, Is.GreaterThan(200));
        Assert.That(session.Runtime.TryUseQuickMedicine(out _), Is.False);
        session.Frames(130);
        Assert.That(game.Player.TimersHeld, Is.True);
        Assert.That(MedicineLeft(), Is.EqualTo(buff).Within(.05));
        Assert.That(session.Runtime.QuickMedicineCooldown, Is.EqualTo(cooldown).Within(.05));
        session.Frames(72);
        Assert.That(game.Player.TimersHeld, Is.False, session.Trace());
        Assert.That(MedicineLeft(), Is.InRange(buff - 2.5, buff - 1.5));
        Assert.That(session.Runtime.QuickMedicineCooldown, Is.InRange(cooldown - 2.5, cooldown - 1.5));
        Assert.That(session.Deaths, Is.Empty, session.Trace());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ManualTankMustProvideTheLimitBreak(bool press)
    {
        using var session = new Session(21, delegated: true, manual: true);
        var run = session.Run;
        while (run.JudgmentAt == null && run.Elapsed < 274 && session.Game.Status == SessionStatus.Running) session.Frames(1);
        Assert.That(run.JudgmentAt, Is.Not.Null, session.Trace());
        session.Runtime.ConfigurePlayerAi(false);
        var party = session.Game.World.Party;
        var player = session.Game.Player!;
        var cue = run.JudgmentAt!.Value + TeaP3AlexanderPrimeScenario.FourSecondCue;
        for (var frame = 0; frame < 160 && run.Elapsed < cue && session.Game.Status == SessionStatus.Running; frame++) session.Frames(1);
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(cue), session.Trace());
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
        if (press)
        {
            var handler = new LimitBreakHandler();
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 4240, player.GameObjectId.Id, SourceSequence: 307);
            handler.OnAction(input);
            handler.OnAction(input);
            Assert.That(party.LimitBreak.FilledBars, Is.Zero);
            Assert.That(party.AllMembers().Any(m => m.FindStatus(863, player.GameObjectId) != null), Is.False);
            session.Frames(42);
            Assert.That(party.AllMembers().Count(m => m.FindStatus(863, player.GameObjectId) != null), Is.EqualTo(8));
        }
        session.Frames(220);
        Assert.That(session.Deaths.Any(d => d.ActionId == TeaConstants.ActionId.DivineJudgmentRaidwide), Is.EqualTo(!press), session.Trace());
        Assert.That(run.CanComplete, Is.EqualTo(press), session.Trace());
        if (!press) Assert.That(session.Game.Status, Is.Not.EqualTo(SessionStatus.Succeeded));
    }

    [TestCase(TeaControlDuty.P3Cn, 178, "default")]
    [TestCase(TeaControlDuty.P3Na, 178, "default")]
    [TestCase(TeaControlDuty.P3Cn, 271, "sage")]
    [TestCase(TeaControlDuty.P3Na, 493, "sage")]
    [TestCase(TeaControlDuty.P3Cn, 703, "painter")]
    [TestCase(TeaControlDuty.P3Na, 823, "monk")]
    public void OwnedCombat(string phase, int seed, string group)
    {
        int[]? roster = group switch
        {
            "default" => null,
            "sage" => [32, 37, 33, 40, 22, 30, 31, 27],
            "painter" => [19, 21, 24, 28, 39, 41, 38, 42],
            "monk" => [37, 32, 33, 40, 20, 22, 23, 35],
            _ => throw new ArgumentOutOfRangeException(nameof(group))
        };
        byte job = group switch { "painter" => 42, "monk" => 20, _ => 22 };
        using var session = new Session(job, phase, delegated: true, manual: true, seed: seed, roster: roster);
        var run = session.Run;
        var world = session.Game.World;
        var failures = new Dictionary<string, string>();
        var readings = new List<string>();
        var coverage = new HashSet<PartyRole>();
        var healerDots = new HashSet<uint>();
        var shatters = new List<EnemyDamageConfirmation>();
        var wormhole = new List<(uint Action, PartyRole Role, bool Resisted)>();
        world.EnemyDamageConfirmed += hits =>
        {
            foreach (var hit in hits)
            {
                if (hit.ActionId == TeaConstants.ActionId.Tetrashatter) shatters.Add(hit);
                if (hit.ActionId is TeaConstants.ActionId.AlphaSword or TeaConstants.ActionId.SuperBlasstyChargeP3 &&
                    hit.Target.Actor is ISimPartyMember member)
                    wormhole.Add((hit.ActionId, member.Role, hit.Target.Actor.HasConfirmedKnockbackImmunity));
            }
        };
        for (var tick = 0; tick < 6900 && session.Deaths.Count == 0 && session.Game.Status == SessionStatus.Running; tick++)
        {
            session.Frames(1);
            if (run.Elapsed is >= 198 and < 224 && run.Justice is { Targetable: true } justice && tick % 4 == 0)
                foreach (var hit in session.Runtime.Results)
                    if (hit.ActionId is 16532 or 16540 && hit.TargetEntityId == justice.EntityId &&
                        hit.HealthAfter < hit.HealthBefore && run.LastState?.Objects.CruiseChaser is { Targetable: true })
                        healerDots.Add(hit.ActionId);
            if (run.JudgmentAt is { } snap && run.Elapsed - snap is >= 15.35f and < 15.4f)
            {
                readings.Add("Judgment snapshot " + string.Join("; ", world.Party.ActiveMembers().Select(m =>
                    $"{((ISimPartyMember)m).Role} {m.Health}/{m.MaxHealth}+{m.ConfirmedShieldHp} [{string.Join(',', m.ActiveStatusSnapshot.Select(s => s.StatusId))}]")));
                readings.Add("Final support " + string.Join(' ', session.Runtime.RotationTrace
                    .Where(r => r.Job is 24 or 28 or 40 or 33 && r.At > snap + 24f).Select(r => $"{r.At:F2} {r.Key}")));
            }
            if (run.JudgmentAt is { } start && run.Elapsed - start is >= 15.2f and < 15.46f)
                foreach (var member in world.Party.ActiveMembers().Where(m => m.ActiveStatusSnapshot.Any(s => s.StatusId is 196 or 863 or 864 or 1931)))
                    coverage.Add(((ISimPartyMember)member).Role);
            if (tick % 180 == 0 && run.Elapsed is >= 193 and < 277)
                readings.Add($"{run.Elapsed:F2} Prime={run.Prime?.Health} CC={world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.CruiseChaser)?.Health} " +
                    $"BJ={run.Justice?.Health} HP {string.Join('/', world.Party.AllMembers().Select(a => a.Health))} healer MP " +
                    string.Join('/', world.Party.AllMembers().OfType<SimPartyNpc>().Where(p => p.Role is PartyRole.RegenHealer or PartyRole.ShieldHealer).Select(a => a.Proxy?.Mana)));
            if (tick % 20 == 0)
                foreach (var m in session.Runtime.Capture().jobModels.Where(m => m.faulted))
                    failures.TryAdd(m.job, $"{run.Elapsed:F2} {m.job} {m.failure}");
        }
        var summary = $"P3 t={run.Elapsed:F2} judgment={run.JudgmentAt:F2} LB3={coverage.Count} completed={run.CanComplete} status={session.Game.Status}\n" +
            string.Join(" ", session.Runtime.RotationTrace.GroupBy(r => r.Job).Select(g => $"{g.Key} GCD={g.Count(r => r.Gcd)}"));
        TestContext.Out.WriteLine(summary);
        if (group == "default")
            Assert.That(healerDots, Is.EquivalentTo(new uint[] { 16532, 16540 }), "Both healers should dot Justice while Chaser is still active.");
        var trace = session.Trace() + "\n" + summary + "\n" + string.Join("\n", failures.Values) + "\n" + string.Join("\n", readings) + "\n" +
            string.Join("\n", session.Log.Lines.Where(s => !s.Contains("[Combat]") && !s.Contains("VERB") &&
                (s.Contains("Tank") || s.Contains("failed") || s.Contains("declined") || s.Contains("WARN"))).TakeLast(36));
        Assert.That(failures, Is.Empty, trace);
        Assert.That(session.Deaths, Is.Empty, trace);
        Assert.That(run.AddsDefeated, Is.True, trace);
        Assert.That(shatters, Has.Count.EqualTo(32), trace);
        Assert.That(shatters.GroupBy(h => h.ExecutionId).Select(g => g.Select(h => h.Target.Actor).Distinct().Count()),
            Is.EqualTo(new[] { 8, 8, 8, 8 }), trace);
        Assert.That(shatters.All(h => h.ShieldAbsorbed == 0 && h.HealthAfter < h.HealthBefore && !h.Protected), Is.True, trace);
        if (phase == TeaControlDuty.P3Cn)
        {
            Assert.That(wormhole.Select(h => h.Role), Is.EqualTo(run.LastState!.Numbers), trace);
            Assert.That(wormhole.Select(h => h.Action), Is.EqualTo(Enumerable.Range(1, 8).Select(n => n % 2 == 1
                ? TeaConstants.ActionId.AlphaSword : TeaConstants.ActionId.SuperBlasstyChargeP3)), trace);
            Assert.That(wormhole.Where(h => !h.Resisted), Is.Empty, trace);
        }
        Assert.That(run.JudgmentAt, Is.Not.Null, trace);
        Assert.That(coverage, Has.Count.EqualTo(8), trace);
        Assert.That(run.CanComplete, Is.True, trace);
        Assert.That(session.Game.Status, Is.EqualTo(SessionStatus.Succeeded), trace);
    }
}
