#nullable enable
using System;
using System.Collections.Generic;
namespace AnoMech.Control;
internal sealed class PracticeSupportProbeReservations
{
    private object? run;
    private readonly HashSet<uint> actions=[];
    internal bool CanReserve(object? current,uint action)=>current!=null&&action!=0&&(!ReferenceEquals(run,current)||!actions.Contains(action));
    internal void Reserve(object current,uint action)
    {
        if(!CanReserve(current,action))throw new InvalidOperationException("This action already had a native input attempt in this run; inspect its result without replay.");
        if(!ReferenceEquals(run,current)){run=current;actions.Clear();}
        actions.Add(action);
    }
}
