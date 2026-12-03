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
    // Fixed i735 group, report 6MaK/6. Both Chimatsuri damage packets retain their
    // original pre-overkill value; the live target supplies its own remaining HP.
    public uint? MeleeLimitBreakDamage(SimCharacter user, SimEnemy target, uint actionId) =>
        world != null && ReferenceEquals(world.Party.Get(PartyRole.MeleeDpsA), user) && world.Children.Contains(target) &&
        actionId == 4243 && user.Proxy?.ClassJob == 30 && target.Targetable && target.IsAlive()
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
        1826 => CombatPartyMitigationRules.Embedded.ByStatus(status)!.ReductionAt(100) / 100f,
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
        40167 => Raw(74_050, 117_019),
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
        40271 => Raw(46_938, 74_199),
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
        _ => null
    };

    private static IncomingHit Raw(uint tank, uint other) => new(tank, other, tank, other);
}
