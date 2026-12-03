#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public sealed record CombatRoutedPartyAction(CombatJobConfirmedAction Action,CombatJobPartyResourceGrant Grant,
    double InputConfirmTime,double ApplicationTime);

public sealed class CombatPartyResourceRouter
{
    private sealed record Window(CombatJobPartyResourceGrant Grant,double Start,double End);
    private sealed record Queued(CombatJobConfirmedAction Action,double Confirm,double Application);
    private readonly Dictionary<(CombatActorToken Source,long Revision),Window> windows=[];
    private readonly Dictionary<Guid,CombatJobConfirmedAction> receipts=[];
    private readonly Queue<Queued> pending=[];
    public int RetainedWindows=>windows.Count;
    public int Pending=>pending.Count;
    public void Observe(CombatJobPartyResourceGrant grant,double worldNow,IReadOnlyList<CombatActorToken> recipients)
    {
        if(!double.IsFinite(worldNow)||!double.IsFinite(grant.SourceClock)||!double.IsFinite(grant.Start)||
            !double.IsFinite(grant.End)||grant.End<=grant.Start||grant.Revision<=0||recipients.Count>8||
            recipients.Distinct().Count()!=recipients.Count||recipients.Any(t=>!grant.Recipients.Contains(t)||
                t.WorldId!=grant.Source.WorldId||t.Generation!=grant.Source.Generation))
            throw new InvalidOperationException("A party resource window requires a finite source clock and frozen owned recipients.");
        var key=(grant.Source,grant.Revision);
        if(windows.TryGetValue(key,out var prior))
        {
            if(prior.Grant.Sequence!=grant.Sequence||prior.Grant.Resource!=grant.Resource||prior.Grant.ActionId!=grant.ActionId||
                prior.Grant.Start!=grant.Start||prior.Grant.End!=grant.End)
                throw new InvalidOperationException("A confirmed party resource window changed its frozen identity.");
            return;
        }
        if(windows.Count>=8192)throw new InvalidOperationException("Party resource window retention reached capacity.");
        var offset=worldNow-grant.SourceClock;
        windows.Add(key,new(grant with{Recipients=recipients.ToArray()},grant.Start+offset,grant.End+offset));
    }
    public void Deliver(double now, IReadOnlyList<CombatJobModelBridge> models, OwnedWorldCombatTransport transport,
        Func<CombatJobModelBridge, uint, CombatJobActionMetadata?> metadata, Action<CombatJobModelBridge>? onObserved = null)
    {
        var available = new HashSet<(CombatActorToken Source, long Revision)>();
        foreach (var model in models)
        {
            foreach (var grant in model.ConfirmedPartyResourceGrants())
            {
                available.Add((grant.Source, grant.Revision));
                CombatActorToken[] actual;
                if (grant.Resource == "ESPRIT_PARTNER")
                    actual = grant.Recipients.Where(t => t == model.DancePartner && transport.TryRead(t, out var actor, out _) &&
                        actor is { Alive: true, PartyMember: true, Hostile: false }).ToArray();
                else
                {
                    if (metadata(model, grant.ActionId) is not { } row || OwnedWorldCombatTransport.PartyEffectRadius(grant.ActionId, row) is not { } radius ||
                        !transport.TryRead(grant.Source, out var caster, out _) || caster == null) continue;
                    actual = grant.Recipients.Where(t => transport.TryRead(t, out var actor, out _) && actor is { Alive: true, PartyMember: true, Hostile: false } &&
                        Vector3.Distance(caster.Position, actor.Position) <= radius + caster.HitboxRadius + actor.HitboxRadius).ToArray();
                }
                Observe(grant, now, actual);
            }
        }
        if (Pending == 0) return;
        var receivers = models.ToDictionary(m => m.SourceActor);
        var clocks = models.ToDictionary(m => m.SourceActor, m => m.Snapshot.GetProperty("time").GetDouble());
        var observed = new HashSet<(Guid Receipt, CombatActorToken Receiver)>();
        foreach (var routed in Drain(now, clocks))
        {
            var key = (routed.Action.ReceiptId, routed.Grant.Source);
            if (observed.Contains(key) || !available.Contains((routed.Grant.Source, routed.Grant.Revision)) ||
                !receivers.TryGetValue(routed.Grant.Source, out var model)) continue;
            if (model.ObservePartyAction(routed.Action, routed.Grant, routed.InputConfirmTime, routed.ApplicationTime))
            {
                observed.Add(key);
                onObserved?.Invoke(model);
            }
        }
    }
    public void Enqueue(CombatJobConfirmedAction action,double worldNow)
    {
        if(action.ReceiptId==Guid.Empty||action.GlobalSequence==0||!double.IsFinite(worldNow)||
            !double.IsFinite(action.SourceClock)||!double.IsFinite(action.InputConfirmTime)||!double.IsFinite(action.ApplicationTime))
            throw new InvalidOperationException("A party action requires a positive native receipt and finite source times.");
        if(receipts.TryGetValue(action.ReceiptId,out var retained))
        {
            if(retained!=action)throw new InvalidOperationException("A confirmed party action changed its frozen payload.");
            return;
        }
        if(receipts.Count>=16384||pending.Count>=8192)throw new InvalidOperationException("Party action retention reached capacity.");
        receipts.Add(action.ReceiptId,action);
        var offset=worldNow-action.SourceClock;
        pending.Enqueue(new(action,action.InputConfirmTime+offset,action.ApplicationTime+offset));
    }
    public IReadOnlyList<CombatRoutedPartyAction> Drain(double worldNow,IReadOnlyDictionary<CombatActorToken,double> modelClocks)
    {
        if(!double.IsFinite(worldNow)||modelClocks.Values.Any(t=>!double.IsFinite(t)))throw new InvalidOperationException("Finite receiver clocks are required.");
        var result=new List<CombatRoutedPartyAction>();
        while(pending.TryDequeue(out var queued))
            foreach(var window in windows.Values.Where(w=>w.Grant.Recipients.Contains(queued.Action.Caster)&&
                (queued.Confirm>=w.Start&&queued.Confirm<w.End||queued.Application>=w.Start&&queued.Application<w.End))
                .OrderBy(w=>w.Grant.Resource=="ESPRIT_TECHNICAL"?0:w.Grant.Resource=="ESPRIT_PARTNER"?1:2))
            {
                var grant=window.Grant;
                if(!modelClocks.TryGetValue(grant.Source,out var clock)||queued.Action.Caster.WorldId!=grant.Source.WorldId||
                    queued.Action.Caster.Generation!=grant.Source.Generation)continue;
                var offset=worldNow-clock;
                result.Add(new(queued.Action,grant,queued.Confirm-offset,queued.Application-offset));
            }
        return result;
    }
}
