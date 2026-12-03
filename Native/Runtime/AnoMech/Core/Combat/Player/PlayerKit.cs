using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat.Player;

public enum Positional { None, Rear, Flank }

// Potency by situation. Zero means the situation has no potency of its own (the base applies).
public readonly record struct Potency(int Base, int Combo = 0, int Positional = 0, int ComboPositional = 0)
{
    public int Resolve(bool combo, bool positional) => (combo, positional) switch
    {
        (true, true) when ComboPositional > 0 => ComboPositional,
        (true, _) when Combo > 0 => Combo,
        (false, true) when Positional > 0 => Positional,
        _ => Base,
    };

    // The flytext bonus percentage retail sends in a damage entry's Param2: the share of the hit's
    // potency that combo and positional bonuses added.
    public byte BonusPercent(double total) => total > Base ? (byte)Math.Floor((total - Base) * 100 / total) : (byte)0;
}

// Predicted: retail shows it the moment the effect arrives and the server confirms it at Delay; the
// sim never gets the client to predict, so it grants these at once instead.
// Where a status lands and how its ActionEffect entry is shaped: OnTarget sends 0x0E on that
// target's own list; AtSource sends 0x0F flagged at-source on the enemy's list, the way retail
// shows a buff the caster gains from hitting something.
public enum GrantShape { OnTarget, AtSource }

public sealed record StatusGrant(ushort StatusId, float Duration, GrantShape Shape, double Delay,
    byte Param0 = 0, byte Param1 = 0, byte Param2 = 0, bool ComboOnly = false, bool Party = false, int MinLevel = 0,
    Func<int, float>? DurationAtLevel = null, bool Predicted = false);

// An ActionEffect entry sent verbatim alongside the computed ones (gauge flashes, stuns).
public readonly record struct ExtraEntry(byte Type, byte Param0, byte Param1, byte Param2, byte Param3, byte Param4, ushort Value);

public sealed record KitAction
{
    public required uint Id { get; init; }
    public int Level { get; init; } = 1;
    public bool Weaponskill { get; init; }
    // The server ActionEffect header lock.
    public float Lock { get; init; } = 0.6f;
    // From the response to the server applying damage, healing and statuses.
    public double HitDelay { get; init; }
    public (int Level, Potency Potency)[] Potencies { get; init; } = [];
    public Positional Positional { get; init; }
    // Share of potency secondary targets lose; null for single-target actions.
    public float? Falloff { get; init; }
    public bool ComboStarter { get; init; }
    public uint[] ComboFrom { get; init; } = [];
    // A weaponskill outside the combo tree leaves the combo running.
    public bool KeepsCombo { get; init; }
    public StatusGrant[] Grants { get; init; } = [];
    public ushort[] Consumes { get; init; } = [];
    public ExtraEntry[] Extra { get; init; } = [];
    public int HealPotency { get; init; }
    public Func<KitState, bool>? Requires { get; init; }
    // Gauge and other job state, after the response is sent; the bool is "landed as combo".
    public Action<KitState, bool>? OnResolve { get; init; }

    public bool IsComboAction => ComboStarter || ComboFrom.Length > 0;

    public Potency? PotencyAt(int level)
    {
        Potency? found = null;
        foreach (var (min, potency) in Potencies)
            if (level >= min) found = potency;
        return found;
    }
}

public abstract class JobKit
{
    private readonly Dictionary<uint, KitAction> actions;

    protected JobKit(IEnumerable<KitAction> actions) => this.actions = actions.ToDictionary(a => a.Id);

    public abstract uint JobId { get; }
    public IReadOnlyDictionary<uint, KitAction> Actions => actions;

    public KitAction? Find(uint actionId, int level)
        => actions.TryGetValue(actionId, out var action) && level >= action.Level ? action : null;

    // Damage-up statuses on the caster, as a multiplier (Power Surge, Lance Charge, ...).
    public virtual double DamageMultiplier(KitState state) => 1.0;
    public virtual double CritRateBonus(KitState state) => 0.0;
    // Flat potency a status adds to one action (Enhanced Piercing Talon).
    public virtual double PotencyAdd(KitState state, KitAction action) => 0.0;
    // The weapon's damage type, for actions whose sheet AttackType is -1 ("by weapon").
    public abstract byte WeaponAttackType { get; }
    // ClassJob's main-stat weapon modifier.
    public virtual int WeaponModifier => 115;
    // A status that makes the next damaging weaponskill a certain critical hit, consumed by it.
    public virtual ushort GuaranteedCritStatus => 0;

    public virtual void Reset(KitState state) { }
    public virtual void Tick(KitState state, float deltaSeconds) { }
}
