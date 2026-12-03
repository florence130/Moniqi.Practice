#nullable enable
using System;using System.Collections.Generic;using System.Linq;using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Combat;
public interface ICombatSourceHealingMagic
{
    IReadOnlyList<string> ReadSourceHealingMagic(CombatActorToken source);
    IReadOnlyList<CombatPartyBuffObservation> ReadSourceHealingMagicEffects(CombatActorToken source);
    IReadOnlyList<CombatPartyBuffObservation> ReadReceivedHealingEffects(CombatActorToken target);
}
public sealed partial class OwnedWorldCombatTransport : ICombatSourceHealingMagic
{

    public IReadOnlyList<CombatPartyBuffObservation> ReadReceivedHealingEffects(CombatActorToken target)
    {
        var binding=Get(target);if(binding.Proxy is not ICombatStatusReadback reader||reader.ReadCombatStatuses() is not{} native)throw new InvalidOperationException("Received-healing context requires actual native readback.");
        var result=new List<CombatPartyBuffObservation>();
        foreach(var rule in CombatGroundEffectRules.Embedded.Rules.Where(r=>r.ReceivedHealingModifier!=null).Select(r=>r.RecipientStatus).Concat(CombatMaxHealthRules.Embedded.Rules.Where(r=>r.ReceivedHealingModifier!=null).Select(r=>r.StatusId)).Append(CombatMantraRules.Embedded.Rule.StatusId).Distinct())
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
                // A selected encounter's native effect can reach zero during the frame that retires its logical lease.
                // Grant no healing bonus at that boundary. Provider and native identity checks above still apply.
                if (float.IsFinite(remaining) && remaining <= 0 &&
                    AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true }) continue;
                if(!float.IsFinite(remaining)||remaining<=0)throw new InvalidOperationException("Received-healing field window is not current.");
                result.Add(new(source!,target,rule,status.Stacks,remaining,status.Revision,false));
            }
        }
        result.AddRange(ReadEncounterRecovery(target));
        return result;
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
        foreach(var rule in CombatPetCommandRules.Embedded.Rules.SelectMany(r=>r.Statuses??[]).Where(s=>s.HealingMagicModifier!=null).DistinctBy(s=>s.StatusId))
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
                    // The client countdown can expire one frame before the corresponding owned status is removed.
                    if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true }) continue;
                    throw new InvalidOperationException($"Expired healing-magic window for {rule.StatusId}: native {nativeSeconds}, logical {logicalSeconds}.");
                }
                result.Add(new(token!,source,status.StatusId,status.Stacks,remaining,status.Revision,false));
            }
        }
        return result;
    }
}
