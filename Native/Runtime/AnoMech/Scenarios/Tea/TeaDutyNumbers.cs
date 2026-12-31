using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea;

// Provisional post-squish values for practice. Keep geometry, route logic and job rules independent.
internal sealed class TeaDutyNumbers(SimWorld world, TeaRun owner) : IDutyNumbers
{
    public bool ConfirmsIncomingDamage => ReferenceEquals(world.Numbers, this) &&
        ReferenceEquals(world.SimEvents.Listener, owner) && world.PrepareEnemyDamageAbsorption != null;
    public bool OwnsHealingStatusExpiry => ConfirmsIncomingDamage;
    public float? PartyDamageReduction(ushort status) => TeaEncounterNumbers.Reduction(status);
    public uint? MaxHealth(uint id) => id switch
    {
        BNpcBaseId.LivingLiquid or BNpcBaseId.LiquidHand => 3_050_000,
        BNpcBaseId.JagdDoll => 70_000,
        BNpcBaseId.BruteJustice or BNpcBaseId.CruiseChaser => TeaEncounterNumbers.RobotHp,
        // Practice budget for the short frontal burst window. No verified retail HP sample.
        BNpcBaseId.PlasmaShield => 32_000,
        BNpcBaseId.PerfectAlexander => 6_750_000,
        _ => null
    };
    public uint HealthFloor(uint id) => MaxHealth(id).HasValue ? 1u : 0u;
    internal static uint Raidwide(uint action) => (TeaSkill)action is TeaSkill.Cascade or TeaSkill.Splash or
        TeaSkill.Whirlwind or TeaSkill.Kick or TeaSkill.Grace ? action : 0;

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
    {
        if (!ConfirmsIncomingDamage || caster is not SimEnemy { SpawnConfig.IsHostile: true }) return null;
        if (action.ActionId is ActionId.AlphaSword or ActionId.SuperJumpLanding) return Raw(6_300, 10_000);
        if (action.ActionId == ActionId.PlaintOfSeverity) return Raw(8_000, 12_500);
        if (action.ActionId == ActionId.PlaintOfSolidarity) return Raw(8_000, 12_500, 4);
        return (TeaSkill)action.ActionId switch
        {
            TeaSkill.LiquidAttack or TeaSkill.HandAttack or TeaSkill.ChaserAttack or TeaSkill.JusticeAttack or
                TeaSkill.PerfectAttack => Raw(5_000, 8_000),
            TeaSkill.DollAttack => Raw(1_200, 1_900),
            TeaSkill.FluidSwing or TeaSkill.FluidStrike => Raw(18_000, 29_000),
            TeaSkill.Cascade or TeaSkill.Whirlwind or TeaSkill.Kick => Raw(13_500, 21_500),
            TeaSkill.Prayer or TeaSkill.Parting or TeaSkill.Pain or TeaSkill.Feed => Raw(3_000, 4_800),
            TeaSkill.Splash => Raw(2_800, 4_500),
            TeaSkill.Drainage or TeaSkill.WaterDrain or TeaSkill.Mine => Raw(14_000, 22_500),
            TeaSkill.RageWave or TeaSkill.BaitWave or TeaSkill.Exhaust or TeaSkill.Charge => Raw(5_500, 8_800),
            TeaSkill.Water => Raw(7_500, 12_000, 3),
            TeaSkill.Lightning => Raw(9_000, 14_500, 2),
            TeaSkill.Punch => Raw(20_000, 32_000, 2),
            TeaSkill.Individual or TeaSkill.Jump or TeaSkill.IceMissile or TeaSkill.Obloquy => Raw(6_500, 10_500),
            TeaSkill.Collective => Raw(9_000, 14_000, 4),
            TeaSkill.CapitalHit => Raw(13_000, 21_000, 2),
            TeaSkill.Punishment => Raw(28_000, 45_000),
            TeaSkill.Grace => Raw(14_000, 22_000, 8),
            _ => null
        };
    }

    private static IncomingHit Raw(uint tank, uint other, int shared = 0) => new(tank, other, tank, other)
        { CasterAndHealer = other, ReferenceRecipients = shared };
}
