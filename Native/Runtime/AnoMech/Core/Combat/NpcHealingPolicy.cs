using System;
using System.Collections.Generic;
using System.Linq;
namespace AnoMech.Core.Combat;

public enum NpcHealingKind { None, Direct, Periodic }
public sealed record NpcHealingOptions(decimal EmergencyHealthFraction, uint MinimumMissingHealth);
public sealed record NpcHealingTarget<TToken>(TToken Token, uint Health, uint MaxHealth, bool Alive,
    bool PartyMember, bool Owned, bool RegenNeedsRefresh) where TToken : class;
public sealed record NpcHealingDecision<TToken>(NpcHealingKind Kind, uint ActionId, TToken? Target, string Reason) where TToken : class;
public sealed record NpcHealingAction(uint ActionId, uint JobId, int Potency, int BaseCastMilliseconds, int BaseRecastMilliseconds,
    int Range, int CooldownGroup, int PrimaryCostType, int PrimaryCostValue, uint ProcStatus, CombatSource Source);

/// <summary>Configurable practice triage, not a claim about retail healer AI or an authorization to bypass action admission.</summary>
public static class NpcHealingPolicy
{
    // Practice decisions only. Shields, periodic effects and manual inputs have their own admission.
    internal static bool BasicCure(uint action) => action is 120 or 135 or 190;

    internal static bool NeedsCure(uint health, uint maximum, bool alreadyCasting) =>
        health > 0 && maximum > 0 && health * 100L <= maximum * (alreadyCasting ? 45L : 90L);

    public const string Evidence = "Sources/Combat/cn-player-actions.raw.json";
    public static readonly NpcHealingAction CureII = new(135, 24, 800, 2000, 2500, 30, 58, 3, 10, 2,
        new("2026.10.06.0000.0000", "ActionTransient", 135, "Description/job24 level90 branch; " + Evidence, "恢复目标的体力　<colortype(504)><edgecolortype(505)>恢复力：<edgecolortype(0)><colortype(0)><if([gnum68==24],<if([gnum72>=85],800,700)>,700)>"));
    public static readonly NpcHealingAction Physick = new(190, 28, 450, 1500, 2500, 30, 58, 3, 4, 0,
        new("2026.10.06.0000.0000", "ActionTransient", 190, "Description/job28 level90 branch; " + Evidence, "恢复目标的体力　<colortype(504)><edgecolortype(505)>恢复力：<edgecolortype(0)><colortype(0)><if([gnum68==28],<if([gnum72>=85],450,400)>,400)>"));
    public static bool TryGetDirectAction(uint jobId, int level, out NpcHealingAction? action)
    {
        action = level == 90 ? jobId switch { 24 => CureII, 28 => Physick, _ => null } : null;
        return action != null;
    }

    public static bool TryGet(uint jobId, int level, out NpcHealingAction? action) => TryGetDirectAction(jobId, level, out action);
    public static bool IsReviewed(NpcHealingAction action) => action == CureII || action == Physick;

    public static NpcHealingDecision<TToken> Select<TToken>(uint jobId, int level, bool sourceIsOwnedNpc,
        IEnumerable<NpcHealingTarget<TToken>> targets, NpcHealingOptions options) where TToken : class
    {
        NpcHealingDecision<TToken> None(string reason) => new(NpcHealingKind.None, 0, null, reason);
        if (!sourceIsOwnedNpc) return None("Only an explicitly owned NPC source may use automatic healing policy.");
        if (!TryGetDirectAction(jobId, level, out var direct)) return None("Only source-reviewed level90 WHM and SCH are supported.");
        if (options.EmergencyHealthFraction is <= 0 or >= 1 || options.MinimumMissingHealth == 0)
            return None("Practice thresholds must be explicit: emergency fraction between zero and one, minimum missing HP positive.");
        var injured = targets.Where(t => t.Token != null && t.Owned && t.PartyMember && t.Alive && t.Health > 0 &&
                t.MaxHealth > 0 && t.Health < t.MaxHealth && t.MaxHealth - t.Health >= options.MinimumMissingHealth)
            .OrderBy(t => (decimal)t.Health / t.MaxHealth).ThenByDescending(t => t.MaxHealth - t.Health).ToArray();
        if (injured.Length == 0) return None("No eligible owned living party member has a real HP deficit.");
        var urgent = injured.FirstOrDefault(t => (decimal)t.Health / t.MaxHealth <= options.EmergencyHealthFraction);
        if (urgent != null || jobId == 28)
            return new(NpcHealingKind.Direct, direct!.ActionId, (urgent ?? injured[0]).Token,
                "Practice triage recommends direct healing; cast, cooldown, MP, range, LOS and complete modifier context still require shared admission.");
        var regen = injured.FirstOrDefault(t => t.RegenNeedsRefresh);
        return regen == null ? new(NpcHealingKind.Direct, direct!.ActionId, injured[0].Token, "Existing Regen has not resolved a real HP deficit; recommend direct healing without refreshing it.")
            : new(NpcHealingKind.Periodic, 137, regen.Token,
                "Practice triage recommends source-aware Regen refresh; shared admission must validate actual periodic state, MP, range, LOS and modifiers.");
    }
}
