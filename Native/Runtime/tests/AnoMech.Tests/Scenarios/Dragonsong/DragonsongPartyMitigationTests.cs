using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// The party's cooldowns with real numbers on (DragonsongFight): the retail plan pressed on a
// raidwide, the healers' cooldowns on the Heavenly Heel swap, and the enemy debuffs counted
// against a helper's hit. The standard party is WAR, PLD, WHM, SCH, DRG, MNK, BRD and BLM; the
// human player sits in a melee seat.
public class DragonsongPartyMitigationTests
{
    private const uint FinalChorus = 26377;

    [TestCase(24u, DragonsongFight.Move.TankShield)]
    [TestCase(33u, DragonsongFight.Move.TankShield)]
    [TestCase(32u, DragonsongFight.Move.TankCover)]
    public void TwoChargesRechargeInSequence(uint job, DragonsongFight.Move move)
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP3DiveFromGraceScenario());
        using var dispose = game;
        DragonsongTankingTests.RunTo(fake, game, combat, .3f);
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        roster[(int)PartyRole.RegenHealer] = new BotSlot(PartyPresets.Standard[(int)PartyRole.RegenHealer] with { ClassJob = (byte)job });
        game.World.SeatParty(roster);
        var source = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        Assert.That(source.ClassJob, Is.EqualTo(job));
        var target = game.World.Party.Get(PartyRole.MainTank)!;
        var fight = DragonsongFight.Of(game.World)!;
        var recast = job == 32 ? 60f : 30f;
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True);
        game.Events.Advance(10f);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.False);
        game.Events.Advance(recast - 10f + .1f);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True, "Only the first charge has recovered.");
        game.Events.Advance(10f);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.False, "Spending a second charge must not start a parallel recharge.");
        game.Events.Advance(recast - 10f);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True);
        game.Events.Advance(3 * recast);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.True);
        Assert.That(fight.Press(game.World, source, move, null, target), Is.False);
    }

    // Final Chorus's plan is a tank's party mitigation, a ranged's, Magick Barrier and a healer's
    // field. This party has no Red Mage, so with Troubadour and Sacred Soil up (81% let through
    // against the retail 72.9%) and a tank's shield, every bot takes less than bare and no more than
    // the logged loss scaled by 0.81 / 0.729.
    [Test]
    public void TheBotsPressFinalChorusPlan()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP3DiveFromGraceScenario());
        using var _ = game;
        DragonsongTankingTests.RunTo(fake, game, combat, DragonsongP3DiveFromGraceState.FinalChorusAt - 0.1f);
        var bots = game.World.Party.AllMembers().OfType<SimPartyNpc>().ToList();
        foreach (var bot in bots)
        {
            var on = bot.ActiveStatusSnapshot.Select(s => s.StatusId).ToList();
            Assert.That(on, Does.Contain((ushort)1934), $"{bot.Role} Troubadour");
            Assert.That(on, Does.Contain((ushort)299), $"{bot.Role} Sacred Soil");
            Assert.That(on.Any(id => id is 1457 or 1362), Is.True, $"{bot.Role} Shake It Off or Divine Veil");
        }
        DragonsongTankingTests.RunTo(fake, game, combat, DragonsongP3DiveFromGraceState.FinalChorusAt + 1.5f);
        var shown = DragonsongNumbersTests.Shown(fake, FinalChorus);
        foreach (var bot in bots)
        {
            var logged = bot.Role is PartyRole.MainTank or PartyRole.OffTank ? 8618 : 32244;
            var amount = shown[bot.Proxy!.GameObjectId.Id];
            Assert.That(amount, Is.LessThan(logged / 0.729 * 0.95), bot.Role.ToString());
            Assert.That(amount, Is.AtMost(logged * 0.81 / 0.729 * 1.05), bot.Role.ToString());
        }
    }

    // On the logged Heel hits the Heel tank carried two or more healer cooldowns: here the White
    // Mage's Aquaveil and Divine Benison and the Scholar's Protraction go on the main tank, and the
    // second Benison charge on the off tank before the Mights.
    [Test]
    public void TheHealersCoverTheHeelSwap()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        DragonsongTankingTests.RunTo(fake, game, combat, DragonsongTankingTests.HeelAt + 3f);
        var main = game.World.Party.Get(PartyRole.MainTank)!.ActiveStatusSnapshot.Select(s => s.StatusId).ToList();
        Assert.That(main, Does.Contain((ushort)2708), "Aquaveil");
        Assert.That(main, Does.Contain((ushort)2710), "Protraction");
        Assert.That(main, Does.Contain((ushort)1218), "Divine Benison");
        DragonsongTankingTests.RunTo(fake, game, combat, DragonsongTankingTests.HeelAt + 6.5f);
        Assert.That(game.World.Party.Get(PartyRole.OffTank)!.ActiveStatusSnapshot.Any(s => s.StatusId == 1218), Is.True, "Divine Benison");
    }

    // A Reprisal on Thordan counts against any hostile hit, as the retail Reprisals do against the
    // boss's helpers' hits.
    [Test]
    public void AReprisalOnTheBossCountsAgainstAHelpersHit()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP2StrengthOfTheWardScenario(), player: PartyRole.MainTank);
        using var _ = game;
        DragonsongTankingTests.RunTo(fake, game, combat, 0.5f);
        var fight = DragonsongFight.Of(game.World)!;
        var thordan = DragonsongTankingTests.Thordan(game);
        var helper = game.World.Party.Get(PartyRole.OffTank)!;
        Assert.That(((IDutyNumbers)fight).EnemyDebuffs(helper), Does.Not.Contain((ushort)1193));
        thordan.AddStatus(1193, 10f);
        fight.OnPlayerAction(new(PlayerActionStep.Resolved, ActionType.Action, 7535,
            thordan.GameObjectId.Id), game.World);
        Assert.That(((IDutyNumbers)fight).EnemyDebuffs(helper), Does.Contain((ushort)1193));
        thordan.AddStatus(860, 10f);
        Assert.That(((IDutyNumbers)fight).EnemyDebuffs(thordan), Does.Contain((ushort)860));
        Assert.That(((IDutyNumbers)fight).EnemyDebuffs(helper), Does.Not.Contain((ushort)860),
            "Reprisal must not spread a single-target Dismantle to unrelated actors.");
    }
}
