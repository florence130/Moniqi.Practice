using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    private const uint Shirk = 7537;
    internal override SimCharacter? Tank(SimEnemy enemy) => base.Tank(enemy) ?? FindDoll(enemy)?.Owner;

    private void PullHands()
    {
        liquid.SetTarget(Tank(liquid));
        if (hand != null) hand.SetTarget(Tank(hand));
    }

    private void ScheduleSwaps()
    {
        // A movement-only drill has no action engine. In combat the release
        // callbacks below are the only place that applies a scripted swap.
        if (Numerical || !Routing) return;
        At(31, () => DrillSwap(liquid, 1));
        At(38.5f, () => DrillSwap(liquid, 0));
        At(39, () => DrillSwap(hand, 0));
        At(58, () => DrillSwap(hand, 1));
    }

    private void DrillSwap(SimEnemy? enemy, int index)
    {
        if (enemy != null && Seat(index) is { } actor && Party.IsBotDriven(actor)) Exchange(enemy, actor);
    }

    private SimEnemy? ProvokeTarget(int seat) => (seat, Time) switch
    {
        (1, >= 30.7f and < 36.5f) when Lead(liquid) != 1 => liquid,
        (0, >= 38.3f and < 45) when hand != null && Lead(hand) != 0 => hand,
        (1, >= 61 and < 68) when hand != null && Lead(hand) != 1 => hand,
        _ => null
    };

    internal override uint? AssignedAbility(SimCharacter actor, SimEnemy target) =>
        Numerical && Routing && Party.IsBotDriven(actor) && actor is ISimPartyMember member &&
        target == ProvokeTarget((int)member.Role) ? Provoke : null;

    internal override void SupportReleased(SimCharacter actor, uint action)
    {
        if (action == Shirk && ShouldShirk(actor) && Seat(0) is { } main) Exchange(liquid, main);
    }

    private bool ShouldShirk(SimCharacter actor) => Time is >= 38.3f and < 45 && Lead(liquid) == 1 &&
        actor == Seat(1) && Party.IsBotDriven(actor);

    protected override void OnLeadChanged(SimEnemy enemy, SimCharacter actor)
    {
        // After the second cleave both bosses park in the middle for Protean Waves.
        enemy.SetTarget(actor, follow: Time is < RegroupAt or >= 115.3f and < 125);
    }

    private void Swing()
    {
        if (Tank(liquid) is { } main) FaceCone(TeaSkill.FluidSwing, Flat(liquid), Flat(main), 90);
        if (hand != null && Tank(hand) is { } off) FaceCone(TeaSkill.FluidStrike, Flat(hand), Flat(off), 90);
    }

    private IEnumerable<EncounterSupport90> TankSupport(SimCharacter actor, uint job)
    {
        if (ShouldShirk(actor) && Seat(0) is { } main) yield return new(Shirk, Recipient: main);
        var defenses = CombatDefensiveActions.Tank90(job);
        if (actor == Seat(1) && Time is >= 34 and < 37.7f || actor == Seat(0) && Time is >= 52.5f and < 56.7f)
            yield return new(defenses.Invulnerability);
        if (Time is >= 42 and < 46 && actor == Seat(0)) yield return new(defenses.Long);
        if (Time is >= 12 and < 15.5f && job is 19 or 21 || Time is >= 78 and < 81.2f && job is 32 or 37)
            yield return new(defenses.Party);
        if (Time is >= 83 and < 86 && actor == Seat(1) || Time is >= 105 and < 108 && actor == Seat(0))
            yield return new(7535);
        if (Time is >= 81 and < 86) yield return new(7531);
        if (Time is >= 126 and < 133) yield return new(actor == Seat(1) ? defenses.Long : defenses.Secondary);
    }
}
