#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Collections.Immutable;
using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public interface ICombatMnkEarthTransport
{
    void ConfigureMnkEarthSource(CombatActorToken source,bool enabled);
    bool HasOwnedMnkEarthStatus(CombatActorToken source,string resource,ushort status);
}
public sealed partial class OwnedWorldCombatTransport:ICombatMnkEarthTransport
{
    private readonly HashSet<CombatActorToken> mnkEarthSources=[];
    public void ConfigureMnkEarthSource(CombatActorToken source,bool enabled){if(enabled)mnkEarthSources.Add(source);else{mnkEarthSources.Remove(source);feintGrants.Remove(source);}}
    public bool HasOwnedMnkEarthStatus(CombatActorToken source,string resource,ushort status)=>
        mnkEarthSources.Contains(source)&&Ready&&IsFrameworkThread&&TryRead(source,out var actor,out _)&&actor is{Alive:true,Hostile:false}&&Get(source).Proxy.ClassJob==20&&
        modelStatuses.TryGetValue((source,source,resource),out var owned)&&owned.Id==status&&owned.Status.IsActive&&
        owned.Status.Stacks==1&&owned.Status.RemainingTime>0&&owned.Status.RemainingTime<=(status==CombatMnkEarthRules.Rule.RiddleStatus?CombatMnkEarthRules.Rule.RiddleDuration:status==CombatMnkEarthRules.Rule.ResolveStatus?CombatMnkEarthRules.Rule.ResolveDuration:CombatMnkEarthRules.Rule.RuminationDuration)+.001&&
        ReferenceEquals(Get(source).Actor.FindStatus(status,Get(source).Actor.GameObjectId),owned.Status)&&
        Get(source).Proxy is ICombatStatusReadback reader&&reader.ReadCombatStatuses() is{} rows&&
        rows.Count(s=>s.StatusId==status)==1&&rows.Count(s=>s.StatusId==status&&s.SourceEntityId==source.EntityId&&s.Param==1&&float.IsFinite(s.RemainingTime)&&s.RemainingTime>0&&s.RemainingTime<=owned.Status.RemainingTime+.2)==1;
}
public sealed partial class CombatJobModelBridge
{
    private System.Collections.Immutable.ImmutableArray<CombatActorToken> MnkReplyRecipients(CombatJobModelAction skill,bool healing,IReadOnlyList<CombatActorToken> targets,IReadOnlyList<CombatActorToken>? requested)
    {
        if(!healing||targets.Count!=1||targets[0]!=source||metadata(skill.ActionId) is not{CastType:2} action||action.EffectRange!=CombatMnkEarthRules.Rule.ReplyRadius||
            !transport.TryRead(source,out var caster,out _)||caster is not{Alive:true,Hostile:false,PartyMember:true})
            throw new InvalidOperationException("Earth's Reply requires its owned self input and reviewed5y party circle.");
        if(requested!=null&&requested.Any(t=>!friendlyParty.Contains(t)))throw new InvalidOperationException("Earth's Reply cannot accept a foreign recipient.");
        return friendlyParty.Where(t=>transport.TryRead(t,out var actor,out _)&&actor is{Alive:true,Hostile:false,PartyMember:true}&&
            System.Numerics.Vector3.Distance(caster.Position,actor.Position)<=CombatMnkEarthRules.Rule.ReplyRadius+caster.HitboxRadius+actor.HitboxRadius).ToImmutableArray();
    }
    private readonly bool selectedMonkEarth100;
    private bool MnkEarthEnabled=>job=="MNK"&&((profile.Level>=CombatMnkEarthRules.Rule.MinimumLevel&&profile.Level<=CombatMnkEarthRules.Rule.MaximumNativeLevel)||Mnk100Enabled||selectedMonkEarth100)&&transport is ICombatMnkEarthTransport;
    private bool ObserveMnkEarthIncoming(CombatConfirmedIncomingDamage receipt,double sourceEventTime)
    {
        if(!MnkEarthEnabled||transport is not ICombatMnkEarthTransport earth||!earth.HasOwnedMnkEarthStatus(source,"RIDDLE_OF_EARTH",CombatMnkEarthRules.Rule.RiddleStatus))return false;
        var grant=ConfirmedGrants().SingleOrDefault(g=>g.SourceKey=="RIDDLE_OF_EARTH");
        if(grant==null||!confirmedInputs.Contains(grant.Sequence)||receipt.HealthAfter==0)return false;
        ObserveReceivedHealing(sourceEventTime);
        var result=dispatch(new{op="mnkEarthDamage",id,profile=profile.Level==100?CombatMnk100Profile.Rule.EarthProfile:CombatMnkEarthRules.Rule.Profile,origin=grant.Sequence,receipt=receipt.ReceiptId.ToString("N"),time=sourceEventTime,healthDamage=receipt.HealthDamage,@protected=receipt.Protected});
        friendlyEffects["EARTHS_RESOLVE"]=new[]{source};
        SetFriendlySequence(grant.Sequence, System.Collections.Immutable.ImmutableArray.Create(source));
        ReadState(result.GetProperty("state"));
        var accepted=result.GetProperty("triggered").GetBoolean()||result.TryGetProperty("queued",out var queued)&&queued.GetBoolean();
        IncomingDamageFeedbackReason=accepted?"Confirmed injury admitted on the original MNK HoT scheduler.":"The confirmed MNK Earth window was not active.";
        return accepted;
    }
}
