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
        private CardMotion? motion;
        internal void MoveTo(Prop prop, CardMotion? card)
        {
            if (Target == prop && motion == card) return;
            if (Target.Dye != prop.Dye) Stained = false;
            motion = card;
            Start = Current; Target = prop; Elapsed = card == null ? 0 : 1; Dirty = true;
        }
        internal void Tick(float delta, Vector3 origin, TableLayout layout)
        {
            if (motion != null && (Dirty || motion.Moving || Current != Target.Pose))
            {
                Current = motion.Apply(Target.Pose);
                Dirty = true;
            }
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
                var pose = layout.WorldPose(Target.Key, Current);
                Object->Position=origin+pose.Position;
                Object->Rotation=pose.Rotation;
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
    private Dictionary<string, CardMotion> cards = new(StringComparer.Ordinal);
    private readonly Vector3 origin;
    private readonly TableLayout layout;
    internal WorldModels(Vector3 origin, TableLayout layout) => (this.origin, this.layout) = (origin, layout);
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
    internal void Sync(SceneFrame frame, TableChange change, bool leftBot, bool rightBot)
    {
        var wanted=new HashSet<string>(StringComparer.Ordinal);
        var next = new Dictionary<string, CardMotion>(frame.Cards.Count, StringComparer.Ordinal);
        int group = 0, end = 0;
        CardMotion? motion = null;
        for(int index=0; index<frame.Models.Count; index++)
        {
            if (index == end) motion = null;
            if (group < frame.Cards.Count && frame.Cards[group].First == index)
            {
                var card = frame.Cards[group++];
                motion = CardMotion.Plan(card, change, cards);
                next.Add(card.Key, motion);
                end = index + card.Count;
            }
            var prop = frame.Models[index];
            if (!layout.Visible(prop.Key, leftBot, rightBot)) continue;
            if(!wanted.Add(prop.Key)) throw new InvalidOperationException("Duplicate scene key "+prop.Key);
            // Carry the already-loaded boards into a local throw. Changing from a
            // rack to a play key must not hide the first frames behind a model load.
            if (change.PlayedBy == Round.Me && prop.Key.StartsWith("play.", StringComparison.Ordinal)
                && !live.ContainsKey(prop.Key) && live.Remove("hand" + prop.Key[4..], out var held))
                live.Add(prop.Key, held);
            if(live.TryGetValue(prop.Key,out var old))
            {
                if(old.Target.Model==prop.Model) { old.MoveTo(prop,motion); continue; }
                live.Remove(prop.Key); old.Free();
            }
            var obj=BgObject.Create(Prop.GamePath(prop.Model),"Starlit");
            if(obj==null) throw new InvalidOperationException("Model allocation failed "+prop.Model);
            var instance=new Instance(prop,obj); live.Add(prop.Key,instance);
            instance.MoveTo(prop,motion); instance.Tick(0,origin,layout);
        }
        cards = next;
        foreach(var name in live.Keys.Where(k=>!wanted.Contains(k)).ToArray())
        { var old=live[name]; live.Remove(name); old.Free(); }
    }
    internal void Tick(float seconds)
    {
        foreach (var card in cards.Values) if (card.Moving) card.Tick(seconds);
        foreach(var entry in live.Values) entry.Tick(seconds,origin,layout);
    }
    internal Face HitArea(Target target) => target.Card != null && cards.TryGetValue(target.Card, out var card)
        ? card.Current : target.Area;
    public void Dispose()
    {
        foreach(var key in live.Keys.ToArray()) { var old=live[key]; live.Remove(key); old.Free(); }
    }
}
