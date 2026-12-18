using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private (SimPartyNpc Healer, CombatJobModelBridge Model) ThordanOpeningHealer(PartyRole role)
    {
        var healer = (SimPartyNpc)game.World.Party.Get(role)!;
        NpcCombatPresets.TryGet(healer.ClassJob, out var preset);
        var model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [healer, preset])!;
        return (healer, model);
    }

    [TestCase(PartyRole.RegenHealer, "VERHOLY")]
    [TestCase(PartyRole.ShieldHealer, "VERFLARE")]
    public void ThordanRedMageOpeningCarriesThreeStacksThroughARealHealerPrecast(PartyRole role, string finisher)
    {
        StartLaterPhaseSource("RDM", "P1.5", PartyRole.CasterDps);
        P1OriginalInput("FLECHE", "enter-combat", 1.5);
        Assert.That(bridge.Press("MANAFICATION", "swordplay", [actor], healing: true), Is.True);
        AdvanceP6Pet(1);
        P1OriginalInput("ENCHANTED_RIPOSTE", "first", 1.7);
        P1OriginalInput("ENCHANTED_ZWERCHHAU", "second", 1.7);
        P1OriginalInput("ENCHANTED_REDOUBLEMENT", "third", 1);
        Assert.That(bridge.Resource("MANA_STACKS"), Is.EqualTo(3));
        Assert.That(bridge.Resource("DUALCAST"), Is.Zero);

        var fight = P6Fight.EnterPhase("P2", [], []);
        var (healer, model) = ThordanOpeningHealer(role);
        var pulls = 0;
        fight.WaitForOpeningCast(game.World, () => pulls++);
        Assert.That(fight.SelectOpeningSpell(game.World, source, bridge), Is.Null);
        Assert.That(fight.SelectOpeningSpell(game.World, healer, model), Is.Null, "The sword GCD is still running.");
        AdvanceP6Pet(5);
        Assert.That(bridge.Actions(25855).Any(a => a.Ready), Is.False);
        Assert.That(bridge.Actions().Any(a => a.Key == finisher && a.Ready && a.CastSeconds == 0), Is.True);
        Assert.That(fight.SelectOpeningSpell(game.World, source, bridge), Is.Null);
        var spell = fight.SelectOpeningSpell(game.World, healer, model);
        Assert.That(spell?.ActionId, Is.EqualTo(DragonsongFight.OpeningSpell(healer.ClassJob)));
        Assert.That(spell!.CastSeconds, Is.Positive);
        fight.OpeningCastStarted(game.World, source, 7526, 0);
        fight.OpeningCastStarted(game.World, healer, spell.ActionId, spell.CastSeconds);
        game.Events.Tick(spell.CastSeconds - .1f);
        Assert.That(pulls, Is.Zero);
        game.Events.Tick(.2f);
        Assert.That(pulls, Is.EqualTo(1));
        Assert.That(fight.OpeningPrecast, Is.False);
        Assert.That(bridge.Resource("MANA_STACKS"), Is.EqualTo(3));
        P1OriginalInput(finisher, "first-p2-spell", 2.6);
        Assert.That(bridge.Resource("MANA_STACKS"), Is.Zero);
        Assert.That(bridge.Resource("RDM_FINISHER_COUNTER"), Is.EqualTo(1));
    }

    [Test]
    public void ThordanRedMageOpeningKeepsTheNormalCasterAsLeaderWithoutStacks()
    {
        StartLaterPhaseSource("RDM", "P2", PartyRole.CasterDps);
        var (healer, model) = ThordanOpeningHealer(PartyRole.RegenHealer);
        P6Fight.WaitForOpeningCast(game.World, () => { });
        var spell = P6Fight.SelectOpeningSpell(game.World, source, bridge);
        Assert.That(spell?.ActionId, Is.EqualTo(25855u));
        Assert.That(spell!.CastSeconds, Is.Positive);
        Assert.That(P6Fight.SelectOpeningSpell(game.World, healer, model), Is.Null);
    }
}
