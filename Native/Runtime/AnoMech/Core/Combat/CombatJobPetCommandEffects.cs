#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly HashSet<(string Origin,CombatActorToken Target,ushort Status)> petEffectStatuses=[];
    private bool AttachedPetPeriodic(JsonElement p)=>PetCommandIdentity(p) is{ApplicationConfirmed:true,Rule.EffectKind:"hot" or "channel"};
    private bool ApplyPetCommandApplication(JsonElement emitted)
    {
        var p=emitted.GetProperty("args")[0];var input=PetCommandIdentity(p)??throw new InvalidOperationException("Pet effect application lost its original command.");
        if(input.ApplicationConfirmed)return false;
        if(!PetCommandCurrent(p)||transport is not ICombatHealingPayloadTransport statuses)return false;
        var emitter=SummonEmitter(p);if(!transport.TryRead(emitter,out var pet,out _)||pet is not{Alive:true}||metadata(input.Rule.EffectActionId) is not{} action)throw new InvalidOperationException("Pet application requires its actual helper emitter and metadata.");
        var targets=input.Recipients.Where(t => SameRecipientLife(OriginOf(p), t))
            .Select(t=>transport.TryRead(t,out var actor,out _)?actor:null).Where(a=>a is{Alive:true,Hostile:false,PartyMember:true}&&
            Vector3.Distance(pet.Position,a.Position)<=action.EffectiveRange+pet.HitboxRadius+a.HitboxRadius).Select(a=>a!).ToArray();
        if(targets.Length==0){PetCommandReason="The original pet effect has no living in-range frozen recipients.";return false;}
        var entries=targets.Select(a=>new ActionEffectTarget(new GameObjectId{Id=a.Token.GameObjectId},[ActionEffectEntry.ActionMarker(input.Rule.EffectActionId)])).ToArray();
        var global=transport.Emit(emitter,new(input.Rule.EffectActionId,ActionType.Action,0,(ushort)input.Rule.EffectActionId,0,0,pet.Rotation,pet.Position,
            AnimationTarget:action.CastType==2?new GameObjectId{Id=emitter.GameObjectId}:entries[0].Id,Targets:entries));
        if(global==0)throw new InvalidOperationException("Pet effect release was not emitted.");
        input.Emitter=emitter;
        var states=snapshot.GetProperty("petCommandEffects").EnumerateArray().Single(v=>v.GetProperty("instance").GetString()==input.Instance).GetProperty("statuses");
        for(var index=0;index<targets.Length;index++)
        {
            var target=targets[index];transport.Confirm(target.Token,global,(byte)index,target.Health);
            if(!transport.TryRead(target.Token,out var current,out _)||current?.Health!=target.Health)throw new InvalidOperationException("Pet status release did not confirm unchanged recipient HP.");
            var permitted=true;
            foreach(var status in input.Rule.Statuses??[])
                if(!statuses.CanAttachPayloadStatus(source,status.Placement=="pet"?emitter:target.Token,status.StatusId,status.ConflictingStatuses,out var reason)){PetCommandReason=reason;permitted=false;break;}
            if(permitted)foreach(var status in input.Rule.Statuses??[])
            {
                var value=states.EnumerateArray().Single(s=>s.GetProperty("statusId").GetUInt16()==status.StatusId);
                var remaining=value.GetProperty("remaining").GetDouble();
                if(!double.IsFinite(remaining)||remaining>status.MaximumDuration+.001)throw new InvalidOperationException("Pet status duration differs from its original resource window.");
                if(remaining<=0&&status.MaximumDuration>0){permitted=false;continue;}
                if(!statuses.AddPeriodicStatus(source,status.Placement=="pet"?emitter:target.Token,status.StatusId,(float)remaining))throw new InvalidOperationException("Pet recipient status application failed readback.");
                petEffectStatuses.Add((OriginOf(p)!,status.Placement=="pet"?emitter:target.Token,status.StatusId));
            }
            if(permitted)input.AppliedTargets.Add(target.Token);
            completed(new(Guid.NewGuid(),"applied","The original queued pet helper confirmed its actual recipient without HP mutation.",HealthBefore:target.Health,HealthAfter:target.Health,
                GlobalSequence:global,ResponseEmissionStarted:true,ActionId:input.Rule.EffectActionId,SourceEntityId:source.EntityId,TargetEntityId:target.Token.EntityId,NativeEmitterEntityId:emitter.EntityId));
        }
        input.ApplicationConfirmed=true;PetCommandReason??="The original queued pet application froze its actual recipients and status window.";return true;
    }
    private bool PetCommandRecipientAllowed(JsonElement p,CombatActorToken target)
    {
        var input=PetCommandIdentity(p);if(input==null||input.Rule.EffectKind is "barrier" or "heal")return true;
        if(!input.ApplicationConfirmed||!input.AppliedTargets.Contains(target)||input.RetiredTargets.Contains(target))return false;
        if(transport is not ICombatPeriodicTransport statuses)return false;
        if((input.Rule.Statuses??[]).Where(s=>s.Placement=="recipient").Any(s=>statuses.PeriodicStatusState(source,target,s.StatusId)!=CombatPeriodicStatusState.Active))
        {input.RetiredTargets.Add(target);return false;}
        if(input.Rule.EffectKind=="channel"&&(!transport.TryRead(target,out var receiver,out _)||receiver is not{Alive:true}||input.Emitter==null||!transport.TryRead(input.Emitter,out var pet,out _)||pet is not{Alive:true}||Vector3.Distance(pet.Position,receiver.Position)>input.Rule.ContinuousRange))return false;
        return true;
    }
    private void SynchronizePetCommandEffects()
    {
        if(transport is not ICombatPeriodicTransport statuses||!snapshot.TryGetProperty("petCommandEffects",out var frames))return;
        foreach(var (origin,target,status) in petEffectStatuses.ToArray())
        {
            var frame=frames.EnumerateArray().FirstOrDefault(f=>f.GetProperty("origin").GetString()==origin);
            var state=frame.ValueKind==JsonValueKind.Object?frame.GetProperty("statuses").EnumerateArray().FirstOrDefault(s=>s.GetProperty("statusId").GetUInt16()==status):default;
            if(state.ValueKind==JsonValueKind.Object&&state.GetProperty("value").GetDecimal()>0&&(state.GetProperty("remaining").GetDouble()>0||petCommandInputs.TryGetValue(origin,out var channel)&&channel.Rule.EffectKind=="channel")&&transport.TryRead(target,out var alive,out _)&&alive is{Alive:true})continue;
            statuses.RemovePeriodicStatus(source,target,status);petEffectStatuses.Remove((origin,target,status));
            if(petCommandInputs.TryGetValue(origin,out var input))input.RetiredTargets.Add(target);
        }
    }
    private void ValidatePetChannels()
    {
        foreach (var (origin, input) in petCommandInputs)
        {
            if (input.ChannelRetired || !input.ApplicationConfirmed || input.Rule.EffectKind != "channel") continue;
            if (transport.TryRead(source, out var owner, out _) && owner is { Alive: true } &&
                input.Recipients.All(t => SameRecipientLife(origin, t) && transport.TryRead(t, out var target, out _) && target is { Alive: true }) &&
                Summons.Any(s => s.Sequence == input.PetSequence && s.Revision == input.PetRevision && s.State == "ready")) continue;
            var reply = dispatch(new { op = "retirePetChannel", id, instance = input.Instance });
            // The engine's retirement is terminal for this particular command instance.
            // A new fairy or Aetherpact has its own binding and still gets checked.
            input.ChannelRetired = reply.GetProperty("retired").GetBoolean() ||
                reply.GetProperty("state").GetProperty("petCommandEffects").EnumerateArray().Any(frame =>
                    frame.GetProperty("instance").GetString() == input.Instance && frame.GetProperty("retired").GetBoolean());
        }
    }
    private void ClearPetCommandEffects()
    {
        if(transport is ICombatPeriodicTransport statuses)foreach(var (_,target,status) in petEffectStatuses)statuses.RemovePeriodicStatus(source,target,status);
        petEffectStatuses.Clear();
    }
}
