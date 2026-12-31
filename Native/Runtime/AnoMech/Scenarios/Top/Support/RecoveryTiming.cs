using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    bool ICombatEncounter90.DeferAreaRecovery(SimCharacter source, uint action, float deadline)
    {
        if (currentWorld == null || deadline <= 3)
            return false;
        if (WaitingForRegroup(source, action))
            return true;
        if (action == 186 && supportReleases.TryGetValue((source, action), out var at) &&
            currentWorld.Events.Elapsed - at is >= 0 and < 1.12f)
            return true;
        if (action == 16534 && P6 is { Opened: true, Elapsed: >= 114 and < 117 or >= 181 and < 183 })
            return true;
        return action == 3583 && P6 is { Opened: true, Elapsed: >= 80 and < 83.25f or >= 114 and < 117 };
    }

    internal bool WaitingForRegroup(SimCharacter source, uint action) =>
        currentWorld != null && (Twins is { Elapsed: >= 60.8f and < 64.2f } && action is 3583 or 16534 ||
            action == 16534 && P4 is { } wave && wave.Elapsed >= TopP4.BaitAt(1) && wave.Elapsed < TopP4.StackAt(1) - 2.5f) &&
        Natives.Data.Action(action) is { EffectRange: > 0 } row &&
        currentWorld.Party.ActiveMembers().Any(m => m.Health < m.MaxHealth * .75f &&
            Vector3.Distance(source.Position, m.Position) > row.EffectRange);

    bool ICombatEncounter90.RecoveryCanWait(SimCharacter member)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true || Member(member) != member)
            return false;
        if (member.HasStatus(StatusId.HPPenalty))
            return true;
        if (Core.EnemyActions.IncomingDamage.SelfProtectionLasts(member, 2.5f) &&
            !(member is ISimPartyMember covered && P6?.UpcomingDamage(covered.Role) is { Action: ActionId.FlashGale }))
            return true;
        if (P6 is { Opened: true, Cleared: false, Expired: false } ending &&
            (member.HasStatus(StatusId.MagicNumber) || ending.MagicNumbersResolved == 2 || ending.FirstRebirthPending()))
            return true;
        if (PartyRecovery.Critical(member))
            return false;
        if (Intermission is { Elapsed: >= P3.TopIntermission.SnipersAt })
            return true;
        if (HelloWorld is { Elapsed: < 1.4f } && member is ISimPartyMember returning && !returning.Role.IsTank())
            return true;

        return Phase == TopZone.P1 && WaitDuringOpening(numbers, member) ||
            Twins is { } twins && WaitDuringTwins(numbers, member, twins) ||
            WaitDuringHelloWorld(numbers, member) ||
            P5 is { } phase && P5Practice == null && WaitDuringDynamis(member, phase) ||
            P6 is { Opened: true, Cleared: false, Expired: false } final && WaitDuringFinal(numbers, member, final);
    }

    private bool WaitDuringOpening(TopEncounterNumbers combat, SimCharacter member)
    {
        if (pantokrator == null && loop is { Elapsed: >= 8.9f and < 16 } &&
            member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f &&
            (member.HasStatusFromAnySource(74) || member.HasStatusFromAnySource(89) || member.HasStatusFromAnySource(1191) ||
             member.HasStatusFromAnySource(2674) || member.HasStatusFromAnySource(2675)))
            return true;

        if (PastStandaloneLoop())
            return true;

        if (loop is { Elapsed: >= 47.9f and < 68.5f } &&
            (loop.Elapsed > 56.95f || !member.HasStatus(StatusId.Looper) &&
                State != null && member is ISimPartyMember soaker && State.Loop.Number(soaker.Role) != 2))
            return true;
        if (pantokrator is { } rotation && rotation.Elapsed >= new TopMissileWave(0).HitAt &&
            rotation.Elapsed < new TopMissileWave(3).HitAt &&
            member.Health + member.ConfirmedShieldHp > member.MaxHealth * .60f &&
            member.ActiveStatusSnapshot.Any(s => s.StatusId is 1873 or 1934 or 1917))
            return true;

        if (pantokrator is { } lastWave && lastWave.Elapsed >= new TopMissileWave(3).HitAt + 1 &&
            lastWave.Elapsed < TopPantokrator.LastCannon && member is ISimPartyMember ranged && !ranged.Role.IsTank() &&
            Boss != null && SurvivesHit(combat, member, ActionId.WaveCannonKyrios, Boss))
            return true;

        if (pantokrator is { } pant && pant.Elapsed >= TopPantokrator.FirstCannon)
        {
            if (pant.Elapsed >= TopPantokrator.LastCannon)
                return true;
            if (member is ISimPartyMember cannonSeat && !cannonSeat.Role.IsTank() && State != null &&
                State.CannonTargets.Take(3).Contains(cannonSeat.Role))
                return true;
            if (member.ActiveStatusSnapshot.Any(s => s.StatusId is 409 or 82 or 1836))
                return true;
        }

        return pantokrator == null && loop is { Elapsed: >= 21 and < 56.9f } &&
            member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f;
    }

    private static bool WaitDuringTwins(TopEncounterNumbers combat, SimCharacter member, TopP2Twins twins)
    {
        var ratio = (member.Health + member.ConfirmedShieldHp) / (double)member.MaxHealth;
        if (twins.Elapsed is >= 49 and < 54.4f && ratio >= .45)
            return true;
        if (twins.Limitless?.MemoryResolved == true && (ratio >= .30 || twins.Elapsed < 130))
            return true;
        if (twins.Elapsed is >= 60.8f and < 64.2f && member is ISimPartyMember stacking && !stacking.Role.IsTank())
            return true;

        if (member is not ISimPartyMember seat || !seat.Role.IsTank())
            return false;

        if (twins.Elapsed < TopP2Twins.TargetableAt && ratio > .55)
            return true;
        if (twins.Elapsed is >= 17 and < 20 && ratio > .6 || twins.Elapsed is >= 23 and < 27.3f && ratio > .48)
            return true;
        if (twins.Elapsed is >= 27.3f and < 34 && combat.NextSwing(member) is not { In: < 8 } && ratio >= .25)
            return true;
        if (twins.Elapsed is >= 64 and < 84)
        {
            var next = combat.NextSwing(member);
            if (next == null && ratio > .30)
                return true;
            if (next is { } swing && ratio > .55 && SurvivesHit(combat, member, swing.Action, swing.Owner))
                return true;
        }
        return twins.Elapsed is >= 99 and < 107 && ratio >= .5;
    }

    private bool WaitDuringHelloWorld(TopEncounterNumbers combat, SimCharacter member)
    {
        if (Phase == TopZone.P3 && HelloWorld == null && Intermission == null && Monitors == null &&
            Boss is { Targetable: true } finalBoss && ((IPartyEnmitySource)this).EnmityHolder(finalBoss) != member &&
            member.Health + member.ConfirmedShieldHp >= member.MaxHealth * .45f)
            return true;
        if (Monitors is { Elapsed: >= P3.TopMonitors.FireAt + 1 } monitors &&
            (monitors.Elapsed >= P3.TopMonitors.EnrageCastAt + 1 ||
             Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) != member ||
             monitors.Elapsed >= 14 && member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f))
            return true;
        if (HelloWorld is { Elapsed: >= 42 and < 49 } && member is ISimPartyMember tank && tank.Role.IsTank() &&
            combat.NextSwing(member) is not { In: < 8 } && member.Health > member.MaxHealth * .25f)
            return true;
        if (HelloWorld is { } hello && member is ISimPartyMember hwSeat && !hwSeat.Role.IsTank())
        {
            var effective = member.Health + member.ConfirmedShieldHp;
            var clock = hello.Elapsed;
            var sinceBlast = clock - P3.TopHelloWorldState.Application - P3.TopHelloWorldState.FirstBlast;
            if (sinceBlast is >= 0 and < 72 && effective >= member.MaxHealth * .4f &&
                sinceBlast % P3.TopHelloWorldState.Interval is >= 5.8f and < 13 &&
                (member.HasStatusFromAnySource(150) || member.HasStatusFromAnySource(297) ||
                 member.HasStatusFromAnySource(1917)))
                return true;
            if (clock >= 116 && effective >= member.MaxHealth * .45f)
                return true;
        }
        return false;
    }

    private static bool WaitDuringDynamis(SimCharacter member, TopP5 phase)
    {
        var effective = member.Health + member.ConfirmedShieldHp;
        if (phase.Elapsed is >= TopP5.BlindFaithAt and < TopP5.CheckAt &&
            effective >= member.MaxHealth * .75f)
            return true;
        if (phase.Elapsed is >= TopP5.OmegaAt + TopP5OmegaScenario.TargetableAgainAt and < TopP5.BlindFaithAt - 8 &&
            member is ISimPartyMember lastRay && !lastRay.Role.IsTank() && effective >= member.MaxHealth * .4f)
            return true;
        if (phase.Elapsed >= TopP5.RayTimes[^1] + 6 && phase.Elapsed < TopP5.BlindFaithAt - 2 &&
            member != phase.Holder && effective >= member.MaxHealth * .5f)
            return true;
        return false;
    }

    private bool WaitDuringFinal(TopEncounterNumbers combat, SimCharacter member, TopP6 final)
    {
        if (member is not ISimPartyMember finalSeat)
            return false;
        var upcoming = final.UpcomingDamage(finalSeat.Role);
        var health = member.Health + member.ConfirmedShieldHp;

        if (upcoming is { Action: ActionId.FlashGale } gale && Boss is { } caster &&
            SurvivesHit(combat, member, gale.Action, caster) && health > member.MaxHealth * .55f)
            return true;

        if (upcoming != null)
            return false;
        if (finalSeat.Role.IsTank())
            return health > member.MaxHealth * .55f &&
            final.Elapsed is >= 21 and < 34 or >= 55 and < 73 or >= 98 and < 107 or >= 132 and < 147;
        if (final.Elapsed is >= 93 and < 103 && health > member.MaxHealth * .25f &&
            member.HasStatusFromAnySource(150))
            return true;
        return health > member.MaxHealth * .42f &&
            final.Elapsed is >= 14 and < 34 or >= 45 and < 73 or >= 91 and < 107 or >= 125 and < 148 or >= 159 and < 171;
    }

    private static bool SurvivesHit(TopEncounterNumbers combat, SimCharacter member, uint action, SimEnemy owner) =>
        combat.Hit(new(action), owner) is { } hit &&
        member.Health > hit.For(member) * (1 + Core.EnemyActions.IncomingDamage.Variance);
}
