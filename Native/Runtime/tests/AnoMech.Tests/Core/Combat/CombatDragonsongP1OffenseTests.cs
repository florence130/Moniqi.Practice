using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("P1", true, true, 90, true)]
    [TestCase("P2", true, true, 90, false)]
    [TestCase("P6", true, true, 90, false)]
    [TestCase("P1", false, true, 90, false)]
    [TestCase("P1", true, false, 90, false)]
    [TestCase("P1", true, true, 70, false)]
    [TestCase("P1", true, true, 80, false)]
    [TestCase("P1", true, true, 100, false)]
    public void P1OffenseAdmissionRequiresTheExplicitNumericalPhaseAndOriginalLevel(
        string phase, bool owned, bool selected, int level, bool expected)
        => Assert.That(CombatDragonsongP1Offense.Selected(phase, owned, selected, level), Is.EqualTo(expected));

    private CombatJobModelAction? P1Action(CombatJobModelBridge model, float distance,
        bool moving = false, Func<CombatJobModelAction, bool>? held = null)
        => CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target, id => P1Metadata(model, id),
            action => CombatDragonsongP1Offense.CanSubmit(action, P1Metadata(model, action.ActionId),
                Vector3.Zero, game.Player!.HitboxRadius, new Vector3(distance, 0, 0), enemy.HitboxRadius, moving), held, moving, moving);

    private CombatJobActionMetadata? P1Metadata(CombatJobModelBridge model, uint action)
    {
        var known = model.NativeMetadata(action);
        if (known == null) return null;
        var row = playerPolicySheets!.GetExcelSheet<Lumina.Excel.Sheets.Action>()!.GetRow(action);
        var weapon = AnoMech.Core.Game.Party.AllJobPartyPresets.All.First(p => p.Member.ClassJob == fake.BattleCharas.Player.ClassJob).Member.MainHand;
        return known with { Range = row.Range == -1
            ? playerPolicySheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!.GetRow(weapon).Unknown3 : row.Range };
    }

    [TestCase("PLD", 24u, "SHIELD_LOB")]
    [TestCase("WAR", 46u, "TOMAHAWK")]
    public void P1OriginalRangedFallbackReplacesAnUnreachableMeleeGcdWithoutGrantingResources(string job, uint actionId, string key)
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel(job, observed);
        game.Player!.SetPosition(enemy.Position + new Vector3(15, 0, 0));
        var before = model.Snapshot.GetRawText();
        var action = P1Action(model, 15, held: candidate => candidate.Kind == "ability");
        Assert.That(action?.ActionId, Is.EqualTo(actionId));
        Assert.That(action!.Key, Is.EqualTo(key));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before), "Selection must not mutate the source.");
        Assert.That(action.DamagePotency, Is.GreaterThan(0));
        var hp = enemy.Health;
        AcceptPlayerPolicyAction(model, action, 1);
        Assert.That(model.Actions(actionId).Single(a => a.Key == key).Ready, Is.False, "The original GCD owns the fallback cadence.");
        model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(enemy.Health, Is.LessThan(hp));
        Assert.That(observed.Emitted.Count(e => e.ActionId == actionId && e.SourceSequence == 1), Is.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void DsrDragoonNeverUsesTalonWhenMeleeIsOutOfRange(bool moving)
    {
        var model=PlayerPolicyModel("DRG",new ObserveTransport(transport));
        game.Player!.SetPosition(enemy.Position+new Vector3(15,0,0));
        var before=model.Snapshot.GetRawText();
        Assert.That(P1Action(model,15,moving,a=>a.Kind=="ability"),Is.Null);
        var generic=CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,model,target,
            id=>P1Metadata(model,id),a=>a.ActionId!=90,movementRequired:moving);
        Assert.That(generic,Is.Null);
        Assert.That(model.Snapshot.GetRawText(),Is.EqualTo(before));
        game.Player.SetPosition(enemy.Position+new Vector3(2,0,0));
        Assert.That(P1Action(model,2,moving,a=>a.Kind=="ability")?.Key,Is.EqualTo("TRUE_THRUST"));
    }

    [Test]
    public void P1PaladinKeepsItsLegalConfiteorChainWhenGoringBladeCannotReach()
    {
        var model = PlayerPolicyModel("PLD", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions(20).Single(a => a.Key == "FIGHT_OR_FLIGHT"), 10);
        model.Advance(1, false);
        AcceptPlayerPolicyAction(model, model.Actions(7383).Single(a => a.Key == "REQUIESCAT"), 1);
        model.Advance(1, false);
        game.Player!.SetPosition(enemy.Position + new Vector3(15, 0, 0));
        Assert.That(PlayerPolicyAction(model, a => a.Kind == "ability")!.Key, Is.EqualTo("GORING_BLADE"));
        var charges = model.Resource("REQUIESCAT");
        var selected = P1Action(model, 15, held: a => a.Kind == "ability");
        Assert.That(selected?.Key, Is.EqualTo("CONFITEOR"));
        Assert.That(model.Resource("REQUIESCAT"), Is.EqualTo(charges));
        AcceptPlayerPolicyAction(model, selected!, 2);
        model.Advance(3, false);
        Assert.That(model.Resource("REQUIESCAT"), Is.EqualTo(charges - 1));
        Assert.That(P1Action(model, 15, held: a => a.Kind == "ability")?.Key, Is.EqualTo("BLADE_OF_FAITH"));
    }

    [Test]
    public void P1ScholarUsesOriginalRuinTwoOnlyWhenMovingPreventsBroilAndBiolysisIsAlreadyActive()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions(16540).Single(a => a.Key == "BIOLYSIS"), 1);
        model.Advance(3, false);
        Assert.That(P1Action(model, 15, held: a => a.Kind == "ability")?.Key, Is.EqualTo("BROIL_IV"));
        var mana = model.Resource("MANA");
        var moving = P1Action(model, 15, true, a => a.Kind == "ability");
        Assert.That(moving?.ActionId, Is.EqualTo(17870));
        Assert.That(moving!.CastSeconds, Is.Zero);
        Assert.That(moving.ManaCost, Is.EqualTo(400));
        AcceptPlayerPolicyAction(model, moving, 2);
        Assert.That(model.Resource("MANA"), Is.EqualTo(mana - moving.ManaCost));
        Assert.That(model.Actions(17870).Single(a => a.Key == "RUIN_II").Ready, Is.False);
    }

    [TestCase("PLD")][TestCase("WAR")][TestCase("DRG")][TestCase("SCH")]
    public void P1NoLegalFallbackLeavesOriginalResourcesAndCooldownsUnchanged(string job)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport));
        var before = model.Snapshot.GetRawText();
        Assert.That(P1Action(model, 100, true, action => action.Kind == "ability"), Is.Null);
        Assert.That(CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model,
            target, model.NativeMetadata, _ => false, moving: true), Is.Null);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void P1SelectionPreservesOriginalMeleeWhenReachableAndSkipsQueriesWhileLocked()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        Assert.That(P1Action(model, 2)?.Key, Is.EqualTo("TRUE_THRUST"));
        Assert.That(PlayerPolicyAction(model)?.Key, Is.EqualTo("TRUE_THRUST"), "Both duty selectors preserve the ready melee GCD.");
        Assert.That(P1Action(model, 2, held: a => a.Kind == "ability")?.Key, Is.EqualTo("TRUE_THRUST"));
        AcceptPlayerPolicyAction(model, P1Action(model, 2)!, 1);
        var revision = engine.DispatchRevision;
        Assert.That(P1Action(model, 15), Is.Null);
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision));
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void P1OffenseCannotEnterUnselectedSourceLevels(int level)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport), level);
        Assert.Throws<InvalidOperationException>(() => P1Action(model, 15));
    }

    [Test]
    public void ThordanDragoonWeavesTheReservedDragonActionOnlyAfterTheReadyGcd()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        CombatJobModelAction? Choose(bool hold, bool buffsReserved = true) => CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90,
            model, target, id => P1Metadata(model, id), _ => true, a => hold && a.Key == "GEIRSKOGUL" || buffsReserved && a.Key is "BATTLE_LITANY" or "LANCE_CHARGE",
            lateStardiver: true, prioritizeThordanDragonActions: true);
        var opener = Choose(false)!;
        Assert.That(opener.Kind, Is.Not.EqualTo("ability"));
        AcceptPlayerPolicyAction(model, opener, 1);
        model.Advance(.74, false);
        Assert.That(Choose(false, buffsReserved: false)?.Key, Is.EqualTo("BATTLE_LITANY"));
        Assert.That(Choose(true)?.Key, Is.Not.EqualTo("GEIRSKOGUL"));
        Assert.That(Choose(false)?.Key, Is.EqualTo("GEIRSKOGUL"));
        model.Advance(CombatDragonsongP1Offense.GcdRemaining(model) - .4, false);
        Assert.That(Choose(false)?.Key, Is.Not.EqualTo("GEIRSKOGUL"));
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public void ThordanHighJumpUsesTheFirstLegalWeave(bool travelling, bool reserved, bool expectJump)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        var opener = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), _ => true)!;
        AcceptPlayerPolicyAction(model, opener, 1);
        model.Advance(.74, false);
        var selected = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), _ => true, a => a.Key is "BATTLE_LITANY" or "LANCE_CHARGE" or "GEIRSKOGUL" || reserved && a.Key == "HIGH_JUMP",
            movementRequired: travelling, lateStardiver: true, prioritizeThordanDragonActions: true);
        Assert.That(selected?.ActionId == 16478, Is.EqualTo(expectJump));
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public void ThordanDragonfireUsesAnOpenWeaveBeforeLifeSurge(bool travelling, bool reserved, bool expectDive)
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        var opener = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), _ => true)!;
        AcceptPlayerPolicyAction(model, opener, 1);
        model.Advance(.74, false);
        var next = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
            id => P1Metadata(model, id), _ => true, a => a.Key is "BATTLE_LITANY" or "LANCE_CHARGE" or "GEIRSKOGUL" or "HIGH_JUMP" or "STARDIVER" || reserved && a.Key == "DRAGONFIRE_DIVE",
            movementRequired: travelling, lateStardiver: true, prioritizeThordanDragonActions: true);
        Assert.That(next?.ActionId == 96, Is.EqualTo(expectDive));
    }

    [Test]
    public void P1OffenseRejectsAnUnselectedProfile()
    {
        var model = PlayerPolicyModel("DRG", new ObserveTransport(transport));
        Assert.Throws<InvalidOperationException>(() => CombatDragonsongP1Offense.Select("legacy", model,
            target, model.NativeMetadata, _ => true));
    }

    [Test]
    public void P1GeometryUsesTheOriginalRangeAndBothHitboxesAndDoesNotRejectSelfBuffsForEnemyDistance()
    {
        var skill = new CombatJobModelAction("TEST", 1, true, 0, 2.5f, 0, default, DamagePotency: 100);
        var metadata = new CombatJobActionMetadata(1, 3, 1);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(skill, metadata, Vector3.Zero, .5f, new Vector3(5.5f, 0, 0), 2, false), Is.True);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(skill, metadata, Vector3.Zero, .5f, new Vector3(5.51f, 0, 0), 2, false), Is.False);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(skill with { CastSeconds = 1.5f }, metadata, Vector3.Zero, .5f, Vector3.Zero, 2, true), Is.False);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(skill with { DamagePotency = 0 },
            metadata with { CanTargetSelf = true, CanTargetHostile = false }, Vector3.Zero, .5f, new Vector3(50, 0, 0), 2, false), Is.True);
        Assert.That(CombatDragonsongP1Offense.CanSubmit(skill, null, Vector3.Zero, .5f, Vector3.Zero, 2, false), Is.False);
    }

    [Test]
    public void P1ScholarLateCancelledBroilDoesNotByItselfBlockTheNextOriginalAetherflow()
    {
        var model = PlayerPolicyModel("SCH", new ObserveTransport(transport));
        AcceptPlayerPolicyAction(model, model.Actions(16540).Single(a => a.Key == "BIOLYSIS"), 1);
        model.Advance(3, false);
        AcceptPlayerPolicyAction(model, model.Actions(166).Single(a => a.Key == "AETHERFLOW"), 2);
        model.Advance(1, false);
        var broil = model.Actions(25865).Single(a => a.Key == "BROIL_IV");
        Assert.That(model.Press(broil.Key, "p1-cancelled-broil", [target], deferNative: true, nativeSequence: 3), Is.True);
        model.Advance(broil.CastSeconds + .1, false);
        enemy.SetTargetable(false);
        Assert.That(model.CancelInput("p1-cancelled-broil"), Is.True);
        model.Advance(2, false);
        enemy.SetTargetable(true);
        model.Advance(30, false);
        model.Advance(30, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(CombatDragonsong90ActionPolicy.SourceCanAct(model), Is.True);
        Assert.That(P1Action(model, 15, held: a => a.Key != "AETHERFLOW")?.Key, Is.EqualTo("AETHERFLOW"));
        TestContext.Out.WriteLine("This reproduces only original Broil/target-loss/Aetherflow source flow; it does not prove the unsampled native Scholar stopped for that reason.");
    }

    [Test]
    public void P1BardRetainsRealRepertoireUntilEightyAndThenSpendsOriginalApexAndBlast()
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel("BRD", observed);
        ushort sequence = 1;
        AcceptPlayerPolicyAction(model, model.Actions(16495).Single(a => a.Key == "BURST_SHOT"), sequence++);
        model.Advance(3, false);
        var songs = new[] { "WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON" };
        var inputs = new List<string>();
        for (var i = 0; i < 16; i++)
        {
            if (!songs.Any(key => model.Resource(key) > 0))
            {
                var song = model.Actions().First(a => songs.Contains(a.Key) && a.Ready);
                AcceptPlayerPolicyAction(model, song, sequence++);
                model.Advance(1, false);
            }
            var arrow = model.Actions(3558).Single(a => a.Ready && a.HotbarEntry);
            AcceptPlayerPolicyAction(model, arrow, sequence++);
            model.Advance(1, false);
            var gauge = model.Resource("SOUL_VOICE");
            var before = model.Snapshot.GetRawText();
            bool Held(CombatJobModelAction a) => a.Key is not ("APEX_ARROW" or "BLAST_ARROW" or "BURST_SHOT");
            var action = P1Action(model, 15, held: Held);
            Assert.That(gauge, Is.EqualTo((i + 1) * 5), "Gauge must come only from original Empyreal repertoire under procMode Never.");
            Assert.That(action?.Key, Is.EqualTo(gauge < 80 ? "BURST_SHOT" : "APEX_ARROW"));
            if (gauge == 20) Assert.That(PlayerPolicyAction(model, Held)?.Key, Is.EqualTo("APEX_ARROW"), "Retain the old path outside selected P1.");
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
            inputs.Add($"time={model.Snapshot.GetProperty("time").GetDouble():F3} gauge={gauge} selected={action!.Key}");
            if (gauge < 80) { model.Advance(14.1, false); continue; }
            Assert.That(action.DamagePotency, Is.EqualTo(400));
            AcceptPlayerPolicyAction(model, action, sequence++);
            Assert.That(model.Resource("SOUL_VOICE"), Is.Zero);
            Assert.That(model.Resource("BLAST_ARROW_READY"), Is.EqualTo(1));
            model.Advance(3, false);
            var blast = P1Action(model, 15, held: Held);
            Assert.That(blast?.Key, Is.EqualTo("BLAST_ARROW"));
            Assert.That(blast!.DamagePotency, Is.EqualTo(600));
            AcceptPlayerPolicyAction(model, blast, sequence++);
            Assert.That(model.Resource("BLAST_ARROW_READY"), Is.Zero);
            model.Advance(3, false);
        }
        Assert.That(observed.Emitted.Count(e => e.ActionId == 16496), Is.EqualTo(1));
        Assert.That(observed.Emitted.Count(e => e.ActionId == 25784), Is.EqualTo(1));
        Assert.That(model.Faulted, Is.False, model.Failure);
        TestContext.Out.WriteLine(string.Join(Environment.NewLine, inputs));
    }
}
