using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Starlit.World;

namespace Starlit.Stage;

// Instances are independent scene objects owned by the current visit. No layout edits, file
// replacement, custom renderer, event-object slots or object pointers from another stay.
internal sealed unsafe class WorldModels : IDisposable
{
    private sealed class Instance(Prop prop, BgObject* obj)
    {
        internal readonly BgObject* Object = obj;
        internal Prop Target = prop;
        internal ModelPose Start = prop.Pose, Current = prop.Pose;
        internal bool Ready, Stained, Dirty = true;
        internal float Elapsed = 1;
        internal void MoveTo(Prop prop)
        {
            if (Target == prop) return;
            if (Target.Dye != prop.Dye) Stained = false;
            Start = Current; Target = prop; Elapsed = 0; Dirty = true;
        }
        internal void Tick(float delta, Vector3 origin)
        {
            if (Ready && !Dirty && Elapsed>=1 && (Target.Dye==0 || Stained)) return;
            if (Elapsed < 1)
            {
                Elapsed = Math.Min(1,Elapsed+delta*8.0f);
                float t=Elapsed*Elapsed*(3-2*Elapsed);
                var end=Target.Pose;
                Current=new(Vector3.Lerp(Start.Position,end.Position,t),Quaternion.Slerp(Start.Rotation,end.Rotation,t),Vector3.Lerp(Start.Scale,end.Scale,t));
                Dirty=true;
            }
            if (Dirty)
            {
                Object->Position=origin+Current.Position;
                Object->Rotation=Current.Rotation;
                Object->Scale=Current.Scale;
                Object->IsTransformChanged=true;
            }
            if (Object->ModelResourceHandle == null || Object->ModelResourceHandle->LoadState != 7) return;
            if (Target.Dye!=0 && !Stained)
            {
                var rgb=Target.Dye;
                Stained=Object->TrySetStainColor(new ByteColor { R=(byte)(rgb>>16),G=(byte)(rgb>>8),B=(byte)rgb,A=255 });
                if (Stained) Dirty=true;
            }
            if (!Ready || Dirty) { Object->UpdateCulling(); Ready=true; Dirty=false; }
        }
        internal void Free()
        {
            Object->CleanupRender(); Object->Dtor(1);
        }
    }
    private readonly Dictionary<string, Instance> live = new(StringComparer.Ordinal);
    private readonly Vector3 origin;
    internal WorldModels(Vector3 origin) => this.origin=origin;
    internal int Count => live.Count;
    internal int Loaded => live.Values.Count(v=>v.Ready);
    internal int Dyed => live.Values.Count(v=>v.Stained);
    internal bool LoadedKey(string key) => live.TryGetValue(key,out var p)&&p.Ready;
    internal bool Resolve(Marker mark, out Vector3 point,out Face? face)
    {
        point=mark.Point;face=null;
        if (mark.Anchor==null) return true;
        if (!live.TryGetValue(mark.Anchor,out var instance) || !instance.Ready) return false;
        var end=instance.Target.Pose;
        var now=instance.Current;
        face=new Face(now.Position+Vector3.Transform(Vector3.UnitY,now.Rotation)*(1.5f*now.Scale.Y),now.Rotation,4*now.Scale.X,3*now.Scale.Y);
        if (instance.Elapsed>=1) return true;
        var local=Vector3.Transform(point-end.Position,Quaternion.Conjugate(end.Rotation))/end.Scale;
        point=now.Position+Vector3.Transform(local*now.Scale,now.Rotation);
        return true;
    }
    internal void Sync(SceneFrame frame)
    {
        var wanted=new HashSet<string>(StringComparer.Ordinal);
        foreach(var prop in frame.Models)
        {
            if(!wanted.Add(prop.Key)) throw new InvalidOperationException("Duplicate scene key "+prop.Key);
            if(live.TryGetValue(prop.Key,out var old))
            {
                if(old.Target.Model==prop.Model) { old.MoveTo(prop); continue; }
                live.Remove(prop.Key); old.Free();
            }
            var obj=BgObject.Create(Prop.GamePath(prop.Model),"Starlit");
            if(obj==null) throw new InvalidOperationException("Model allocation failed "+prop.Model);
            var instance=new Instance(prop,obj); live.Add(prop.Key,instance); instance.Tick(0,origin);
        }
        foreach(var name in live.Keys.Where(k=>!wanted.Contains(k)).ToArray())
        { var old=live[name]; live.Remove(name); old.Free(); }
    }
    internal void Tick(float seconds) { foreach(var entry in live.Values) entry.Tick(seconds,origin); }
    public void Dispose()
    {
        foreach(var key in live.Keys.ToArray()) { var old=live[key]; live.Remove(key); old.Free(); }
    }
}
