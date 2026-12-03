using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrHazardActors
{
    private readonly Dictionary<Hazard, SimEnemy> actors = new();
    private readonly Dictionary<Hazard,float> retainedSources=new();
    internal SimEnemy? RetainSource(Hazard hazard,float until)
    {
        if(!actors.TryGetValue(hazard,out var actor))return null;
        retainedSources[hazard]=Math.Max(retainedSources.GetValueOrDefault(hazard),until);return actor;
    }
    private readonly HashSet<Hazard> attempted = new();
    private readonly HashSet<Hazard> mercyConsumed = new();
    private sealed record Prop(Hazard Hazard, uint Oid, float ShowAt, float HideAt, ushort State, float EnableAt = float.PositiveInfinity, float DisableAt = float.PositiveInfinity)
    {
        internal bool Attempted, Enabled, Disabled;
        internal SimEventObject? Actor;
    }
    private readonly Dictionary<Hazard, Prop> props = new();
    private sealed class WrothOrb(float resolve,Vec2 origin,float spawn)
    {
        internal readonly float Resolve=resolve,SpawnAt=spawn;
        internal readonly Vec2 Origin=origin;
        internal SimEnemy? Actor;
        internal Hazard? Hazard;
        internal bool Attempted,ReadyObserved,MissedOriginalResolve;
    }
    private readonly List<WrothOrb> wrothOrbs=new();
    internal object CaptureWroth()=>new
    {
        Actors=wrothOrbs.Select(o=>new{o.Resolve,o.SpawnAt,RetireAt=o.Resolve+1.5f,
            Position=new{o.Origin.X,Z=o.Origin.Y},EntityId=o.Actor?.EntityId??0,Active=o.Actor?.IsActive??false,
            o.Attempted,o.ReadyObserved,o.MissedOriginalResolve,RuleHazardBound=o.Hazard!=null,
            CastSubmitted=o.Hazard?.NativeCastAlreadyPresented??false}).ToArray()
    };

    private WrothOrb? WrothSource(Hazard h)=>h.ActionId!=26409?null:wrothOrbs.FirstOrDefault(o=>
        Math.Abs(o.Resolve-h.Resolve)<.001f&&Vec2.Distance(o.Origin,h.Origin)<.001f);

    private void UpdateWroth(DsrEncounter encounter,SimWorld world)
    {
        if(encounter.Phase!=Rules.Phase.P6Dragons)
        {
            foreach(var orb in wrothOrbs){orb.Actor?.Despawn();if(orb.Hazard!=null)actors.Remove(orb.Hazard);}
            wrothOrbs.Clear();return;
        }
        if(wrothOrbs.Count==0)
            foreach(var (name,lead) in new[]{("Cross 1",12.31f),("Cross 2",12.29f),("Cross 3",12.09f)})
                if(encounter.Timeline.FirstOrDefault(e=>e.Component=="P6WrothFlames"&&e.Name==name)is{} clock)
                    foreach(var origin in DsrEncounter.WrothCrossOrigins(name))wrothOrbs.Add(new(clock.At,origin,clock.At-lead));
        foreach(var orb in wrothOrbs)
        {
            if(encounter.Time>=orb.Resolve+1.5f){orb.Actor?.Despawn();continue;}
            if(!orb.Attempted&&encounter.Time>=orb.SpawnAt)
            {
                orb.Attempted=true;
                if(encounter.Time>=orb.Resolve)continue;
                orb.Actor=world.SpawnEnemy(new EnemySpawnConfig(0x33B6,NameId:DsrActorSources.NameId(0x33B6),Level:90,
                    Targetable:false,EnemyList:EnemyListMode.Never,Engaged:false,
                    Placement:new Placement(new Vector3(orb.Origin.X,0,orb.Origin.Y),0)));
                if(orb.Actor==null)world.Fail("DSR Wroth Flame orb allocation failed",true);
            }
            if(orb.Actor is{Dead:true} dead){dead.CancelCast(CastCancelReason.Interrupted);continue;}
            if(orb.Actor?.Proxy is{Exists:true,IsModelReady:true})orb.ReadyObserved=true;
        }
    }

    internal static uint Oid(Hazard hazard) => hazard.ActionId switch
    {
        25304 => 0x330F,
        25295 => 0x330E,
        26815 => 0x313F,
        26817 => 0x3140,
        26409 => 0x33B6,
        26378 or 26385 or 26391 or 26392 or 26393 or 26394 => 0x313E,
        25545 or 25370 or 26380 or 27542 or 27948 or 27950 or 27960 or 28060 or 29452 or 29453 or 29454 or 28058 or 28114 or 28115 or 29455 or 29456 or 29457 => 0x233C,
        _ => 0,
    };

    private static Prop? PlanProp(Hazard hazard) => hazard.ActionId switch
    {
        27532 => new(hazard, 0x1E8910, hazard.Resolve - .5f, Math.Max(hazard.Resolve, hazard.PersistentUntil), 0),
        27537 => new(hazard, 0x1EB684, hazard.Resolve + .8f, hazard.Resolve + 12.9f, 0, hazard.Resolve + 1.5f, hazard.Resolve + 10.8f),
        27542 when hazard.Label == "净化池" => new(hazard, 0x1EB685, hazard.Resolve + .8f,
            hazard.PersistentUntil > hazard.Resolve ? hazard.PersistentUntil : hazard.Resolve + 6.7f, 0,
            hazard.ReadyAt > 0 ? hazard.ReadyAt : hazard.Resolve + .85f),
        _ => null,
    };

    internal void Update(DsrEncounter encounter, SimWorld world)
    {
        UpdateWroth(encounter,world);
        foreach (var hazard in encounter.Hazards)
        {
            if(encounter.IsCounterGeirskogul(hazard)||encounter.IsSourceSkyblind(hazard))continue;
            if(WrothSource(hazard)is{} orb)
            {
                orb.Hazard=hazard;
                if(attempted.Add(hazard)&&orb.Actor!=null)actors.Add(hazard,orb.Actor);
                continue;
            }
            if (!props.ContainsKey(hazard) && PlanProp(hazard) is { } prop) props.Add(hazard, prop);
            var oid = Oid(hazard);
            var showAt = hazard.ActionId switch
            {
                25295 => Math.Max(hazard.Start, hazard.Resolve - 1),
                26409 => Math.Max(hazard.Start, hazard.Resolve - 5),
                _ when IsPrecast(hazard) => Math.Max(hazard.Start, hazard.Resolve - (Natives.Data.Action((uint)hazard.ActionId)?.CastSeconds ?? 0)),
                _ => hazard.Start,
            };
            var persistentTear = hazard.ActionId == 25304 && hazard.PersistentUntil > encounter.Time;
            if (oid == 0 || showAt > encounter.Time || hazard.Resolved && !persistentTear || !attempted.Add(hazard)) continue;
            var actor = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
                Visibility: oid == 0x233C ? SpawnVisibility.InvisibleHelper : SpawnVisibility.Visible,
                EnemyList: EnemyListMode.Never, Engaged: false,
                Placement: new(new Vector3(hazard.Origin.X, 0, hazard.Origin.Y), hazard.Facing)));
            if (actor != null) actors.Add(hazard, actor);
            else world.Fail($"DSR mechanic actor allocation failed: {oid:X}", true);
        }
        foreach (var (hazard, actor) in actors.ToArray())
        {
            if(hazard.ContactOrb && !hazard.Resolved && actor.Proxy is IActorModelScale scale)
                scale.TrySetModelScale(EyeOrbRules.Radius(hazard.GildedOrb, encounter.Time-hazard.Start));
            // Keep the actual source through its impact animation, including persistent tears.
            if (encounter.Time < Math.Max(Math.Max(hazard.Resolve + 1.5f, hazard.PersistentUntil),retainedSources.GetValueOrDefault(hazard))) continue;
            actor.Despawn(); actors.Remove(hazard);retainedSources.Remove(hazard);
        }
        foreach (var prop in props.Values)
        {
            if (prop.Hazard.Consumed) { prop.Actor?.Despawn(); continue; }
            if (encounter.Time >= prop.HideAt) { prop.Actor?.Despawn(); continue; }
            if (prop.Actor is { IsActive: true } live)
            {
                if (!prop.Enabled && encounter.Time >= prop.EnableAt) { live.EObjSetState(1, 0); prop.Enabled = true; }
                if (!prop.Disabled && encounter.Time >= prop.DisableAt) { live.EObjSetState(0, 0); prop.Disabled = true; }
            }
            if (prop.Attempted || encounter.Time < prop.ShowAt) continue;
            prop.Attempted = true;
            prop.Actor = world.SpawnEventObject(new EventObjectSpawnConfig
            {
                EObjId = prop.Oid, TimelineState = prop.State,
                Placement = new(new Vector3(prop.Hazard.Origin.X, 0, prop.Hazard.Origin.Y), 0),
            });
            if (prop.Actor == null) world.Fail($"DSR mechanic prop allocation failed: {prop.Oid:X}", true);
        }
    }

    internal static bool IsPrecast(Hazard hazard) => hazard.ActionId is 25545 or 25370 or 26378 or 26380 or 26385 or 26391 or 26392 or 26393 or 26394 or 26409 or 27542 or 27948 or 27950 or 27960
        or 28060 or 29452 or 29453 or 29454 or 28058 or 28114 or 28115 or 29455 or 29456 or 29457;

    internal IEnumerable<(Hazard Hazard, SimEnemy Actor)> PendingCasts() => actors
        .Where(pair => IsPrecast(pair.Key) && !pair.Key.Resolved && !pair.Key.NativeCastAlreadyPresented && pair.Value.Proxy is { Exists: true }&&
            (pair.Key.ActionId!=25545||pair.Value is{IsActive:true,Dead:false,Health:>0})&&
            (WrothSource(pair.Key)==null||pair.Value is{IsActive:true,Dead:false,Health:>0,Proxy.IsModelReady:true}))
        .Select(pair => (pair.Key, pair.Value));

    internal bool PresentMercy(Cue cue,DsrEncounter encounter,SimWorld world,EnemyAction action)
    {
        if(!encounter.SourcePureHeart||encounter.Phase!=Rules.Phase.P2Thordan||cue.Kind!="Resolve"||cue.ActionId!=25545)return false;
        if(cue.AssociatedHazard is not{} hazard||!mercyConsumed.Add(hazard)||cue.NativeCastAlreadyPresented)return true;
        if(actors.TryGetValue(hazard,out var actor)&&actor is{IsActive:true,Dead:false,Health:>0,Proxy.Exists:true})
        {
            actor.SetPosition(new Placement(new Vector3(hazard.Origin.X,0,hazard.Origin.Y),hazard.Facing));
            actor.TryResolveAndReleaseNow(action,actor);
        }
        return true;
    }

    internal bool TryWrothSource(Cue cue,out SimEnemy? actor)
    {
        actor=null;
        if(cue.Kind!="Resolve"||cue.AssociatedHazard is not{} h||cue.ActionId!=h.ActionId||WrothSource(h)is not{} orb)return false;
        if(orb.Actor is{IsActive:true,Dead:false,Health:>0,Proxy:{Exists:true,IsModelReady:true}} ready)actor=ready;
        else orb.MissedOriginalResolve=true;
        return true;
    }

    internal SimEnemy? Source(Cue cue) => actors.FirstOrDefault(pair =>
        pair.Key.ActionId == cue.ActionId && Math.Abs(pair.Key.Resolve - cue.At) < .1f &&
        Vec2.Distance(pair.Key.Origin, cue.Position) < .01f).Value;

    internal void Clear()
    {
        foreach (var actor in actors.Values.Concat(wrothOrbs.Select(o=>o.Actor).OfType<SimEnemy>()).Distinct()) actor.Despawn();
        foreach (var prop in props.Values) prop.Actor?.Despawn();
        actors.Clear();retainedSources.Clear(); attempted.Clear();mercyConsumed.Clear(); props.Clear();wrothOrbs.Clear();
    }
}
