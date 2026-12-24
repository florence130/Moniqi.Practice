#nullable enable
using System;using System.Collections.Generic;using System.Collections.Immutable;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    internal CombatHitResult? ScholarFairyHealing90(CombatHealingRolls rolls)
    {
        if (job != "SCH" || profile.Level is not (80 or 90) ||
            hitSettlement is not { } stats ||
            stats.ProfileId != (profile.Level == 80 ? CombatHitSettlement.Level80 : CombatHitSettlement.Level90))
            return null;
        // Level 90 Embrace and Seraphic Veil use 180 healing potency.
        // Use the same SchPet factor as SCHState.makePetPotency for commanded heals.
        var input = new CombatHitInput(stats.ProfileId, 1, "direct", 180, 0, 180, [new("SchPet", .9m)],
            1, 0, 0, false, false, true, false, false, false, false, 0, 0, 0, stats.Attributes);
        return CombatHealingSettlement.Direct(profile.Level == 80 ? CombatHealingSettlement.Level80 : CombatHealingSettlement.Level90, profile, input, rolls);
    }

    private sealed record PetCommandInput(CombatPetCommandRule Rule,string Instance,string PetSequence,long PetRevision,double? PetEndsAt,ImmutableArray<CombatActorToken> Recipients)
    {
        public bool ApplicationConfirmed;
        public bool ChannelRetired;
        public CombatActorToken? Emitter;
        public readonly HashSet<CombatActorToken> AppliedTargets=[];
        public readonly HashSet<CombatActorToken> RetiredTargets=[];
    }
    private readonly Dictionary<string,PetCommandInput> petCommandInputs=[];
    public string? PetCommandReason{get;private set;}
    internal bool HasReadyCommandPet(CombatJobModelAction action)
    {
        if (action.PetCommandEffectActionId == 0) return true;
        var active = ConfirmedSummons();
        var visible = Summons;
        return CombatPetCommandRules.Embedded.Rules.Any(rule => rule.Job == job && rule.InputKey == action.Key &&
            profile.Level >= rule.MinimumLevel && active.Any(pet => pet.Rule.Resource == rule.PetResource &&
                pet.Rule.PetRow == rule.PetRow && visible.Any(view => view.Sequence == pet.Sequence &&
                    view.Revision == pet.Revision && view.State == "ready")));
    }

    private object? PreparePetCommand(CombatJobModelAction action,string sequence,bool healing,IReadOnlyList<CombatActorToken> targets,IReadOnlyList<CombatActorToken>? friends)
    {
        var choices=CombatPetCommandRules.Embedded.Rules.Where(r=>r.Job==job&&r.InputKey==action.Key&&profile.Level>=r.MinimumLevel).ToArray();if(choices.Length==0)return null;
        var states=ConfirmedSummons();var rule=choices.FirstOrDefault(r=>states.Any(s=>s.Rule.Resource==r.PetResource&&s.Rule.PetRow==r.PetRow))??choices[0];
        if(!healing||targets.Count!=1||rule.InputTarget=="self"&&targets[0]!=source||transport is not ICombatSummonTransport)throw new InvalidOperationException("A pet command requires its actual self input and owned native summon transport.");
        var summon=ConfirmedSummons().SingleOrDefault(s=>s.Rule.Resource==rule.PetResource&&s.Rule.PetRow==rule.PetRow);
        if(summon==null||!Summons.Any(s=>s.Sequence==summon.Sequence&&s.Revision==summon.Revision&&s.State is "ready" or "pending"))throw new InvalidOperationException("The pet command has no matching confirmed owned summon instance.");
        var recipients=(rule.InputTarget=="selected"?targets:friends??friendlyParty).ToImmutableArray();
        if(recipients.Length is<1 or>8||recipients.Distinct().Count()!=recipients.Length||recipients.Any(t=>!friendlyParty.Contains(t)||!transport.TryRead(t,out var actor,out _)||actor is not{Alive:true,PartyMember:true,Hostile:false}))throw new InvalidOperationException("Pet command recipients require a frozen current owned living party roster.");
        var input=new PetCommandInput(rule,Guid.NewGuid().ToString("N"),summon.Sequence,summon.Revision,summon.Remaining is{} remaining?summon.SourceClock+remaining:null,recipients);petCommandInputs.Add(sequence,input);
        return new{profile=rule.ContractProfile,instance=input.Instance,petSequence=input.PetSequence,petRevision=input.PetRevision};
    }
    private PetCommandInput? PetCommandIdentity(JsonElement potency)
    {
        if(!potency.TryGetProperty("petCommand",out var payload)||payload.ValueKind!=JsonValueKind.Object)return null;
        if(OriginOf(potency) is not{} origin||!petCommandInputs.TryGetValue(origin,out var input)||payload.GetProperty("profile").GetString()!=input.Rule.ContractProfile||payload.GetProperty("instance").GetString()!=input.Instance||payload.GetProperty("inputActionId").GetUInt32()!=input.Rule.InputActionId||payload.GetProperty("effectActionId").GetUInt32()!=input.Rule.EffectActionId||payload.GetProperty("petSequence").GetString()!=input.PetSequence||payload.GetProperty("petRevision").GetInt64()!=input.PetRevision)throw new InvalidOperationException("A pet helper changed its captured command or summon identity.");return input;
    }
    private bool PetCommandCurrent(JsonElement potency)
    {
        var input=PetCommandIdentity(potency);if(input==null)return true;
        if(input.Rule.EffectKind=="hot"&&input.ApplicationConfirmed)return !cancelledInputs.Contains(OriginOf(potency)!);
        if(input.PetEndsAt is{} end&&potency.GetProperty("applicationTime").GetDouble()>=end||cancelledInputs.Contains(OriginOf(potency)!)||!Summons.Any(s=>s.Sequence==input.PetSequence&&s.Revision==input.PetRevision&&s.PetRow==input.Rule.PetRow&&s.State is "ready" or "pending"))
        {PetCommandReason="The original confirmed pet command summon has retired; no new summon can receive its helper.";return false;}
        PetCommandReason="Original queued pet command and exact native summon identity are current.";return true;
    }
}
