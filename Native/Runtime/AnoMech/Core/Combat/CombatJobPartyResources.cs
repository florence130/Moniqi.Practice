#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatJobConfirmedAction(Guid ReceiptId,CombatActorToken Caster,string InputSequence,uint ActionId,string Kind,
    uint CasterJob,double InputConfirmTime,double ApplicationTime,double SourceClock,uint GlobalSequence,bool DirectDamage,bool DirectHealing);
public sealed record CombatJobPartyResourceGrant(CombatActorToken Source,string Sequence,string Resource,uint ActionId,long Revision,
    double Start,double End,double SourceClock,IReadOnlyList<CombatActorToken> Recipients);

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string,string> inputKinds=[];
    private readonly HashSet<string> publishedActions=[];
    private readonly Dictionary<string,double> nativeInputConfirmedAt=[];
    private readonly Dictionary<(Guid Receipt,long Revision),CombatJobConfirmedAction> partyActionReceipts=[];
    private readonly Dictionary<long,CombatActorToken[]> resourceParticipants=[];
    public event Action<CombatJobConfirmedAction>? ActionConfirmed;
    public int ObservedPartyActions{get;private set;}
    public string? PartyResourceReason{get;private set;}
    private CombatJobConfirmedAction? PublishConfirmedAction(JsonElement potency,CombatResolutionResult receipt,bool healing,bool periodic)
    {
        if(periodic||receipt.State!="applied"||receipt.NominalAmount==0||receipt.GlobalSequence==0||
            !potency.TryGetProperty("originSequence",out var origin)||origin.ValueKind!=JsonValueKind.String||origin.GetString() is not{} sequence||
            !inputKinds.TryGetValue(sequence,out var kind)||!inputActions.TryGetValue(sequence,out var inputAction)||
            potency.GetProperty("skill").GetString()!=inputAction||!publishedActions.Add(sequence))return null;
        var confirmation=potency.GetProperty("snapshotTime").GetDouble();
        var application=potency.GetProperty("applicationTime").GetDouble();
        var action=new CombatJobConfirmedAction(receipt.ExecutionId,source,sequence,receipt.ActionId,kind,
            CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,confirmation,application,snapshot.GetProperty("time").GetDouble(),
            receipt.GlobalSequence,!healing,healing);
        ActionConfirmed?.Invoke(action);
        return action;
    }
    public IReadOnlyList<CombatJobPartyResourceGrant> ConfirmedPartyResourceGrants()
    {
        if(Faulted)return Array.Empty<CombatJobPartyResourceGrant>();
        ValidatePartner();var clock=snapshot.GetProperty("time").GetDouble();
        var result=new List<CombatJobPartyResourceGrant>();
        foreach(var grant in snapshot.GetProperty("partyResourceGrants").EnumerateArray())
        {
            var sequence=grant.GetProperty("sequence").GetString()!;
            if(!confirmedInputs.Contains(sequence)||pendingInputs.Contains(sequence)||cancelledInputs.Contains(sequence))continue;
            var resource=grant.GetProperty("resource").GetString()!;
            IReadOnlyList<CombatActorToken> recipients=inputParties[sequence];
            if(resource=="ESPRIT_PARTNER")
            {
                if(partnerBinding?.RecipientFor(sequence) is not{} partner||partnerBinding.Partner!=partner)continue;
                recipients=new[]{partner};
            }
            var start=Math.Max(grant.GetProperty("start").GetDouble(),nativeInputConfirmedAt[sequence]);
            var end=grant.GetProperty("end").GetDouble();
            if(end<=start)continue;
            result.Add(new(source,sequence,resource,grant.GetProperty("actionId").GetUInt32(),grant.GetProperty("revision").GetInt64(),start,end,clock,recipients));
        }
        return result;
    }
    public bool ObservePartyAction(CombatJobConfirmedAction action,CombatJobPartyResourceGrant grant,double inputConfirmTime,double applicationTime)
    {
        Guard();
        if(action.ReceiptId==Guid.Empty||action.GlobalSequence==0||action.Caster.WorldId!=source.WorldId||action.Caster.Generation!=source.Generation||
            grant.Source!=source||!double.IsFinite(inputConfirmTime)||!double.IsFinite(applicationTime))
            throw new InvalidOperationException("A confirmed party action must retain its native execution, generation and receiver clock.");
        ObserveBrotherhoodLifetime();
        var identity=(action.ReceiptId,grant.Revision);
        var original=ConfirmedPartyResourceGrants().SingleOrDefault(g=>g.Revision==grant.Revision);
        if(original==null||original.Sequence!=grant.Sequence||original.Resource!=grant.Resource||original.ActionId!=grant.ActionId||
            original.Start!=grant.Start||original.End!=grant.End||grant.Recipients.Count>8||
            grant.Recipients.Any(t=>!original.Recipients.Contains(t))||grant.Recipients.Distinct().Count()!=grant.Recipients.Count)
            throw new InvalidOperationException("Party reaction window is not a source-confirmed grant with actual owned participants.");
        if(partyActionReceipts.TryGetValue(identity,out var retained))
        {if(retained!=action)throw new InvalidOperationException("A party action receipt changed its frozen input.");return false;}
        if(resourceParticipants.TryGetValue(grant.Revision,out var participants))
        {
            if(!participants.ToHashSet().SetEquals(grant.Recipients))throw new InvalidOperationException("A confirmed party window changed its frozen participants.");
        }
        else resourceParticipants.Add(grant.Revision,grant.Recipients.ToArray());
        if(!grant.Recipients.Contains(action.Caster))return false;
        if(applicationTime<grant.Start||applicationTime>=grant.End)return false;
        if(MnkEarthEnabled&&grant.Resource=="MEDITATIVE_BROTHERHOOD"&&transport is ICombatBrotherhoodLifecycleTransport native)
        {
            var lifetime=native.ReadBrotherhoodLifetime(source,grant.Sequence,grant.Revision,action.Caster);
            if(lifetime is "lost" or "unobserved" or "unavailable"){PartyResourceReason="This recipient has no active exact provider Meditative Brotherhood status.";return false;}
            if(lifetime!="active")throw new InvalidOperationException("Party chakra requires its exact original recipient Meditative status: "+lifetime);
        }
        if(partyActionReceipts.Count>=16384)throw new InvalidOperationException("Party action receipt capacity reached.");
        partyActionReceipts.Add(identity,action);
        try
        {
            var reply=dispatch(new{op="partyAction",id,receipt=action.ReceiptId.ToString("N"),revision=grant.Revision,sequence=grant.Sequence,
                caster=action.Caster.InstanceId.ToString("N"),casterJob=action.CasterJob,kind=action.Kind,self=action.Caster==source,
                directDamage=action.DirectDamage,directHealing=action.DirectHealing,confirmTime=inputConfirmTime,applicationTime});
            var observed=reply.GetProperty("observed").GetBoolean();if(observed)ObservedPartyActions++;
            PartyResourceReason=reply.GetProperty("referenceProbability").GetBoolean()?"Observed with the pinned source uniform Esprit probability; job-specific CN rates remain uncalibrated.":
                observed?"Confirmed party action invoked an original source resource callback.":"No qualifying unused participant action in the confirmed source window.";
            ReadState(reply.GetProperty("state"));return observed;
        }
        catch(Exception error){Faulted=true;Failure=error.Message;throw;}
    }
}
