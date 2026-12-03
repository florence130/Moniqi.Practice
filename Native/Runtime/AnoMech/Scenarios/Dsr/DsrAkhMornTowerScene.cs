using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrAkhMornTowerScene
{
    private sealed class Tower(Hazard first,Hazard[] followups)
    {
        internal readonly Hazard First=first;
        internal readonly Hazard[] Followups=followups;
        internal SimEnemy? Source;
        internal uint Identity;
    }
    private readonly List<Tower> towers=[];
    private readonly Dictionary<Hazard,Tower> owners=[];
    private readonly HashSet<Hazard> discovered=[];
    private readonly HashSet<Cue> attempted=[];
    private readonly List<object> deliveries=[];
    public void Update(DsrEncounter encounter,DsrHazardActors actors)
    {
        if(encounter.Phase!=Rules.Phase.P7DragonKing){Clear();return;}
        foreach(var first in encounter.Hazards.Where(h=>h.Shape==Shape.Tower&&h.ActionId is >=29452 and <=29454))
        {
            if(!discovered.Add(first))continue;
            var followups=encounter.Hazards.Where(h=>h.Shape==Shape.Tower&&h.ActionId==(first.ActionId==29454?28055:28054)&&
                h.Start==first.Start&&h.Resolve>first.Resolve&&Vec2.Distance(h.Origin,first.Origin)<.001f).OrderBy(h=>h.Resolve).ToArray();
            var tower=new Tower(first,followups);towers.Add(tower);foreach(var followup in followups)owners.Add(followup,tower);
        }
        foreach(var tower in towers)
        {
            if(tower.Source==null)tower.Source=actors.RetainSource(tower.First,
                tower.Followups.Length==0?tower.First.Resolve+1.5f:tower.Followups[^1].Resolve+1.5f);
            if(tower.Source is{IsActive:true,Proxy:{Exists:true}} source)tower.Identity=source.EntityId;
        }
    }
    public bool Present(Cue cue,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} hazard||!owners.TryGetValue(hazard,out var tower))return false;
        if(!attempted.Add(cue))return true;
        var source=tower.Source;var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        cue.SourceActorOID=0x233C;
        var ready=source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x233C,Proxy:{Exists:true}};
        var submitted=ready&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
            Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.At,cue.ActionId,Resolve=hazard.Resolve,FirstResolve=tower.First.Resolve,FirstAction=tower.First.ActionId,
            SourceEntityAtAttempt=source?.EntityId??0,HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=submitted,
            UnreadyAtOriginalCue=!ready,HandlerRejected=ready&&!submitted});
        return true;
    }
    public object Capture()=>new
    {
        Towers=towers.Select(t=>new{FirstResolve=t.First.Resolve,FirstAction=t.First.ActionId,FollowupResolves=t.Followups.Select(h=>h.Resolve).ToArray(),
            Position=new{t.First.Origin.X,Z=t.First.Origin.Y},EntityId=t.Identity,Active=t.Source?.IsActive??false,Bound=t.Source?.Proxy?.Exists??false,
            NativeModelReady=t.Source?.Proxy?.IsModelReady,Oid=t.Source?.BNpcBaseId??0}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="Existing original tower-helper ownership retained for all unchanged5/6/7rule hits. Invisible helpers require native binding, not a drawn model. Submitted means an accepted attempt, not native TMB/pixels/audio consumption."
    };
    public void Clear()
    {
        foreach(var source in towers.Select(t=>t.Source).OfType<SimEnemy>().Where(s=>s.IsActive).Distinct())
        {source.Casting.Despawn();source.Despawn();}
        towers.Clear();owners.Clear();discovered.Clear();attempted.Clear();deliveries.Clear();
    }
}
