using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat.Player.Kits;

// Dragoon, levels 1-100. Potencies, hit delays and trait levels follow XIV in the Shell's DRG
// module; locks, status delays and the shape of every ActionEffect entry follow retail traces.
public sealed class DragoonKit : JobKit
{
    private const ushort PowerSurge = 2720;
    private const ushort LanceCharge = 1864;
    private const ushort BattleLitany = 786;
    private const ushort LifeSurge = 116;
    private const ushort DraconianFire = 1863;
    private const ushort DiveReady = 1243;
    private const ushort DragonsFlight = 3845;
    private const ushort NastrondReady = 3844;
    private const ushort StarcrossReady = 3846;
    private const ushort EnhancedPiercingTalon = 1870;
    private const ushort ChaosThrustDot = 118;
    private const ushort ChaoticSpringDot = 2719;

    // Server gauge bytes: Life of the Dragon timer (ms, u16) at 0, its state at 2, Firstminds'
    // Focus at 4.
    private const int LotdTimer = 0;
    private const int LotdState = 2;
    private const int Focus = 4;
    private const byte LotdActive = 2;
    private const float LotdSeconds = 20f;

    private static readonly uint[] Starters = [75, 16479];
    private static readonly uint[] ChaosFirst = [87, 36955];
    private static readonly uint[] HeavensFirst = [78, 36954];

    public DragoonKit() : base(Build()) { }

    public override uint JobId => 22;
    public override ushort GuaranteedCritStatus => LifeSurge;
    public override byte WeaponAttackType => 2; // piercing

    public static bool LifeActive(KitState s) => s.Gauge(LotdState) != 0;

    public override double DamageMultiplier(KitState s)
    {
        var m = 1.0;
        if (s.HasStatus(PowerSurge)) m *= 1.1;
        if (s.HasStatus(LanceCharge)) m *= 1.1;
        if (LifeActive(s)) m *= 1.15;
        return m;
    }

    // Party grants retain the caster's source. Overlapping Litanies on this recipient count once.
    public override double CritRateBonus(KitState s)
        => s.Player.ActiveStatuses.Any(status => status.StatusId == BattleLitany && status.RemainingTime > 0) ? 0.1 : 0.0;

    private static KitAction Gcd(uint id, int level, double hit, params (int, Potency)[] potencies) => new()
    {
        Id = id, Level = level, Weaponskill = true, HitDelay = hit, Potencies = potencies,
    };

    private static KitAction Ability(uint id, int level, double hit, params (int, Potency)[] potencies) => new()
    {
        Id = id, Level = level, HitDelay = hit, Potencies = potencies,
    };

    // Every self buff granted this way is one retail shows predicted (recorded at level 100).
    private static StatusGrant Self(ushort id, float duration, double delay, byte p0 = 0, bool combo = false, int minLevel = 0)
        => new(id, duration, GrantShape.AtSource, delay, p0, ComboOnly: combo, MinLevel: minLevel, Predicted: true);

    private static IEnumerable<KitAction> Build() =>
    [
        // Single-target combo.
        Gcd(75, 1, 0.76, (1, new(200)), (76, new(230))) with { ComboStarter = true },
        Gcd(16479, 76, 0.62, (76, new(280)), (94, new(320))) with
        {
            ComboStarter = true, Consumes = [DraconianFire], Requires = s => s.HasStatus(DraconianFire),
            OnResolve = (s, _) => GainFocus(s),
        },
        Gcd(87, 18, 1.65, (18, new(100, 220)), (76, new(140, 250))) with
        { ComboFrom = Starters, Grants = [Self(PowerSurge, 30, 1.65, 10, combo: true)] },
        Gcd(36955, 96, 1.38, (96, new(140, 300))) with
        { ComboFrom = Starters, Grants = [Self(PowerSurge, 30, 1.36, 10, combo: true)] },
        Gcd(88, 50, 1.65, (50, new(100, 220, 140, 260))) with
        {
            ComboFrom = ChaosFirst,
            Grants = [new(ChaosThrustDot, 24, GrantShape.OnTarget, 1.65, ComboOnly: true)],
        },
        Gcd(25772, 86, 0.45, (86, new(140, 300, 180, 340))) with
        {
            ComboFrom = ChaosFirst,
            Grants = [new(ChaoticSpringDot, 24, GrantShape.OnTarget, 0.46, ComboOnly: true)],
        },
        Gcd(3556, 58, 0.67, (58, new(100, 260, 140, 300)), (94, new(140, 300, 180, 340))) with
        { ComboFrom = [88, 25772] },
        Gcd(78, 4, 1.02, (4, new(100, 250)), (76, new(130, 280))) with { ComboFrom = Starters },
        Gcd(36954, 96, 0.94, (96, new(130, 340))) with { ComboFrom = Starters },
        Gcd(84, 26, 1.12, (26, new(100, 380))) with { ComboFrom = HeavensFirst },
        Gcd(25771, 86, 0.71, (86, new(100, 400)), (94, new(160, 460))) with { ComboFrom = HeavensFirst },
        Gcd(3554, 56, 0.62, (56, new(100, 260, 140, 300)), (94, new(140, 300, 180, 340))) with
        { ComboFrom = [84, 25771] },
        Gcd(36952, 64, 1.0, (64, new(380)), (86, new(400)), (94, new(460))) with
        { ComboFrom = [3554, 3556], Grants = [Self(DraconianFire, 30, 1.7, combo: true)] },

        // Area combo.
        Gcd(86, 40, 1.29, (40, new(110))) with { ComboStarter = true, Falloff = 0 },
        Gcd(25770, 82, 0.76, (82, new(130))) with
        {
            ComboStarter = true, Falloff = 0, Consumes = [DraconianFire], Requires = s => s.HasStatus(DraconianFire),
            OnResolve = (s, _) => GainFocus(s),
        },
        Gcd(7397, 62, 0.8, (62, new(100, 120))) with
        { ComboFrom = [86, 25770], Falloff = 0, Grants = [Self(PowerSurge, 30, 0.76, 10, combo: true)] },
        Gcd(16477, 72, 0.49, (72, new(100, 150))) with
        { ComboFrom = [7397], Falloff = 0, Grants = [Self(DraconianFire, 30, 0.5, combo: true, minLevel: 82)] },

        Gcd(90, 15, 0.85, (15, new(150)), (76, new(200))) with { KeepsCombo = true, Consumes = [EnhancedPiercingTalon] },

        // Abilities.
        new() { Id = 83, Level = 6, Grants = [new(LifeSurge, 5, GrantShape.OnTarget, 0.55, 25, Predicted: true)] },
        new() { Id = 85, Level = 30, Grants = [new(LanceCharge, 20, GrantShape.OnTarget, 0.62, 10)] },
        new() { Id = 3557, Level = 52, Grants = [new(BattleLitany, 20, GrantShape.OnTarget, 0.62, 10, Party: true)] },
        Ability(92, 30, 0.49, (30, new(320))) with { Lock = 0.8f, Grants = [Self(DiveReady, 15, 0.49, minLevel: 68)] },
        Ability(16478, 74, 0.49, (74, new(400))) with { Lock = 0.8f, Grants = [Self(DiveReady, 15, 0.5)] },
        Ability(7399, 68, 0.8, (68, new(380))) with { Consumes = [DiveReady], Requires = s => s.HasStatus(DiveReady) },
        Ability(96, 50, 0.8, (50, new(500))) with
        { Lock = 0.8f, Falloff = 0.5f, Grants = [Self(DragonsFlight, 30, 0.82, minLevel: 92)] },
        Ability(36953, 92, 1.16, (92, new(550))) with
        { Falloff = 0.5f, Consumes = [DragonsFlight], Requires = s => s.HasStatus(DragonsFlight) },
        Ability(3555, 60, 0.67, (60, new(200)), (90, new(280))) with
        {
            Falloff = 0.5f, Grants = [Self(NastrondReady, 20, 0.64, minLevel: 70)],
            Extra = [new(62, 2, 0, 0, 0, 128, 189)], OnResolve = (s, _) => EnterLife(s),
        },
        Ability(7400, 70, 0.76, (70, new(600)), (90, new(720))) with
        {
            Falloff = 0.5f, Consumes = [NastrondReady], Requires = s => LifeActive(s) && s.HasStatus(NastrondReady),
        },
        Ability(16480, 80, 1.29, (80, new(720)), (94, new(840))) with
        {
            Lock = 1.5f, Falloff = 0.4f, Requires = LifeActive, Grants = [Self(StarcrossReady, 20, 1.34, minLevel: 100)],
        },
        Ability(36956, 100, 0.98, (100, new(1000))) with
        {
            Falloff = 0.4f, Consumes = [StarcrossReady], Requires = s => LifeActive(s) && s.HasStatus(StarcrossReady),
        },
        Ability(25773, 90, 1.2, (90, new(420)), (94, new(440))) with
        {
            Falloff = 0.5f, Requires = s => s.Gauge(Focus) >= 2, OnResolve = (s, _) => s.EditGauge(g => g[Focus] = 0),
        },
        new() { Id = 94, Level = 35, Lock = 0.8f, Grants = [Self(EnhancedPiercingTalon, 15, 0.68)] },
        new() { Id = 36951, Level = 45, Lock = 0.8f },

        // Role actions.
        new() { Id = 7546, Level = 50, Grants = [new(1250, 10, GrantShape.OnTarget, 0.6, Predicted: true)] },
        new()
        {
            Id = 7549, Level = 22,
            Grants = [new(1195, 10, GrantShape.OnTarget, 0.54, 246, 251, DurationAtLevel: level => level >= 98 ? 15 : 10)],
        },
        new() { Id = 7542, Level = 12, Grants = [new(84, 20, GrantShape.OnTarget, 0.64, 25)] },
        new() { Id = 7548, Level = 32, Grants = [new(1209, 6, GrantShape.AtSource, 0.72, 67, 0, 100)] },
        new() { Id = 7541, Level = 8, HealPotency = 800 },
        new() { Id = 7863, Level = 10, Extra = [new(55, 0, 0, 0, 0, 0, 2)] },
    ];

    public override double PotencyAdd(KitState s, KitAction action)
        => action.Id == 90 && s.HasStatus(EnhancedPiercingTalon) ? 150 : 0;

    private static void GainFocus(KitState s)
    {
        if (s.Level < 90) return;
        s.EditGauge(g => g[Focus] = (byte)System.Math.Min(2, g[Focus] + 1));
    }

    // Twenty seconds of Life of the Dragon; Nastrond and Starcross readiness end with it.
    private static void EnterLife(KitState s)
    {
        s.EditGauge(g =>
        {
            g[LotdTimer] = (byte)((int)(LotdSeconds * 1000) & 0xFF);
            g[LotdTimer + 1] = (byte)((int)(LotdSeconds * 1000) >> 8);
            g[LotdState] = LotdActive;
        });
        var activation = ++s.TimerGeneration;
        s.After(LotdSeconds, () =>
        {
            if (activation != s.TimerGeneration) return;
            s.EditGauge(g => { g[LotdTimer] = 0; g[LotdTimer + 1] = 0; g[LotdState] = 0; });
            s.RemoveStatus(NastrondReady);
            s.RemoveStatus(StarcrossReady);
        });
    }

    public override void Reset(KitState s)
    {
        s.TimerGeneration++;
        s.EditGauge(g => g.Clear());
    }
}
