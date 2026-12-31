#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // The source owns the grant, button replacement and consumption. Its Microcosmos
    // has no potency event. CN actions 25874/25875 specify 200 potency plus half of
    // each recipient's accumulated damage, capped at that recipient's maximum HP.
    private sealed record CosmosWindow(string Origin, double Start, double End, uint Release)
    {
        internal readonly Dictionary<CombatActorToken, ulong> Damage = [];
        internal readonly HashSet<Guid> Receipts = [];
    }

    private CosmosWindow? cosmos;

    private void ConfirmCosmos(string sequence)
    {
        var action = inputActions.GetValueOrDefault(sequence);
        if (action == "MICROCOSMOS")
        {
            FinishCosmos(nativeInputGlobals.GetValueOrDefault(sequence));
            return;
        }
        if (action != "MACROCOSMOS" || profile.Level < 90 ||
            NativeMetadata(25874) is not { EffectRange: > 0 } native ||
            !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return;
        var grant = snapshot.GetProperty("resources").EnumerateArray()
            .FirstOrDefault(r => r.GetProperty("key").ValueEquals("MACROCOSMOS"));
        if (grant.ValueKind != JsonValueKind.Object || !grant.TryGetProperty("remaining", out var timer) ||
            timer.ValueKind != JsonValueKind.Number || !timer.TryGetDouble(out var remaining) || remaining <= 0) return;
        var now = snapshot.GetProperty("time").GetDouble();
        cosmos = new(sequence, now, now + remaining, nativeInputGlobals.GetValueOrDefault(sequence));
        foreach (var token in inputParties[sequence].Append(source).Distinct())
            if (transport.TryRead(token, out var ally, out _) && ally is { Alive: true, Hostile: false } &&
                SameRecipientLife(sequence, token) && Vector3.Distance(caster.Position, ally.Position) <= native.EffectRange + ally.HitboxRadius)
                cosmos.Damage.Add(token, 0);
        friendlyEffects["MACROCOSMOS"] = cosmos.Damage.Keys.ToArray();
    }

    private bool ObserveCosmosDamage(CombatConfirmedIncomingDamage hit, double time)
    {
        if (cosmos is not { } window || !window.Damage.ContainsKey(hit.Target) ||
            hit.Protected || hit.HealthDamage == 0 || hit.ReceiptId == Guid.Empty ||
            hit.ExecutionId == Guid.Empty || hit.GlobalSequence == 0 || hit.Source.WorldId != source.WorldId ||
            hit.Source.Generation != source.Generation || !double.IsFinite(time) || time < window.Start || time >= window.End ||
            !SameRecipientLife(window.Origin, hit.Target) || !window.Receipts.Add(hit.ReceiptId)) return false;
        if (hit.HealthAfter == 0) window.Damage.Remove(hit.Target);
        else window.Damage[hit.Target] += hit.HealthDamage;
        return true;
    }

    private void ClearCosmos()
    {
        cosmos = null;
        friendlyEffects.Remove("MACROCOSMOS");
    }

    private void FinishCosmos(uint detonationRelease = 0)
    {
        if (cosmos is not { } window) return;
        ClearCosmos();
        var release = detonationRelease != 0 ? detonationRelease : window.Release;
        if (release == 0) return;
        if (transport is not ICombatPeriodicTransport presentation || !IsInputCurrent(window.Origin) ||
            !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return;
        var heal = CombatSourceHealingCalculator.Calculate(200, CurrentNumericProfile());
        if (!heal.Supported) throw new InvalidOperationException(heal.Reason);
        var baseline = BonusForInput(window.Origin).Healing(heal.Baseline);
        foreach (var (token, damage) in window.Damage)
        {
            if (!SameRecipientLife(window.Origin, token) || !transport.TryRead(token, out var ally, out _) ||
                ally is not { Alive: true, Hostile: false }) continue;
            var amount = (uint)Math.Min(ally.MaxHealth, baseline + damage / 2);
            ApplyRecoveryAmount(ally, amount, presentation, "cn-microcosmos-reference",
                "Microcosmos restored health from confirmed damage during Macrocosmos.", 25875, parentSequence: release);
        }
    }
}
