using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.EnemyActions;

// A duty's numbers, set on SimWorld.Numbers for its phase. A hit the table knows takes real HP: its
// unmitigated amount, varied, through the target's mitigation and shields. A hit it does not know
// stays a pass/fail check that shows a fixed number. An enemy it knows spawns with its max HP.
public interface IDutyNumbers
{
    bool ConfirmsIncomingDamage => false;
    bool OwnsHealingStatusExpiry => false;
    bool TracksLethalDamageForLimitBreak => false;
    // Additional living ally supplied by this phase. The action still owns its range check.
    SimCharacter? LimitBreakAlly => null;
    uint? MeleeLimitBreakDamage(SimCharacter user, SimEnemy target, uint actionId) => null;
    // Duty penalties on an admitted job hit, before its effect and HP delta are published.
    uint PartyDamageDivisor(SimCharacter source, SimEnemy target, uint actionId) => 1;
    bool ResolvesProtectionAtImpact(uint actionId) => false;
    // Null when the action has no number.
    IncomingHit? Hit(EnemyAction action, SimCharacter caster);
    // An assignment can include simultaneous collateral hits. This is only
    // a forecast. Each actual effect still settles its own hit once.
    IncomingHit? AssignedDamage(EnemyAction action, SimCharacter caster) => Hit(action, caster);

    // Null for an enemy without one: it keeps its spawn config's HP.
    uint? MaxHealth(uint bnpcBaseId) => null;

    // `target` has just taken an enemy hit and lived (a heal that waits on its holder's HP).
    void Damaged(SimCharacter target) { }
    // A mechanic can consume a one-use lethal-hit status after job and shield protection.
    bool ConsumeLethalProtection(SimCharacter target) => false;

    // What `target`'s hits are multiplied by before its mitigation: 1 keeps the logged amounts.
    float HpScale(SimCharacter target) => 1f;
    float? PartyDamageReduction(ushort status) => null;

    // HP the enemy keeps whatever it is dealt; 0, it dies when emptied. A duty whose phases end on
    // their own clock rather than on the boss's HP holds its bosses at 1.
    uint HealthFloor(uint bnpcBaseId) => 0;

    // The human player's own action, as the scenario gets it (a Provoke moves enmity).
    void OnPlayerAction(PlayerAction action, SimWorld world) { }
    // A remote member keeps its own identity when a phase observes enmity or protection.
    void OnMemberAction(SimCharacter caster, PlayerAction action, SimWorld world) { }

    // An enemy action starting, `resolvesIn` seconds before it resolves (a duty's party presses its
    // cooldowns on it).
    void ActionStarted(EnemyAction action, SimCharacter caster, float resolvesIn, SimWorld world) { }

    // The debuffs on the enemy side that count against `caster`'s hit: its own, and any the duty
    // keeps for the enemies it fights (a boss's Reprisal against its helpers' hits).
    IEnumerable<ushort> EnemyDebuffs(SimCharacter caster) => caster.ActiveStatusSnapshot.Select(s => s.StatusId);
}

// What one target takes from one hit before mitigation, and the HP a retail party member in its
// place lost to it after the party's mitigation and shields; the logs give both per target. The
// logged unmitigated amount keeps the target's defence, so a tank's is its own. TankDirect: the
// tank's amount is a hit aimed at the tank (an auto-attack, a buster, a tether, the front of a dive),
// which the logged tanks took through their own cooldowns, not the party's. RetailThrough: what the
// percentage mitigation on a retail member and on the enemy let through of it (1 where unknown),
// already in the HP lost.
public readonly record struct IncomingHit(uint Tank, uint Other, uint TankLost, uint OtherLost, bool TankDirect = false, float RetailThrough = 1f)
{
    // Optional number of recipients represented by the per-target log sample.
    public int ReferenceRecipients { get; init; }
    // An encounter with pre-mitigation measurements can quote all three defense
    // groups directly. Legacy log samples keep their original loss/through path.
    public uint? CasterAndHealer { get; init; }
    public bool PiercesTankProtection { get; init; }
    public (ushort Status, float Multiplier)? AmplifiedBy { get; init; }
    internal float ShareScale(int actualRecipients) => ReferenceRecipients > 0 && actualRecipients > 0
        ? (float)ReferenceRecipients / actualRecipients : 1f;

    public uint For(SimCharacter target) => DamageCheck.IsTank(target) ? Tank :
        CasterAndHealer is { } magic && target.Proxy is { } proxy &&
        CombatJobCatalog.Find(proxy.ClassJob)?.Role is "caster" or "healer" ? magic : Other;
    public uint LostFor(SimCharacter target) => DamageCheck.IsTank(target) ? TankLost : OtherLost;

    internal float BeforeMitigation(SimCharacter target, float scale, float seconds = 0)
    {
        if (AmplifiedBy is { } vulnerability &&
            target.ActiveStatusSnapshot.Any(s => s.StatusId == vulnerability.Status && s.RemainingTime > seconds))
            scale *= vulnerability.Multiplier;
        return CasterAndHealer.HasValue || TankDirect && DamageCheck.IsTank(target)
            ? For(target) * scale
            : LostFor(target) * scale / MathF.Max(.05f, RetailThrough);
    }
}

public static class IncomingDamage
{
    // A helper can deliver its owner's hit without carrying the owner's status list.
    internal static float? Level100PartyReduction(ushort status) => status switch
    {
        1826 or 1934 or 1951 => CombatPartyMitigationRules.Embedded.ByStatus(status)!.ReductionAt(100) / 100f,
        1179 => CombatMnkEarthRules.Rule.ReductionPercent / 100f,
        1176 => .15f, // Recipient of Passage of Arms.
        _ => null
    };

    internal static bool IsOutgoingDebuff(ushort id) => id is 860 or 1193 or 1195 or 1203;

    // Retail's damage variance, both ways.
    public const float Variance = 0.05f;

    // Hallowed Ground and Superbolide take nothing; Holmgang and Living Dead (including Undead Rebirth)
    // keep the holder at 1 HP or more.
    private static readonly ushort[] Invulnerable = [82, 1836];
    private static readonly ushort[] Undying = [409, 810, 811, 3255];

    internal static bool HasSelfProtection(SimCharacter target) => HasSelfImmunity(target) || HasSelfFloor(target);
    internal static bool HasSelfImmunity(SimCharacter target) => Invulnerable.Any(id => target.FindStatus(id, target.GameObjectId) != null);
    internal static bool HasSelfFloor(SimCharacter target) => Undying.Any(id => target.FindStatus(id, target.GameObjectId) != null);
    internal static bool SelfProtectionLasts(SimCharacter target, float seconds) =>
        Invulnerable.Any(id => target.FindStatus(id, target.GameObjectId)?.RemainingTime > seconds) ||
        Undying.Any(id => target.FindStatus(id, target.GameObjectId)?.RemainingTime > seconds);
    internal static bool GivesHpFloor(ushort statusId) => Undying.Contains(statusId);

    // A planning estimate. Never roll combat RNG, spend a shield or assume a later cooldown.
    internal static float UpperEstimate(SimCharacter target, SimEnemy caster, IncomingHit hit, DamageKind kind,
        float seconds, IDutyNumbers numbers)
    {
        var active = target.ActiveStatusSnapshot.Where(s => s.RemainingTime > seconds).Select(s => s.StatusId).ToArray();
        if (!hit.PiercesTankProtection && active.Any(id => Invulnerable.Contains(id) || GivesHpFloor(id)) ||
            target.ResurrectionProtection is { IsActive: true } protection && protection.RemainingTime > seconds) return 0;
        var debuffs = caster.ActiveStatusSnapshot.Where(s => s.RemainingTime > seconds).Select(s => s.StatusId);
        var amount = GlobalDamageReduction.Adjust(target, hit, hit.BeforeMitigation(target, 1, seconds));
        return MathF.Round(Through(target, active.Concat(debuffs), amount * numbers.HpScale(target) * (1 + Variance), kind, false, numbers));
    }

    // HP the hit takes from `target`, varied. `enemyDebuffs`: the statuses on the enemy side that
    // count against it (IDutyNumbers.EnemyDebuffs).
    // - A tank-direct hit on a tank: the tank's unmitigated amount through its own statuses and the
    //   enemy's debuffs (Dismantle, Reprisal, Addle, Feint), then its shields.
    // - Any other hit, on a bot or the human player alike: what a retail member in its place lost,
    //   scaled by the percentage mitigation up now (on the target and the enemy) against what the
    //   retail party had up (RetailThrough), then less the target's shields. A raidwide taken with
    //   the retail plan up is the logged hit; one taken bare is that much bigger. The logged HP lost
    //   already has the retail party's shields in it; the shields the bots put up are the tanks'
    //   only, so counting them on top is a small overlap on tank hits.
    // Shields counted are spent (Mitigation.SpendShields: a shield is used up by the hit it is
    // counted against). Invulnerabilities hold whatever the path. `botDriven` can include a human
    // on autopilot. All party members share the same practice adjustment.
    public static uint Taken(SimCharacter target, IncomingHit hit, DamageKind kind, Rng rng, bool botDriven, IEnumerable<ushort>? enemyDebuffs = null,
        float scale = 1f, bool includeShields = true, IDutyNumbers? numbers = null, IReadOnlyCollection<ushort>? snapshot = null,
        bool deferHpFloor = false)
    {
        return Taken(target, hit, kind, rng, out _, enemyDebuffs, scale, includeShields, numbers, snapshot, deferHpFloor);
    }

    internal static uint Taken(SimCharacter target, IncomingHit hit, DamageKind kind, Rng rng,
        out uint beforePartyDefense, IEnumerable<ushort>? enemyDebuffs = null, float scale = 1f,
        bool includeShields = true, IDutyNumbers? numbers = null, IReadOnlyCollection<ushort>? snapshot = null,
        bool deferHpFloor = false)
        => Taken(target, hit, kind, rng, out beforePartyDefense, out _, enemyDebuffs, scale, includeShields,
            numbers, snapshot, deferHpFloor);

    internal static uint Taken(SimCharacter target, IncomingHit hit, DamageKind kind, Rng rng,
        out uint beforePartyDefense, out uint? beforeMitigation, IEnumerable<ushort>? enemyDebuffs = null, float scale = 1f,
        bool includeShields = true, IDutyNumbers? numbers = null, IReadOnlyCollection<ushort>? snapshot = null,
        bool deferHpFloor = false)
    {
        beforePartyDefense = 0;
        beforeMitigation = null;
        var variance = (1f + (rng.NextSingle() * 2f - 1f) * Variance) * scale;
        var statuses = target.ActiveStatusSnapshot.Select(s => s.StatusId).ToList();
        if (target.ResurrectionActionLocked || !hit.PiercesTankProtection && statuses.Any(id => Invulnerable.Contains(id))) return 0;
        var baseDamage = hit.BeforeMitigation(target, variance);
        // Use this roll, including shared damage and vulnerability. A legacy loss
        // sample cannot establish a pre-mitigation amount.
        if (hit.CasterAndHealer.HasValue) beforeMitigation = (uint)MathF.Round(MathF.Max(0, baseDamage));
        // Practice reduction cannot earn limit break gauge for a cooldown that was never used.
        baseDamage = GlobalDamageReduction.Adjust(target, hit, baseDamage);
        if (numbers?.TracksLethalDamageForLimitBreak == true && !statuses.Any(GivesHpFloor))
        {
            beforePartyDefense = (uint)MathF.Round(MathF.Max(0, Through(target, enemyDebuffs ?? [], baseDamage, kind, false, numbers)));
        }
        var all = snapshot ?? statuses.Concat(enemyDebuffs ?? []).ToArray();
        var taken = Through(target, all, baseDamage, kind, includeShields, numbers);
        var amount = (uint)MathF.Round(MathF.Max(0f, taken));
        // Confirmed hits spend exact shields before testing lethality against impact HP.
        if (!hit.PiercesTankProtection && !deferHpFloor && (includeShields || numbers?.ConfirmsIncomingDamage != true) && statuses.Any(GivesHpFloor)) amount = Math.Min(amount, target.Health > 1 ? target.Health - 1 : 0);
        return amount;
    }

    // `amount` through the percentage reductions in `statuses`, then whatever the target's shields
    // hold. Undying statuses are left to the caller.
    private static float Through(SimCharacter target, System.Collections.Generic.IEnumerable<ushort> statuses, float amount, DamageKind kind, bool includeShields, IDutyNumbers? numbers)
    {
        var shield = 0f;
        foreach (var id in statuses.Distinct())
        {
            if (Undying.Contains(id) || Invulnerable.Contains(id)) continue;
            var selectedReduction = numbers?.PartyDamageReduction(id);
            if (!Mitigation.ByStatusId.TryGetValue(id, out var m) && selectedReduction == null) continue;
            amount *= (1f - (selectedReduction ?? m.Damage)) * (1f - kind switch { DamageKind.Magic => m.Magic, DamageKind.Physical => m.Physical, _ => 0f });
            if (includeShields && target.FindStatus(id) != null) shield += (m.ShieldHp + m.ShieldPotency * Mitigation.ShieldHpPerPotency) * target.MaxHealth;
        }
        if (shield > 0f) Mitigation.SpendShields(target);
        return amount - shield;
    }
}
