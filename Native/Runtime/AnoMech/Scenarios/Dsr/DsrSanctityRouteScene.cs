using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSanctityRouteScene
{
    private readonly Dictionary<uint,SimEnemy> originals=new();
    private readonly HashSet<uint> returned=new(),faded=new();
    private readonly Dictionary<Hazard,SimEnemy?> sources=new();
    private sealed record Landing(Hazard Hazard,Vector3 Destination){internal bool ObservedStart;}
    private readonly Dictionary<SimEnemy,Landing> landings=new();
    private float? firstHit;
    private SanctityRouteProfile profile;

    internal object Capture()=>new
    {
        Profile=profile.ToString(),FirstChargeAt=firstHit,
        Actors=originals.Select(p=>new{Oid=p.Key,p.Value.EntityId,Active=p.Value.IsActive,Returned=returned.Contains(p.Key),Faded=faded.Contains(p.Key),
            Position=new{p.Value.Position.X,p.Value.Position.Y,p.Value.Position.Z},
            Landing=landings.TryGetValue(p.Value,out var l)?new{l.ObservedStart,Action=25570,Destination=new{l.Destination.X,l.Destination.Y,l.Destination.Z}}:null}).ToArray()
    };

    internal void Update(DsrEncounter encounter,DsrSanctityIntroScene intro)
    {
        if(encounter.Phase!=Rules.Phase.P2Thordan){Clear();return;}
        profile=encounter.SanctityProfile;
        var gaze=encounter.Timeline.FirstOrDefault(e=>e.ActionId==25552&&e.Kind=="CastStart"&&e.Group=="P2SanctityOfTheWard");
        if(gaze==null)return;
        var at=gaze.At+4;firstHit=at;
        foreach(var oid in new uint[]{0x3139,0x3158,0x3130})
        {
            if(!originals.TryGetValue(oid,out var actor)&&intro.IntroductionActor(oid) is{} original)originals.Add(oid,actor=original);
            if(actor is not{IsActive:true,Dead:false,Health:>0})continue;
            var fade=oid==0x3130?at+.3f+3*1.8f+1.56f:at+2*2.1f+1.57f;
            if(encounter.Time>=fade)
            {
                if(faded.Add(oid))actor.FadeOut();
                continue;
            }
            if(encounter.Time>=gaze.At-4.23f&&encounter.Time<at&&actor.Proxy is{Exists:true,IsModelReady:true}&&returned.Add(oid))
            {
                if(oid!=0x3130)
                {
                    var p=profile==SanctityRouteProfile.PinnedAsuRoutes
                        ?encounter.PinnedSanctityRoutes.FirstOrDefault(r=>r.Oid==oid)?.Points[0]
                        :new Vec2(oid==0x3139?-5:5,0);
                    if(p is{} point)actor.SetPosition(new Placement(Position(point),oid==0x3139?0:MathF.PI));
                }
                actor.PlayActionTimeline(7747);
            }
            if(landings.TryGetValue(actor,out var landing)&&actor.Proxy is IActionTimelineReadback readback&&
                readback.TryReadActionTimeline(3201,out var playback)&&float.IsFinite(playback.Timestamp))
            {
                if(playback.Present)landing.ObservedStart=true;
                else if(landing.ObservedStart){actor.SetPosition(landing.Destination);landings.Remove(actor);}
            }
        }
        var charges=encounter.Hazards.Where(h=>h.ActionId==25570&&h.Resolve>=at-.001f&&h.Resolve<=at+4.201f).ToArray();
        for(var i=0;i<charges.Length;i++)
        {
            var h=charges[i];if(sources.ContainsKey(h))continue;
            var oid=profile==SanctityRouteProfile.PinnedAsuRoutes?(h.ActorKey=="SerAdelphel"?0x3139u:0x3158u):(i<3?0x3139u:0x3158u);
            sources.Add(h,originals.GetValueOrDefault(oid));
        }
        foreach(var h in encounter.Hazards.Where(h=>h.ActionId==25571&&h.Resolve>=at&&h.Resolve<at+6))
            sources.TryAdd(h,originals.GetValueOrDefault(0x3130u));
    }

    internal bool TrySource(Cue cue,SimWorld world,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||h.ActionId!=cue.ActionId||!sources.TryGetValue(h,out var original))return false;
        if(original is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}}&&returned.Contains(original.BNpcBaseId)&&!faded.Contains(original.BNpcBaseId)&&
            (h.ActionId!=25571||world.Party.Get(h.TargetSlot) is{IsActive:true,Dead:false,Health:>0}))
        {
            actor=original;
            actor.SetPosition(new Placement(Position(h.Origin),h.Facing));
        }
        return true;
    }

    internal bool TryDestination(Cue cue,out Vector3 destination)
    {
        destination=default;
        if(cue.AssociatedHazard is not{ActionId:25570} h||!sources.ContainsKey(h))return false;
        destination=Position(h.Origin+Vec2.Direction(h.Facing)*h.Length);return true;
    }

    internal void OnPresented(Cue cue,SimEnemy actor)
    {
        if(cue.AssociatedHazard is{} h&&sources.GetValueOrDefault(h)==actor&&TryDestination(cue,out var destination))
            landings[actor]=new(h,destination);
    }

    private static Vector3 Position(Vec2 point)=>new(point.X,0,point.Y);
    internal void Clear(){originals.Clear();returned.Clear();faded.Clear();sources.Clear();landings.Clear();firstHit=null;profile=default;}
}
