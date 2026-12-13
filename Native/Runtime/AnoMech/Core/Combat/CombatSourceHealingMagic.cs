#nullable enable
using System;using System.Collections.Generic;using System.Linq;using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public interface ICombatSourceHealingMagic
{
    IReadOnlyList<string> ReadSourceHealingMagic(CombatActorToken source);
    IReadOnlyList<CombatPartyBuffObservation> ReadSourceHealingMagicEffects(CombatActorToken source);
    IReadOnlyList<CombatPartyBuffObservation> ReadReceivedHealingEffects(CombatActorToken target);
}
internal static class HealingStatusRules
{
    internal static readonly ushort[] Received = CombatGroundEffectRules.Embedded.Rules
        .Where(rule => rule.ReceivedHealingModifier != null).Select(rule => rule.RecipientStatus)
        .Concat(CombatMaxHealthRules.Embedded.Rules.Where(rule => rule.ReceivedHealingModifier != null).Select(rule => rule.StatusId))
        .Append(CombatMantraRules.Embedded.Rule.StatusId).Distinct().ToArray();
    internal static readonly CombatPetCommandStatus[] SourceModifiers = CombatPetCommandRules.Embedded.Rules
        .SelectMany(rule => rule.Statuses ?? []).Where(status => status.HealingMagicModifier != null)
        .DistinctBy(status => status.StatusId).ToArray();
}

public sealed partial class OwnedWorldCombatTransport : ICombatSourceHealingMagic
{

    public IReadOnlyList<CombatPartyBuffObservation> ReadReceivedHealingEffects(CombatActorToken target)
    {
        var binding=Get(target);if(binding.Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)throw new InvalidOperationException("Received-healing context requires actual native readback.");
        var result=new List<CombatPartyBuffObservation>();
        foreach(var rule in HealingStatusRules.Received)
        {
                var logical=binding.Actor.ActiveStatuses.Where(s=>s.IsActive&&s.StatusId==rule).ToArray();var rows=native.Where(s=>s.StatusId==rule).ToArray();
            if(logical.Length!=rows.Length||logical.Any(s=>rows.Count(n=>n.SourceEntityId==(uint)s.SourceObject.Id)!=1))throw new InvalidOperationException("Received-healing native/logical recipient identity differs: "+rule);
            foreach(var status in logical)
            {
                var provider=world.Party.AllMembers().FirstOrDefault(a=>a.GameObjectId.Id==status.SourceObject.Id);
                if(provider==null||!TryBind(provider,out var source))throw new InvalidOperationException("Received-healing authorization lacks its confirmed provider.");
                var vital=OwnedVitalStatus(source!,target,status);
                var mantra = rule == CombatMantraRules.Embedded.Rule.StatusId && IsConfirmedPartyEffect(source!, target, rule);
                if(!((periodicStatuses.TryGetValue((source!,target,rule),out var tracked)&&ReferenceEquals(tracked,status))||vital||mantra))throw new InvalidOperationException("Received-healing authorization lacks its confirmed owned field, Mantra grant, or vital recipient.");
                if(vital&&!OwnedVitalHealingStatus(source!,target,status))continue;
                var row=rows.Single(s=>s.SourceEntityId==source!.EntityId);var remaining=Math.Min(status.RemainingTime,row.RemainingTime);
                if (ExpiredOwnedHealingWindow(row.RemainingTime, status.RemainingTime)) continue;
                if(!float.IsFinite(remaining)||remaining<=0)throw new InvalidOperationException("Received-healing field window is not current.");
                result.Add(new(source!,target,rule,status.Stacks,remaining,status.Revision,false));
            }
        }
        result.AddRange(ReadEncounterRecovery(target));
        return result;
    }
    private bool ExpiredOwnedHealingWindow(float nativeSeconds, float logicalSeconds)
    {
        var remaining = Math.Min(nativeSeconds, logicalSeconds);
        if (!float.IsFinite(remaining) || remaining > 0) return false;
        // An owned status can reach zero in the client one frame before its logical timer retires.
        // The shorter timer ends the bonus. The caller has already checked its source and recipient.
        return remaining == 0 && float.IsFinite(nativeSeconds) && float.IsFinite(logicalSeconds) && EdenPartyBarriers ||
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
    }

    public IReadOnlyList<string> ReadSourceHealingMagic(CombatActorToken source)
    {
        var active=ReadSourceHealingMagicEffects(source).Select(s=>s.StatusId).ToHashSet();
        return CombatPetCommandRules.Embedded.Rules.SelectMany(r=>r.Statuses??[]).Where(s=>active.Contains(s.StatusId)&&s.HealingMagicModifier!=null)
            .Select(s=>s.HealingMagicModifier!).Distinct().ToArray();
    }
    public IReadOnlyList<CombatPartyBuffObservation> ReadSourceHealingMagicEffects(CombatActorToken source)
    {
        if(!Ready||!IsFrameworkThread||!TryRead(source,out var actor,out _)||actor is not{Alive:true,Hostile:false})
            throw new InvalidOperationException("Source healing-magic context requires current native status readback.");
        var binding=Get(source);
        binding.Actor.FlushPendingStatuses();
        if(binding.Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)
            throw new InvalidOperationException("Source healing-magic context requires current native status readback.");
        var result=new List<CombatPartyBuffObservation>();
        foreach(var rule in HealingStatusRules.SourceModifiers)
        {
            var logical=Get(source).Actor.ActiveStatuses.Where(s=>s.IsActive&&s.StatusId==rule.StatusId).ToArray();var rows=native.Where(s=>s.StatusId==rule.StatusId).ToArray();
            if(logical.Length!=rows.Length||logical.Any(s=>rows.Count(n=>n.SourceEntityId==(uint)s.SourceObject.Id)!=1))throw new InvalidOperationException("Source healing-magic native/logical status identity differs: "+rule.StatusId);
            foreach(var status in logical)
            {
                var row=rows.Single(n=>n.SourceEntityId==(uint)status.SourceObject.Id);
                var provider=world.Party.AllMembers().FirstOrDefault(a=>a.GameObjectId.Id==status.SourceObject.Id);
                if (provider == null || !TryBind(provider, out var token) || !TryRead(token!, out var owner, out _) || owner is not { Hostile: false, PartyMember: true })
                    throw new InvalidOperationException($"Source healing-magic effect {rule.StatusId} lacks its owned provider {row.SourceEntityId:X}.");
                var nativeSeconds = row.RemainingTime;
                var logicalSeconds = status.RemainingTime;
                if (!float.IsFinite(nativeSeconds) || !float.IsFinite(logicalSeconds) || logicalSeconds > rule.MaximumDuration + .001)
                    throw new InvalidOperationException($"Invalid healing-magic window for {rule.StatusId}: native {nativeSeconds}, logical {logicalSeconds}.");
                var remaining = Math.Min(nativeSeconds, logicalSeconds);
                if (remaining <= 0)
                {
                    if (ExpiredOwnedHealingWindow(nativeSeconds, logicalSeconds)) continue;
                    throw new InvalidOperationException($"Expired healing-magic window for {rule.StatusId}: native {nativeSeconds}, logical {logicalSeconds}.");
                }
                result.Add(new(token!,source,status.StatusId,status.Stacks,remaining,status.Revision,false));
            }
        }
        return result;
    }
}
