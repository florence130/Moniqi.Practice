using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Top;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class PracticeScholarFairyTests
{
    private const string Eden = nameof(FruEncounterScenario) + ".P4";
    private const string Dsr = nameof(DragonsongP3DiveFromGraceScenario);

    private sealed class Opening : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly ClientCombatRuntime Runtime;
        private readonly Action<double>? advancePreset;
        private ushort sequence;
        internal CombatJobModelBridge Model => Game.PartyCombat?.ExistingPlayerModel(Game.Player!) ?? Runtime.RoomPlayerModel!;

        internal Opening(string phase, byte job = 28)
        {
            var native = Fake.BattleCharas.Player;
            native.ClassJob = job;
            native.Level = phase.StartsWith("Fru") ? (byte)100 : phase.StartsWith("Tea") ? (byte)80 : (byte)90;
            native.Health = native.MaxHealth = 150000;
            native.Mana = native.MaxMana = 10000;
            Game = new() { ManualPulls = true };
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Runtime = new(Game);
            IControlDuty duty = phase.StartsWith("Fru") ? new FruControlDuty(Game, developmentEntry: true) :
                phase.StartsWith("Top") ? new TopControlDuty(Game, TopRun.BeetleHealth) :
                phase.StartsWith("Tea") ? new TeaControlDuty(Game) : new DragonsongControlDuty(Game, null);
            duty.Enter(phase, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Wait(.2);
            duty.Start(phase, 1234, result => Assert.That(result.Succeeded, Is.True, result.Message));
            Wait(.3);
            // The fake client cannot confirm a native DSR equipment override.
            if (duty is DragonsongControlDuty)
                CombatAllJobsManualInputTests.BindPreset(Runtime, Game.Player!, job, out advancePreset);
            Wait(.15);
            Assert.That(Model, Is.Not.Null);
            Assert.That(Game.ActiveScenario, Is.Null);
        }

        internal void Wait(double seconds)
        {
            for (; seconds > .00001; seconds -= .05)
                Fake.Frame((float)Math.Min(seconds, .05), dt =>
                {
                    Game.Tick(dt);
                    if (advancePreset == null) Runtime.Tick();
                    else if (Game.ActiveScenario != null) advancePreset(Game.Events.Elapsed);
                });
        }

        internal PlayerAction Press(uint button)
        {
            var skill = Model.SelectManualAction(button, allowQueue: false);
            Assert.That(skill, Is.Not.Null, $"Unavailable {button} {Model.Failure}");
            var target = Game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsOpeningTarget && e.Targetable);
            var input = new PlayerAction(skill!.CastSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, button, target?.GameObjectId.Id ?? Game.Player!.GameObjectId.Id, skill.CastSeconds, ++sequence);
            Assert.That(Runtime.OwnsAction(input), Is.True);
            Runtime.ObserveAccepted(input);
            return input;
        }

        internal void Release(PlayerAction cast)
        {
            var release = cast with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            Fake.UserActions.Act(release);
            Assert.That(Runtime.Prepare(release)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                () => $"Action {cast.ActionId} {Model.Failure} {Model.UnsupportedActionReason}");
        }

        internal void Countdown() => Assert.That(Game.BeginCountdown(error => Assert.That(error, Is.Null), 5), Is.True);
        public void Dispose() { Game.Dispose(); Runtime.Dispose(); }
    }

    [TestCase(nameof(DragonsongRun))]
    [TestCase(Dsr)]
    [TestCase(TopControlDuty.Intermission)]
    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(TeaControlDuty.P3Cn)]
    [TestCase(nameof(FruEncounterScenario))]
    [TestCase(Eden)]
    public void SeatedScholarKeepsOneReleasedFairyThroughPull(string phase)
    {
        using var s = new Opening(phase);
        var model = s.Model;
        var player = s.Game.Player!;
        if (phase == TopControlDuty.Intermission)
        {
            Assert.That(s.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsOpeningTarget && e.IsActive), Is.False);
            Assert.That(s.Game.PullOnAttack(player.GameObjectId.Id), Is.False);
        }
        var interrupted = s.Press(17215);
        s.Wait(.25);
        s.Runtime.ObserveInterrupted(interrupted with { Step = PlayerActionStep.Interrupted });
        s.Wait(3);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(player.EntityId), Is.Empty);
        var cast = s.Press(17215);
        s.Wait(cast.CastSeconds + .05);
        s.Release(cast);
        s.Wait(.4);
        var pet = model.Summons.Single();
        Assert.That(pet.State, Is.EqualTo("ready"), pet.Reason);
        Assert.That(s.Game.ActiveScenario, Is.Null);
        Assert.That(s.Game.Events.Elapsed, Is.Zero);
        s.Countdown();
        s.Wait(5.5);
        Assert.That(s.Game.ActiveScenario, Is.Not.Null);
        if (phase == TopControlDuty.Intermission)
        {
            Assert.That(((TopRun)s.Game.ActiveScenario!).Intermission, Is.Not.Null);
            Assert.That(s.Game.World.Children.OfType<SimEnemy>().Any(CombatAttackTarget.Available), Is.False);
        }
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("MONIQI_PERSISTENT_EOS"), Is.EqualTo(1));
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
        Assert.That(model.Summons.Single().Pawn, Is.EqualTo(pet.Pawn));
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(player.EntityId), Has.Count.EqualTo(1));
        Assert.That(s.Fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId && e.Effect.ActionId == 17215), Is.EqualTo(1));
        Assert.That(s.Game.ReturnToLocalOpening(), Is.True);
        s.Wait(.3);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(player.EntityId), Is.Empty);
        Assert.That(s.Model, Is.Not.SameAs(model));
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void CastCanFinishAfterHandoffAndResetRetiresThePreparedPet(string phase)
    {
        using var s = new Opening(phase);
        var model = s.Model;
        var scripted = s.Game.Opening!.Parameters.Scenario.IncludesPullCountdown;
        if (!scripted) { s.Countdown(); s.Wait(4.5); }
        var cast = s.Press(17215);
        if (scripted) s.Countdown();
        s.Wait(cast.CastSeconds + .05);
        Assert.That(s.Game.ActiveScenario, Is.Not.Null);
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(model.Summons, Is.Empty);
        s.Release(cast);
        s.Wait(.4);
        Assert.That(model.Summons.Single().State, Is.EqualTo("ready"));
        Assert.That(s.Game.ReturnToLocalOpening(), Is.True);
        s.Wait(.4);
        var fresh = s.Press(17215);
        s.Wait(fresh.CastSeconds + .05);
        s.Release(fresh);
        s.Wait(.3);
        Assert.That(s.Model.Summons.Single().State, Is.EqualTo("ready"));
        s.Game.Reset();
        s.Wait(.3);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(s.Game.Player!.EntityId), Is.Empty);
        Assert.That(s.Runtime.OwnsJobState, Is.False);
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void AnUnfinishedCastAtZeroStillNeedsItsOwnRelease(string phase)
    {
        using var s = new Opening(phase);
        var model = s.Model;
        s.Countdown();
        s.Wait(4.5);
        Assert.That(s.Game.CountingDown, Is.True);
        var cast = s.Press(17215);
        s.Wait(cast.CastSeconds + .05);
        Assert.That(s.Game.CountingDown, Is.False);
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(model.Summons, Is.Empty);
        s.Release(cast);
        s.Wait(.4);
        Assert.That(model.Summons.Single().State, Is.EqualTo("ready"));
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void WaitingRunsDownStatusesAndLeavingRetiresThePet(string phase)
    {
        using var s = new Opening(phase);
        var model = s.Model;
        s.Release(s.Press(16542));
        s.Wait(.95);
        var before = model.SingleUseCooldown(16542)!.Value.Ready;
        Assert.That(model.Resource("RECITATION"), Is.EqualTo(1));
        s.Wait(16);
        Assert.That(model.Resource("RECITATION"), Is.Zero);
        Assert.That(model.SingleUseCooldown(16542)!.Value.Ready, Is.EqualTo(before - 16).Within(.12));
        Assert.That(s.Game.Events.Elapsed, Is.Zero);
        var owner = s.Game.Player!.EntityId;
        var cast = s.Press(17215);
        s.Wait(cast.CastSeconds + .05);
        s.Release(cast);
        s.Wait(.4);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(owner), Has.Count.EqualTo(1));
        s.Game.Leave();
        s.Wait(.3);
        Assert.That(s.Runtime.OwnsJobState, Is.False);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(owner), Is.Empty);
        Assert.That(s.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void RecitationAndItsRemainingCooldownCrossZeroOnce(string phase)
    {
        using var s = new Opening(phase);
        var model = s.Model;
        s.Release(s.Press(16542));
        s.Wait(1);
        Assert.That(model.Resource("RECITATION"), Is.EqualTo(1));
        var cooldown = model.SingleUseCooldown(16542)!.Value.Ready;
        Assert.That(cooldown, Is.GreaterThan(10));
        s.Countdown();
        s.Wait(5.3);
        Assert.That(s.Game.CountingDown, Is.False);
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(s.Model.Resource("RECITATION"), Is.EqualTo(1));
        Assert.That(s.Model.SingleUseCooldown(16542)!.Value.Ready, Is.EqualTo(cooldown - 5.3).Within(.15));
        Assert.That(s.Fake.UserActions.PrepareScenarioStarts, Is.EqualTo(1));
        Assert.That(s.Fake.UserActions.PreservedScenarioStarts, Is.EqualTo(1));
        Assert.That(s.Game.ReturnToLocalOpening(), Is.True);
        s.Wait(.3);
        Assert.That(s.Model.Resource("RECITATION"), Is.Zero);
        Assert.That(s.Model.SingleUseCooldown(16542)!.Value.Ready, Is.Zero);
    }

    [TestCase(TeaControlDuty.P3Cn)]
    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void SummonerKeepsCarbuncleFromTheWaitingArea(string phase)
    {
        using var s = new Opening(phase, 27);
        var model = s.Model;
        var summon = s.Press(25798);
        s.Wait(summon.CastSeconds + .05);
        s.Release(summon);
        s.Wait(.4);
        var pet = model.Summons.Single();
        Assert.That(pet.State, Is.EqualTo("ready"), pet.Reason);
        Assert.That(pet.PetRow, Is.EqualTo(23));
        s.Countdown();
        s.Wait(5.3);
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(model.Summons.Single().Pawn, Is.EqualTo(pet.Pawn));
        Assert.That(model.MissingPersistentPetSpell(), Is.Null);
        Assert.That(s.Fake.BattleCharas.ReadOwnedPets(s.Game.Player!.EntityId), Has.Count.EqualTo(1));
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void StandardStepProgressSurvivesThePull(string phase)
    {
        using var s = new Opening(phase, 38);
        s.Release(s.Press(15997));
        s.Wait(1.6);
        s.Release(s.Press(15999));
        s.Wait(1.1);
        Assert.That(s.Model.Resource("STANDARD_DANCE"), Is.EqualTo(1));
        s.Countdown();
        s.Wait(5.3);
        Assert.That(s.Model.Resource("STANDARD_DANCE"), Is.EqualTo(1));
        s.Release(s.Press(16000));
        s.Wait(1.1);
        Assert.That(s.Model.Resource("STANDARD_DANCE"), Is.EqualTo(2));
    }

    [TestCase(TopControlDuty.HelloWorld)]
    [TestCase(Eden)]
    public void VercureEarnsDualcastDuringCountdown(string phase)
    {
        using var s = new Opening(phase, 35);
        var model = s.Model;
        s.Countdown();
        s.Wait(1);
        var cast = s.Press(7514);
        s.Wait(cast.CastSeconds + .05);
        s.Release(cast);
        s.Wait(.3);
        Assert.That(model.Resource("DUALCAST"), Is.EqualTo(1));
        s.Wait(3.9 - cast.CastSeconds);
        Assert.That(s.Game.CountingDown, Is.False);
        Assert.That(s.Model, Is.SameAs(model));
        Assert.That(s.Model.Resource("DUALCAST"), Is.EqualTo(1));
        Assert.That(s.Game.Player!.FindStatus(1249, s.Game.Player.GameObjectId), Is.Not.Null);
    }
}
