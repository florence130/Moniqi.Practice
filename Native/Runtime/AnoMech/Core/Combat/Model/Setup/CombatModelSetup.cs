#nullable enable
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

internal readonly record struct CombatModelHost(
    Func<object, JsonElement> Dispatch,
    ICombatResolutionTransport Transport,
    Func<uint, CombatJobActionMetadata?> Metadata,
    Action<CombatResolutionResult> Completed,
    Func<long>? Revision = null);

internal enum CombatSeatBinding
{
    Automatic, PreparedNpc, LocalPlayer, RemotePlayer
}

// Identity and captured inputs belong to one actor. A prepared NPC receives its
// world hooks only after the host has claimed that actor for this run.
internal sealed record CombatModelSource(string Id, string Job, CombatActorToken Actor,
    CombatNumericProfile Numeric, DirectFormula Formula)
{
    internal CombatSeatBinding Binding { get; init; }
    internal object? Stats { get; init; }
    internal CombatJobNativeData? Native { get; init; }
    internal CombatAutoAttackProfile? Weapon { get; init; }
    internal CombatMnk100Context? Monk { get; init; }
    internal CombatHitSettlementContext? Settlement { get; init; }

    internal static CombatSeatBinding ResolveBinding(bool local, bool remote, bool prepareNpc)
    {
        if (prepareNpc && (local || remote))
            throw new InvalidOperationException("Only unclaimed NPCs may defer source binding.");
        if (prepareNpc) return CombatSeatBinding.PreparedNpc;
        if (local) return CombatSeatBinding.LocalPlayer;
        return remote ? CombatSeatBinding.RemotePlayer : CombatSeatBinding.Automatic;
    }

    internal static object Attributes(CombatHitAttributes value, int? piety = null) => piety is { } healing
        ? new
        {
            skillSpeed = value.SkillSpeed,
            spellSpeed = value.SpellSpeed,
            determination = value.Determination,
            criticalHit = value.CriticalHit,
            directHit = value.DirectHit,
            piety = healing
        }
        : new
        {
            skillSpeed = value.SkillSpeed,
            spellSpeed = value.SpellSpeed,
            determination = value.Determination,
            criticalHit = value.CriticalHit,
            directHit = value.DirectHit
        };

    internal static CombatHitAttributes HitAttributes(CombatStatsSnapshot stats) =>
        new(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);

    internal object? EffectiveStats()
    {
        if (Monk == null)
            return Stats;
        if (Job != "MNK" || Monk.Stats.EntityId != Actor.EntityId || Formula != DirectFormula.PhysicalDamage ||
            !CombatMnk100Profile.Matches(Monk, Numeric) || Weapon != null && Weapon != Monk.AutoAttack)
            throw new InvalidOperationException("Owned MNK100 requires its independently built actual-stat context.");
        return Attributes(HitAttributes(Monk.Stats));
    }
}

// Each versioned contract is opt-in. Neither a zone name nor a phase grants a job feature.
internal sealed record CombatModelProfiles
{
    internal string? AutoApplication { get; init; }
    internal string? EnemyMitigation { get; init; }
    internal string? Resistance { get; init; }
    internal string? TargetEffects { get; init; }
    internal double? WorldOrigin { get; init; }
    internal string? PartyDefense { get; init; }
    internal string? TankStatus { get; init; }
    internal string? HealerSupport { get; init; }
    internal string? LeyLines { get; init; }
    internal string? Shake { get; init; }
    internal string? PetBarrier { get; init; }
    internal bool SelectedJob90 { get; init; }
    internal string? Sheltron { get; init; }
    internal string? Bard { get; init; }
    internal string? Rotation { get; init; }

    internal static string? AutoFor(int level) => level switch
    {
        80 => CombatJobModelBridge.AutoApplication80,
        90 => CombatJobModelBridge.AutoApplication90,
        100 => CombatJobModelBridge.AutoApplication100,
        _ => null
    };
}
