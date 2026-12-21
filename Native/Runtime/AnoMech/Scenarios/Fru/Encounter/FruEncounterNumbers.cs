using AnoMech.Core.Game.Party;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Both columns are before player mitigation and shields. Sharing and vulnerability failures are
// evaluated by the attack. IncomingDamage samples variance and applies current defensive effects.
internal sealed class FruEncounterNumbers(SimWorld? world = null) : IDutyNumbers
{
    private readonly HashSet<SimEnemy> blizzardShields = [];
    internal bool MarkBlizzardShield(SimEnemy target) => blizzardShields.Add(target);
    internal bool BlizzardShielded(SimEnemy target) => blizzardShields.Contains(target);
    internal void ClearBlizzardShields() => blizzardShields.Clear();

    public uint PartyDamageDivisor(SimCharacter source, SimEnemy target, uint actionId)
    {
        if (world == null || actionId == 40121 || AnoMech.Core.UserActions.LimitBreakHandler.IsDamageLimitBreak(actionId))
            return 1;
        if (source is SimEnemy { SpawnConfig.PetOwnership: { } pet })
            source = world.Party.AllMembers().FirstOrDefault(m => m.Proxy?.EntityId == pet.OwnerEntityId) ?? source;
        if (source is not ISimPartyMember seat || world.Party.Get(seat.Role) != source) return 1;
        // One Mark of Mortality and the intermission crystal shield each reduce damage by 90%.
        return (source.HasStatus(FruMortalityStack.Mark) ? 10u : 1u) * (BlizzardShielded(target) ? 10u : 1u);
    }

    // Fixed i735 group, report 6MaK/6. Both Chimatsuri damage packets retain their
    // original pre-overkill value; the live target supplies its own remaining HP.
    public uint? MeleeLimitBreakDamage(SimCharacter user, SimEnemy target, uint actionId) =>
        world != null && user is ISimPartyMember member && world.Party.Get(member.Role) == user && world.Children.Contains(target) &&
        AnoMech.Core.UserActions.LimitBreakHandler.IsMeleeThree(actionId) && user.Proxy is { } proxy &&
        AnoMech.Core.UserActions.LimitBreakHandler.ActionId(proxy.ClassJob, 3) == actionId && target.Targetable && target.IsAlive()
            ? (EdenActor)target.BNpcBaseId switch { EdenActor.Oracle => 1_093_122u, EdenActor.Pandora => 1_090_421u, _ => null }
            : null;

    private ActionActorSnapshot? fatebreaker;
    private DamageEventContext? openingContext;

    internal void BindFatebreaker(SimEnemy boss)
    {
        fatebreaker = ActionActorSnapshot.Capture(boss);
        openingContext = world?.DamageContext;
    }

    private SimEnemy? raidwideHelper, raidwideOwner;
    private DamageEventContext? raidwideContext;

    internal void BindRaidwideOwner(SimEnemy helper, SimEnemy owner)
    {
        raidwideHelper = helper;
        raidwideOwner = owner;
        raidwideContext = world?.DamageContext;
    }

    public IEnumerable<ushort> EnemyDebuffs(SimCharacter caster)
    {
        var own = caster.ActiveStatusSnapshot.Select(s => s.StatusId);
        if (world != null && world.DamageContext == raidwideContext && ReferenceEquals(caster, raidwideHelper) &&
            raidwideOwner is { IsActive: true } owner && world.Children.Contains(owner))
            return own.Concat(owner.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id is 1193 or 1195 or 1203)).Distinct();
        if (world == null || world.DamageContext != openingContext || fatebreaker is not { IsCurrent: true } source ||
            caster is not SimEnemy { BNpcBaseId: FruConstants.BNpcBaseId.Helper or 17820 } helper || !world.Children.Contains(helper)) return own;
        // Feint and Reprisal are applied to Fatebreaker. Both affect his helpers' Cyclonic hits.
        return own.Concat(source.Actor.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id is 1193 or 1195)).Distinct();
    }

    public float? PartyDamageReduction(ushort status) => world?.PrepareEnemyDamageAbsorption == null ? null : status switch
    {
        1826 or 1934 or 1951 => CombatPartyMitigationRules.Embedded.ByStatus(status)!.ReductionAt(100) / 100f,
        1179 => CombatMnkEarthRules.Rule.ReductionPercent / 100f,
        1176 => .15f, // Recipient of Passage of Arms.
        _ => null
    };

    public bool TracksLethalDamageForLimitBreak => ConfirmsIncomingDamage;
    public bool ConfirmsIncomingDamage => world?.PrepareEnemyDamageAbsorption != null;

    public bool ResolvesProtectionAtImpact(uint actionId) => actionId is 40191 or 40192 &&
        world?.PrepareEnemyDamageAbsorption?.Target is OwnedWorldCombatTransport;

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster) => action.ActionId switch
    {
        40116 => Raw(60_292, 104_160),
        // Tower soakers in the sampled pulls were non-tanks. Their tank columns use the
        // observed tank/non-tank ratio for the same element's raidwide. Both narrow tower
        // swords borrow the tank column of the recorded lightning image's narrow sword.
        40122 => Raw(27_977, 44_136),
        40123 => Raw(28_289, 44_629),
        40124 => Raw(28_379, 44_770),
        40125 => Raw(29_023, 44_221),
        40126 => Raw(29_114, 44_359),
        40127 => Raw(29_370, 44_750),
        40129 => Raw(331_860, 539_054),
        40131 => Raw(27_439, 43_288),
        40132 => Raw(92_625, 146_125),
        40133 => Raw(331_860, 487_395),
        40134 => Raw(84_294, 139_131),
        40135 => Raw(28_060, 42_754),
        40136 => Raw(89_395, 136_207),
        40152 => Raw(88_076, 146_360),
        40153 => Raw(85_480, 139_724),
        40157 => Raw(316_639, 526_815),
        40161 => Raw(263_784, 395_905),
        40163 => Raw(331_860, 541_007),
        40164 => Raw(91_096, 139_774),
        40143 => Raw(78_925, 119_394),
        40156 => Raw(78_786, 112_167),
        40167 => Raw(74_050, 117_019, 4),
        // The two tank busters have unshielded tank samples only.
        40168 => Raw(681_539, 681_539),
        40169 => Raw(264_201, 264_201),
        40170 => Raw(90_081, 140_573),
        40174 => Raw(37_757, 59_013),
        40176 => Raw(61_089, 61_089),
        40177 => Raw(64_193, 64_193),
        40178 => Raw(62_111, 62_111),
        40191 => Raw(504_140, 504_140),
        40192 => Raw(516_712, 516_712),
        40197 => Raw(125_802, 187_618),
        40211 => Raw(118_250, 181_295),
        40212 => Raw(123_591, 186_807),
        40213 => Raw(28_696, 46_526),
        40226 => Raw(111_013, 165_648),
        40250 => Raw(115_188, 175_579),
        40256 => Raw(87_689, 134_295),
        40257 => Raw(28_012, 45_580),
        40262 => Raw(90_352, 90_352),
        40264 => Raw(60_514, 60_514),
        40266 => Raw(119_256, 189_334),
        40271 => Raw(46_938, 74_199, 4),
        40281 => Raw(13_595, 19_576),
        40290 => Raw(677_051, 677_051),
        40298 => Raw(123_432, 185_638),
        40333 => Raw(124_067, 187_517),
        40335 => Raw(118_751, 190_960),
        40145 => Raw(53_709, 88_181),
        // No unshielded tank hit in this sample. Use the preceding physical cone for the tank column.
        40146 => Raw(53_709, 88_565),
        40147 => Raw(56_050, 87_515),
        40149 => Raw(55_524, 87_570),
        40159 => Raw(74_576, 118_466),
        40160 => Raw(75_950, 119_582),
        40206 => Raw(75_581, 119_162),
        40223 => Raw(52_560, 79_011),
        40115 => Raw(61_006, 97_694),
        40306 => Raw(118_064, 182_587),
        40311 => Raw(127_419, 184_834),
        40312 => Raw(122_815, 191_710),
        40317 => Raw(74_391, 112_772),
        40318 => Raw(72_580, 110_162),
        40326 => Raw(484_793, 752_329),
        // Four CN clears, median positive unmitigated hit by role. Shared rows are per
        // recipient at the listed count. Split each over the group actually hit.
        // The 40199, 40207 and 40320 tank columns use the 40197 defense ratio.
        40142 => Raw(77_404, 115_412), // Sinsmite
        40182 => Raw(655_368, 655_368), // Darkest Dance
        40183 => Raw(9_488, 14_990), // Darkest Dance
        40188 => Raw(74_420, 117_793), // The House of Light
        40190 => Raw(77_254, 114_340), // The Path of Light
        40199 => Raw(76_719, 116_713), // Frigid Stone
        40207 => Raw(18_148, 27_609), // Heavenly Strike
        40209 => Raw(44_430, 69_532, 4), // Sinbound Holy
        40217 => Raw(74_832, 117_146, 4), // Powerful Light
        40218 => Raw(13_448, 21_947), // Luminous Hammer
        40222 => Raw(55_964, 88_063, 2), // Banish III
        40235 => Raw(75_095, 116_529), // Sinbound Meltdown
        40239 => Raw(116_700, 187_665), // Darklit Dragonsong
        40241 => Raw(64_375, 100_472), // Longing of the Lost
        40248 => Raw(43_832, 66_173, 4), // Akh Morn
        40274 => Raw(46_610, 73_624), // Dark Eruption
        40276 => Raw(94_401, 145_586), // Dark Fire III
        40277 => Raw(74_567, 114_934, 5), // Unholy Darkness
        40280 => Raw(16_585, 25_699), // Dark Aero III
        40282 => Raw(98_139, 151_630), // Shockwave Pulsar
        40284 => Raw(287_544, 287_544), // Somber Dance
        40287 => Raw(77_970, 116_524, 8), // Shell Crusher
        40289 => Raw(43_026, 69_369), // Spirit Taker
        40303 => Raw(41_606, 66_745, 4), // Akh Morn
        40320 => Raw(29_107, 44_281, 2), // Explosion
        _ => null
    };

    // CN P4 probe packets, grouped by position in the line and prior magic vulnerability.
    // The lead is a tank buster. A repeat front hit is survivable through sufficient defenses.
    internal static IncomingHit HallowedWingHit(int rank, SimCharacter target)
    {
        bool vulnerable = target.HasStatus(FruConstants.StatusId.MagicVulnerabilityUp);
        return rank switch
        {
            0 => vulnerable ? Raw(452_668, 452_668) : Raw(105_726, 105_726),
            < 4 => vulnerable ? Raw(181_098, 218_116) : Raw(45_283, 54_612),
            _ => vulnerable ? Raw(134_719, 70_735) : Raw(7_297, 41_702)
        };
    }

    private static IncomingHit Raw(uint tank, uint other, int recipients = 0) =>
        new(tank, other, tank, other) { ReferenceRecipients = recipients };
}
