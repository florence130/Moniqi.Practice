#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatFriendlyLinkRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,string Resource,
    string RecipientEffect,ushort SourceStatusId,ushort RecipientStatusId,bool AllowsSelf,string ApplicationRecipient,bool TimedSourceResource=false,bool ExplicitOnly=false,bool RetainSourceOnRecipientLoss=false);
public sealed record CombatFriendlyLinkSelection(string Sequence,string Instance,CombatActorToken Target);

public sealed class CombatFriendlyLinkBinding(CombatActorToken owner,Func<CombatActorToken,bool> present,bool allowsSelf)
{
    private readonly Dictionary<string,CombatFriendlyLinkSelection> inputs=[];
    private readonly HashSet<string> confirmed=[];
    public CombatFriendlyLinkSelection? Current{get;private set;}
    public CombatFriendlyLinkSelection Prepare(string sequence,CombatActorToken target)
    {
        if(string.IsNullOrWhiteSpace(sequence)||sequence.Length>128)throw new ArgumentException("Invalid friendly-link input identity.");
        if(inputs.TryGetValue(sequence,out var prior))
        {if(prior.Target!=target)throw new InvalidOperationException("A friendly-link input changed its selected target.");return prior;}
        if(inputs.Count>=4096)throw new InvalidOperationException("Friendly-link input capacity reached.");
        if(target.WorldId!=owner.WorldId||target.Generation!=owner.Generation||target==owner&&!allowsSelf||!present(target))
            throw new InvalidOperationException("The selected friendly link is not an eligible owned actor.");
        var selection=new CombatFriendlyLinkSelection(sequence,Guid.NewGuid().ToString("N"),target);
        inputs.Add(sequence,selection);return selection;
    }
    public CombatFriendlyLinkSelection? Confirm(string sequence,string instance)
    {
        if(!inputs.TryGetValue(sequence,out var selection)||selection.Instance!=instance)
            throw new InvalidOperationException("A friendly-link confirmation lost its original selection.");
        if(!confirmed.Add(sequence))return Current?.Instance==instance?Current:null;
        if(!present(owner)||!present(selection.Target))return null;
        Current=selection;return selection;
    }
    public CombatFriendlyLinkSelection? ValidatePresence()
    {
        if(Current==null||present(owner)&&present(Current.Target))return null;
        var retired=Current;Current=null;return retired;
    }
    public CombatActorToken? Recipient(string instance)
    {
        ValidatePresence();return Current?.Instance==instance?Current.Target:null;
    }
    public CombatFriendlyLinkSelection? Retire()
    {var retired=Current;Current=null;return retired;}
}

public sealed class CombatFriendlyLinkRules
{
    public const string Profile="cn-2026.10.06-source-friendly-links-v3";
    public const string PreviousProfile="cn-2026.10.06-source-friendly-links-v2";
    public const string LegacyProfile="cn-2026.10.06-source-friendly-links-v1";
    public IReadOnlyList<CombatFriendlyLinkRule> Rules{get;}
    public CombatFriendlyLinkRules(JsonElement catalog)
    {
        if(catalog.GetProperty("Profile").GetString() is not(Profile or PreviousProfile or LegacyProfile)||catalog.GetProperty("GameVersion").GetString()!=CombatPeriodicDefinitions.GameVersion||
            catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")
            throw new InvalidOperationException("Friendly-link rules belong to another source or native version.");
        var rules=catalog.GetProperty("Rules").Deserialize<CombatFriendlyLinkRule[]>()??[];
        if(rules.Length==0||rules.Select(r=>(r.Job,r.ActionId)).Distinct().Count()!=rules.Length||rules.Any(r=>
            !CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.ActionId is 0 or >ushort.MaxValue||r.MinimumLevel is <1 or >100||
            string.IsNullOrWhiteSpace(r.ActionKey)||string.IsNullOrWhiteSpace(r.Resource)||string.IsNullOrWhiteSpace(r.RecipientEffect)||
            r.SourceStatusId==0||r.RecipientStatusId==0||r.ApplicationRecipient!="current-confirmed-link"))
            throw new InvalidOperationException("Friendly-link rule identity or recipient contract is invalid.");
        Rules=Array.AsReadOnly(rules);
    }
}
