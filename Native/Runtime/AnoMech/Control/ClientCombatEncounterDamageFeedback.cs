#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly Dictionary<CombatJobModelBridge, double> incomingModelWorldTimes = [];
    private bool processingEncounterDamage;

    internal void ReceiveRoomHit(CombatConfirmedIncomingDamage hit)
    {
        if (RoomCombatPeer && incomingFeedbackFailure == null && playerModel is { Faulted: false } model &&
            model.HasIncomingReaction(hit.Target)) ProcessIncomingFeedback(model, hit);
    }

    private void ObserveEncounterDamage(IReadOnlyList<EnemyDamageConfirmation> confirmations)
    {
        if (!DragonsongFight && LocalEncounter90 == null || incomingFeedbackFailure != null || incomingFeedbackTransport is not { Ready: true } current ||
            !ReferenceEquals(current, transport)) return;
        if (processingEncounterDamage)
        {
            incomingFeedbackFailure = "Encounter damage feedback re-entered before its original confirmation batch finished.";
            return;
        }
        processingEncounterDamage = true;
        try
        {
            // Confirm every recipient before a triggered party heal can change another recipient's HP.
            foreach (var confirmation in confirmations)
            {
                if (!current.ConfirmEncounterDamage(confirmation)) continue;
                if (confirmation.Target.Actor == game.Player && !confirmation.Protected &&
                    confirmation.BeforeMitigation is { } raw && confirmation.ShieldAbsorbed is { } shield)
                    DiagnosticLog.Debug($"[EncounterHit] action={confirmation.ActionId} raw={raw} " +
                        $"afterMitigation={(ulong)confirmation.NominalHealthDamage + shield} shield={shield} " +
                        $"hp={confirmation.HealthBefore}->{confirmation.HealthAfter}");
                if (LocalEncounter90?.HealthCapOnHit(confirmation.ActionId) is { } cap)
                    current.ApplyEncounterHealthCap(confirmation, cap);
            }
            TickSelectedIncomingFeedback();
            TickIncomingFeedback();
        }
        catch (Exception error) { incomingFeedbackFailure = error.Message; }
        finally { processingEncounterDamage = false; }
    }

    private void AdvanceEncounterIncomingOwner(CombatJobModelBridge model, double worldTime)
    {
        if ((!PlayerDragonsong && LocalEncounter90 == null) || !double.IsFinite(worldTime) || worldTime > game.World.Events.Elapsed)
            throw new InvalidOperationException("Encounter feedback requires its original current world event time.");
        if (ReferenceEquals(model, playerModel))
        {
            var last = playerModelClock?.Current ?? ModelWorldTime(model);
            if (worldTime - last > 30 && CatchUpPeerClock(last, worldTime, synchronize: playerModelClock != null)) return;
            if (playerModelClock != null)
            {
                playerModelClock.AdvanceTo(worldTime, PlayerAdvance);
                return;
            }
        }
        var previous = incomingModelWorldTimes.TryGetValue(model, out var retained) ? retained : previousModelTime;
        var elapsed = worldTime - previous;
        if (elapsed < 0 || elapsed > 30)
            throw new InvalidOperationException("Encounter feedback cannot rewind or invent elapsed source time.");
        incomingModelWorldTimes[model] = worldTime;
        partyController?.CancelUnavailable(game.World);
        foreach (var (actor, candidate) in liveJobModels)
        {
            if (!ReferenceEquals(candidate, model)) continue;
            if (elapsed > 0) AdvanceNpcClock(actor, model, elapsed);
            SynchronizeNpcModelMana(actor, model);
            return;
        }
        if (elapsed > 0) model.Advance(elapsed,
            !(ReferenceEquals(model, playerModel) && playerModelActor?.ResurrectionActionLocked == true) &&
            !AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World));
    }

    private static void SynchronizeNpcModelMana(SimPartyNpc actor, CombatJobModelBridge model)
    {
        if (actor.Dead || actor.Proxy is not { } proxy) return;
        var mana = checked((uint)model.Resource("MANA"));
        if (proxy.Mana < mana) actor.RestoreMana(mana - proxy.Mana);
        else if (proxy.Mana > mana) actor.TrySpendMana(proxy.Mana - mana);
    }
}
