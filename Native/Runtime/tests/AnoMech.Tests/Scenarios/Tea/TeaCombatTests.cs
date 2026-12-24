using AnoMech.Control;
using AnoMech.Core.Combat;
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
            int seed = 178, int[]? roster = null)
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
    public void EmptyPhaseIsAnEntranceOnly(string phase)
    {
        using var session = new Session(22, phase);
        session.Frames(240);
        Assert.That(session.Duty.CurrentPhaseId, Is.EqualTo(phase));
        Assert.That(session.Game.Status, Is.EqualTo(SessionStatus.Running));
        Assert.That(session.Game.ActiveScenario!.AiStrats, Is.Empty);
        Assert.That(session.Game.ActiveScenario, Is.Not.InstanceOf<ICombatEncounter90>());
        Assert.That(session.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
        Assert.That(session.Runtime.RoomPlayerModel, Is.Null);
        Assert.That(session.Duty.Describe().phases.Single(p => p.id == phase).strategy, Is.Null.Or.Empty);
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
        Assert.That(session.Game.World.Numbers, Is.Not.InstanceOf<TeaEncounterNumbers>());
        Assert.That(session.Runtime.RoomPlayerModel, Is.Null);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(session.Runtime.OwnsJobState, Is.False);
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
        Assert.That(run.JudgmentAt, Is.Not.Null, trace);
        Assert.That(coverage, Has.Count.EqualTo(8), trace);
        Assert.That(run.CanComplete, Is.True, trace);
        Assert.That(session.Game.Status, Is.EqualTo(SessionStatus.Succeeded), trace);
    }
}
