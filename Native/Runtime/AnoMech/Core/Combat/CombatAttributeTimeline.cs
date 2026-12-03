#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatAttributeChange(double At, CombatConsumableSelection? Food);
public sealed record CombatAttributeFrame(int Revision, double At, CombatAttributeSnapshot Attributes, CombatMedicineProfile? Medicine);

public sealed class CombatAttributeTimeline
{
    public const string Contract = "cn-2026.10.06-attribute-timeline-v1";
    public IReadOnlyList<CombatAttributeFrame> Frames { get; }
    public CombatAttributeTimeline(CombatAttributeSnapshot baseline, CombatMedicineProfile? medicine=null)
    {
        if(baseline.Medicine!=null||baseline.Food!=null)throw new InvalidOperationException("A constant runtime attribute context cannot retain a consumable without its clock.");
        medicine?.Validate(baseline.Numeric,baseline.HitAttributes);
        Frames=Array.AsReadOnly(new[]{new CombatAttributeFrame(0,0,baseline,medicine)});
    }
    public CombatAttributeTimeline(CombatAttributeRequest baseline,IReadOnlyList<CombatAttributeChange> changes,CombatConsumableSelection? medicine=null)
    {
        if(baseline.Medicine!=null||changes.Count>128||changes.Any(c=>!double.IsFinite(c.At)||c.At<=0||c.At>86400)||
            changes.Select(c=>c.At).Distinct().Count()!=changes.Count||!changes.Select(c=>c.At).SequenceEqual(changes.Select(c=>c.At).Order()))
            throw new InvalidOperationException("Attribute timeline requires an unmedicated baseline and ordered unique future changes.");
        var frames=new List<CombatAttributeFrame>();
        void Add(double at,CombatAttributeRequest request)
        {
            var context=medicine==null?null:CombatMedicineProfile.Create(request,medicine);
            frames.Add(new(frames.Count,at,context?.Baseline??CombatAttributeProfile.Compose(request),context));
        }
        Add(0,baseline);
        foreach(var change in changes)Add(change.At,baseline with{Food=change.Food});
        Frames=new ReadOnlyCollection<CombatAttributeFrame>(frames);
    }
    public CombatAttributeFrame At(double time)
    {
        if(!double.IsFinite(time)||time<0)throw new InvalidOperationException("Invalid attribute snapshot time.");
        return Frames.Last(f=>f.At<=time);
    }
    public void Validate(CombatNumericProfile profile,CombatHitAttributes attributes)
    {
        if(profile!=Frames[0].Attributes.Numeric||attributes!=Frames[0].Attributes.HitAttributes)
            throw new InvalidOperationException("The initial source profile differs from its attribute timeline.");
    }
    public object SourceFrames()=>Frames.Select(f=>new{revision=f.Revision,at=f.At,stats=new{
        criticalHit=f.Attributes.HitAttributes.CriticalHit,directHit=f.Attributes.HitAttributes.DirectHit,determination=f.Attributes.HitAttributes.Determination,
        skillSpeed=f.Attributes.HitAttributes.SkillSpeed,spellSpeed=f.Attributes.HitAttributes.SpellSpeed,piety=f.Attributes.Attributes[6]}}).ToArray();
}
