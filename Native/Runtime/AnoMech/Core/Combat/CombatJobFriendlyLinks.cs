#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatJobFriendlyLinkState(string Resource,string Instance,CombatActorToken Target);
public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string,(CombatFriendlyLinkRule Rule,CombatFriendlyLinkBinding Binding)> friendlyBindings=[];
    private readonly Dictionary<string,(CombatFriendlyLinkRule Rule,CombatFriendlyLinkSelection Selection)> friendlyLinkInputs=[];
    public string? FriendlyLinkReason{get;private set;}
    private string[] automaticLinkKeys = [];
    internal bool HasAutomaticFriendlyLinkInputs => automaticLinkKeys.Length != 0;
    internal IReadOnlyList<CombatJobModelAction> UnboundFriendlyLinkActions()
    {
        if (!HasAutomaticFriendlyLinkInputs) return [];
        foreach (var entry in friendlyBindings.Values)
            if (entry.Binding.Current != null) return [];
        return SupportActions(automaticLinkKeys);
    }

    public IReadOnlyList<CombatJobFriendlyLinkState> FriendlyLinks=>friendlyBindings.Values.Where(v=>v.Binding.Current!=null)
        .Select(v=>new CombatJobFriendlyLinkState(v.Rule.Resource,v.Binding.Current!.Instance,v.Binding.Current.Target)).ToArray();
    private bool LinkEligible(CombatActorToken token)=>transport.TryRead(token,out var actor,out _)&&actor is{Alive:true,PartyMember:true,Hostile:false,Targetable:true};
    private void InitializeFriendlyLinkBindings()
    {
        foreach(var rule in new CombatFriendlyLinkRules(dispatch(new{op="friendlyLinkCatalog"})).Rules.Where(r=>r.Job==job&&profile.Level>=r.MinimumLevel))
            friendlyBindings.Add(rule.Resource,(rule,new(source,LinkEligible,rule.AllowsSelf)));
        var rules = friendlyBindings.Values.Select(entry => entry.Rule).ToArray();
        automaticLinkKeys = rules.Where(rule => !rule.ExplicitOnly).Select(rule => rule.ActionKey).Distinct().ToArray();
        (transport as ICombatFriendlyLinkTransport)?.ConfigureFriendlyLinkResources(rules);
    }
    private object? PrepareFriendlyLink(CombatJobModelAction action,string sequence,IReadOnlyList<CombatActorToken> targets,bool healing,CombatJobActionMetadata native)
    {
        var configured=friendlyBindings.Values.SingleOrDefault(v=>v.Rule.ActionId==action.ActionId);
        if(configured.Rule==null)return null;
        if(!healing||targets.Count!=1||targets[0]==source&&!native.CanTargetSelf||targets[0]!=source&&!native.CanTargetParty)
            throw new InvalidOperationException("Friendly-link input requires its selected permitted self/party actor.");
        var selection=configured.Binding.Prepare(sequence,targets[0]);
        friendlyLinkInputs.Add(sequence,(configured.Rule,selection));
        return new{instance=selection.Instance};
    }
    private bool ApplyFriendlyLinkSelection(JsonElement emitted)
    {
        var p=emitted.GetProperty("args")[0];var origin=Origin(emitted);
        if(origin==null||cancelledInputs.Contains(origin)||!friendlyLinkInputs.TryGetValue(origin,out var input)||
            p.GetProperty("friendlyLink").GetProperty("profile").GetString()!=CombatFriendlyLinkRules.Profile||
            p.GetProperty("friendlyLink").GetProperty("instance").GetString()!=input.Selection.Instance||p.GetProperty("actionId").GetUInt32()!=input.Rule.ActionId)
            throw new InvalidOperationException("Friendly-link application lost its frozen selected actor or source version.");
        if(releasedSequences.Contains(origin))return false;
        if(!SameRecipientLife(origin,input.Selection.Target)||!LinkEligible(source)||!LinkEligible(input.Selection.Target))
        {
            dispatch(new{op="retireFriendlyLink",id,resource=input.Rule.Resource,instance=input.Selection.Instance});
            CancelledTargets++;FriendlyLinkReason="The selected friendly link became unavailable before application.";return false;
        }
        if(transport is not ICombatFriendlyLinkTransport links)throw new InvalidOperationException("Native confirmed friendly-link projection is unavailable.");
        if(!ReleaseStatusInput(origin,input.Rule.ActionId,input.Selection.Target))return false;
        links.SynchronizeFriendlyLink(source,input.Rule,input.Selection.Target,FriendlyLinkRemaining(input.Rule));
        if(!links.FriendlyLinkPresent(source,input.Rule,input.Selection.Target))throw new InvalidOperationException("Confirmed friendly-link statuses were not readable.");
        var confirmed=friendlyBindings[input.Rule.Resource].Binding.Confirm(origin,input.Selection.Instance);
        if(confirmed==null)throw new InvalidOperationException("The confirmed friendly-link recipient no longer belongs to this source lifetime.");
        if(job=="WAR"&&profile.Level is 90 or 100&&input.Rule.ActionId==16464&&links is OwnedWorldCombatTransport owned)
            owned.ApplyNascentFlow(source,input.Selection.Target);
        FriendlyLinkReason="The original source application selected its confirmed owned recipient.";return true;
    }
    private double? FriendlyLinkRemaining(CombatFriendlyLinkRule rule)=>rule.TimedSourceResource?snapshot.GetProperty("resources").EnumerateArray().Where(r=>r.GetProperty("key").GetString()==rule.Resource&&r.GetProperty("enabled").GetBoolean()&&r.GetProperty("value").GetDecimal()>0).Select(r=>r.GetProperty("remaining").ValueKind==JsonValueKind.Number?r.GetProperty("remaining").GetDouble():0d).DefaultIfEmpty(0).Single():null;
    private void ValidateFriendlyLinks()
    {
        foreach(var (rule,binding) in friendlyBindings.Values)
        {
            var current=binding.Current;
            var retired=binding.ValidatePresence();
            if(retired==null&&current!=null&&rule.TimedSourceResource&&FriendlyLinkRemaining(rule)<=0)retired=binding.Retire();
            if(retired==null&&current!=null&&transport is ICombatFriendlyLinkTransport links&&!links.FriendlyLinkPresent(source,rule,current.Target))retired=binding.Retire();
            if(retired==null)continue;
            var retainSource=rule.RetainSourceOnRecipientLoss&&LinkEligible(source)&&FriendlyLinkRemaining(rule)>0;
            if(retainSource)(transport as ICombatFriendlyLinkTransport)?.RetireFriendlyLinkRecipient(source,rule.Resource);
            else (transport as ICombatFriendlyLinkTransport)?.ClearFriendlyLink(source,rule.Resource);
            dispatch(new{op="retireFriendlyLink",id,resource=rule.Resource,instance=retired.Instance,retainSource});
            FriendlyLinkReason="The original source or recipient/link statuses retired; no fallback recipient was selected.";
        }
    }
    private ImmutableArray<CombatActorToken>? FriendlyLinkRecipient(JsonElement potency)
    {
        if(!potency.TryGetProperty("friendlyLink",out var link)||link.ValueKind!=JsonValueKind.Object)return null;
        if(link.GetProperty("profile").GetString()!=CombatFriendlyLinkRules.Profile||
            !friendlyBindings.TryGetValue(link.GetProperty("resource").GetString()!,out var entry))
            throw new InvalidOperationException("Unreviewed linked secondary-healing contract.");
        var origin=potency.GetProperty("originSequence").GetString();
        if(origin==null||!SuccessfulHostileApplication(origin,potency.GetProperty("actionId").GetUInt32()))
        {FriendlyLinkReason="The source spell has no successfully confirmed eligible hostile application.";return ImmutableArray<CombatActorToken>.Empty;}
        var target=entry.Binding.Recipient(link.GetProperty("instance").GetString()!);
        if(target==null||transport is not ICombatFriendlyLinkTransport native||!native.FriendlyLinkPresent(source,entry.Rule,target))
        {FriendlyLinkReason="The source healing callback references a retired or unconfirmed friendly link.";return ImmutableArray<CombatActorToken>.Empty;}
        if(metadata(entry.Rule.ActionId) is not{} range||range.Range<0||!float.IsFinite(range.EffectiveRange)||
            !transport.TryRead(source,out var caster,out _)||caster==null||!transport.TryRead(target,out var recipient,out _)||recipient==null||
            System.Numerics.Vector3.Distance(caster.Position,recipient.Position)>range.EffectiveRange+caster.HitboxRadius+recipient.HitboxRadius)
        {FriendlyLinkReason="The linked recipient is outside the reviewed source-link action range.";return ImmutableArray<CombatActorToken>.Empty;}
        return [target];
    }
    private void ClearFriendlyLinks()
    {
        foreach(var (rule,binding) in friendlyBindings.Values)
        {binding.Retire();(transport as ICombatFriendlyLinkTransport)?.ClearFriendlyLink(source,rule.Resource);}
    }
}
