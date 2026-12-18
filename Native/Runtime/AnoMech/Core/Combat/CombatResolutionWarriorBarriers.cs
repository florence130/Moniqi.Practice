#nullable enable
using System;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private string? lastBloodwhettingShield;
    private string? lastNascentShield;

    private void ApplyWarriorBarriers()
    {
        // This synchronization pass runs after both normal and conditional status confirmations.
        if(job=="GNB"){ApplyConfirmedShieldCopy();return;}
        if(job!="WAR" || profile.Level is not (90 or 100) || transport is not OwnedWorldCombatTransport owned)return;
        foreach(var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            var key=resource.GetProperty("key");
            var nascent=key.ValueEquals("NASCENT_FLASH");
            if(!nascent&&!key.ValueEquals("STEM_THE_TIDE"))continue;
            var timer=resource.GetProperty("remaining");
            if(!resource.GetProperty("enabled").GetBoolean()||resource.GetProperty("value").GetDecimal()<=0||
                timer.ValueKind!=JsonValueKind.Number||
                !resource.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||
                grant.GetProperty("sequence").GetString() is not {} origin||
                origin==(nascent?lastNascentShield:lastBloodwhettingShield)||
                !confirmedInputs.Contains(origin)||pendingInputs.Contains(origin)||cancelledInputs.Contains(origin)||
                !nativeInputGlobals.ContainsKey(origin)||!inputActions.TryGetValue(origin,out var action)||
                action!=(nascent?"NASCENT_FLASH":"BLOODWHETTING")||
                grant.GetProperty("actionId").GetUInt32()!=(nascent?16464u:25751u))continue;

            var remaining=timer.GetDouble();
            if(!double.IsFinite(remaining)||remaining<=0)continue;
            var recipient=source;
            if(nascent)
            {
                if(!friendlyBindings.TryGetValue("NASCENT_FLASH",out var pair)||pair.Binding.Current is not {} selection||
                    selection.Sequence!=origin||selection.Target==source||!owned.FriendlyLinkPresent(source,pair.Rule,selection.Target))continue;
                recipient=selection.Target;
                // The model exposes only the 8s link. The companion shield lasts 20s from the same application.
                remaining+=20-8;
                lastNascentShield=origin;
            }
            else lastBloodwhettingShield=origin;

            var healing=CombatSourceHealingCalculator.Calculate(400,CurrentNumericProfile());
            if(!healing.Supported){RejectedBarriers++;BarrierReason=healing.Reason;continue;}
            if(owned.RegisterWarriorBarrier(source,recipient,healing.Baseline,Math.Min(remaining,20),out var reason))AppliedBarriers++;
            else RejectedBarriers++;
            BarrierReason=reason;
        }
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal bool RegisterWarriorBarrier(CombatActorToken source,CombatActorToken target,uint amount,double remaining,out string reason)
    {
        reason="Stem the Tide requires a living owned Warrior and friendly recipient.";
        if(!IsFrameworkThread||amount==0||!double.IsFinite(remaining)||remaining is <=0 or >20||!TryRead(source,out var owner,out _)||owner is not {Alive:true,PartyMember:true,Hostile:false}||
            Get(source).Proxy.ClassJob!=21||!TryRead(target,out var recipient,out _)||recipient is not {Alive:true,PartyMember:true,Hostile:false})return false;
        if(!ShieldReady(out reason))return false;
        shieldOwners.TryGetValue(target,out var tracked);
        if(!Census(target,tracked,out reason))return false;
        if(tracked?.Any(s=>s.Key.StatusId==2680)==true)
        {
            reason="An existing Stem the Tide is preserved without stacking or refreshing it.";
            return false;
        }
        if(!RegisterPartyShield(source,[target],2680,amount,world.Events.Elapsed+remaining,Guid.NewGuid(),"CN 25751/16464 Stem the Tide, 400 potency"))
        {
            reason="Stem the Tide could not be registered in the exact shield ledger.";
            return false;
        }
        reason="Confirmed Stem the Tide registered once using the 400 potency healing reference.";
        return true;
    }
}
