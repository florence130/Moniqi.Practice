using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal const string P1RaidAxisProfile = "dsr90-p1-party-raid-axis-v1";
    private static IEnumerable<P1SupportStep> P1RaidBuffSteps() =>
    [
        new("p1-opener-chain",28,7436,PartyRole.ShieldHealer,3.1f,5.2f,BossBase:P1Adelphel,
            Axis:P1AxisKind.RaidBuff,ExpectedStatus:1221,PreferredUntil:4.7f),
        new("p1-opener-voice",23,118,PartyRole.PhysRangedDps,4,10,
            Axis:P1AxisKind.RaidBuff,ExpectedStatus:141,PreferredUntil:6.5f),
        new("p1-opener-finale",23,25785,PartyRole.PhysRangedDps,6,12,
            Axis:P1AxisKind.RaidBuff,ExpectedStatus:2964,PreferredUntil:8),
        new("p1-litany-first",22,3557,PartyRole.MeleeDpsB,6,10,
            Axis:P1AxisKind.RaidBuff,ExpectedStatus:786,ProviderIndex:0,PreferredUntil:8),
        new("p1-litany-second",22,3557,PartyRole.MeleeDpsA,28,34,
            Axis:P1AxisKind.RaidBuff,ExpectedStatus:786,ProviderIndex:1,PreferredUntil:31),
        new("p1-reference-pom",24,136,PartyRole.RegenHealer,.7f,5f,
            Axis:P1AxisKind.PersonalBurst,ExpectedStatus:157,PreferredUntil:1.7f),
    ];

    private P1SupportEntry AssignP1RaidProvider(SimWorld world,P1SupportStep step)
    {
        var roster = world.Party.AllMembers().Where(a => P1Job(a) == step.Job).ToArray();
        if (RoomProjection || world.SimEvents.Listener is Multiplayer.RoomDragonsongCombatRun)
        {
            // Every client sees a different SimPlayer. Assign the two Litany windows
            // by the same seat order before testing whether that seat is automatic.
            var actor = roster.OrderByDescending(a => (a as ISimPartyMember)?.Role == PartyRole.MeleeDpsB)
                .ThenBy(a => (a as ISimPartyMember)?.Role).ElementAtOrDefault(step.ProviderIndex);
            var owner = actor == null ? null : ActionActorSnapshot.Capture(actor);
            return new(step, P1Eligible(world, owner) ? owner : null, step.Action);
        }
        var singleProvider = roster.Length == 1;
        var provider=roster.Where(a=>
            (singleProvider ? step.ProviderIndex == 0 : step.ProviderIndex==0?a is SimPartyNpc:a is SimPlayer)&&P1Eligible(world,ActionActorSnapshot.Capture(a)))
            .OrderBy(a=>(a as ISimPartyMember)?.Role).FirstOrDefault();
        return new(step,provider==null?null:ActionActorSnapshot.Capture(provider),step.Action);
    }

    private static bool P1AxisPartyInRange(SimWorld world,SimCharacter source,float radius)
        =>float.IsFinite(radius)&&radius>0&&source.Proxy is {Exists:true} from&&
            world.Party.AllMembers().Where(a=>a.IsAlive()).All(a=>a.Proxy is {Exists:true} to&&
                Vector3.Distance(from.Position,to.Position)<=radius+source.HitboxRadius+a.HitboxRadius);

    private bool P1AxisOtherPending(P1SupportEntry entry)
        =>entry.Step.ExpectedStatus!=0&&p1SupportEntries.Any(other=>!ReferenceEquals(other,entry)&&
            other.Step.ExpectedStatus==entry.Step.ExpectedStatus&&other.State==P1SupportState.Pending);

    private static bool P1AxisHasStatus(SimCharacter recipient,ushort status,uint? exceptSource=null)
        =>recipient.ActiveStatuses.Any(s=>s.StatusId==status&&s.RemainingTime>0&&
                (exceptSource==null||s.SourceObject.ObjectId!=exceptSource))||
            recipient.Proxy is ICombatStatusReadback read&&read.ReadCombatStatuses() is{} native&&
                native.Any(s=>s.StatusId==status&&s.RemainingTime>0&&(exceptSource==null||s.SourceEntityId!=exceptSource));

    private bool P1AxisConflicts(SimWorld world,P1SupportEntry entry,bool afterReservation=false)
    {
        if(entry.Step.Axis!=P1AxisKind.RaidBuff)return false;
        if(P1AxisOtherPending(entry))return true;
        var actors=entry.Step.BossBase!=0?world.Children.OfType<SimEnemy>().Where(e=>e.BNpcBaseId==entry.Step.BossBase)
            .Cast<SimCharacter>():world.Party.AllMembers();
        return actors.Where(a=>a.IsAlive()).Any(a=>P1AxisHasStatus(a,entry.Step.ExpectedStatus,
            afterReservation?entry.Owner?.EntityId:null));
    }

    private P1SupportReadiness EvaluateP1Axis(SimWorld world,SimCharacter source,CombatJobModelBridge model,
        P1SupportEntry entry,float now,out string reason)
    {
        reason="Original planned raid ability, resources, target and legal weave required";
        if(model.Snapshot.GetProperty("level").GetInt32()!=90||entry.Action==0||
            !world.Children.OfType<SimEnemy>().Any(e=>e.IsAlive()&&e.Targetable&&e.SpawnConfig.IsHostile))
            return P1SupportReadiness.Waiting;
        if(P1AxisConflicts(world,entry))
        {reason="Same original status has an active recipient or another pending provider";return P1SupportReadiness.Waiting;}
        // This path intentionally has no injured/full-HP condition. Original coda, Aetherflow,
        // ability availability and source locks are checked by the shared real input routes.
        if(entry.Step.PreferredUntil is{} preferred&&now>preferred)
            reason="Preferred opportunity missed; bounded original legal-weave recovery";
        return P1SupportReadiness.Ready;
    }

    internal bool HoldsP1Axis(SimWorld world,SimCharacter source,CombatJobModelBridge model,CombatJobModelAction action)
    {
        if(model.Snapshot.GetProperty("level").GetInt32()!=90||!P1PlanClock(world,out var now))return false;
        if(UsesP1ReferenceHealer(world,source,model)&&action.Key=="ENERGY_DRAIN")return true;
        // Three signs and the ninjutsu must finish before this seat weaves its mitigation.
        // Continuations remain eligible even when the mechanic is already due.
        if (action.Key is ("TEN" or "CHI" or "JIN" or "TEN_CHI_JIN") && P1Job(source) == 30 &&
            model.Resource("MUDRA") == 0 && model.Resource("MUDRA_TRACKER") == 0 && model.Resource("TEN_CHI_JIN") == 0)
        {
            var sequenceSeconds = action.Key == "TEN_CHI_JIN" ? 3.5f : 2.5f;
            if (p1SupportEntries.Any(e => e.Action is (7548 or 7549) && e.Owner is { IsCurrent: true } owner &&
                ReferenceEquals(owner.Actor, source) && e.State is (P1SupportState.Planned or P1SupportState.Pending) &&
                now >= e.Step.From - sequenceSeconds && now <= e.Step.Until)) return true;
        }
        var owned=p1SupportEntries.Where(e=>e.Step.ReferenceGcd<0&&e.Action==action.ActionId&&
            ReferenceEquals(e.Owner?.Actor,source)).ToArray();
        if(owned.Length==0)return false;
        return true;
    }

    private bool CaptureP1AxisRecipients(SimWorld world,P1SupportEntry entry,SimCharacter? effectTarget)
    {
        if(entry.Owner is not {IsCurrent:true} owner||P1AxisConflicts(world,entry))return false;
        IEnumerable<SimCharacter> intended=entry.Step.BossBase!=0
            ?effectTarget is SimEnemy enemy&&enemy.BNpcBaseId==entry.Step.BossBase&&enemy.IsAlive()&&enemy.Targetable?[enemy]:[]
            :entry.Step.Axis==P1AxisKind.PersonalBurst?[owner.Actor]:world.Party.AllMembers().Where(a=>a.IsAlive());
        var recipients=intended.Select(ActionActorSnapshot.Capture).ToArray();
        if(recipients.Length==0||recipients.Any(r=>r==null))return false;
        entry.AxisRecipients=recipients.Select(r=>r!).ToArray();
        entry.AxisRosterCount=entry.Step.BossBase!=0||entry.Step.Axis==P1AxisKind.PersonalBurst?1:world.Party.AllMembers().Count();
        entry.AxisCoverage="AwaitingOriginalEffect";
        entry.AxisCoveredRecipients=0;entry.AxisCoverageAt=null;entry.AxisStatusLeases.Clear();
        return true;
    }

    private bool P1AxisReservationCurrent(SimWorld world,P1SupportEntry entry)
        =>entry.AxisRecipients.All(r=>r.IsCurrent)&&!P1AxisConflicts(world,entry,true);

    private float p1AxisObservedWorld=float.NaN;
    private void ObserveP1AxisCoverage(SimWorld world,float now)
    {
        if(p1AxisObservedWorld==world.Events.Elapsed)return;
        p1AxisObservedWorld=world.Events.Elapsed;
        foreach(var entry in p1SupportEntries.Where(e=>e.Step.Axis!=P1AxisKind.Support&&e.SubmittedAt!=null))
        {
            if(entry.Owner is not {IsCurrent:true} owner||entry.State is P1SupportState.Missed or P1SupportState.Skipped||
                entry.AxisRecipients.Any(r=>!r.IsCurrent))
            {entry.AxisCoverage="RetiredLifeOrInput";entry.AxisCoveredRecipients=0;continue;}
            var count=0;
            foreach(var recipient in entry.AxisRecipients)
            {
                var status=recipient.Actor.FindStatus(entry.Step.ExpectedStatus,owner.Actor.GameObjectId);
                var valid=status is {IsActive:true,Hidden:false,RemainingTime:>0}&&
                    recipient.Proxy is ICombatStatusReadback read&&read.ReadCombatStatuses() is{} rows&&
                    rows.Count(r=>r.StatusId==entry.Step.ExpectedStatus&&r.SourceEntityId==owner.EntityId&&
                        r.Param==status.Stacks&&r.RemainingTime>0)==1;
                if(!valid)continue;
                if(entry.AxisStatusLeases.TryGetValue(recipient.Actor,out var lease))
                {
                    if(!ReferenceEquals(lease.Status,status)||lease.Revision!=status!.Revision)continue;
                }
                else entry.AxisStatusLeases.Add(recipient.Actor,(status!,status!.Revision));
                count++;
            }
            entry.AxisCoveredRecipients=count;
            if(count==entry.AxisRecipients.Length&&count>0)
            {
                entry.AxisCoverage=count==entry.AxisRosterCount?"CompleteOriginalRecipients":"PartialLivingRoster";
                entry.AxisCoverageAt??=now;
            }
            else entry.AxisCoverage=entry.AxisCoverageAt!=null?"CoverageEndedOrReplaced":
                now>entry.SubmittedAt+2.5f?"OriginalRecipientsMissing":"AwaitingOriginalEffect";
        }
    }
}
