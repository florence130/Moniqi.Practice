using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrWrothSourceScene
{
    private sealed class Flame(Hazard hazard)
    {
        internal readonly Hazard Hazard=hazard;
        internal SimEnemy? Source;
        internal uint Identity;
        internal bool Attempted;
    }
    private readonly Dictionary<Hazard,Flame> flames=[];
    private readonly List<object> deliveries=[];
    private float lastTime;
    internal void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P6Dragons||encounter.WrothProfile!=WrothFlameProfile.PinnedWrothFlames||encounter.Time<lastTime)
        {Clear();if(encounter.Phase!=Rules.Phase.P6Dragons||encounter.WrothProfile!=WrothFlameProfile.PinnedWrothFlames)return;}
        lastTime=encounter.Time;
        foreach(var hazard in encounter.Hazards.Where(encounter.IsSourceWroth))
            flames.TryAdd(hazard,new(hazard));
        foreach(var flame in flames.Values)
        {
            var h=flame.Hazard;
            if(encounter.Time>=h.Resolve+10){flame.Source?.Despawn();continue;}
            if(flame.Source==null&&encounter.Time<h.Resolve)
            {
                flame.Source=world.SpawnEnemy(new EnemySpawnConfig(0x233C,Level:90,Targetable:false,EnemyList:EnemyListMode.Never,Visibility:SpawnVisibility.InvisibleHelper,
                    Engaged:false,Placement:new Placement(new Vector3(h.Origin.X,0,h.Origin.Y),0)));
                if(flame.Source==null)world.Fail("DSR Wroth original helper allocation failed",true);
            }
            if(flame.Source is{IsActive:true} source)
            {
                if(source.Proxy is{Exists:true})flame.Identity=source.EntityId;
                source.SetPosition(new Vector3(h.Origin.X,0,h.Origin.Y));
            }
        }
    }
    internal bool Present(Cue cue,SimWorld world,EnemyAction action)
    {
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} hazard||!flames.TryGetValue(hazard,out var flame))return false;
        if(flame.Attempted)return true;
        flame.Attempted=true;
        var source=flame.Source;var hits=(cue.ResolvedHitSlots??[]).Select(world.Party.Get).OfType<SimCharacter>().ToArray();
        cue.SourceActorOID=0x233C;
        var ready=source is{IsActive:true,Dead:false,Health:>0,BNpcBaseId:0x233C,Proxy:{Exists:true}};
        var submitted=ready&&source!.TryResolveAndReleaseNow(action with{Cast=new(){FaceTarget=false},
            Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new DsrVisualHitEffect(()=>hits)]},source);
        deliveries.Add(new{cue.Sequence,cue.At,cue.ActionId,hazard.Resolve,hazard.TargetSlot,SourceEntityAtAttempt=source?.EntityId??0,
            HitEntityIds=hits.Select(h=>h.EntityId).ToArray(),Submitted=submitted,UnreadyAtOriginalCue=!ready,HandlerRejected=ready&&!submitted});
        return true;
    }
    internal object Capture()=>new
    {
        Sources=flames.Values.Select(f=>new{f.Hazard.ActionId,f.Hazard.Resolve,f.Hazard.TargetSlot,EntityId=f.Identity,
            Active=f.Source?.IsActive??false,Bound=f.Source?.Proxy?.Exists??false,Oid=f.Source?.BNpcBaseId??0,Attempted=f.Attempted}).ToArray(),
        Deliveries=deliveries.ToArray(),Scope="PinnedWrothFlames original six meshless self-action owners. Frozen actual hitsets and once-only requests; native consumption, damage magnitude and audiovisual timing remain unverified."
    };
    internal void Clear()
    {
        foreach(var source in flames.Values.Select(f=>f.Source).OfType<SimEnemy>().Where(s=>s.IsActive))
        {source.Casting.Despawn();source.Despawn();}
        flames.Clear();deliveries.Clear();lastTime=0;
    }
}
