#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Fight=AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool UsesP1SupportPlan(NpcCombatPreset preset)=>preset.Profile.Level==90&&Fight.Of(game.World) is
        {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true};
    internal static bool CanWeaveP1Support(double gcdRemaining,bool downtime=false)
        =>double.IsFinite(gcdRemaining)&&gcdRemaining>=0&&(downtime||gcdRemaining>=.71);
    internal static bool CanFinishP1RecoveryWeave(uint action, double gcdRemaining, float deadlineRemaining)
        => action is 3569 or 25862 or 16545 or 16546 or 188 or 7434 or 3583 or 16537 or 16538 or 16543 &&
            gcdRemaining > 0 && gcdRemaining < .71 && deadlineRemaining >= 0 && deadlineRemaining <= 2.5f;
    internal static bool CanFinishP1ResistanceWeave(uint action,double gcdRemaining,float deadlineRemaining)
        =>action is 7548 or 7559&&double.IsFinite(gcdRemaining)&&gcdRemaining>=0&&gcdRemaining<.71&&
            deadlineRemaining>=0&&deadlineRemaining<=(gcdRemaining == 0 ? 2.5f : 1.2f);
    internal static bool CanFinishP1FieldWeave(uint action,double gcdRemaining,float deadlineRemaining)
        =>action is 3569 or 16546 or 188&&double.IsFinite(gcdRemaining)&&gcdRemaining>0&&gcdRemaining<.71&&
            deadlineRemaining>=0&&deadlineRemaining<=1.2f;
    internal static bool CanFinishP1PreventiveWeave(uint action, double gcdRemaining, float deadlineRemaining)
        => action is 16536 or 25862 or 16545 or 16546 or 16538 or 25868 &&
            double.IsFinite(gcdRemaining) && gcdRemaining >= 0 && gcdRemaining < .71 &&
            deadlineRemaining >= 0 && deadlineRemaining <= (action is 25862 or 25868 ? 2.5f : 1.2f);
    internal static bool CanFinishP1BurstWeave(uint action, double gcdRemaining, float deadlineRemaining)
        => action is 136 or 3571 && double.IsFinite(gcdRemaining) && gcdRemaining >= 0 && gcdRemaining < .71 &&
            deadlineRemaining >= 0 && deadlineRemaining <= (action == 136 ? 2.5f : 1.2f);
    private bool P1SupportDowntime()=>!game.World.Children.OfType<SimEnemy>().Any(e=>e.IsAlive()&&e.Targetable&&e.SpawnConfig.IsHostile);
    private bool P1RecoveryDeferred(SimCharacter recipient)
        =>Fight.Of(game.World) is {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true} fight&&
            ReferenceEquals(game.World.Party.Get(Core.Game.Party.PartyRole.MainTank),recipient)&&
            fight.LogTime(game.World) is >=23.31f and <28.6f&&
            recipient.FindStatus(409,recipient.GameObjectId) is {RemainingTime:>2};
    private bool P1NeedsRecoveryGcd(SimCharacter[] injured, bool sage)
    {
        var recipient = injured[0];
        if(recipient.MaxHealth==0)return false;
        var ratio=Fight.P1RecoveryRatio(recipient);
        // Keep Diagnosis and Prognosis available when the instant heals are committed to later hits.
        if (sage && (ratio <= .5m || injured.Length >= 3 && Fight.P1RecoveryRatio(injured[2]) < .7m)) return true;
        return ratio<=.35m||ratio<.95m&&Fight.Of(game.World)?.P1NextSupportHit(game.World) is >=0 and <=6||
            ratio<.7m&&Fight.Of(game.World) is{} fight&&fight.LogTime(game.World)>31.5f&&fight.P1NextSupportHit(game.World) is >=0 and <=9;
    }
    // The next normal weave after a ready hardcast can fall beyond the reserved slot.
    private static bool P1LastSupportSlot(uint action, double gcdRemaining, float remaining)
        => action is 140 or 3540 or 25861 or 7560 or 7541 or 7542 or 7432 or 157 or 36962 or 17 or 7382 or 188 or 3583 or 3569 or 7531 or 7535 or 7549 or 22 or 25746 or 3552 or 43 or 30 or 3638 or 16152 or 24298 or 24299 or 24302 or 24310 && gcdRemaining >= 0 && gcdRemaining < .71 && remaining >= 0 && remaining <= 2.5f;

    private static bool P1SupportBeforeNextCast(Fight.P1SupportEntry entry, double gcd, float remaining)
        => entry.Action == 140 && entry.Step.Recovery || P1LastSupportSlot(entry.Action, gcd, remaining) ||
            entry.Action == 3571 && gcd >= 0 && gcd < .71 && remaining >= 0 &&
            (remaining <= (entry.Step.Key == "p1-ref-assize3" ? 4.2f : 2.5f) ||
             entry.Step.Key == "p1-ref-assize2" && entry.Step.Until - remaining < 44.87f);

    internal static IEnumerable<Fight.P1SupportEntry> OrderP1Support(IReadOnlyList<Fight.P1SupportEntry> entries, double gcd, float now)
    {
        return entries.OrderBy(entry => entry.Step.ReferenceGcd < 0 &&
            (P1SupportBeforeNextCast(entry, gcd, entry.Step.Until - now) ||
             CanFinishP1PreventiveWeave(entry.Action, gcd, entry.Step.Until - now) ||
             CanFinishP1ResistanceWeave(entry.Action, gcd, entry.Step.Until - now) ||
             CanFinishP1BurstWeave(entry.Action, gcd, entry.Step.Until - now)) ? 0 : 1)
            .ThenBy(entry => entry.Action == 136 ? 0 : 1);
    }

    private bool CanStartP1Support(Fight fight, SimCharacter source, CombatJobModelBridge model,
        Fight.P1SupportEntry entry, double gcd, float remaining)
    {
        // At full health the next Glare still leaves a weave for Bell or Assize.
        // Reserve the late slot for an actual deficit, movement or a shorter deadline.
        if (entry.Step.Key is "p1-ref-bell" or "p1-ref-assize2" && gcd is >= 0 and < .71 &&
            remaining > gcd + 2.0 && source.MoveDestination == null &&
            fight.NextP1ReferenceGcd(game.World, source) is { State: Fight.P1SupportState.Planned, Action: 25859 } next &&
            game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == next.Step.BossBase && e.Targetable && e.IsAlive()) &&
            game.World.Party.AllMembers().All(m => m.IsAlive() && m.Health == m.MaxHealth)) return false;
        if (entry.Step.ReferenceGcd >= 0 || entry.Step.PreparationGcd ||
            CanWeaveP1Support(gcd, entry.Step.Axis == Fight.P1AxisKind.Support && P1SupportDowntime()) ||
            P1SupportBeforeNextCast(entry, gcd, remaining) || CanFinishP1PreventiveWeave(entry.Action, gcd, remaining) ||
            CanFinishP1ResistanceWeave(entry.Action, gcd, remaining) || CanFinishP1BurstWeave(entry.Action, gcd, remaining)) return true;
        if (CanFinishP1FieldWeave(entry.Action, gcd, remaining) && game.World.Party.AllMembers().Any(member =>
                !member.Dead && member.MaxHealth > 0 && member.Health / (decimal)member.MaxHealth < .9m)) return true;
        return CanFinishP1RecoveryWeave(entry.Action, gcd, remaining) && fight.P1ReferenceRecoveryRequired(game.World, source, model);
    }

    private bool TryPrepareP1Support(SimPartyNpc source,CombatJobModelBridge model,out DsrNpcSupportPlan? support)
    {
        support=null;
        if(Fight.Of(game.World) is not{} fight)return false;
        var entries = fight.PlannedP1Support(game.World, source, out var now);
        var gcdRemaining = P6GcdRemaining(model);
        foreach(var entry in OrderP1Support(entries, gcdRemaining, now))
        {
            var readiness=fight.EvaluateP1Support(game.World,source,model,entry,now,out var reason);
            entry.Reason=reason;
            if(readiness==Fight.P1SupportReadiness.Skip){fight.SkipP1Support(entry,reason);continue;}
            if (readiness != Fight.P1SupportReadiness.Ready) continue;
            if (!CanStartP1Support(fight, source, model, entry, gcdRemaining, entry.Step.Until - now))
            { entry.Reason=$"Awaiting original weave: gcd={gcdRemaining:F3}, deadline={entry.Step.Until-now:F3}"; continue; }
            var moving=source.MoveDestination is{} destination&&Vector3.DistanceSquared(source.Position,destination)>.01f;
            var action=P1ReferenceAction(source,model,entry,id=>NpcModelActionMetadata(source,id),moving);
            if(action==null||NpcModelActionMetadata(source,action.ActionId) is not{} metadata){entry.Reason="Original action unavailable or required hardcast movement";continue;}
            var rule=CombatGroundEffectRules.Embedded.Placement(CombatJobCatalog.Find(source.ClassJob)!.Key,action.ActionId,90);
            Vector3? ground=null;
            SimCharacter? target=source;
            if(rule!=null)
            {
                entry.Reason="Ground field requires legal placement and all eight actual recipients in radius";
                if(action.Key!=rule.PlacementKey||metadata.CastType!=7||!fight.TryP1GroundPosition(game.World,source,rule,out var point,entry))continue;
                ground=point;
            }
            else if(!fight.TryP1SupportTarget(game.World,source,entry,metadata,out target))continue;
            if(target==null)return false;
            var offensive=action.DamagePotency>0||action.OverTime.EnumerateArray().Any(e=>!e.GetProperty("healing").GetBoolean())||
                metadata.CanTargetHostile&&!metadata.CanTargetSelf&&!metadata.CanTargetParty;
            entry.Reason="Shared model input/target admission";
            if(!BuildModelPlan(source,target,model,action,!offensive,out var cast,ground,reservedP1Support:true))continue;
            var recipient=Core.Game.ActionActorSnapshot.Capture(target);
            bool TargetCurrent()=>recipient is {IsCurrent:true}&&(ground!=null||fight.TryP1SupportTarget(game.World,source,entry,metadata,out var current)&&ReferenceEquals(current,target));
            var ticket=fight.ReserveP1Support(game.World,entry,TargetCurrent,target);
            if(ticket==null){modelPlans.Remove(cast!);continue;}
            var prepared=modelPlans[cast!];entry.GroundPosition=ground;
            modelPlans[cast!]=prepared with{ConfirmAtRelease=entry.Step.ReferenceGcd<0,Valid=ticket.Current,
                OnResolved=accepted=>fight.ResolveP1Support(game.World,ticket,accepted,()=>model.HasConfirmedPlannedInput(prepared.Sequence),()=>model.Faulted,
                    released:()=>accepted)};
            support=ModelSupport(cast!);return true;
        }
        return false;
    }
}
