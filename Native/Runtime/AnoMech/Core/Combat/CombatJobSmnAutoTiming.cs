#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private IReadOnlyDictionary<string,decimal>? SmnAutoTiming(JsonElement potency)
    {
        if(!potency.TryGetProperty("smnAutoApplication",out var tag))return null;
        var timingProfile=hitSettlement?.SmnAutoApplicationProfileId;
        var expectedProfile=profile.Level switch
        {
            90 => "cn-2026.10.06-smn-auto-application90-v1",
            100 => "cn-2026.10.06-smn-auto-application100-v1",
            _ => null
        };
        uint action=potency.GetProperty("actionId").GetUInt32();
        bool solar=profile.Level==100 && action==36993;
        decimal delay=solar ? .803m : 1.025m;
        var sourceTime=potency.GetProperty("sourceTime").GetDouble();
        var snapshotTime=potency.GetProperty("snapshotTime").GetDouble();
        var applicationTime=potency.GetProperty("applicationTime").GetDouble();
        if(job!="SMN"||expectedProfile==null||timingProfile!=expectedProfile||tag.GetProperty("profile").GetString()!=timingProfile||
            !solar&&action is not (7428 or 16519)||potency.GetProperty("base").GetDecimal()!=(solar ? 160 : 150)||
            !double.IsFinite(sourceTime)||!double.IsFinite(snapshotTime)||!double.IsFinite(applicationTime)||
            sourceTime<0||snapshotTime<sourceTime||tag.GetProperty("calculationTime").GetDouble()!=snapshotTime||
            tag.GetProperty("delay").GetDecimal()!=delay||Math.Abs(applicationTime-snapshotTime-(double)delay)>1e-7)
            throw new InvalidOperationException("SMN demi-auto timing lost its selected calculation/application contract.");
        return new Dictionary<string,decimal>
        {
            ["sourceTime"]=(decimal)sourceTime,["snapshotTime"]=(decimal)snapshotTime,["applicationTime"]=(decimal)applicationTime,
            ["smnAutoApplicationDelay"]=delay
        };
    }
}
