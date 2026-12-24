#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// A practice adjustment to the rolled amount. Never change potency, hit
// flags, random streams, target eligibility or the number of applications.
internal readonly record struct CombatAiBonus(int DamagePercent, int HealingPercent)
{
    internal uint Damage(uint amount) => Scale(amount, DamagePercent);
    internal uint Healing(uint amount) => Scale(amount, HealingPercent);

    private static uint Scale(uint amount, int percent)
    {
        if (percent == 0 || amount == 0) return amount;
        var value = (ulong)amount * (uint)(100 + percent) / 100;
        if (value > 0xFFFFFF) throw new InvalidOperationException("AI bonus exceeds the native effect amount.");
        return (uint)value;
    }

    internal CombatHitResult Apply(CombatHitResult hit, bool healing = false)
    {
        var (amount, steps) = Apply(hit.Amount, healing, hit.Steps);
        return ReferenceEquals(steps, hit.Steps) ? hit : hit with { Amount = amount, Steps = steps! };
    }

    // A source-normalized event (e.g. Consolation) has no CombatHitResult.
    // Keep its original formula classification while recording the same adjustment.
    internal (uint Amount, IReadOnlyDictionary<string, decimal>? Steps) Apply(uint amount, bool healing,
        IReadOnlyDictionary<string, decimal>? original = null)
    {
        var percent = healing ? HealingPercent : DamagePercent;
        if (percent == 0 || amount == 0) return (amount, original);
        var adjusted = Scale(amount, percent);
        var steps = original == null ? new Dictionary<string, decimal>() : new Dictionary<string, decimal>(original);
        steps["beforeAiBonus"] = amount;
        steps["finalAmount"] = adjusted;
        steps[healing ? "aiHealingBonusPercent" : "aiDamageBonusPercent"] = percent;
        return (adjusted, steps);
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    // Only owned party encounters opt in. Movement automation alone is
    // insufficient evidence that the player's combat actions are delegated.
    internal Func<bool>? PlayerDelegated { get; set; }

    internal CombatAiBonus AiBonusFor(CombatActorToken token)
    {
        if (PlayerDelegated == null || Plugin.Game is not { } game || !ReferenceEquals(game.World, world) ||
            CurrentProxyBinding(token)?.Actor is not { } actor) return default;
        if (actor is SimPlayer)
        {
            if (!ReferenceEquals(actor, world.Party.Player) || !PlayerDelegated()) return default;
        }
        else if (actor is not SimPartyNpc { AiEnabled: true }) return default;

        // The owning world selects the settings even while the lobby is joining or winding down.
        if (game.Mode == SessionMode.Local)
            return Plugin.Config is { } local ? new(local.AiDamageBonusPercent, local.AiHealingBonusPercent) : default;

        // Only the settling client scales a hit. Replayed peer results already carry the final amount.
        return game.Mode is SessionMode.Host or SessionMode.Peer && Plugin.Multiplayer is { InSession: true } room &&
            room.Session.AiBonuses is { } shared && world.Party.IsBotDriven(actor) && !room.RemoteCombatSeat(actor)
            ? new(shared.damagePercent, shared.healingPercent) : default;
    }
}

public sealed partial class CombatJobModelBridge
{
    private CombatAiBonus CurrentAiBonus => transport is OwnedWorldCombatTransport owned
        ? owned.AiBonusFor(source) : default;

    // Delayed effects retain the original press across takeover and slider changes.
    // Autonomous swings and pet actions without a button use their current owner.
    internal CombatAiBonus BonusForInput(string? origin) =>
        origin != null && sequences.TryGetValue(origin, out var input) ? input.Bonus : CurrentAiBonus;
}
