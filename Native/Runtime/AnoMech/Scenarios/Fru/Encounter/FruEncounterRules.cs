using System;
using System.Collections.Generic;

namespace AnoMech.Scenarios.Fru.Encounter;

public enum EdenPhase { Fatebreaker, Usurper, Ice, Oracle, Both, Pandora, Clear, Wipe, StagePracticeComplete, Training }
public enum EdenActor : uint
{
    Fatebreaker = 17819, Usurper = 17823, Light = 17827, Dark = 17828, Veil = 17829,
    Oracle = 17831, JointUsurper = 17833, JointOracle = 17835, Pandora = 17839, Fragment = 17841
}

public readonly record struct EdenTarget(EdenActor Actor, int Instance = 0);

// This contract owns encounter HP only. Job, gear and action calculation belong to the caller.
public sealed class FruEncounterRules
{
    public const string Contract = "fru-cn-1079-encounter-v1";
    public FruEncounterRules() : this(EdenPhase.Fatebreaker) { }
    internal FruEncounterRules(EdenPhase startingPhase) => Phase = startingPhase;

    public EdenPhase Phase { get; private set; }
    public uint FailureAction { get; private set; }
    private readonly Dictionary<EdenTarget, uint> health = new();
    private bool icecrusherUsed, jointExitReleased;
    private uint memorysEndAction;
    private uint absoluteZeroAction;
    public int DarkCrystalsDestroyed { get; private set; }
    public bool BothDefeated => Phase == EdenPhase.Both && Health(new(EdenActor.JointOracle)) == 0 && Health(new(EdenActor.JointUsurper)) == 0;

    public static uint Maximum(EdenActor actor) => actor switch
    {
        EdenActor.Fatebreaker => 22_289_071, EdenActor.Usurper => 25_151_231,
        EdenActor.Light => 1_628_795, EdenActor.Dark => 625_156, EdenActor.Veil => 2_513_805,
        EdenActor.Oracle => 30_909_445, EdenActor.JointUsurper or EdenActor.JointOracle => 11_943_869,
        EdenActor.Fragment => 201_481, EdenActor.Pandora => 48_541_857,
        _ => throw new ArgumentOutOfRangeException(nameof(actor))
    };

    private bool Present(EdenTarget target) => (Phase, target.Actor) switch
    {
        (EdenPhase.Ice, EdenActor.Light or EdenActor.Dark) => target.Instance is >= 0 and < 4,
        _ when target.Instance != 0 => false,
        (EdenPhase.Fatebreaker, EdenActor.Fatebreaker) or (EdenPhase.Usurper, EdenActor.Usurper)
        or (EdenPhase.Ice, EdenActor.Veil) or (EdenPhase.Oracle, EdenActor.Oracle)
        or (EdenPhase.Both, EdenActor.JointUsurper or EdenActor.JointOracle or EdenActor.Fragment)
        or (EdenPhase.Pandora, EdenActor.Pandora) => true,
        _ => false
    };

    public uint Health(EdenTarget target) => Present(target) ? health.GetValueOrDefault(target, Maximum(target.Actor)) : 0;
    public bool CrystalsIntact(EdenActor kind)
    {
        if (Phase != EdenPhase.Ice || kind is not (EdenActor.Light or EdenActor.Dark)) return false;
        for (int i = 0; i < 4; ++i)
            if (Health(new(kind, i)) == 0) return false;
        return true;
    }

    public bool VeilExposed
    {
        get
        {
            if (Phase != EdenPhase.Ice) return false;
            for (int i = 0; i < 4; ++i)
                if (Health(new(EdenActor.Light, i)) > 0) return false;
            return true;
        }
    }

    public uint PartyHit(EdenTarget target, uint amount)
    {
        if (target.Actor == EdenActor.Fragment || target.Actor == EdenActor.Veil && !VeilExposed) return 0;
        return Damage(target, amount);
    }

    // Only a landed hit from Gaia consumes Icecrusher. Its visual cast precedes that hit.
    public uint ConfirmIcecrusher(uint amount)
    {
        if (icecrusherUsed || amount == 0 || !VeilExposed) return 0;
        icecrusherUsed = true;
        return Damage(new(EdenActor.Veil), amount);
    }

    public void FragmentHit(uint amount) => Damage(new(EdenActor.Fragment), amount);

    private uint Damage(EdenTarget target, uint amount)
    {
        uint before = Health(target);
        uint floor = target.Actor is EdenActor.Usurper or EdenActor.Oracle ? 1u : 0u;
        if (before <= floor || amount == 0) return 0;
        uint taken = Math.Min(amount, before - floor);
        uint remaining = health[target] = before - taken;
        if (remaining != 0) return taken;
        switch (target.Actor)
        {
            case EdenActor.Fatebreaker: Phase = EdenPhase.Usurper; break;
            case EdenActor.Veil: Phase = EdenPhase.Oracle; break;
            case EdenActor.Dark: ++DarkCrystalsDestroyed; break;
            case EdenActor.Pandora: Phase = EdenPhase.Clear; break;
        }
        return taken;
    }

    internal static bool MeetsAbsoluteZeroCheck(uint health) => health * 5UL < Maximum(EdenActor.Usurper);

    internal uint SnapshotAbsoluteZero()
    {
        if (Phase != EdenPhase.Usurper) return 0;
        if (absoluteZeroAction == 0)
            absoluteZeroAction = MeetsAbsoluteZeroCheck(Health(new(EdenActor.Usurper))) ? 40333u : 40334u;
        return absoluteZeroAction;
    }

    internal void ConfirmAbsoluteZero(uint action)
    {
        if (Phase != EdenPhase.Usurper || action != absoluteZeroAction) return;
        if (action == 40333) Phase = EdenPhase.Ice;
        if (action == 40334) Wipe(action);
    }

    internal static bool PassesMemorysEnd(uint originalHp) => originalHp * 5UL < Maximum(EdenActor.Oracle);

    // The Oracle chooses the follow-up when Memory's End releases; late damage cannot change it.
    internal uint SnapshotMemorysEnd()
    {
        if (Phase != EdenPhase.Oracle) return 0;
        if (memorysEndAction == 0)
            memorysEndAction = PassesMemorysEnd(Health(new(EdenActor.Oracle))) ? 40335u : 40336u;
        return memorysEndAction;
    }

    internal void ConfirmMemorysEnd(uint action)
    {
        if (Phase != EdenPhase.Oracle || action != memorysEndAction) return;
        if (action == 40335) Phase = EdenPhase.Both;
        if (action == 40336) Wipe(action);
    }

    internal static bool MornAfahOverLimit(uint usurperHp, uint oracleHp) =>
        Math.Abs((long)usurperHp - oracleHp) * 20 > Maximum(EdenActor.JointOracle);

    public void Resolve(uint action)
    {
        switch (Phase, action)
        {
            case (EdenPhase.Both, 40263): Wipe(action); break;
            case (EdenPhase.Both, 40231) when BothDefeated && Health(new(EdenActor.Fragment)) > 0 && DarkCrystalsDestroyed == 0:
                jointExitReleased = true;
                break;
            case (EdenPhase.Both, 40232) when jointExitReleased && BothDefeated && Health(new(EdenActor.Fragment)) > 0 && DarkCrystalsDestroyed == 0:
                Phase = EdenPhase.Pandora;
                break;
            case (EdenPhase.Fatebreaker, 40128) or (EdenPhase.Ice, 40259) or (EdenPhase.Pandora, 40328):
                Wipe(action); break;
            case (EdenPhase.Both, 40245) when Health(new(EdenActor.JointUsurper)) > 0:
            case (EdenPhase.Both, 40305) when Health(new(EdenActor.JointOracle)) > 0:
                Wipe(action); break;
        }
    }

    public void Wipe(uint action)
    {
        if (Phase is EdenPhase.Clear or EdenPhase.Wipe) return;
        FailureAction = action;
        Phase = EdenPhase.Wipe;
    }
}
