#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public sealed record CombatConfirmedIncomingDamage(Guid ReceiptId,Guid ExecutionId,CombatActorToken Source,CombatActorToken Target,
    uint ActionId,uint GlobalSequence,byte TargetIndex,uint HealthBefore,uint HealthAfter,uint NominalHealthDamage,uint ShieldAbsorbed,
    bool Protected,double WorldTime,uint MaxHealth=0,IncomingDamageType? DamageType=null,
    bool ShieldAbsorbedKnown=true,string DamageBasis="explicit-incoming-resolution")
{
    public double? ResolvedAt { get; init; }
    public uint HealthDamage=>HealthBefore>=HealthAfter?HealthBefore-HealthAfter:0;
}
public interface ICombatIncomingDamageFeedbackTransport
{
    void ConfirmIncomingDamage(Guid executionId,CombatActorToken source,CombatActorToken target,uint actionId,uint globalSequence,
        byte targetIndex,uint healthBefore,uint healthAfter,uint nominalHealthDamage,uint shieldAbsorbed,bool protectedTarget);
    void ConfirmIncomingDamage(Guid executionId,CombatActorToken source,CombatActorToken target,uint actionId,uint globalSequence,
        byte targetIndex,uint healthBefore,uint healthAfter,uint nominalHealthDamage,uint shieldAbsorbed,bool protectedTarget,IncomingDamageType? damageType)
        =>ConfirmIncomingDamage(executionId,source,target,actionId,globalSequence,targetIndex,healthBefore,healthAfter,nominalHealthDamage,shieldAbsorbed,protectedTarget);
}
public sealed partial class OwnedWorldCombatTransport:ICombatIncomingDamageFeedbackTransport
{
    private readonly Dictionary<(Guid Execution,CombatActorToken Target),CombatConfirmedIncomingDamage> incomingDamageReceipts=[];
    public event Action<CombatConfirmedIncomingDamage>? IncomingDamageConfirmed;
    public void ConfirmIncomingDamage(Guid executionId,CombatActorToken source,CombatActorToken target,uint actionId,uint globalSequence,
        byte targetIndex,uint healthBefore,uint healthAfter,uint nominalHealthDamage,uint shieldAbsorbed,bool protectedTarget)
        =>ConfirmIncomingDamage(executionId,source,target,actionId,globalSequence,targetIndex,healthBefore,healthAfter,nominalHealthDamage,shieldAbsorbed,protectedTarget,null);
    public void ConfirmIncomingDamage(Guid executionId,CombatActorToken source,CombatActorToken target,uint actionId,uint globalSequence,
        byte targetIndex,uint healthBefore,uint healthAfter,uint nominalHealthDamage,uint shieldAbsorbed,bool protectedTarget,IncomingDamageType? damageType)
        =>ConfirmIncomingDamageCore(executionId,source,target,actionId,globalSequence,targetIndex,healthBefore,healthAfter,
            nominalHealthDamage,shieldAbsorbed,protectedTarget,damageType,true,"explicit-incoming-resolution");
    private void ConfirmIncomingDamageCore(Guid executionId,CombatActorToken source,CombatActorToken target,uint actionId,uint globalSequence,
        byte targetIndex,uint healthBefore,uint healthAfter,uint nominalHealthDamage,uint shieldAbsorbed,bool protectedTarget,
        IncomingDamageType? damageType,bool shieldAbsorbedKnown,string damageBasis,bool permittedAlly=false,double? resolvedAt=null)
    {
        var key=(executionId,target);
        if(incomingDamageReceipts.TryGetValue(key,out var prior))
        {
            if(prior.Source!=source||prior.ActionId!=actionId||prior.GlobalSequence!=globalSequence||prior.TargetIndex!=targetIndex||
                prior.HealthBefore!=healthBefore||prior.HealthAfter!=healthAfter||prior.NominalHealthDamage!=nominalHealthDamage||
                prior.ShieldAbsorbed!=shieldAbsorbed||prior.Protected!=protectedTarget||prior.DamageType!=damageType||
                prior.ShieldAbsorbedKnown!=shieldAbsorbedKnown||prior.DamageBasis!=damageBasis||prior.ResolvedAt!=resolvedAt)
                throw new InvalidOperationException("A confirmed incoming execution changed its frozen target payload.");
            return;
        }
        if(!Ready||!IsFrameworkThread||damageType is{} knownType&&!Enum.IsDefined(knownType)||executionId==Guid.Empty||globalSequence==0||actionId==0||targetIndex>=32||incomingDamageReceipts.Count>=16384||
            !TryRead(source,out var attacker,out _)||attacker is not{LocalPlayer:false}||!attacker.Hostile&&!permittedAlly||
            !TryRead(target,out var recipient,out _)||recipient is not{Hostile:false}||recipient.Health!=healthAfter||
            healthBefore<healthAfter||healthBefore-healthAfter>nominalHealthDamage||recipient.PracticeProtected!=protectedTarget||protectedTarget&&healthBefore!=healthAfter)
            throw new InvalidOperationException("Native incoming feedback requires final owned HP readback and matching execution context.");
        var receipt=new CombatConfirmedIncomingDamage(Guid.NewGuid(),executionId,source,target,actionId,globalSequence,targetIndex,healthBefore,healthAfter,
            nominalHealthDamage,shieldAbsorbed,protectedTarget,world.Events.Elapsed,recipient.MaxHealth,damageType,shieldAbsorbedKnown,damageBasis)
            { ResolvedAt = resolvedAt };
        incomingDamageReceipts.Add(key,receipt);
        if (damageBasis != PeriodicHealthDamageBasis) ApplyArmsLengthRetaliation(receipt);
        IncomingDamageConfirmed?.Invoke(receipt);
    }
}
