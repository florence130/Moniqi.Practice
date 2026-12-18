using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests.Core.Combat;

public class CombatAttributeProfileTests
{
    private static JsonElement[] Benchmarks()
    {
        using var stream=typeof(CombatAttributeProfileTests).Assembly.GetManifestResourceStream("Moniqi.Tests.AllJob605.json")!;
        using var json=JsonDocument.Parse(stream);return json.RootElement.EnumerateArray().Select(e=>e.Clone()).ToArray();
    }
    public static IEnumerable<uint> Jobs()=>Benchmarks().Select(j=>j.GetProperty("Job").GetUInt32());
    internal static CombatAttributeRequest Request(uint job=22)
    {
        var row=Benchmarks().Single(r=>r.GetProperty("Job").GetUInt32()==job);
        var items=row.GetProperty("Gear").EnumerateArray().Select(g=>new EquipmentSyncItem(g.GetProperty("Slot").GetString()!,g.GetProperty("ItemId").GetUInt32(),605,
            g.GetProperty("Stats").Deserialize<Dictionary<uint,int>>()!,new Dictionary<uint,int>(),new Dictionary<uint,int>(),true,"Retained independent CN605 benchmark fixture")).ToList();
        if(items.All(i=>i.Slot!="offHand"))items.Add(new("offHand",0,0,new Dictionary<uint,int>(),new Dictionary<uint,int>(),new Dictionary<uint,int>(),true,"Explicit empty off hand"));
        var main=items.Single(i=>i.Slot=="mainHand");
        var weapon=row.GetProperty("Gear").EnumerateArray().Single(g=>g.GetProperty("Slot").GetString()=="mainHand").GetProperty("Weapon");
        return new(CombatAttributeProfile.Dsr90,CombatAttributeRules.Embedded.GameVersion,job,1,0,items,
            new(main.ItemId,605,weapon.GetProperty("PhysicalDamage").GetInt32(),weapon.GetProperty("MagicalDamage").GetInt32(),weapon.GetProperty("DelayMilliseconds").GetInt32(),"Retained benchmark weapon"),null,null,"Independent retained all21 benchmark gear");
    }

    [TestCaseSource(nameof(Jobs))]
    public void AllJobsReconstructRetainedIndependent605Totals(uint job)
    {
        var expected=Benchmarks().Single(r=>r.GetProperty("Job").GetUInt32()==job);var p=CombatAttributeProfile.Compose(Request(job));
        Assert.Multiple(()=>
        {
            Assert.That(p.Numeric.MainStat,Is.EqualTo(expected.GetProperty("MainStat").GetInt32()));
            foreach(var (stat,name) in new[]{(3u,"Vitality"),(6u,"Piety"),(19u,"Tenacity"),(22u,"DirectHit"),(27u,"CriticalHit"),(44u,"Determination"),(45u,"SkillSpeed"),(46u,"SpellSpeed")})
                Assert.That(p.Attributes[stat],Is.EqualTo(expected.GetProperty(name).GetInt32()),name);
            foreach(var (stat,name) in new[]{(1u,"Strength"),(2u,"Dexterity"),(4u,"Intelligence"),(5u,"Mind")})
                Assert.That(p.Attributes[stat],Is.EqualTo(expected.GetProperty("PrimaryStats").GetProperty(name).GetProperty("Value").GetInt32()),name);
            Assert.That(p.Numeric.WeaponDamage,Is.EqualTo(120));Assert.That(p.NativeValidated,Is.False);
        });
    }

    [TestCaseSource(nameof(Jobs))]
    public void ConfiguredWeaponFrameMatchesTheIndependentlyRetainedGear(uint job)
    {
        NpcCombatPresets.TryGet(job, out var plain);
        foreach (var roster in new uint[][] { [job], [job, 21, 28, 22, 23, 25] })
        {
            var selected = CombatConfiguredPartyAttributes.ComposeNpc(plain!, roster);
            var frame = CombatAutoAttackProfiles.ConfiguredWeaponFrame(selected, roster);
            var reference = CombatAttributeProfile.Compose(Request(job) with { PartyBonusPercent = CombatConfiguredPartyAttributes.Bonus(roster) });
            if (roster.Length == 1)
            {
                var practice = CombatAutoAttackProfiles.PracticeWeaponFrame(plain!);
                Assert.That(practice.PartyBonusPercent, Is.Zero);
                Assert.That(practice.Attributes, Is.EquivalentTo(reference.Attributes));
                Assert.That(practice.Weapon with { Source = reference.Weapon.Source }, Is.EqualTo(reference.Weapon));
            }
            Assert.That(frame.Attributes, Is.EquivalentTo(reference.Attributes));
            Assert.That(frame.Weapon.DelayMilliseconds, Is.EqualTo(reference.Weapon.DelayMilliseconds));
            Assert.That(frame.Weapon.PhysicalDamage, Is.EqualTo(reference.Weapon.PhysicalDamage));
        }
    }

    [Test]
    public void PracticeWeaponAndPetRejectAlteredOrMismatchedOwners()
    {
        NpcCombatPresets.TryGet(31, out var machinist);
        NpcCombatPresets.TryGet(32, out var darkKnight);
        var weapon = CombatAutoAttackProfiles.PracticeWeaponFrame(machinist!);
        var altered = machinist! with { DirectHit = machinist.DirectHit + 1 };
        Assert.Throws<InvalidOperationException>(() => CombatAutoAttackProfiles.PracticeWeaponFrame(altered));
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.PresetPetOwner(weapon, darkKnight!));
    }

    [TestCaseSource(nameof(Jobs))]
    public void AllJobsHaveIndependent100BaseAndNoImplicitDownsync(uint job)
    {
        var request=Request(job) with{Profile=CombatAttributeProfile.Unsynced100};
        var composed=CombatAttributeProfile.Compose(request);var rules=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==job);
        Assert.Multiple(()=>
        {
            Assert.That(composed.Level,Is.EqualTo(100));Assert.That(composed.ItemLevel,Is.Null);
            Assert.That(composed.Numeric.BaseMain,Is.EqualTo(440));Assert.That(composed.Numeric.BaseSub,Is.EqualTo(420));
            Assert.That(composed.Numeric.LevelDiv,Is.EqualTo(2780));
            Assert.That(composed.Attributes[1],Is.EqualTo(440*rules.MainModifiers[1]/100+2+request.Equipment.Sum(i=>i.BaseStats.GetValueOrDefault(1u))));
        });
    }

    [Test]
    public void DsrCapsBaseGearAndWeaponAndRemovesAllMateriaOnlyAbove605()
    {
        var request=Request();var items=request.Equipment.ToArray();var index=Array.FindIndex(items,i=>i.Slot=="mainHand");var old=items[index];
        var stats=new Dictionary<uint,int>(old.BaseStats){[27]=500};var caps=new Dictionary<uint,int>(stats){[27]=200};
        items[index]=old with{ItemLevel=760,BaseStats=stats,EffectiveMateria=new Dictionary<uint,int>{{27,36},{22,36}},TargetCaps=new Dictionary<uint,int>(caps){[22]=200}};
        request=request with{Equipment=items,Weapon=request.Weapon with{ItemLevel=760,PhysicalDamage=150,MagicalDamage=150}};
        var synced=CombatAttributeProfile.Compose(request);var current=CombatAttributeProfile.Compose(request with{Profile=CombatAttributeProfile.Unsynced100});
        Assert.Multiple(()=>
        {
            Assert.That(current.Attributes[27]-synced.Attributes[27],Is.EqualTo(356));
            Assert.That(current.Attributes[22]-synced.Attributes[22],Is.EqualTo(56));
            Assert.That(synced.Weapon.PhysicalDamage,Is.EqualTo(120));Assert.That(current.Weapon.PhysicalDamage,Is.EqualTo(150));
        });
        items[index]=items[index] with{ItemLevel=605};request=request with{Weapon=request.Weapon with{ItemLevel=605}};
        Assert.That(CombatAttributeProfile.Compose(request).Attributes[27],Is.EqualTo(synced.Attributes[27]+336));
    }

    [Test]
    public void MedicineUsesPartyAdjustedAttributeAndItsOwnQualityCap()
    {
        var baseline=CombatAttributeProfile.Compose(Request() with{PartyBonusPercent=5});
        var nq=CombatAttributeProfile.Compose(Request() with{PartyBonusPercent=5,Medicine=new(39727,false)});
        var hq=CombatAttributeProfile.Compose(Request() with{PartyBonusPercent=5,Medicine=new(39727,true)});
        Assert.Multiple(()=>
        {
            Assert.That(baseline.Numeric.MainStat,Is.EqualTo(2756));
            Assert.That(nq.MedicineBonuses[1],Is.EqualTo(209));Assert.That(hq.MedicineBonuses[1],Is.EqualTo(262));
            Assert.That(hq.Numeric.MainStat,Is.EqualTo(3018));
            Assert.That(hq.HitAttributes,Is.EqualTo(baseline.HitAttributes));
        });
    }

    [Test]
    public void FoodUsesPrePartyVitalityAndMedicineUsesAfterFoodValues()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==3&&p.Relative&&p.MaxHQ>=290));
        var p=food.Parameters.Single(p=>p.Stat==3);var plain=CombatAttributeProfile.Compose(Request());
        var result=CombatAttributeProfile.Compose(Request() with{PartyBonusPercent=5,Food=new(food.ItemId,true),Medicine=new(39729,true)});
        var expected=Math.Min(p.MaxHQ,plain.Attributes[3]*p.ValueHQ/100);
        Assert.That(result.FoodBonuses[3],Is.EqualTo(expected));
        Assert.That(result.Attributes[3],Is.EqualTo(plain.Attributes[3]*105/100+expected+result.MedicineBonuses[3]));
    }

    [Test]
    public void RejectsIncompleteAndForeignAttributeContracts()
    {
        var r=Request();
        foreach(var bad in new[]{r with{Profile="legacy100"},r with{GameVersion="unknown"},r with{JobId=36},r with{TribeId=0},
            r with{PartyBonusPercent=6},r with{Equipment=r.Equipment.Skip(1).ToArray()},r with{Medicine=new(4551,true)},r with{Food=new(39727,true)},
            r with{Weapon=r.Weapon with{ItemId=1}}})
            Assert.Throws<InvalidOperationException>(()=>CombatAttributeProfile.Compose(bad));
    }

    [TestCase(48,10702)]
    [TestCase(49,10603)]
    public void DecodesItemFoodAndQualityWithoutPretendingToObserveInventory(int status,int parameter)
    {
        var choice=CombatAttributeReader.DecodeConsumable((ushort)status,(ushort)parameter);
        var rule=CombatAttributeRules.Embedded.Consumables.Single(c=>c.ItemId==choice.ItemId);
        Assert.That(choice.HighQuality,Is.True);Assert.That(rule.ItemFoodId,Is.EqualTo(parameter-10000));Assert.That(rule.StatusId,Is.EqualTo(status));
    }

    [TestCase(new uint[]{19,21,24,28,22,30,23,25},5)]
    [TestCase(new uint[]{22,30},1)]
    [TestCase(new uint[]{22},0)]
    public void PartyCountsFiveCombatRolesIncludingDexterityMelee(uint[] jobs,int expected)=>Assert.That(CombatAttributeReader.PartyPercent(jobs),Is.EqualTo(expected));

    [Test]
    public void VersionedReaderAllowsOrdinary100GearWithoutChangingLegacyGate()
    {
        Assert.That(CombatEquipmentReader.AttributeItemResolved(false,1,0,30000,100),Is.True);
        Assert.That(CombatEquipmentReader.BasicItemResolved(false,1,0,30000,100),Is.False);
        Assert.That(CombatEquipmentReader.AttributeItemResolved(true,1,0,30000,100),Is.False);
    }

    [Test]
    public void DsrMedicineRetainsCalibratedNpcStatsAndSinglePartyBonus()
    {
        foreach(var job in CombatJobCatalog.Jobs)
        {
            Assert.That(NpcCombatPresets.TryGet(job.JobId,out var preset),Is.True);
            var roster=new uint[]{21,19,24,28,22,34,23,25};
            roster[0]=job.JobId;
            var composed=CombatConfiguredPartyAttributes.ComposeNpc(preset!,roster);
            var medicine=CombatMedicineProfile.FromNpc(composed);
            Assert.That(medicine.BaselineNumeric,Is.EqualTo(composed.Profile));
            Assert.That(medicine.BoostedNumeric.MainStat-composed.Profile.MainStat,Is.EqualTo(262));
            Assert.That(medicine.BoostedNumeric with{MainStat=composed.Profile.MainStat},Is.EqualTo(composed.Profile));
            medicine.Validate(composed.Profile,new(composed.CriticalHit,composed.DirectHit,composed.Profile.Determination,composed.SkillSpeed,composed.SpellSpeed));
        }
        var captured=CombatAttributeProfile.Compose(Request() with{PartyBonusPercent=5});
        var actual=CombatMedicineProfile.FromSnapshot(captured);
        Assert.That(actual.Baseline,Is.EqualTo(captured));
        Assert.That(actual.Boosted.Numeric.MainStat-captured.Numeric.MainStat,Is.EqualTo(262));
        Assert.That(actual.Boosted.HitAttributes,Is.EqualTo(captured.HitAttributes));
    }

    [Test]
    public void MedicineAffectsAttributeFormulaOnlyWhenSourceSnapshotContainsTincture()
    {
        var context=CombatMedicineProfile.Create(Request() with{PartyBonusPercent=5},new(39727,true));
        var baseline=context.Baseline;
        var input=new CombatHitInput(CombatHitSettlement.Level90,1,"direct",230,0,230,[],1,0,0,false,false,true,true,false,false,false,
            29.9,29.9,30.6,baseline.HitAttributes);
        var rolls=new CombatHitRolls(.999m,.999m,1);
        var plain=CombatHitSettlement.Direct(baseline.Numeric,DirectFormula.PhysicalDamage,input,rolls,context);
        var boosted=CombatHitSettlement.Direct(baseline.Numeric,DirectFormula.PhysicalDamage,input with{TinctureRequiresAttributeProfile=true},rolls,context);
        Assert.That(boosted.Steps["medicineMainStatBonus"],Is.EqualTo(262));Assert.That(plain.Steps["medicineMainStatBonus"],Is.Zero);
        Assert.That(boosted.Amount,Is.EqualTo(DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage,230,context.Boosted.Numeric)).Amount));
        Assert.That(boosted.Amount,Is.GreaterThan(plain.Amount));
        Assert.Throws<InvalidOperationException>(()=>CombatHitSettlement.Direct(baseline.Numeric with{MainStat=baseline.Numeric.MainStat+1},DirectFormula.PhysicalDamage,input,rolls,context));
        Assert.Throws<InvalidOperationException>(()=>CombatMedicineProfile.Create(Request(),new(39730,true)));
        Assert.Throws<InvalidOperationException>(()=>CombatMedicineProfile.Create(Request() with{Medicine=new(39727,true)},new(39727,true)));
    }

    [Test]
    public void LivePanelVerificationRejectsWrongJobAndEvenSinglePointDrift()
    {
        var composed=CombatAttributeProfile.Compose(Request());var a=composed.Attributes;
        var actual=JsonSerializer.Deserialize<AnoMech.Core.Native.Interfaces.CombatStatsSnapshot>("{\"EntityId\":7}")! with{
            ClassJobId=22,EffectiveLevel=90,Strength=a[1],Dexterity=a[2],Vitality=a[3],Intelligence=a[4],Mind=a[5],Piety=a[6],
            Tenacity=a[19],DirectHit=a[22],CriticalHit=a[27],Determination=a[44],SkillSpeed=a[45],SpellSpeed=a[46]};
        Assert.That(CombatAttributeReader.MatchesCurrent(actual,composed),Is.True);
        Assert.That(CombatAttributeReader.MatchesCurrent(actual with{ClassJobId=20},composed),Is.False);
        Assert.That(CombatAttributeReader.MatchesCurrent(actual with{Vitality=actual.Vitality+1},composed),Is.False);
        Assert.That(CombatAttributeReader.MatchesCurrent(actual with{CriticalHit=actual.CriticalHit-1},composed),Is.False);
        Assert.Throws<InvalidOperationException>(()=>CombatAttributeReader.DecodeConsumable(48,10000));
        Assert.Throws<InvalidOperationException>(()=>CombatAttributeReader.DecodeConsumable(48,9999));
    }

    [TestCase(75,2066,2272)] [TestCase(50,1377,1514)]
    public void MedicineAndWeaknessUseTheSameAttributeFlooringOrder(int percent,int plain,int boosted)
    {
        var medicine=CombatMedicineProfile.Create(Request() with{PartyBonusPercent=5},new(39727,true));
        var baseline=CombatAttributeProfile.WithPrimaryPenalty(medicine.Baseline,percent);
        var input=new CombatHitInput(CombatHitSettlement.Level90,1,"direct",230,0,230,[],1,0,0,false,false,true,true,false,false,true,
            0,0,1,medicine.Baseline.HitAttributes);
        var hit=CombatHitSettlement.Direct(baseline,DirectFormula.PhysicalDamage,input,new(.999m,.999m,1),medicine,percent);
        Assert.That(baseline.MainStat,Is.EqualTo(plain));Assert.That(hit.Steps["mainStat"],Is.EqualTo(boosted));
        Assert.That(hit.Amount,Is.EqualTo(DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage,230,medicine.Boosted.Numeric with{MainStat=boosted})).Amount));
        Assert.Throws<InvalidOperationException>(()=>CombatHitSettlement.Direct(baseline,DirectFormula.PhysicalDamage,input,new(.999m,.999m,1),medicine));
    }
}
