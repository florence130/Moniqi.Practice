#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public class CombatEquipment90
{
    public CombatAttributeSnapshot Attributes { get; }
    public PracticeJobProfile Practice { get; }
    public CombatAutoAttackProfile AutoAttack { get; }
    public IReadOnlyDictionary<uint,int> NativeAttributes { get; }
    public IReadOnlyList<uint>? ConfiguredPartyJobs { get; }
    internal CombatJobSync Sync { get; }
    internal CombatEquipment90(CombatAttributeSnapshot attributes, IReadOnlyList<uint>? configuredPartyJobs, string source,
        float? weaponRange = null)
    {
        Sync = CombatJobContracts.ForEquipment(attributes);
        if (attributes.Medicine != null || attributes.Food != null || attributes.FoodBonuses.Count != 0 || attributes.MedicineBonuses.Count != 0)
            throw new InvalidOperationException("A selected equipment baseline cannot contain an unclocked consumable.");
        Attributes=attributes;
        ConfiguredPartyJobs=configuredPartyJobs;
        var job=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==attributes.JobId);
        if(job.HpModifier is <1 or >200)throw new InvalidOperationException("Missing sourced job HP modifier.");
        var a=attributes.Attributes;
        var level = attributes.Level;
        var maxHealth = level == 80
            ? Level80DerivedStats.MaxHealth(a[3], job.HpModifier, job.Tank)
            : Level90DerivedStats.MaxHealth(a[3], job.HpModifier, job.Tank);
        Practice=new(attributes.JobId,level,attributes.Numeric,
            ImmutableDictionary<uint,int>.Empty.Add(68,(int)attributes.JobId).Add(72,level),
            a[46],a[45],a[6],a[3],maxHealth,10000,
            source+"; reference HP, no native calibration");
        var autoStat=job.PrimaryStat is 4 or 5?1u:job.PrimaryStat;
        var attack = CombatAutoAttackProfiles.Find(job.JobId) ?? throw new InvalidOperationException("Missing AA metadata.");
        AutoAttack = attack with
        {
            MainStat = a[autoStat], JobModifier = job.MainModifiers[autoStat], PhysicalDamage = attributes.Weapon.PhysicalDamage,
            DelayMilliseconds = attributes.Weapon.DelayMilliseconds, Range = weaponRange ?? attack.Range
        };
        var native=a.ToDictionary(p=>p.Key,p=>p.Value);
        native[20]=a[autoStat];
        native[33]=a[job.PrimaryStat==5?5u:4u];
        native[34]=a[5];
        NativeAttributes=native.ToImmutableDictionary();
    }
}

public sealed class CombatActualDsrProfile : CombatEquipment90
{
    public const string Contract = "cn-2026.10.06-actual-equipment-dsr90-v1";
    private CombatActualDsrProfile(CombatAttributeSnapshot attributes, IReadOnlyList<uint>? configuredPartyJobs = null)
        : base(attributes, configuredPartyJobs, configuredPartyJobs == null
            ? Contract + "; actual equipment and captured party composition"
            : CombatConfiguredPartyAttributes.Contract + "; actual equipment and configured local party composition")
    { }

    public static CombatActualDsrProfile Create(CombatAttributeSnapshot attributes)
    {
        if(attributes.Profile!=CombatAttributeProfile.Dsr90||attributes.Level!=90||attributes.ItemLevel!=605||
            attributes.Food!=null||attributes.Medicine!=null)
            throw new InvalidOperationException("Actual DSR runtime v1 requires a complete90/i605 snapshot without active food/medicine; their native clocks are a separate contract.");
        return new(attributes);
    }

    public static CombatActualDsrProfile CreateForParty(CombatAttributeSnapshot attributes, IReadOnlyList<uint> jobs)
    {
        var retained = jobs.ToImmutableArray();
        return new(CombatConfiguredPartyAttributes.Compose(attributes, retained),retained);
    }
}
