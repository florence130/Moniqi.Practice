#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public static class CombatBlockedDamage
{
    public static IReadOnlyList<ActionEffectEntry> Effects(CombatDamageAdmissionQuote quote, bool combo = false, bool marker = true)
    {
        var effects = new List<ActionEffectEntry>();
        if (quote.Decision.State == CombatDamageAdmissionState.Denied) effects.Add(ActionEffectEntry.Invulnerable());
        if (marker) effects.Add(ActionEffectEntry.ActionMarker(quote.ActionId, combo));
        return effects;
    }
    public static CombatResolutionResult Respond(ICombatResolutionTransport transport, CombatDamageAdmissionQuote quote,
        Guid execution, ushort sourceSequence = 0, bool combo = false)
    {
        if (quote.Decision.State == CombatDamageAdmissionState.Allowed) throw new ArgumentException("This response requires blocked damage.");
        uint sequence = 0;bool issued = false;
        try
        {
            if (!CombatDamageAdmission.Current(transport, quote) || !transport.TryRead(quote.Source, out var source, out _) || source is not { Alive: true } ||
                !transport.TryRead(quote.Target, out var target, out _) || target is not { Alive: true })
                return Result("stale", "Blocked input ownership changed before acknowledgement.");
            var id = new GameObjectId { Id = quote.Target.GameObjectId };
            issued=true;
            sequence = transport.Emit(quote.Source, new(quote.ActionId, ActionType.Action, 0, checked((ushort)quote.ActionId), 0, 0,
                source.Rotation, source.Position, AnimationTarget: id, Targets: [new(id, Effects(quote, combo))], SourceSequence: sourceSequence));
            if (sequence == 0) {issued=false;return Result("failed", "Blocked input emitted no acknowledgement.");}
            if(!CombatDamageAdmission.Current(transport,quote)||!transport.TryRead(quote.Target,out var pending,out _)||pending?.Health!=target.Health)
                return Result("partial","Blocked input ownership or HP changed after emission; no confirmation replay.");
            transport.Confirm(quote.Target, sequence, 0, target.Health);
            if (!transport.TryRead(quote.Target, out var after, out _) || after?.Health != target.Health)
                return Result("partial", "Blocked acknowledgement did not preserve owned HP.");
            return Result(quote.Decision.State == CombatDamageAdmissionState.Denied ? "denied" : "unsupported", quote.Decision.Reason,
                target.Health, target.Health);
        }
        catch (Exception error) { return Result(issued ? "partial" : "failed", "Blocked input stopped without replay: " + error.Message); }
        CombatResolutionResult Result(string state, string reason, uint before = 0, uint after = 0) => new(execution, state, reason,
            HealthBefore: before, HealthAfter: after, GlobalSequence: sequence, ResponseEmissionStarted: issued,
            FormulaRevision: "damage-admission-v1", Calibration: "native-immunity-encoding-reference", ActionId: quote.ActionId,
            SourceEntityId: quote.Source.EntityId, TargetEntityId: quote.Target.EntityId);
    }
}
