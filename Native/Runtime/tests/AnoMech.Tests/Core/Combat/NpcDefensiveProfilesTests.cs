using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class NpcDefensiveProfilesTests
{
    private static JsonDocument Evidence(uint job=28)
    {
        for(DirectoryInfo? directory=new(TestContext.CurrentContext.TestDirectory);directory!=null;directory=directory.Parent)
        {
            var path=Path.Combine(directory.FullName,job is 19 or 21 or 24 or 28 or 22 or 20 or 23 or 25 or 27
                ? NpcDefensiveProfiles.Evidence : NpcDefensiveProfiles.AllJobsEvidence);
            if(File.Exists(path))return JsonDocument.Parse(File.ReadAllText(path));
        }
        throw new FileNotFoundException("Actual CN NPC defense export must be available.");
    }

    [TestCase(21u,4492,4492,1095)] [TestCase(19u,4492,4492,1095)]
    [TestCase(24u,1800,3145,400)] [TestCase(28u,1800,3145,400)]
    [TestCase(22u,3145,2473,400)] [TestCase(20u,2473,2473,400)]
    [TestCase(23u,2473,2473,400)] [TestCase(25u,1800,3145,400)] [TestCase(27u,1800,3145,400)]
    [TestCase(32u,4492,4492,1095)] [TestCase(37u,4492,4492,1095)]
    [TestCase(33u,1800,3145,400)] [TestCase(40u,1800,3145,400)]
    [TestCase(30u,2473,2473,400)] [TestCase(34u,2473,2473,400)]
    [TestCase(39u,3145,2473,400)] [TestCase(41u,2473,2473,400)]
    [TestCase(31u,2473,2473,400)] [TestCase(38u,2473,2473,400)]
    [TestCase(35u,1800,3145,400)] [TestCase(42u,1800,3145,400)]
    public void EveryJobUsesItsOwnCompleteCnEquipmentDefenseAndSameExportedTenacity(uint job,int physical,int magical,int tenacity)
    {
        using var evidence=Evidence(job);
        var row=evidence.RootElement.EnumerateArray().Single(row=>row.GetProperty("Job").GetUInt32()==job);
        Assert.That(NpcDefensiveProfiles.TryGet(job,90,out var profile,out _),Is.True);
        Assert.That(profile!.EquipmentPhysicalDefense,Is.EqualTo(physical));
        Assert.That(profile.EquipmentMagicalDefense,Is.EqualTo(magical));
        Assert.That(profile.Tenacity,Is.EqualTo(tenacity));
        Assert.That(profile.EquipmentPhysicalDefense,Is.EqualTo(row.GetProperty("EquipmentPhysicalDefense").GetInt32()));
        Assert.That(profile.EquipmentMagicalDefense,Is.EqualTo(row.GetProperty("EquipmentMagicalDefense").GetInt32()));
        Assert.That(profile.Tenacity,Is.EqualTo(row.GetProperty("Tenacity").GetInt32()));
        Assert.That(profile.TenacityApplies,Is.EqualTo(row.GetProperty("TenacityApplies").GetBoolean()));
        Assert.That(profile.GameVersion,Is.EqualTo(row.GetProperty("GameVersion").GetString()));
        Assert.That(profile.Level,Is.EqualTo(90));Assert.That(profile.TargetItemLevel,Is.EqualTo(605));
        Assert.That(profile.NativeValidated,Is.False);Assert.That(profile.CompleteIncomingContext,Is.False);
        Assert.That(NpcCombatPresets.TryGet(job,out var preset),Is.True);
        Assert.That(profile.Tenacity,Is.EqualTo(preset!.Profile.Tenacity));
        Assert.That(profile.TenacityApplies,Is.EqualTo(preset.Profile.TenacityApplies));
        var gear=row.GetProperty("Gear").EnumerateArray().ToArray();
        Assert.That(400+gear.Sum(item=>item.GetProperty("Stats").TryGetProperty("19",out var value)?value.GetInt32():0),Is.EqualTo(tenacity));
        Assert.That(gear.Length,Is.EqualTo(job==19?12:11));
        Assert.That(gear.Select(item=>item.GetProperty("Slot").GetString()).Distinct().Count(),Is.EqualTo(gear.Length));
        var physicalSum=0;var magicalSum=0;
        foreach(var item in gear)
        {
            var defense=item.GetProperty("Defense");
            Assert.That(defense.GetProperty("CanBeHq").GetBoolean(),Is.False);
            var physicalBefore=defense.GetProperty("SheetPhysicalDefense").GetInt32()+defense.GetProperty("BasePhysicalBonus").GetInt32();
            var magicalBefore=defense.GetProperty("SheetMagicalDefense").GetInt32()+defense.GetProperty("BaseMagicalBonus").GetInt32();
            Assert.That(defense.GetProperty("PhysicalDefenseBeforeSync").GetInt32(),Is.EqualTo(physicalBefore));
            Assert.That(defense.GetProperty("MagicalDefenseBeforeSync").GetInt32(),Is.EqualTo(magicalBefore));
            var physicalCap=EquipmentSyncCalculator.CalculateDefenseSlotCap(defense.GetProperty("TargetItemLevelDefense").GetInt32(),
                defense.GetProperty("PhysicalMeldPercent").GetInt32(),defense.GetProperty("PhysicalSlotPercent").GetInt32());
            var magicalCap=EquipmentSyncCalculator.CalculateDefenseSlotCap(defense.GetProperty("TargetItemLevelMagicDefense").GetInt32(),
                defense.GetProperty("MagicalMeldPercent").GetInt32(),defense.GetProperty("MagicalSlotPercent").GetInt32());
            Assert.That(defense.GetProperty("TargetPhysicalCap").GetInt32(),Is.EqualTo(physicalCap));
            Assert.That(defense.GetProperty("TargetMagicalCap").GetInt32(),Is.EqualTo(magicalCap));
            var above=item.GetProperty("ItemLevel").GetInt32()>605;
            var selectedPhysical=above?Math.Min(physicalBefore,physicalCap):physicalBefore;
            var selectedMagical=above?Math.Min(magicalBefore,magicalCap):magicalBefore;
            Assert.That(defense.GetProperty("PhysicalDefense").GetInt32(),Is.EqualTo(selectedPhysical));
            Assert.That(defense.GetProperty("MagicalDefense").GetInt32(),Is.EqualTo(selectedMagical));
            physicalSum+=selectedPhysical;magicalSum+=selectedMagical;
        }
        Assert.That(physicalSum,Is.EqualTo(physical));Assert.That(magicalSum,Is.EqualTo(magical));
    }

    [Test]
    public void ActualAtTargetArmorAndAccessoryAreNotClampedWhileAboveTargetRingUsesExplicitZeroCap()
    {
        using var source=Evidence();
        var scholar=source.RootElement.EnumerateArray().Single(row=>row.GetProperty("Job").GetUInt32()==28);
        var gear=scholar.GetProperty("Gear").EnumerateArray().ToArray();
        var body=gear.Single(item=>item.GetProperty("Slot").GetString()=="body");
        Assert.That(body.GetProperty("ItemId").GetUInt32(),Is.EqualTo(38983));
        Assert.That(body.GetProperty("ItemLevel").GetInt32(),Is.EqualTo(605));
        Assert.That(body.GetProperty("Defense").GetProperty("SheetPhysicalDefense").GetInt32(),Is.EqualTo(424));
        Assert.That(body.GetProperty("Defense").GetProperty("TargetPhysicalCap").GetInt32(),Is.EqualTo(423));
        Assert.That(body.GetProperty("Defense").GetProperty("PhysicalDefense").GetInt32(),Is.EqualTo(424));
        var accessory=gear.Single(item=>item.GetProperty("Slot").GetString()=="rightRing");
        Assert.That(accessory.GetProperty("Defense").GetProperty("SheetPhysicalDefense").GetInt32(),Is.EqualTo(1));
        Assert.That(accessory.GetProperty("Defense").GetProperty("PhysicalDefense").GetInt32(),Is.EqualTo(1));
        var synced=gear.Single(item=>item.GetProperty("Slot").GetString()=="leftRing");
        Assert.That(synced.GetProperty("ItemLevel").GetInt32(),Is.EqualTo(610));
        Assert.That(synced.GetProperty("Defense").GetProperty("TargetPhysicalCap").GetInt32(),Is.Zero);
        Assert.That(synced.GetProperty("Defense").GetProperty("PhysicalDefense").GetInt32(),Is.Zero);
    }

    [TestCase(19u,317u)] [TestCase(21u,318u)] [TestCase(32u,319u)] [TestCase(37u,320u)]
    public void TankPassiveUsesActualCnMatchingTraitAndDescriptionRatherThanInferringFromRole(uint job,uint trait)
    {
        using var source=Evidence(job);
        var row=source.RootElement.EnumerateArray().Single(row=>row.GetProperty("Job").GetUInt32()==job).GetProperty("IncomingPassive");
        Assert.That(row.GetProperty("TraitId").GetUInt32(),Is.EqualTo(trait));
        Assert.That(row.GetProperty("Level").GetInt32(),Is.EqualTo(1));
        Assert.That(row.GetProperty("Value").GetInt32(),Is.EqualTo(-20));
        Assert.That(row.GetProperty("AppliesToJob").GetBoolean(),Is.True);
        Assert.That(row.GetProperty("DescriptionMacro").GetString(),Does.Contain("伤害减轻20%"));
        Assert.That(NpcDefensiveProfiles.TryGet(job,90,out var profile,out _),Is.True);
        Assert.That(profile!.IncomingPassive!.TraitId,Is.EqualTo(trait));
        Assert.That(profile.IncomingPassive.Numerator,Is.EqualTo(80));
        Assert.That(profile.IncomingPassive.Denominator,Is.EqualTo(100));
        Assert.That(profile.PassiveUnsupportedReason,Is.Empty);
    }

    [Test]
    public void NonTankUnknownPassiveRemainsNullAndUnknownJobOrLevelHasNoFallbackProfile()
    {
        foreach(var job in CombatJobCatalog.Jobs.Where(job=>job.Role!="tank").Select(job=>job.JobId))
        {
            Assert.That(NpcDefensiveProfiles.TryGet(job,90,out var profile,out _),Is.True);
            Assert.That(profile!.IncomingPassive,Is.Null);
            Assert.That(profile.PassiveUnsupportedReason,Does.Contain("unknown"));
        }
        Assert.That(NpcDefensiveProfiles.TryGet(36,90,out var unknown,out _),Is.False);Assert.That(unknown,Is.Null);
        Assert.That(NpcDefensiveProfiles.TryGet(28,100,out _,out _),Is.False);
        Assert.That(NpcDefensiveProfiles.TryGet(0,90,out _,out _),Is.False);
    }
}
