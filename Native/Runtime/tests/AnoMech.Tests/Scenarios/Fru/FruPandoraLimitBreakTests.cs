using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruPandoraLimitBreakTests
{
    private sealed class SamuraiParty : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = FruRecordedParty.Create().Roster(playerJob).ToArray();
            slots[(int)PartyRole.MeleeDpsA] = new BotSlot(FruRecordedParty.RecordedMember(34));
            return slots;
        }
    }

    [Test]
    public void OnlyTheFinalMeleeRequestMovesToTheRefillWindow()
    {
        var profile = FruPartyProfile.Instance;
        var plan = profile.Inputs(EdenPhase.Pandora);
        var melee = plan.Single(r => r.Action == 4243);
        Assert.That(melee.Seat, Is.EqualTo(PartyRole.MeleeDpsA));
        Assert.That(melee.Target, Is.EqualTo((int)EdenActor.Pandora));
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(melee, 34), Is.True);
        Assert.That(plan.Select(r => r.TimeMs), Is.Ordered);
        Assert.That(melee.TimeMs, Is.InRange(263009, 263140));
        Assert.That(melee.TimeMs + FruPartyCombat.SupportRetryMs(EdenPhase.Pandora, melee), Is.GreaterThan(263862));
        Assert.That(plan.Single(r => r.Action == 4241).TimeMs, Is.EqualTo(107832));
        Assert.That(profile.Inputs(EdenPhase.Oracle).Single(r => r.Action == 4243).TimeMs, Is.EqualTo(91110));
    }

    [Test]
    public void SamuraiStartsOnceOnRefillAndHitsBeforeParadiseLost()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        game.StartScenario(new(scenario, new SamuraiParty(), 0, 0, 2411));
        void Frame() => fake.Frame(.04f, game.Tick);
        Frame();
        var party = game.World.Party;
        foreach (var bot in party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var start = FruTestPull.FinishCountdown(fake, game, scenario);
        void Until(float seconds)
        {
            for (int i = 0; i < 6800 && game.Events.Elapsed - start < seconds; ++i) Frame();
            Assert.That(game.Events.Elapsed - start, Is.GreaterThanOrEqualTo(seconds));
        }
        Until(262f);
        var boss = scenario.DamageTargets.Single();
        var samurai = (SimPartyNpc)party.Get(PartyRole.MeleeDpsA)!;
        samurai.SetPosition(boss.Position);
        // Isolate the scripted refill from the unspent tank LB in this protected fixture.
        party.LimitBreak.Set(1.782f);
        var accepted = new List<bool>();
        FruPartyCombat.Of(game)!.ObserveRecordedInput = (input, _, success) =>
        {
            if (input.Action == 4243) accepted.Add(success);
        };
        for (int i = 0; i < 40 && party.LimitBreak.FilledBars < 3; ++i) Frame();
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
        Assert.That(accepted, Is.Empty);
        var before = boss.Health;
        samurai.AiEnabled = true;
        Until(263.7f); // Pull 2411 began the competing cast at +263.862.
        Assert.That(samurai.Casting.ActionId, Is.EqualTo(7861u));
        Until(270.8f);
        Assert.That(accepted, Is.EqualTo(new[] { true }));
        Assert.That(party.LimitBreak.FilledBars, Is.Zero);
        Assert.That(before - boss.Health, Is.GreaterThanOrEqualTo(1_090_421u));
        Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Pandora));
    }
}
