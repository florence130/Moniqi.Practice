using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrRescueShockwaveTests
{
    [TestCase(false)] [TestCase(true)]
    public void PulsesContinueUntilTheExistingPureHeartEndWithLivingPartyAndAlly(bool limitBreak)
    {
        var encounter = NewEncounter();
        while (encounter.Time < 26.5f) encounter.Advance(.025f);
        if (limitBreak) encounter.TankLimitBreak(0);
        encounter.Party[7].Alive = false;
        while (encounter.Time < 56) encounter.Advance(.025f);
        var pulses = Pulses(encounter);
        Assert.That(pulses, Has.Length.EqualTo(27));
        Assert.That(pulses[0].At, Is.EqualTo(26.6f).Within(.05f));
        Assert.That(pulses[^1].At, Is.EqualTo(55.2f).Within(.05f));
        Assert.That(pulses.All(cue => cue.At < 55.3f && cue.ActorKey == "Spear" && cue.SourceActorOID == 0x2E22), Is.True);
        Assert.That(pulses.All(cue => cue.ResolvedHitSlots.SequenceEqual(Enumerable.Range(0, 7)) &&
            cue.ResolvedActorKeys.SequenceEqual(new[] { "Haurchefant" })), Is.True);
        Assert.That(pulses.Count(cue => cue.ActionId == 25368), Is.EqualTo(limitBreak ? 8 : 0));
        Assert.That(encounter.HaurchefantHP, Is.EqualTo(100));
    }

    [TestCase("death")] [TestCase("jump")] [TestCase("retry")] [TestCase("spear-death")]
    public void LaterPulsesCannotSurviveTheirEncounterOrActors(string operation)
    {
        var encounter = NewEncounter();
        while (encounter.Time < 30) encounter.Advance(.025f);
        var count = Pulses(encounter).Length;
        if (operation == "death") encounter.ObserveBossHealth("Haurchefant", 0, 100);
        else if (operation == "spear-death") encounter.FindActor("Spear").HP = 0;
        else if (operation == "jump") encounter.SelectPhase(Rules.Phase.P3Nidhogg);
        else encounter.Retry();
        encounter.SetPaused(false);
        for (var i = 0; i < 200; i++) encounter.Advance(.025f);
        Assert.That(Pulses(encounter), Has.Length.EqualTo(operation is "jump" or "retry" ? 0 : count));
    }

    [TestCase("complete")] [TestCase("jump")] [TestCase("ally-death")] [TestCase("party-death")]
    public void NativeReleasesUseTheOwnedSpearAndActualNonPartyAllyOnceOrCancelOnJump(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Rescue, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        var ally = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333D);
        var spear = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x2E22);
        var initialAllyHealth = ally.Health;
        Assert.That(ally.SpawnConfig.IsHostile, Is.False);
        Assert.That(game.World.Party.AllMembers(), Does.Not.Contain(ally));
        AdvanceTo(26.5f);
        scenario.Encounter.TankLimitBreak(0);
        AdvanceTo(30.5f);
        var before = Releases().Length;
        if (operation == "jump")
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            for (var frame = 0; frame < 240; frame++) Frame();
            Assert.That(Releases(), Has.Length.EqualTo(before));
            Assert.That(ally.IsActive || spear.IsActive, Is.False);
            return;
        }
        if (operation == "ally-death")
        {
            ally.ApplyDamage(ally.Health, 26971, "rescue pulse source lifetime");
            AdvanceTo(40);
            Assert.That(ally.Dead, Is.True);
            Assert.That(Releases(), Has.Length.EqualTo(before));
            return;
        }
        var deadMember = game.World.Party.Get(7)!;
        if (operation == "party-death")
        {
            ((SimPartyNpc)deadMember).OnKilled(false);
        }
        AdvanceTo(56);
        var releases = Releases();
        var expected = game.World.Party.AllMembers().Where(actor => !actor.Dead).Select(actor => actor.EntityId.ToString("X8"))
            .Append(ally.EntityId.ToString("X8")).ToArray();
        Assert.That(releases, Has.Length.EqualTo(27));
        Assert.That(releases.Count(row => row["id"] == "25368"), Is.EqualTo(8));
        Assert.That(releases.All(row => row["actor"] == spear.EntityId.ToString("X8")), Is.True);
        foreach (var release in operation == "party-death" ? releases.Skip(before) : releases)
            Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(expected));
        if (operation == "party-death") Assert.That(deadMember.Dead, Is.True);
        Assert.That(ally.Health, Is.EqualTo(initialAllyHealth), "Uncalibrated rescue damage must not be invented by visual hits.");
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x2E22), Is.EqualTo(1));

        Dictionary<string, string>[] Releases() => fake.Timeline.Rows.Where(row => row["kind"] == "ability" &&
            row["id"] is "25315" or "25368").ToArray();
        void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 2500 && scenario.Encounter.Time < at; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at), "The source encounter must still advance at normal speed.");
        }
    }

    private static Rules.DsrEncounter NewEncounter()
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false,
            EnableNominalAutoAttacks = false, EnableNominalRescueDamage = false };
        encounter.SelectPhase(Rules.Phase.P4Rescue); encounter.SetPaused(false);
        return encounter;
    }

    private static Rules.Cue[] Pulses(Rules.DsrEncounter encounter)
        => encounter.Cues.Where(cue => cue.Kind == "Resolve" && cue.ActionId is 25315 or 25368).ToArray();
}
