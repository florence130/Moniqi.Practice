#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

internal static class CombatNativeStatusPreservation
{
    // Jog is a simulator-owned movement effect and must expire when combat starts.
    internal static bool Retained(ushort id, ushort param) =>
        id != Combat.CombatCnSprintLifecycle.JogStatus && CombatAttributeReader.NonCombatStatus(id, param);

    internal static IReadOnlyList<StatusSlot> Compose(bool actualDsrOwner,IReadOnlyList<StatusSlot> requested,
        IReadOnlyList<StatusSlot> current)
    {
        if(!actualDsrOwner)return requested;
        if(requested.Count>60||current.Count>60)throw new InvalidOperationException("Native status capacity exceeded.");
        var retained=current.Select((status,index)=>(status,index))
            .Where(s=>Retained(s.status.StatusId,s.status.Param)).ToArray();
        if(retained.Length==0)return requested;
        if(retained.GroupBy(s=>s.status.StatusId).Any(g=>g.Count()!=1))
            throw new InvalidOperationException("Duplicate retained non-combat status.");
        var result=new StatusSlot[60];
        for(var i=0;i<requested.Count;i++)result[i]=requested[i];
        foreach(var (status,index) in retained)
        {
            var matches=Enumerable.Range(0,result.Length).Where(i=>result[i].StatusId==status.StatusId).ToArray();
            if(matches.Length>1||matches.Length==1&&result[matches[0]]!=status)
                throw new InvalidOperationException("Simulator status conflicts with an existing non-combat status.");
            if(matches.Length==1)continue;
            var free=result[index].StatusId==0?index:Array.FindIndex(result,s=>s.StatusId==0);
            if(free<0)throw new InvalidOperationException("No native status slot available without losing a retained non-combat status.");
            result[free]=status;
        }
        return result;
    }
}
