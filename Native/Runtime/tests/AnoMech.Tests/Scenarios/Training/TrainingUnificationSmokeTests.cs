using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class TrainingUnificationSmokeTests
{
    private sealed class RegisteredTraining : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly ClientCombatRuntime Runtime;
        internal readonly CombatJobModelBridge Model;
        internal SimPlayer Player => Game.Player!;
        internal SimEnemy Dummy => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);

        internal RegisteredTraining(uint job)
        {
            Fake.BattleCharas.Player.ClassJob = checked((byte)job);
            Fake.BattleCharas.Player.Level = 100;
            Fake.BattleCharas.Player.MaxHealth = Fake.BattleCharas.Player.Health = 150000;
            Game = new();
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Runtime = new(Game);
            Game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
            Frames(2);
            new TrainingControlDuty(Game).Start("dummies1", 7, _ => { });
            Frames(5);
            Assert.That(Game.PartyCombat, Is.Null);
            Model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Runtime)!;
            Assert.That(Model, Is.Not.Null);
        }

        internal void Frames(int count)
        {
            for (var i = 0; i < count; i++) Fake.Frame(.05f, delta => { Game.Tick(delta); Runtime.Tick(); });
        }

        internal PlayerActionResponseDisposition? Commit(PlayerAction input) =>
            Runtime.Prepare(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit();

        private ushort sequence;
        internal void Press(uint action, SimCharacter target)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action,
                target.GameObjectId.Id, SourceSequence: ++sequence);
            Runtime.ObserveAccepted(input);
            Assert.That(Commit(input), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                $"Action {action} {Model.Failure}");
        }

        public void Dispose()
        {
            Runtime.Dispose();
            Game.Dispose();
        }
    }

    [TestCase(28u, 25865u, 167u, 1.07, 3)]
    [TestCase(33u, 25871u, 7444u, .62, 1)]
    public void HealerWeaveKeepsBothReleasesAndEachTimedImpact(uint job, uint spell, uint ability,
        double abilityDelay, int rounds)
    {
        foreach (var hz in new[] { 20, 60, 100 })
        {
            using var run = new RegisteredTraining(job);
            var dummy = run.Dummy;
            var actors = run.Fake.BattleCharas;
            var runtime = run.Runtime;
            run.Player.SetPosition(Vector3.Zero);
            var frame = 1d / hz;
            double Now() => run.Game.World.Events.Elapsed;
            bool Watched(uint id) => id == spell || id == ability;
            var releases = new List<(uint Id, int Sequence, double At)>();
            var hits = new List<(uint Id, double At)>();
            void Observe()
            {
                foreach (var e in actors.ActionEffects.Where(e => e.Source == run.Player.EntityId &&
                             Watched(e.Effect.ActionId)).Skip(releases.Count))
                    releases.Add((e.Effect.ActionId, e.Effect.SourceSequence, Now()));
                var rows = runtime.Results.Where(r => Watched(r.ActionId) && r.TargetEntityId == dummy.EntityId &&
                    r.State == "applied").ToArray();
                var texts = actors.DirectDamageText.Where(t => Watched(t.Action) && t.Target == dummy.EntityId).ToArray();
                Assert.That(texts.Length, Is.EqualTo(rows.Length), $"{hz} Hz at {Now():F4}");
                while (hits.Count < rows.Length)
                {
                    var row = rows[hits.Count];
                    var text = texts[hits.Count];
                    Assert.That(text.Action, Is.EqualTo(row.ActionId));
                    Assert.That(text.Amount, Is.Positive.And.EqualTo(row.HealthBefore - row.HealthAfter));
                    hits.Add((row.ActionId, Now()));
                }
            }
            void Advance(double seconds)
            {
                for (; seconds > .000001; seconds -= frame)
                {
                    run.Fake.Frame((float)Math.Min(frame, seconds), delta => { run.Game.Tick(delta); runtime.Tick(); });
                    Observe();
                }
            }
            if (job == 28)
            {
                run.Press(17870, dummy);
                Advance(1.1);
                run.Press(166, run.Player);
                Advance(1.6);
            }
            else Advance(.2);
            ushort sequence = 4;
            for (var i = 0; i < rounds; i++)
            {
                runtime.PrepareNativeButton(spell);
                var cast = run.Model.Actions(spell).Single(a => a.ActionId == spell);
                Assert.That(cast.Ready, Is.True, $"{hz} Hz round {i}");
                var application = cast.Availability.GetProperty("timeTillDamageApplication").GetDouble();
                var start = Now();
                var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, spell,
                    dummy.GameObjectId.Id, cast.CastSeconds, sequence++);
                runtime.ObserveAccepted(input);
                Advance(cast.CastSeconds);
                Assert.That(run.Commit(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
                Observe();
                Assert.That(releases, Has.Count.EqualTo(2 * i + 1));
                Assert.That(releases[^1], Is.EqualTo((spell, (int)input.SourceSequence, Now())));
                runtime.PrepareNativeButton(ability);
                var weave = run.Model.Actions(ability).Single(a => a.ActionId == ability);
                var wait = weave.Availability.GetProperty("timeTillAvailable").GetDouble();
                Assert.That(wait, Is.GreaterThan(0).And.LessThan(.5));
                var next = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, ability,
                    job == 28 ? dummy.GameObjectId.Id : run.Player.GameObjectId.Id, SourceSequence: sequence++);
                runtime.ObserveAccepted(next);
                Assert.That(run.Commit(next), Is.EqualTo(PlayerActionResponseDisposition.Owned));
                Observe();
                Assert.That(releases, Has.Count.EqualTo(2 * i + 1));
                Assert.That(hits, Has.Count.EqualTo(2 * i));
                Advance(cast.RecastSeconds - cast.CastSeconds + .02);
                Assert.That(releases, Has.Count.EqualTo(2 * i + 2));
                var released = releases[^1];
                Assert.That((released.Id, released.Sequence), Is.EqualTo((ability, (int)next.SourceSequence)));
                Assert.That(released.At - releases[^2].At, Is.InRange(wait - .001, wait + frame + .001));
                Assert.That(hits[2 * i].Id, Is.EqualTo(spell));
                Assert.That(hits[2 * i].At - start, Is.InRange(application - .001, application + frame + .001));
                if (job == 28) Assert.That(hits, Has.Count.EqualTo(2 * i + 1));
            }
            Advance(1.5);
            Assert.That(releases, Has.Count.EqualTo(2 * rounds));
            Assert.That(hits.Select(h => h.Id), Is.EqualTo(releases.Select(r => r.Id)));
            for (var i = 1; i < hits.Count; i += 2)
                Assert.That(hits[i].At - releases[i].At, Is.InRange(abilityDelay - .001, abilityDelay + frame + .001));
            Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
        }
    }

    [Test]
    public void ScholarCanReleaseEnergyDrainAgainBeforeThePreviousImpact()
    {
        using var run = new RegisteredTraining(28);
        var dummy = run.Dummy;
        var actors = run.Fake.BattleCharas;
        run.Player.SetPosition(Vector3.Zero);
        run.Press(17870, dummy);
        run.Frames(22);
        run.Press(166, run.Player);
        run.Frames(16);
        void Check(int releases, int impacts)
        {
            var sequences = actors.ActionEffects.Where(e => e.Effect.ActionId == 167).Select(e => (int)e.Effect.SourceSequence);
            Assert.That(sequences, Is.EqualTo(Enumerable.Range(3, releases)));
            var hits = run.Runtime.Results.Where(r => r.ActionId == 167 && r.State == "applied").ToArray();
            Assert.That(hits, Has.Length.EqualTo(impacts));
            var texts = actors.DirectDamageText.Where(t => t.Action == 167 && t.Target == dummy.EntityId);
            Assert.That(texts.Select(t => t.Amount), Is.EqualTo(hits.Select(h => h.HealthBefore - h.HealthAfter)));
            Assert.That(hits.All(h => h.HealthBefore > h.HealthAfter), Is.True);
        }
        run.Press(167, dummy);
        Check(1, 0);
        run.Frames(20);
        run.Press(167, dummy);
        Check(2, 0);
        run.Frames(2);
        Check(2, 1);
        run.Frames(18);
        Check(2, 1);
        run.Frames(2);
        Check(2, 2);
        run.Frames(30);
        Check(2, 2);
        Assert.That(run.Model.Resource("AETHERFLOW"), Is.EqualTo(1));
    }

    [TestCase(16498u, 1.15)]
    [TestCase(16500u, 1.15)]
    [TestCase(25788u, 1.03)]
    [TestCase(36979u, .71)]
    public void MachinistAcknowledgesManualAttackBeforeOneTimedHit(uint action, double delay)
    {
        using var run = new RegisteredTraining(31);
        var dummy = run.Dummy;
        run.Player.SetPosition(Vector3.Zero);
        var actors = run.Fake.BattleCharas;
        // A manual request first catches the model up to the current world frame.
        var start = run.Game.World.Events.Elapsed;
        run.Press(action, dummy);
        var release = actors.ActionEffects.Single(e => e.Effect.ActionId == action).Effect;
        Assert.That(release.SourceSequence, Is.EqualTo(1));
        Assert.That(release.AnimationTarget?.Id, Is.EqualTo(dummy.GameObjectId.Id));
        int Texts() => actors.DirectDamageText.Count(d => d.Action == action);
        int Hits() => run.Runtime.Results.Count(r => r.ActionId == action && r.State == "applied");
        Assert.That(Hits(), Is.Zero);
        Assert.That(Texts(), Is.Zero);
        for (int i = 0; i < 30 && Hits() == 0; ++i)
        {
            Assert.That(Texts(), Is.Zero);
            run.Frames(1);
        }
        var elapsed = run.Game.World.Events.Elapsed - start;
        Assert.That(elapsed, Is.InRange(delay - .001, delay + .051), run.Model.Failure);
        var hit = run.Runtime.Results.Single(r => r.ActionId == action && r.State == "applied");
        var text = actors.DirectDamageText.Single(d => d.Action == action);
        Assert.That(text.Target, Is.EqualTo(dummy.EntityId));
        Assert.That(text.Amount, Is.Positive.And.EqualTo(hit.HealthBefore - hit.HealthAfter));
        run.Frames(32);
        Assert.That(Hits(), Is.EqualTo(1));
        Assert.That(Texts(), Is.EqualTo(1));
        Assert.That(actors.ActionEffects.Count(e => e.Effect.ActionId == action), Is.EqualTo(1));
    }

    [Test]
    public void MachinistDismantleCannotArriveInAnotherDamageWindow()
    {
        using var run = new RegisteredTraining(31);
        var enemy = run.Dummy;
        run.Player.SetPosition(Vector3.Zero);
        run.Press(2887, enemy);
        run.Game.World.SetDamageContext("another phase");
        run.Frames(16);
        Assert.That(run.Model.Failure, Is.Null);
        Assert.That(enemy.FindStatus(860, run.Player.GameObjectId), Is.Null);
        Assert.That(run.Model.ConfirmedGrants().Any(g => g.ActionId == 2887), Is.False);
    }

    [Test]
    public void MachinistDismantleAppliesToOneEnemyForTenSeconds()
    {
        using var run = new RegisteredTraining(31);
        var enemy = run.Dummy;
        var player = run.Player;
        // The sheet's -1 is resolved from the selected gun when the action is admitted.
        player.SetPosition(enemy.Position + Vector3.UnitX * 25);
        run.Press(2887, enemy);
        var release = run.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 2887).Effect;
        Assert.That(release.Targets!.Single().Id.Id, Is.EqualTo(enemy.GameObjectId.Id));
        Assert.That(release.Targets!.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.StatusGain(860) }));
        run.Frames(12);
        Assert.That(enemy.FindStatus(860, player.GameObjectId), Is.Null);
        run.Frames(2);
        Assert.That(player.FindStatus(860, player.GameObjectId), Is.Null);
        var status = enemy.FindStatus(860, player.GameObjectId);
        Assert.That(status?.RemainingTime, Is.EqualTo(9.92).Within(.06), run.Model.Failure);
        Assert.That(((ICombatStatusReadback)enemy.Proxy!).ReadCombatStatuses()!
            .Count(s => s.StatusId == 860 && s.SourceEntityId == player.EntityId), Is.EqualTo(1));
        var grant = run.Model.ConfirmedGrants().Single(g => g.ActionId == 2887);
        Assert.That(grant.Scope, Is.EqualTo("enemy"));
        Assert.That(grant.Recipients.Single().EntityId, Is.EqualTo(enemy.EntityId));
        foreach (var kind in new[] { DamageKind.Physical, DamageKind.Magic })
        {
            uint Roll(IEnumerable<ushort> statuses) => IncomingDamage.Taken(player, new(10000, 10000, 10000, 10000),
                kind, new Rng(31), false, statuses, includeShields: false);
            var bare = Roll([]);
            var marks = enemy.ActiveStatusSnapshot.Select(s => s.StatusId);
            Assert.That(Roll(marks), Is.EqualTo(bare * .90).Within(1));
            Assert.That(Roll(marks.Append((ushort)860)), Is.EqualTo(Roll(marks)));
            Assert.That(Roll(marks.Append((ushort)1193)), Is.EqualTo(bare * .81).Within(1));
        }
        run.Frames(197);
        Assert.That(enemy.FindStatus(860, player.GameObjectId), Is.Not.Null);
        run.Frames(3);
        Assert.That(enemy.FindStatus(860, player.GameObjectId), Is.Null);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 2887 && r.AppliedDelta > 0), Is.False);
        Assert.That(run.Model.SelectManualAction(2887), Is.Null);
    }

    [Test]
    public void MachinistWildfireQueuesOnHyperchargeAndExplodesOnceOnTheDummy()
    {
        using var run = new RegisteredTraining(31);
        var dummy = run.Dummy;
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        run.Press(7411, dummy);
        run.Frames(32);
        run.Press(7414, player);
        run.Frames(16);
        run.Press(17209, player);
        run.Frames(2);
        Assert.That(run.Model.Actions(2878).Single().Availability.GetProperty("timeTillAvailable").GetDouble(),
            Is.GreaterThan(.5));
        run.Press(2878, dummy);
        Assert.That(dummy.FindStatus(861, player.GameObjectId), Is.Null);
        run.Frames(16);
        Assert.That(player.FindStatus(1946, player.GameObjectId), Is.Not.Null, run.Model.Failure);
        Assert.That(dummy.FindStatus(861, player.GameObjectId), Is.Not.Null);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 2878 && r.State == "applied"), Is.False);
        run.Frames(16);
        run.Press(36978, dummy);
        run.Frames(210);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
        Assert.That(dummy.FindStatus(861, player.GameObjectId), Is.Null);
        Assert.That(player.FindStatus(1946, player.GameObjectId), Is.Null);
        var release = run.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 2878).Effect;
        Assert.That(release.SourceSequence, Is.EqualTo(4));
        Assert.That(release.Targets!.Single().Id.Id, Is.EqualTo(dummy.GameObjectId.Id));
        Assert.That(release.Targets!.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.StatusGain(861) }));
        Assert.That(run.Runtime.Results.Single(r => r.ActionId == 2878 && r.State == "applied").AppliedDelta, Is.Positive);
        Assert.That(run.Fake.Timeline.Rows.Count(r => r["actor"] == dummy.EntityId.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(11588)), Is.EqualTo(1));
    }

    [TestCase("turn")]
    [TestCase("move-before-first-tick")]
    [TestCase("other-action")]
    [TestCase("expire")]
    public void MachinistFlamethrowerHasOneReleaseAndNoLingeringStatus(string stop)
    {
        using var run = new RegisteredTraining(31);
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        run.Press(7418, player);
        run.Frames(stop == "move-before-first-tick" ? 3 : 60);
        if (stop != "move-before-first-tick")
            Assert.That(player.FindStatus(1205, player.GameObjectId), Is.Not.Null);
        switch (stop)
        {
            case "turn": player.SetRotation(player.Proxy!.Rotation + 1); break;
            case "move-before-first-tick": player.SetPosition(Vector3.UnitX); break;
            case "other-action": run.Press(7411, run.Dummy); break;
            case "expire": run.Frames(162); break;
        }
        run.Frames(25);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
        Assert.That(run.Model.Resource("FLAMETHROWER"), Is.Zero);
        Assert.That(player.FindStatus(1205, player.GameObjectId), Is.Null);
        Assert.That(run.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7418), Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MachinistOverdriveClosesOnManualOrNaturalFinishAndEndsTheSummon(bool manual)
    {
        using var run = new RegisteredTraining(31);
        run.Player.SetPosition(Vector3.Zero);
        foreach (var id in new uint[] { 16500, 25788, 7411, 7412, 7413 })
        {
            run.Press(id, run.Dummy);
            run.Frames(60);
        }
        run.Press(16501, run.Player);
        run.Frames(180);
        var pet = run.Model.Summons.Single();
        Assert.That(run.Model.LocalCommandPet, Is.EqualTo(pet));
        Assert.That(run.Model.SelectManualAction(16502)?.Ready, Is.True);
        if (manual) run.Press(16502, run.Player);
        else run.Frames(92);
        Assert.That(run.Model.LocalCommandPet, Is.Null);
        Assert.That(run.Model.Summons.Single().Pawn, Is.EqualTo(pet.Pawn));
        Assert.That(run.Model.SelectManualAction(16502), Is.Null);
        run.Frames(240);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
        Assert.That(run.Runtime.Results.Where(r => r.FormulaRevision == CombatPetSettlement.Revision)
            .Select(r => r.ActionId), Is.EqualTo(manual ? new uint[] { 17206, 16504, 16503, 25787 }
                : new uint[] { 17206, 16504, 16504, 16504, 16503, 25787 }));
        Assert.That(run.Model.Summons, Is.Empty);
        Assert.That(run.Model.LocalCommandPet, Is.Null);
    }

    [Test]
    public void QueuedLeyLinesKeepsTheConfirmedPointWhileThePlayerWalks()
    {
        using var run = new RegisteredTraining(25);
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        var addle = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 7560, run.Dummy.GameObjectId.Id, SourceSequence: 1);
        run.Runtime.ObserveAccepted(addle);
        Assert.That(run.Commit(addle), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        run.Frames(6);
        var point = player.Proxy!.Position;
        var field = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3573, CombatDsrLeyLinesRules.GroundTarget,
            SourceSequence: 2, GroundPosition: point);
        run.Fake.PlayerInput.AcceptedGroundAction = (2, 3573, point);
        Assert.That(run.Model.Actions(3573).Any(a => a.Ready), Is.False, "Press during animation lock.");
        run.Runtime.ObserveAccepted(field);
        Assert.That(run.Commit(field), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        player.SetPosition(Vector3.UnitX * 8);
        run.Frames(26);
        Assert.That(player.FindStatus(737, player.GameObjectId), Is.Not.Null, run.Model.Failure);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Null);
        player.SetPosition(Vector3.Zero);
        run.Frames(8);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        Assert.That(run.Fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId &&
            e.Effect.ActionId == 3573 && e.Effect.SourceSequence == 2), Is.EqualTo(1));
    }

    [TestCase("interrupt")]
    [TestCase("new-window")]
    [TestCase("release")]
    public void ManualMovementWaitsForItsOwnRelease(string completion)
    {
        using var run = new RegisteredTraining(24);
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        var dash = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 37008, player.GameObjectId.Id, SourceSequence: 1);
        run.Runtime.ObserveAccepted(dash);
        Assert.That(player.IsForcedMoving, Is.False, "Admission must not start movement.");
        if (completion == "interrupt") run.Runtime.ObserveInterrupted(dash with { Step = PlayerActionStep.Interrupted });
        if (completion == "new-window") run.Game.World.SetDamageContext("another phase");
        Assert.That(run.Commit(dash), Is.EqualTo(completion == "release" ?
            PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain));
        run.Frames(18);
        Assert.That(player.Position.Length(), Is.EqualTo(completion == "release" ? 15 : 0).Within(.01f));
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [Test]
    public void InterruptedCastCannotReleaseFromAnEnginePrediction()
    {
        using var run = new RegisteredTraining(25);
        var spell = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, run.Dummy.GameObjectId.Id,
            2.5f, SourceSequence: 1);
        run.Runtime.ObserveAccepted(spell);
        run.Frames(50);
        Assert.That(run.Model.AwaitingInputResponse, Is.True);
        run.Runtime.ObserveInterrupted(spell with { Step = PlayerActionStep.Interrupted });
        Assert.That(run.Commit(spell), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        run.Frames(32);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 152 && r.AppliedDelta > 0), Is.False);
        Assert.That(run.Fake.BattleCharas.ActionEffects.Any(e => e.Source == run.Player.EntityId &&
            e.Effect.ActionId == 152 && e.Effect.SourceSequence == 1), Is.False);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [Test]
    public void CastCannotHitTheNextDamageWindow()
    {
        using var run = new RegisteredTraining(25);
        var spell = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, run.Dummy.GameObjectId.Id, 2.5f, SourceSequence: 1);
        run.Runtime.ObserveAccepted(spell);
        run.Frames(50);
        run.Game.World.SetDamageContext("next pull");
        Assert.That(run.Commit(spell), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        run.Frames(32);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 152 && r.AppliedDelta > 0), Is.False);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [TestCase(25u, TestName = "RegisteredDummyPlacesRetracesAndReturnsToLeyLines")]
    [TestCase(27u, TestName = "RegisteredDummyAcceptsTheExistingCarbuncleForSolarBahamut")]
    [TestCase(24u, 7432u, (ushort)1218, TestName = "RegisteredDummyConfirmsDivineBenisonOnce")]
    [TestCase(19u, 36920u, (ushort)3830, TestName = "RegisteredDummyConfirmsGuardianOnce")]
    [TestCase(19u, 3540u, (ushort)1362, TestName = "RegisteredDummyConfirmsDivineVeilOnce")]
    [TestCase(25u, 7560u, (ushort)1203, TestName = "RegisteredDummyConfirmsAddleOnce")]
    public void RegisteredDummyExecutesTheSelectedJob(uint job, uint support = 0, ushort status = 0)
    {
        using var run = new RegisteredTraining(job);
        var (fake, game, runtime, player, model) = (run.Fake, run.Game, run.Runtime, run.Player, run.Model);
        void Frames(int count) => run.Frames(count);
        ushort sequence = 0;
        PlayerAction Press(uint action, ulong target, Vector3? point = null)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, target,
                SourceSequence: ++sequence, GroundPosition: point);
            if (point.HasValue) fake.PlayerInput.AcceptedGroundAction = (sequence, action, point.Value);
            Assert.That(runtime.OwnsAction(input), Is.True, $"Button {action}");
            runtime.ObserveAccepted(input);
            Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                $"Button {action} {model.Failure} {model.SummonReason}");
            return input;
        }

        if (support != 0)
        {
            SimCharacter target = support == 7560
                ? game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable) : player;
            var released = Press(support, target.GameObjectId.Id);
            Frames(20);
            Assert.That(model.Faulted, Is.False, model.Failure);
            var confirmed = target.FindStatus(status, player.GameObjectId);
            Assert.That(confirmed, Is.Not.Null, $"Missing status {status} after {support}");
            var shield = target.ConfirmedShieldHp;
            if (target == player) Assert.That(shield, Is.Positive);
            var revision = confirmed!.Revision;
            Assert.That(runtime.Prepare(released)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Frames(20);
            Assert.That(target.FindStatus(status, player.GameObjectId)?.Revision, Is.EqualTo(revision));
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shield));
            return;
        }

        if (job == 27)
        {
            var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            var real = game.World.SpawnEnemy(new EnemySpawnConfig(13498, Level: 100, EnemyList: EnemyListMode.Never,
                IsHostile: false, ModelCharaId: 411, PetOwnership: new(player.EntityId, 23)))!;
            var pet = fake.BattleCharas.ReadOwnedPets(player.EntityId)!.Single();
            fake.BattleCharas.PetContext = new(player.EntityId, pet, true, pet.EntityId, 23, 2, 5, "inn");
            Press(36992, dummy.GameObjectId.Id);
            Frames(100);
            var demi = model.Summons.Single();
            Assert.That(demi.PetRow, Is.EqualTo(46));
            Assert.That(demi.Pawn!.EntityId, Is.Not.EqualTo(real.EntityId));
            Assert.That(runtime.Results.Any(hit => hit.ActionId == 36993 && hit.NativeEmitterEntityId == demi.Pawn.EntityId &&
                hit.TargetEntityId == dummy.EntityId && hit.AppliedDelta > 0), Is.True, model.SummonReason);
            Frames(260);
            Assert.That(real.Proxy!.Exists, Is.True);
            Assert.That(fake.BattleCharas.ReadOwnedPets(player.EntityId), Is.EqualTo(new[] { pet }));
            return;
        }

        player.SetPosition(Vector3.Zero);
        Press(3573, CombatDsrLeyLinesRules.GroundTarget, player.Proxy!.Position);
        Frames(24);
        Assert.That(player.FindStatus(737, player.GameObjectId), Is.Not.Null);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        var moved = new Vector3(8, 0, 0);
        player.SetPosition(moved);
        Frames(8);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Null);
        Press(36988, CombatDsrLeyLinesRules.GroundTarget, player.Proxy.Position);
        Frames(24);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        player.SetPosition(Vector3.Zero);
        Frames(8);
        Press(7419, player.GameObjectId.Id);
        Frames(18);
        Assert.That(Vector3.Distance(player.Position, moved), Is.LessThan(.01f));
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
    }

    [Test]
    public unsafe void DefaultLv100TrainingUsesTheSelectedProfileModel()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 25;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        void Frames(int count) { for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick); }
        Frames(2);
        new TrainingControlDuty(game).Start("dummies1", 7, _ => { });
        Frames(2);
        Assert.That(game.PartyCombat, Is.Null, "Training must not create the second CombatParty100 owner.");
        Assert.That(game.ActiveScenario, Is.InstanceOf<TrainingScenario>());
        Assert.That(game.ActiveScenario, Is.Not.InstanceOf<ICombatEncounter100>());
        FieldInfo Field(string name) => typeof(ClientCombatRuntime).GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        runtime.Tick();
        var model = (CombatJobModelBridge?)Field("playerModel").GetValue(runtime);
        Assert.That(model, Is.Not.Null, "The registered training entry must bind its own model.");
        var player = game.Player!;
        player.SetPosition(Vector3.Zero);
        var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
        var gear = CombatGear100.Find(25, 100)!;
        Assert.That(model!.LocalGaugeProfile, Is.EqualTo(CombatJobActionPolicy.Level100GaugeProfile("BLM")));
        Assert.That(model.LocalGaugeProfile, Is.Not.Null);
        var buffer = new JobGaugeManager();
        SourceJobGaugeMirror.Project(&buffer, 25, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
        var (bindings, warnings) = SourceRecastMirror.Bind(model.Actions(),
            id => id == 152 ? new NativeRecastGroups(57, -1, 1, 1) : null, party100: true);
        var recasts = SourceRecastMirror.Project(25, model.Snapshot, bindings, new RecastDetail[80], warnings, party100: true);
        Assert.That(recasts.Mapped, Does.Contain(57));
        Assert.That(model.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level100));
        Assert.That(runtime.directHitsEnabledOrFalseForSmoke(), Is.True);
        var captured = runtime.Capture();
        Assert.That(captured.level, Is.EqualTo(100));
        Assert.That(captured.weaponDamage, Is.EqualTo(146));
        Assert.That(captured.state, Is.EqualTo("active"));
        var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, dummy.GameObjectId.Id,
            2.5f, SourceSequence: 1);
        Assert.That(runtime.OwnsAction(input), Is.True);
        Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True);
        model.Advance(2.5);
        var released = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
        Assert.That(runtime.CompletePlayerModelInput(released, () => { }),
            Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
        model.Advance(3.0);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(runtime.Results.Any(r => r.ActionId == 152 && r.State == "applied" && r.AppliedDelta > 0), Is.True);
        Assert.That(model.TryUseMedicineItem(gear.MedicineItem + 1), Is.False,
            "A potion belonging to another job must not enter the local model.");
        Assert.That(model.TryUseMedicineItem(gear.MedicineItem), Is.True, model.Failure);
        model.Advance(1.0);
        Assert.That(model.Resource("TINCTURE"), Is.GreaterThan(0),
            "A local manual potion press must grant the model's tincture resource.");
    }
}

internal static class TrainingUnificationSmokeProbe
{
    public static bool directHitsEnabledOrFalseForSmoke(this ClientCombatRuntime runtime) =>
        (bool)(typeof(ClientCombatRuntime).GetField("directHitsEnabled", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(runtime) ?? false);
}
