#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public const string AutoApplication90="cn-2026.10.06-auto-application90-v1";
    public const string AutoApplication100="cn-2026.10.06-auto-application100-v1";
    public string? AutoApplicationProfile { get; }
    public int ConfirmedAutoApplications { get; private set; }
    private readonly Dictionary<string,CombatActorToken> autoApplicationTargets=[];
    private readonly HashSet<(CombatActorToken Target, int Number)> recycledAutoSlots = [];
    private int autoRetiredThrough;

    private CombatAttributeSnapshot AutoAttributesAt(double snapshotTime)
        => hitSettlement?.Timeline?.At(snapshotTime).Attributes ?? hitSettlement?.PresetAutoAttributes
            ?? throw new InvalidOperationException("Missing original attributes for the weapon swing.");

    private CombatHitAttributes ExpectedAutoHitAttributes(CombatAttributeSnapshot equipment)
    {
        if (hitSettlement?.PresetAutoAttributes == null) return equipment.HitAttributes;
        if (!NpcCombatPresets.TryGet(equipment.JobId, out var preset) || preset == null)
            throw new InvalidOperationException("Unknown benchmark weapon owner.");
        // The preset has independently calibrated crit/DH. Keep the exported equipment
        // intact and use precisely the same hit stats as this actor's ordinary attacks.
        return equipment.HitAttributes with { CriticalHit = preset.CriticalHit, DirectHit = preset.DirectHit };
    }

    private CombatHitResult SettleAutoDamage(CombatNumericProfile numeric, CombatHitInput input, int primaryPercent)
    {
        if (hitSettlement?.RecordedEdenWeapon is { } observed)
        {
            var owner = CombatJobCatalog.Jobs.Single(entry => entry.Key == job);
            return CombatAutoSettlement.RecordedEdenDamage(numeric, owner.JobId, observed, input,
                hitSettlement.AutoRoll!(), MedicineAt(input), primaryPercent);
        }
        var equipment = AutoAttributesAt(input.SnapshotTime);
        var hitStats = AutoApplicationProfile == AutoApplication90 && hitSettlement!.Timeline != null
            ? equipment.HitAttributes : hitSettlement!.Attributes;
        return CombatAutoSettlement.Damage(AutoProfileId!, numeric, equipment, hitStats, input,
            hitSettlement.AutoRoll!(), MedicineAt(input), primaryPercent);
    }

    private void RetireAutoApplications()
    {
        if(AutoApplicationProfile!=null)
            autoRetiredThrough=dispatch(new{op="retireAutoApplications",id}).GetProperty("retiredThrough").GetInt32();
    }

    private object? PrepareAutoApplicationTarget(bool available)
    {
        if(AutoApplicationProfile==null||!available)return null;
        var target=autoTarget!;
        if(target.WorldId!=source.WorldId||target.Generation!=source.Generation)
            throw new InvalidOperationException("Auto target belongs to another native world generation.");
        if (AssignEnemyNumber(target, recycleInactive: AutoApplicationProfile == AutoApplication90) is not { } number)
        {
            if (AutoApplicationProfile == AutoApplication90) return null;
            throw new InvalidOperationException("Auto target needs an unused source enemy slot.");
        }
        var key=target.InstanceId.ToString("N");
        if(autoApplicationTargets.TryGetValue(key,out var previous)&&previous!=target)
            throw new InvalidOperationException("An auto target instance changed its native token.");
        if(!autoApplicationTargets.ContainsKey(key)&&autoApplicationTargets.Count>=256)
            throw new InvalidOperationException("Auto target retention capacity reached.");
        autoApplicationTargets[key]=target;
        return new{key,number};
    }

    private CombatActorToken? AutoApplicationTarget(JsonElement potency)
    {
        if(AutoApplicationProfile==null)return autoTarget;
        if(!potency.TryGetProperty("autoApplication",out var tag)||tag.GetProperty("profile").GetString()!=AutoApplicationProfile||
            tag.GetProperty("snapshotTime").GetDouble()!=potency.GetProperty("snapshotTime").GetDouble()||
            tag.GetProperty("sourceTime").GetDouble()!=potency.GetProperty("sourceTime").GetDouble()||
            !autoApplicationTargets.TryGetValue(tag.GetProperty("target").GetString()!,out var target))
            throw new InvalidOperationException("Auto application lost its original target or snapshot identity.");
        var instance=tag.GetProperty("instance").GetString()!;
        if(!instance.StartsWith("auto-",StringComparison.Ordinal)||!int.TryParse(instance.AsSpan(5),out var sequence)||sequence<1)
            throw new InvalidOperationException("Auto application has no valid retained sequence.");
        var targets = potency.GetProperty("targets");
        var number = tag.GetProperty("targetNumber").GetInt32();
        // releaseTarget removes the old number from pending source potencies. Only a
        // swing bearing that exact retired native identity may settle without a target.
        if (targets.GetArrayLength() == 0 && recycledAutoSlots.Contains((target, number))) return null;
        if (targets.GetArrayLength() != 1 || targets[0].GetInt32() != number)
            throw new InvalidOperationException("Auto application lost its original target or snapshot identity.");
        return sequence<=autoRetiredThrough?null:target;
    }

    private void ConfirmAutoApplication(JsonElement potency,CombatActorToken target,CombatResolutionResult receipt)
    {
        if(AutoApplicationProfile==null)return;
        if(AutoApplicationTarget(potency)!=target||receipt.State!="applied"||receipt.GlobalSequence==0||receipt.NominalAmount==0||
            receipt.TargetEntityId!=target.EntityId||receipt.SourceEntityId!=source.EntityId)
            throw new InvalidOperationException("Auto resource feedback requires an exact applied native response.");
        var tag=potency.GetProperty("autoApplication");
        var response=dispatch(new{op="confirmedAutoApplication",id,profile=AutoApplicationProfile,
            instance=tag.GetProperty("instance").GetString(),target=tag.GetProperty("target").GetString(),
            targetNumber=tag.GetProperty("targetNumber").GetInt32(),snapshotTime=tag.GetProperty("snapshotTime").GetDouble(),
            applicationTime=potency.GetProperty("applicationTime").GetDouble(),receipt=receipt.ExecutionId.ToString("N"),
            nominalDamage=receipt.NominalAmount,appliedDamage=receipt.AppliedDelta});
        if(!response.GetProperty("duplicate").GetBoolean())ConfirmedAutoApplications++;
        ReadState(response.GetProperty("state"));
    }
}
