using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Tests;

public sealed class CombatRecordedPetWeaknessTests
{
    [TestCase(32u, "living-shadow", 17904u, 420)]
    [TestCase(31u, "automaton-queen", 16504u, 120)]
    [TestCase(27u, "summoner", 36993u, 160)]
    public void OwnerAndPetShareTheSameWeakenedSnapshot(uint job, string kind, uint action, int potency)
    {
        foreach (var player in new[] { false, true })
        {
            var actor = CombatSyncedJob.Preset100(CombatJobCatalog.Find(job)!, player);
            var context = actor.Settlement(new Rng(1079).Fork, managed: true);
            var owner = context.RecordedPetOwner!;
            var medicine = context.Medicine!;
            var rolls = new CombatHitRolls(.99m, .99m, 1);
            var weapon = context.Weapon100!;
            int raw = job == 31 ? 80 : 90;
            decimal swing = raw * CombatAutoSettlement.SkillSpeedFactor(actor.Numeric, actor.Attributes.SkillSpeed);
            foreach (int percent in new[] { 100, 75, 50, 100 })
            {
                var numeric = medicine.BaselineWithPrimaryPenalty(percent);
                var expected = owner.BaseAndGear * percent / 100 * 105 / 100;
                Assert.That(numeric.MainStat, Is.EqualTo(expected));
                if (percent == 100) Assert.That(numeric, Is.EqualTo(actor.Numeric));
                foreach (var dosed in new[] { false, true })
                {
                    var input = new CombatHitInput(context.ProfileId, 1, "pet", potency, 0, potency, [], 1, 0, 0,
                        false, false, true, true, true, false, dosed, 0, 1, 1.8, context.Attributes, Pet: new(kind, action));
                    CombatHitResult Pet(CombatNumericProfile p) => job == 27
                        ? CombatSmnPetSettlement.RecordedDamage(p, owner, input, rolls, percent, medicine)
                        : CombatPetSettlement.Damage(context.PetProfileId!, p, owner, input, rolls, medicine, percent);
                    var pet = Pet(numeric);
                    var bonus = dosed ? medicine.BoostedWithPrimaryPenalty(percent).MainStat - expected : 0;
                    Assert.That(pet.Amount, Is.Positive);
                    Assert.That(pet.Steps["ownerMainStat"], Is.EqualTo(expected));
                    Assert.That(pet.Steps["medicineMainStatBonus"], Is.EqualTo(bonus));
                    Assert.Throws<InvalidOperationException>(() => Pet(numeric with { MainStat = expected + 1 }));
                    var direct = input with { Component = "direct", PetModifier = false, Pet = null };
                    var hit = CombatHitSettlement.Direct(numeric, job == 27 ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage,
                        direct, rolls, medicine, percent);
                    Assert.That(hit.Steps["mainStat"], Is.EqualTo(expected + bonus));
                    var auto = CombatAutoSettlement.Damage100(numeric, job, weapon, direct with
                    {
                        Component = "auto", BasePotency = swing, EffectivePotency = swing,
                        AutoAttack = new(raw, weapon.DelayMilliseconds)
                    }, rolls, medicine, percent);
                    Assert.That(auto.Steps["mainStat"], Is.EqualTo(job == 27 ? weapon.MainStat * percent / 100 : expected + bonus));
                }
            }
        }
    }

    [Test]
    public void AnIncorrectRecordedBonusCannotBecomeAValidWeakenedOwner()
    {
        var owner = CombatGear100.DarkKnightShadowOwner;
        Assert.That(owner.PrimaryAt(75), Is.EqualTo(3859));
        Assert.That((owner with { PartyBonus = owner.PartyBonus + 1 }).PrimaryAt(75), Is.Null);
        Assert.That(owner.PrimaryAt(60), Is.Null);
        var actor = CombatSyncedJob.Preset100(CombatJobCatalog.Find(owner.Job)!, player: false);
        foreach (uint item in new[] { 0u, CombatGear100.For(owner.Job).MedicineItem })
        {
            void Bind(CombatPetOwnerStats candidate) => CombatSyncedJob.Gear100(owner.Job, actor.Numeric, actor.Attributes,
                actor.Weapon, 0, item, candidate, false);
            Assert.Throws<InvalidOperationException>(() => Bind(owner with { BaseAndGear = owner.BaseAndGear + 1 }));
            Assert.Throws<InvalidOperationException>(() => Bind(owner with
                { BaseAndGear = owner.BaseAndGear - 1, PartyBonus = owner.PartyBonus + 1 }));
        }
    }
}

public sealed partial class CombatTimedSummonBridgeTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void RecordedLivingShadowAfterRaiseDoesNotInterruptTheOwnersNextWeaponskill(bool enableMedicine)
    {
        var tank = fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;
        tank.ClassJob = 32;
        tank.Level = 100;
        tank.Mana = tank.MaxMana = 10000;
        var healer = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n => n.ClassJob == 24);
        healer.SetPosition(Vector3.Zero);
        owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        Assert.That(owned.TryBind(caster, out var actor), Is.True);
        Assert.That(owned.TryBind(healer, out var raiser), Is.True);
        Assert.That(owned.TryBind(enemy, out var boss), Is.True);
        source = actor!;
        target = boss!;
        var job = CombatSyncedJob.Preset100(CombatJobCatalog.Find(32)!, player: false);
        if (!enableMedicine)
            job = CombatSyncedJob.Gear100(32, job.Numeric, job.Attributes, job.Weapon, CombatGear100.For(32).Piety,
                0, CombatGear100.DarkKnightShadowOwner, false);
        CombatJobActionMetadata? Metadata(uint id) => data.Action(id) is { } row
            ? row with { Range = 25, AttackType = row.AttackType == 0 ? (byte)1 : row.AttackType } : null;
        const string id = "revived-shadow";
        model = job.Create(engine.Dispatch, owned, Metadata, results.Add, id, source, data, false,
            new Rng(1079).Fork, () => engine.SessionRevision(id));
        model.SetFriendlyParty([source, raiser!]);
        void Step(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                fake.Frame(.1f, dt => { game.Events.Advance(dt); game.World.Tick(dt); });
                model.Advance(.1, false);
                Natives.Tick(.1f);
            }
        }
        caster.OnKilled(false);
        Step(2);
        var rule = CombatResurrectionRules.Embedded.Find("WHM", 125, healer.Proxy!.Level)!;
        var plan = owned.PrepareResurrection(raiser!, source, rule, out var reason);
        Assert.That(plan, Is.Not.Null, reason);
        var global = owned.Emit(raiser!, new(125, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
            0, 125, 0, 0, healer.Rotation, healer.Position, Targets: [new(caster.GameObjectId, [ActionEffectEntry.ActionMarker(125)])]));
        model.ObserveResurrection(owned.CommitResurrection(plan!, global));
        Step(60);
        Press("HARD_SLASH", "first");
        Step(30);
        Press("LIVING_SHADOW", "shadow", true);
        Step(240);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var shadow = results.Where(r => r.FormulaRevision == CombatPetSettlement.Revision).ToArray();
        Assert.That(shadow, Has.Length.EqualTo(5));
        Assert.That(shadow.All(r => r.HealthAfter < r.HealthBefore && r.CalculationSteps!["ownerMainStat"] == 3859), Is.True);
        Press("HARD_SLASH", "after-shadow");
        Step(30);
        var hits = results.Where(r => r.ActionId == 3617 && r.HealthAfter < r.HealthBefore).ToList();
        Assert.That(hits, Has.Count.EqualTo(2));
        Assert.That(hits.Last().CalculationSteps!["mainStat"], Is.EqualTo(3859));
        Step(660);
        Press("HARD_SLASH", "recovered");
        Step(30);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(results.Last(r => r.ActionId == 3617 && r.HealthAfter < r.HealthBefore).CalculationSteps!["mainStat"],
            Is.EqualTo(job.Numeric.MainStat));
    }
}
