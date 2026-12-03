using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrP7TransitionScene
{
    internal const float EyesAt=6.5f, HumanAt=19.5f, VisualCutAt=43, DragonKingAt=52.1f;
    private sealed class Owner(string role,uint oid,float appears,Vector3 position)
    {
        internal readonly string Role=role;internal readonly uint Oid=oid;internal readonly float Appears=appears;internal readonly Vector3 Position=position;
        internal SimEnemy? Actor;internal bool Attempted,Ready,Retired;internal uint EntityId;
    }
    private readonly Owner[] owners=[new("RaidwideHelper",0x233C,0,Vector3.Zero),
        new("LeftEye",0x3141,EyesAt,new(10,0,0)),new("RightEye",0x3142,EyesAt,new(-10,0,0)),
        new("Estinien",0x333F,EyesAt,Vector3.Zero),new("HumanThordan",0x3143,HumanAt,new(0,0,-8))];
    private readonly List<object> attempts=[];

    public void Update(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P7DragonKing){if(owners.Any(o=>o.Attempted))Clear();return;}
        foreach(var owner in owners)
        {
            var retires=owner.Oid==0x233C?DragonKingAt:VisualCutAt;
            if(encounter.Time>=retires){Retire(owner);continue;}
            if(!owner.Attempted&&encounter.Time>=owner.Appears)
            {
                owner.Attempted=true;
                owner.Actor=world.SpawnEnemy(new EnemySpawnConfig(owner.Oid,NameId:DsrActorSources.NameId(owner.Oid),Level:90,
                    Targetable:false,IsHostile:false,EnemyList:EnemyListMode.Never,
                    Visibility:owner.Oid==0x233C?SpawnVisibility.InvisibleHelper:SpawnVisibility.Visible,
                    Placement:new Placement(owner.Position,MathF.PI)));
                if(owner.Actor==null)world.Fail($"DSR P7 transition allocation failed: {owner.Role}",true);
            }
            if(owner.Actor is{IsActive:true,Dead:false,Proxy:{Exists:true}} actor)
            {owner.EntityId=actor.EntityId;owner.Ready|=owner.Oid==0x233C||actor.Proxy.IsModelReady;}
        }
    }

    public bool TrySource(Cue cue,DsrEncounter encounter,out SimEnemy? source)
    {
        source=null;
        if(encounter.Phase!=Rules.Phase.P7DragonKing||cue.Kind!="Raidwide"||cue.ActionId is not(26810 or 29156 or 29752))return false;
        var owner=owners.Single(o=>o.Oid==(cue.ActionId==26810?0x333Fu:0x233Cu));
        if(owner.Actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true}} actor&&(owner.Oid==0x233C||actor.Proxy.IsModelReady))source=actor;
        attempts.Add(new{cue.ActionId,cue.At,SourceRole=owner.Role,SourceOid=owner.Oid,SourceEntityId=owner.EntityId,ReadyAtOriginalCue=source!=null});
        return true;
    }

    public bool TryDestination(Cue cue,out SimCharacter? target)
    {
        target=null;
        if(cue.Kind!="Raidwide"||cue.ActionId is not(26810 or 29156 or 29752))return false;
        target=owners.Single(o=>o.Oid==(cue.ActionId==26810?0x333Fu:0x233Cu)).Actor;
        return target!=null;
    }

    public object Capture()=>new
    {
        Scope="Video-relative practice alignment to the 43s visual cut; neither a server action timestamp nor the unidentified three eye absorption actions.",
        EyesAt,HumanAt,VisualCutAt,DragonKingAt,
        Actors=owners.Select(o=>new{o.Role,BnpcBaseId=o.Oid,o.Appears,o.Attempted,o.EntityId,o.Ready,o.Retired,
            Active=o.Actor?.IsActive??false,Targetable=o.Actor?.Targetable??false,NativeExists=o.Actor?.Proxy?.Exists??false,
            Position=new{o.Position.X,o.Position.Y,o.Position.Z}}).ToArray(),Attempts=attempts.ToArray()
    };

    private static void Retire(Owner owner)
    {if(owner.Retired)return;owner.Retired=true;owner.Actor?.CancelCast(CastCancelReason.Silent);owner.Actor?.Despawn();}
    public void Clear()
    {
        foreach(var owner in owners){Retire(owner);owner.Actor=null;owner.Attempted=owner.Ready=owner.Retired=false;owner.EntityId=0;}
        attempts.Clear();
    }
}

