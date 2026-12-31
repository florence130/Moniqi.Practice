using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

namespace AnoMech.Tests;

// The FFLogs numbers on boss hits (Configuration.DragonsongRealDamage).
public class DragonsongNumbersTests
{
    private const uint FinalChorus = 26377;

    private static (FakeGame Fake, Game Game) StartP3(bool realDamage)
    {
        var fake = FakeGame.Install();
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = realDamage });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = false;
        var scenario = new DragonsongP3DiveFromGraceScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 2026));
        return (fake, game);
    }

    private static void Run(FakeGame fake, Game game, float seconds)
    {
        for (var i = 0; i < seconds * 60; i++) fake.Frame(1f / 60f, game.Tick);
    }

    // The damage each target of `actionId`'s first ActionEffect was shown, by game object id.
    internal static Dictionary<ulong, uint> Shown(FakeGame fake, uint actionId)
    {
        var effect = fake.BattleCharas.ActionEffects.First(e => e.Effect.ActionId == actionId).Effect;
        return effect.Targets!.ToDictionary(t => t.Id.Id, t => t.Effects!.Where(e => e.Type == 3)
            .Select(e => (uint)e.Value | (uint)e.Param3 << 16).Single());
    }

    // Final Chorus logs 61,484 unmitigated on a tank and 94,493 on the others; after the retail
    // party's mitigation and shields a tank lost 8,618 and the others 32,244 (medians over the three
    // kills), with 72.9% let through by the retail party's percentage mitigation. Nothing drives the
    // bots here, so no one presses the plan: each loses the retail amount over 0.729, scaled by its
    // max HP over the logged one for its role (DragonsongFight.HpScale), within the 5%
    // variance, and its HP drops by what it was shown.
    [Test]
    public void FinalChorusTakenBareIsTheRetailLossWithoutItsMitigation()
    {
        var (fake, game) = StartP3(realDamage: true);
        using var _ = game;
        Plugin.Config.AiTankReductionPercent = 0; // Measure the unassisted retail baseline for every role.
        Run(fake, game, 4f);
        var shown = Shown(fake, FinalChorus);
        var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToList();
        Assert.That(bots, Has.Count.EqualTo(7));
        Assert.That(DragonsongNumbers.Unmitigated("P3", FinalChorus), Is.EqualTo(new AnoMech.Core.EnemyActions.IncomingHit(61484, 94493, 8618, 32244)));
        foreach (var bot in bots)
        {
            var amount = shown[bot.Proxy!.GameObjectId.Id];
            var logged = (bot.Role is PartyRole.MainTank or PartyRole.OffTank ? 8618 : 32244) / 0.729 * ((AnoMech.Core.EnemyActions.IDutyNumbers)DragonsongFight.Of(game.World)!).HpScale(bot);
            Assert.That(amount, Is.InRange(logged * 0.95, logged * 1.05), bot.Role.ToString());
            Assert.That(bot.Health, Is.EqualTo(bot.MaxHealth - amount), bot.Role.ToString());
        }
    }

    // A bot left with less HP than the hit dies to it.
    [Test]
    public void AHitLargerThanTheHpLeftKills()
    {
        var (fake, game) = StartP3(realDamage: true);
        using var _ = game;
        Run(fake, game, 0.3f);
        var bot = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        fake.BattleCharas.Find(bot.EntityId)!.Health = 1000;
        Run(fake, game, 4f);
        Assert.That(bot.Dead, Is.True);
    }

    // Off, the hit is the old pass/fail check: a fixed number and no HP taken.
    [Test]
    public void OffTheHitTakesNoHp()
    {
        var (fake, game) = StartP3(realDamage: false);
        using var _ = game;
        Run(fake, game, 4f);
        var shown = Shown(fake, FinalChorus);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(shown[bot.Proxy!.GameObjectId.Id], Is.EqualTo(40_000u));
            Assert.That(bot.Health, Is.EqualTo(bot.MaxHealth));
        }
    }
}
