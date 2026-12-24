using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(300, 0, 0, true)]
    [TestCase(300, 1, 0, false)]
    [TestCase(400, 0, 0, false)]
    [TestCase(1800, 0, .8, true)]
    [TestCase(1800, 0, .4, false)]
    [TestCase(9900, 0, 1, false)]
    public void HealerDecisionThinAirPreservesTheNextGcd(int mana, int active, double gcd, bool use)
        => Assert.That(CombatWhiteMageActionPolicy.NeedsThinAir90(mana, active, gcd), Is.EqualTo(use));

    [Test]
    public void HealerDecisionThinAirActuallyMakesTheNextAttackFree()
    {
        Start("WHM");
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        for (var i = 0; i < 10 && bridge.Resource("MANA") >= 1500; ++i)
        {
            var cast = $"mana-spend-{i}";
            Assert.That(bridge.Press("CURE_III", cast, [actor], true, true, [actor]), Is.True);
            Assert.That(bridge.CompleteInput(cast), Is.True);
            Step(2.6);
        }
        Assert.That(bridge.Resource("MANA"), Is.LessThan(2500));
        Assert.That(bridge.Press("DIA", "damage-gcd", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("damage-gcd"), Is.True);
        Step(.8);
        var free = CombatWhiteMageActionPolicy.ThinAir90(bridge, false);
        Assert.That(free?.ActionId, Is.EqualTo(7430u));
        Assert.That(bridge.Press(free!.Key, "thin-air", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("thin-air"), Is.True);
        Step(1.9);
        Assert.That(bridge.Resource("THIN_AIR"), Is.Positive);
        var glare = bridge.Actions(25859).Single(a => a.ActionId == 25859);
        Assert.That(glare.Ready, Is.True, glare.Availability.GetRawText());
        var before = bridge.Resource("MANA");
        Assert.That(bridge.Press(glare.Key, "free-glare", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("free-glare"), Is.True);
        Step(2.6);
        Assert.That(bridge.Resource("THIN_AIR"), Is.Zero);
        Assert.That(bridge.Resource("MANA"), Is.GreaterThanOrEqualTo(before));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == 25859), Is.True);
    }

    [Test]
    public void HealerDecisionEmptyWhiteMageCanRecoverWithoutAnAttackTarget()
    {
        StartLaterPhaseSource("WHM", "P5", PartyRole.RegenHealer, numerical: true);
        P6Fight.SourceOwnsP1Support = true;
        Assert.That(owned.TryBind(boss, out var target), Is.True);
        Assert.That(bridge.Press("DIA", "start-combat", [target!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("start-combat"), Is.True);
        Step(2.6);
        Assert.That(bridge.Press("TETRAGRAMMATON", "prior-spot-heal", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("prior-spot-heal"), Is.True);
        Step(.9);
        for (var i = 0; i < 24 && (bridge.Resource("MANA") >= 400 || bridge.Resource("LILLIES") > 0); ++i)
        {
            var skill = bridge.Resource("LILLIES") > 0 ? "AFFLATUS_RAPTURE" :
                bridge.Resource("MANA") >= 1500 ? "CURE_III" : bridge.Resource("MANA") >= 1000 ? "CURE_II" : "CURE";
            var seq = $"use-mana-{i}";
            Assert.That(bridge.Press(skill, seq, [actor], true, true, [actor]), Is.True, skill);
            Assert.That(bridge.CompleteInput(seq), Is.True);
            Step(2.6);
        }
        Assert.That(bridge.Resource("MANA"), Is.LessThan(400));
        Assert.That(bridge.Resource("LILLIES"), Is.Zero);
        boss.SetTargetable(false);
        SetP6Clock(45);
        var idle = PrepareP6Support();
        Assert.That(idle?.Cast.ActionId, Is.Not.EqualTo(7430u), "Do not use a free spell with nobody to heal.");
        if (idle != null) runtime.CancelPrepared(source, idle.Cast);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        patient.SetPosition(source.Position);
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth / 2;
        var before = patient.Health;
        var air = PrepareP6Support();
        Assert.That(air?.Cast.ActionId, Is.EqualTo(7430u));
        Assert.That(BeginP6Support(air!) && ReleaseP6Support(air!), Is.True);
        Step(.85);
        Assert.That(bridge.Resource("THIN_AIR"), Is.Positive);
        var heal = PrepareP6Support();
        Assert.That(heal?.Target, Is.SameAs(patient));
        Assert.That(heal!.Cast.ActionId, Is.EqualTo(135u));
        Assert.That(heal.Cast.ManaCost, Is.Zero);
        Assert.That(BeginP6Support(heal), Is.True);
        Step(heal.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(heal), Is.True);
        Step(.9);
        Assert.That(patient.Health, Is.GreaterThan(before));
        Assert.That(bridge.Resource("THIN_AIR"), Is.Zero);
    }

    [TestCase(124u)]
    [TestCase(133u)]
    [TestCase(186u)]
    public void HealerDecisionPaidGroupSpellUsesReachablePatientsAndRealPreparation(uint id)
    {
        Start(id == 186 ? "SCH" : "WHM");
        var party = game.World.Party.ActiveMembers().ToArray();
        foreach (var actor in party)
        {
            actor.SetPosition(Vector3.Zero);
            fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Health = actor.MaxHealth;
        }
        bool Useful(bool prepare = false, bool pending = false) =>
            PartyRecovery.GroupSpellUseful(game.World, source, id, 15, 2, prepare, prepare, _ => pending);
        Assert.That(Useful(), Is.False);
        Assert.That(Useful(prepare: true), Is.EqualTo(id != 124), "Only a shield or HoT can prepare for future damage.");
        var patients = party.Where(m => m != source).Take(2).ToArray();
        foreach (var patient in patients)
            fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * 3 / 4;
        Assert.That(Useful(), Is.True);
        Assert.That(Useful(pending: true), Is.False);
        patients[1].SetPosition(new Vector3(20, 0, 0));
        Assert.That(Useful(), Is.False);
        patients[1].SetPosition(Vector3.Zero);
        if (id == 133)
        {
            foreach (var member in party) member.AddStatus(150, 12, sourceObject: source.GameObjectId);
            Assert.That(Useful(prepare: true), Is.False, "Do not refresh an active Medica II over the same party.");
        }
        if (id == 186)
        {
            foreach (var member in party)
            {
                fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
                member.AddStatus(297, 12, sourceObject: patients[0].GameObjectId);
                member.SetExactShieldDisplay(owned, () => 8000);
            }
            Assert.That(Useful(prepare: true), Is.False, "Galvanize from a different Scholar is still protection.");
            foreach (var patient in patients) patient.ClearExactShieldDisplay(owned);
            Assert.That(Useful(prepare: true), Is.True, "The icon alone is not a confirmed shield.");
        }
    }

    [TestCase(4.7f, false)]
    [TestCase(3.7f, true)]
    public void HealerDecisionPureOfHeartDoesNotSpendBenedictionOnTheOtherHealersPatient(float remaining, bool release)
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        var enemy = game.World.Children.OfType<SimEnemy>().Single(e => e.Casting.ActionId == 25316);
        var cast = fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        cast.CurrentCastTime = cast.TotalCastTime - remaining;
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 58929;
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health = caster.MaxHealth * 2 / 3;
        var plan = PrepareP6Support();
        if (!release)
        {
            Assert.That(plan?.Cast.ActionId, Is.Not.EqualTo(140u));
            if (plan != null) runtime.CancelPrepared(source, plan.Cast);
            return;
        }
        Assert.That(plan?.Cast.ActionId, Is.EqualTo(140u));
        Assert.That(plan!.Target, Is.SameAs(ally));
        Assert.That(BeginP6Support(plan) && ReleaseP6Support(plan), Is.True);
        Assert.That(ally.Health, Is.EqualTo(58929), "Selection and release cannot manufacture HP.");
        bridge.Advance(.8, false);
        Assert.That(ally.Health, Is.EqualTo(ally.MaxHealth));
    }

    [Test]
    public void HealerDecisionCannotHealAnUnreachableRescueAllyOrLoseTheNearerPatient()
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        ally.SetPosition(new Vector3(40, 0, 0));
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = 16000;
        var patient = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth / 2;
        var plan = PrepareP6Support();
        Assert.That(plan?.Target, Is.SameAs(patient));
        Assert.That(plan!.Cast.ActionId, Is.EqualTo(3570u));
        runtime.CancelPrepared(source, plan.Cast);
    }

    [TestCase(85, false)]
    [TestCase(25, true)]
    public void HealerDecisionWaitsForTheOtherCastOnlyWhileSafe(int percent, bool urgent)
    {
        var ally = StartRescueHealth();
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        var enemy = game.World.Children.OfType<SimEnemy>().Single(e => e.Casting.ActionId == 25316);
        var cast = fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        cast.CurrentCastTime = cast.TotalCastTime - 6;
        fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = ally.MaxHealth;
        var patient = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * (uint)percent / 100;
        var sch = game.World.Party.Get(PartyRole.ShieldHealer)!;
        sch.Casting.NativeCast(190, ActionType.Action, 0, 1.5f, false, targetId: patient.GameObjectId);
        var plan = PrepareP6Support();
        Assert.That(plan?.Target == patient, Is.EqualTo(urgent),
            $"WHM chose {plan?.Cast.ActionId} while Physick was casting on the same member.");
        if (plan != null) runtime.CancelPrepared(source, plan.Cast);
    }

    [Test]
    public void HealerDecisionFinishesGlareWhenTheReferenceSpearWouldAlreadyBeDown()
    {
        var ally = StartRescueHealth();
        game.GodMode = true;
        while (game.Events.Elapsed < 48)
        {
            fake.BattleCharas.ActorAt(ally.Proxy!.Slot)!.Health = ally.MaxHealth;
            Step(.05);
        }
        P6Fight.SourceOwnsActions = P6Fight.SourceOwnsP1Support = true;
        var spear = game.World.Children.OfType<SimEnemy>()
            .Single(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.SpearOfTheFury);
        Assert.That(DragonsongPartyCombat.Target(game.World, source), Is.SameAs(spear));
        // The checkpoint opens with a full Blood Lily. Spend it on the live
        // spear first so the next choice has to fit a real cast.
        Assert.That(owned.TryBind(spear, out var enemy), Is.True);
        Assert.That(bridge.Press("AFFLATUS_MISERY", "spear-blood", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("spear-blood"), Is.True);
        Step(3);
        Assert.That(bridge.Resource("BLOOD_LILY"), Is.Zero);
        Assert.That(P6Fight.PartyPlanDowntimeIn(game.World), Is.InRange(0f, 1f));
        var remaining = P6Fight.ActiveRescue!.PierceTimeRemaining(spear.EntityId);
        Assert.That(remaining, Is.InRange(3.5f, 4.1f));
        Assert.That(P6Fight.OutputDowntimeIn(game.World, source), Is.EqualTo(remaining));
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        Assert.That(runtime.TryPrepareModel(source, spear, preset!, out var plan), Is.True);
        Assert.That(plan!.ActionId, Is.EqualTo(25859u));
        Assert.That(plan.CastSeconds + 1.29f, Is.LessThan(remaining));
        runtime.CancelPrepared(source, plan);
        spear.CancelCast(AnoMech.Core.Game.CastCancelReason.Interrupted);
        Assert.That(P6Fight.OutputDowntimeIn(game.World, source), Is.EqualTo(P6Fight.PartyPlanDowntimeIn(game.World)));
    }
}
