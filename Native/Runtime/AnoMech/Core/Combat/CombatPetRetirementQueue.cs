#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public sealed class CombatPetRetirementQueue(Func<int,CombatPetIdentity?> read,Action<int> destroy,Action<int> release,Func<nint> nativeContext)
{
    private sealed class Entry(CombatPetRetirementRequest request,nint context)
    {public CombatPetRetirementRequest Request=request;public nint Context=context;public int Frames;public bool Failed;}
    private readonly Dictionary<int,Entry> entries=[];
    public int Pending=>entries.Count;
    public string? Failure{get;private set;}
    public bool HasOwner(uint owner)=>entries.Values.Any(e=>e.Request.OwnerEntityId==owner);
    public void Schedule(CombatPetRetirementRequest request)
    {
        if(request.Slot is<0 or>=100||request.EntityId is 0 or 0xE0000000||request.OwnerEntityId is 0 or 0xE0000000||request.ModelCharaId==0)
            throw new ArgumentException("A reserved own pet slot and exact identity are required.");
        if(entries.TryGetValue(request.Slot,out var previous))
        {if(previous.Request!=request)throw new InvalidOperationException("A pending pet slot has another retirement owner.");return;}
        entries.Add(request.Slot,new(request,nativeContext()));
    }
    public void Tick()
    {
        foreach(var (slot,entry) in entries.ToArray())
        {
            if(entry.Failed)continue;
            try
            {
                if(entry.Context==0||nativeContext()!=entry.Context)throw new InvalidOperationException("Native pet manager identity changed during reserved-slot retirement.");
                var actual=read(slot);
                if(actual==null)
                {
                    if(++entry.Frames<20)continue;
                    release(slot);entries.Remove(slot);continue;
                }
                var expected=entry.Request;
                if(actual.EntityId!=expected.EntityId||actual.OwnerEntityId!=expected.OwnerEntityId||actual.ModelCharaId!=expected.ModelCharaId||actual.SubKind!=2)
                    throw new InvalidOperationException("Reserved pet slot contains another native identity; no foreign actor was modified.");
                destroy(slot);
                if(read(slot)!=null)throw new InvalidOperationException("Retired pet native absence did not read back.");
                release(slot);entries.Remove(slot);
            }
            catch(Exception error){entry.Failed=true;Failure=error.Message;}
        }
    }
}
