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
        var profile=hitSettlement?.SmnAutoApplicationProfileId;
        var sourceTime=potency.GetProperty("sourceTime").GetDouble();
        var snapshotTime=potency.GetProperty("snapshotTime").GetDouble();
        var applicationTime=potency.GetProperty("applicationTime").GetDouble();
        if(job!="SMN"||profile!="cn-2026.10.06-smn-auto-application90-v1"||tag.GetProperty("profile").GetString()!=profile||
            potency.GetProperty("actionId").GetUInt32() is not (7428 or 16519)||potency.GetProperty("base").GetDecimal()!=150||
            !double.IsFinite(sourceTime)||!double.IsFinite(snapshotTime)||!double.IsFinite(applicationTime)||
            sourceTime<0||snapshotTime<sourceTime||tag.GetProperty("calculationTime").GetDouble()!=snapshotTime||
            tag.GetProperty("delay").GetDouble()!=1.025||Math.Abs(applicationTime-snapshotTime-1.025)>1e-7)
            throw new InvalidOperationException("SMN demi-auto timing lost its selected calculation/application contract.");
        return new Dictionary<string,decimal>
        {
            ["sourceTime"]=(decimal)sourceTime,["snapshotTime"]=(decimal)snapshotTime,["applicationTime"]=(decimal)applicationTime,
            ["smnAutoApplicationDelay"]=1.025m
        };
    }
}
