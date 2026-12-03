using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrCounterGeirskogulScene
{
    private readonly Dictionary<int,SimEnemy> sources=[];
    private readonly Dictionary<int,uint> identities=[];
    private readonly HashSet<int> bars=[];
    private readonly HashSet<int> cancelledBars=[];
    private readonly Dictionary<int,float> barTimes=[];
    private readonly HashSet<Cue> attempted=[];
    private readonly List<object> deliveries=[];
    public void Observe(DsrEncounter encounter)
    {
        foreach(var (tower,source) in sources)
            encounter.ObserveCounterGeirskogulSource(tower,new(source.Position.X,source.Position.Z),
                source.IsActive&&!source.Dead&&source.Proxy is not{Exists:true,Health:0});
    }
    public void Update(DsrEncounter encounter,DsrHazardActors hazards)
    {
        if(encounter.Phase!=Rules.Phase.P3Nidhogg||encounter.SoulProfile!=SoulTetherProfile.PinnedSoulTether){Clear();return;}
        if(encounter.SoulPlan is not{} plan)return;
        foreach(var line in encounter.CounterGeirskoguls)
        {
            if(!sources.ContainsKey(line.Tower))
            {
                var tower=encounter.Hazards.FirstOrDefault(h=>h.Shape==Shape.Tower&&h.ActionId is >=26391 and <=26394&&
                    Math.Abs(h.Resolve-(plan.ResolvesAt-7.1f))<.001f&&Vec2.Distance(h.Origin,line.Origin)<.001f);
                if(tower!=null&&hazards.RetainSource(tower,line.ResolveAt+3)is{} retained)sources.Add(line.Tower,retained);
            }
            if(!sources.TryGetValue(line.Tower,out var source))continue;
            if(source is{IsActive:true,Proxy:{Exists:true}})identities[line.Tower]=source.EntityId;
            if(line.Cancelled||source.Dead){if(bars.Contains(line.Tower)&&cancelledBars.Add(line.Tower))source.Casting.Cancel(CastCancelReason.Silent);continue;}
            if(line.Hazard is not{} hazard||encounter.Time>=line.CastAt+4.2f||
                source is not{IsActive:true,Health:>0,Proxy:{Exists:true,IsModelReady:true}}||!bars.Add(line.Tower))continue;
            barTimes[line.Tower]=encounter.Time;source.TurnTo(hazard.Facing);
            source.Casting.NativeCast(26378,ActionType.Action,Math.Max(0,3.6f-(encounter.Time-line.CastAt)),
                4.2f,false,rotation:hazard.Facing,position:source.Position,targetId:source.GameObjectId);
            hazard.NativeCastAlreadyPresented=true;
        }
        Observe(encounter);
    }
    public bool Present(Cue cue,DsrEncounter encounter,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} hazard||!encounter.IsCounterGeirskogul(hazard))return false;
        if(!attempted.Add(cue))return true;
        var line=encounter.CounterGeirskoguls.Single(l=>ReferenceEquals(l.Hazard,hazard));
        sources.TryGetValue(line.Tower,out var source);
        var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        var ready=!line.Cancelled&&source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x313E,Proxy:{Exists:true,IsModelReady:true}};
        var submitted=ready&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
            Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.At,Tower=line.Tower,SourceEntityAtAttempt=source?.EntityId??0,
            HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=submitted,UnreadyAtOriginalCue=!ready,
            HandlerRejected=ready&&!submitted});
        return true;
    }
    public object Capture(DsrEncounter encounter)=>new
    {
        Profile=encounter.SoulProfile.ToString(),Sources=encounter.CounterGeirskoguls.Select(l=>new{l.Tower,l.CastAt,l.ResolveAt,l.Cancelled,l.BaitedSlot,
            EntityId=identities.GetValueOrDefault(l.Tower),Active=sources.GetValueOrDefault(l.Tower)?.IsActive??false,BarSubmitted=bars.Contains(l.Tower),BarSubmittedAt=barTimes.TryGetValue(l.Tower,out var at)?(float?)at:null,NativeBarSeconds=4.2f}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="Original non-quiet counter-tower drakes; author4.2s bar and cue-time inline release. Practice clock/positions, not audiovisual or retail damage acceptance."
    };
    public void Clear()
    {
        foreach(var source in sources.Values){source.Casting.Despawn();source.Despawn();}
        sources.Clear();identities.Clear();bars.Clear();cancelledBars.Clear();barTimes.Clear();attempted.Clear();deliveries.Clear();
    }
}
