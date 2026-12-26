using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    // The two reopeners use the live cooldowns left by the previous enemy.
    // Laser Shower bounds the latest possible return, even while F is immune.
    float? ICombatEncounter90.NextBurstIn
    {
        get
        {
            if (!moveParty || openingHealth is not > 0 || currentWorld == null || enraged) return null;
            if (Twins is { } twins) return twins.EnrageIn + TopIntermission.ReturnAt;
            if (Intermission is { } transition) return TopIntermission.ReturnAt - transition.Elapsed;
            if (Phase != TopZone.P1 || route == null || Boss?.Targetable != true) return null;
            var remaining = targetWindowEnd - currentWorld.Events.Elapsed;
            return remaining is > 0 and <= 25 ? remaining + TopP2Twins.TargetableAt : null;
        }
    }

    private readonly Dictionary<(SimCharacter Source, uint Action), float> supportReleases = [];

    void ICombatEncounter90.ConfirmSupport(SimCharacter source, uint action)
    {
        if (currentWorld != null && action is 124 or 133 or 185 or 186 or 7432 or 16534 or 16546)
            supportReleases[(source, action)] = currentWorld.Events.Elapsed;
    }

    bool ICombatEncounter90.DeferAreaRecovery(SimCharacter source, uint action, float deadline)
    {
        if (currentWorld == null || deadline <= 3) return false;
        if (WaitingForRegroup(source, action)) return true;
        if (action == 186 && supportReleases.TryGetValue((source, action), out var at) &&
            currentWorld.Events.Elapsed - at is >= 0 and < 1.12f) return true;
        if (action == 16534 && P6 is { Opened: true, Elapsed: >= 114 and < 117 or >= 181 and < 183 }) return true;
        return action == 3583 && P6 is { Opened: true, Elapsed: >= 80 and < 83.25f or >= 114 and < 117 };
    }

    private bool WaitingForRegroup(SimCharacter source, uint action) =>
        currentWorld != null && (Twins is { Elapsed: >= 60.8f and < 64.2f } && action is 3583 or 16534 ||
            action == 16534 && P4 is { } wave && wave.Elapsed >= TopP4.BaitAt(1) && wave.Elapsed < TopP4.StackAt(1) - 2.5f) &&
        Natives.Data.Action(action) is { EffectRange: > 0 } row &&
        currentWorld.Party.ActiveMembers().Any(m => m.Health < m.MaxHealth * .75f &&
            Vector3.Distance(source.Position, m.Position) > row.EffectRange);

    private static uint RangedMitigation(uint job) => job switch { 23 => 7405u, 31 => 16889u, 38 => 16012u, _ => 0 };

    private static uint TankPartyDefense(uint job) => job switch
    {
        19 => 3540, 21 => 7388, 32 => 16471, 37 => 16160, _ => 0
    };

    private static uint TankMitigation(uint job, bool shortCooldown) => (job, shortCooldown) switch
    {
        (19, true) => 25746, (21, true) => 25751, (32, true) => 25754, (37, true) => 25758,
        (19, false) => 17, (21, false) => 44, (32, false) => 3636, (37, false) => 16148,
        _ => 0
    };

    private static uint Invulnerability(uint job) => job switch
    {
        19 => 30, 21 => 43, 32 => 3638, 37 => 16152, _ => 0
    };

    private static uint SecondaryDefense(uint job) => job switch
    {
        19 => 22, 21 => 40, 32 => 3634, 37 => 16140, _ => 0
    };

    private IEnumerable<EncounterSupport90> RaySupport(TopP5 phase, SimCharacter source, uint job)
    {
        if (P5Practice != null || Boss?.Targetable != true || currentWorld == null ||
            phase.FirstRayTarget is not { } first) yield break;
        for (var i = 0; i < TopP5.RayTimes.Length; i++)
        {
            var time = phase.Elapsed - TopP5.RayTimes[i];
            if (time is < -5 or >= 13) continue;
            if (i % 2 == 0 && currentWorld.Party.IsBotDriven(first))
            {
                var earliest = i == 0 && job == 19 ? .25f : 1;
                if (source == first && time >= earliest && time < 3.5f && Invulnerability(job) is > 0 and var immunity)
                    yield return new(immunity);
                if (time is >= 8.8f and < 11.5f && first.Health < first.MaxHealth * .5f)
                {
                    if (source == first && job == 21) yield return new(3552);
                    if (job == 24) yield return new(140, Recipient: first);
                }
                yield break;
            }
            if (job == 24)
            {
                var warrior = currentWorld.Party.ActiveMembers().FirstOrDefault(m => m.Proxy?.ClassJob == 21) ?? first;
                if (time is >= 0 and < 3) yield return new(25861, Recipient: warrior);
                if (time is >= 3 and < 5 && TopP5Ai.OtherTank(currentWorld.Party, warrior) is { } partner)
                    yield return new(7432, Recipient: partner);
            }
            if (job == 28 && time is >= -.5f and < 2 &&
                (first.FindStatus(297, source.GameObjectId)?.RemainingTime is not > 9 ||
                 TopP5Ai.OtherTank(currentWorld.Party, first)?.FindStatus(297, source.GameObjectId)?.RemainingTime is not > 9))
                yield return new(186);
            if (TankMitigation(job, true) is not (> 0 and var shortAction)) yield break;
            if (time is >= -4 and < -.5f) yield return new(7531);
            if (time is >= -1 and < 2) yield return new(TankMitigation(job, false));
            if (time is >= 1 and < 3.5f) yield return new(SecondaryDefense(job));
            if (source == first && time is >= 1.5f and < 4 && !Boss.HasStatusFromAnySource(1193)) yield return new(7535);
            if (time >= (source == first ? 3 : 5.4f) && time < (source == first ? 4.8f : 7.8f))
                yield return new(shortAction);
            if (job == 21 && time is >= 8.8f and < 11.5f && source.Health < source.MaxHealth * .7f)
                yield return new(3552);
            yield break;
        }
    }

    uint ICombatEncounter90.ForecastRaidwide(uint cast) => cast switch
    {
        ActionId.CosmoMemoryM => ActionId.CosmoMemoryP2,
        ActionId.BlueScreen => ActionId.BlueScreenEffect,
        ActionId.BlindFaith => ActionId.BlindFaithEffect,
        ActionId.HelloWorld or ActionId.CriticalError or ActionId.RunMiDeltaVersion or
            ActionId.RunMiSigmaVersion or ActionId.RunMiOmegaVersion or ActionId.CosmoMemory or ActionId.MagicNumber => cast,
        _ => 0
    };

    bool ICombatEncounter90.RecoveryCanWait(SimCharacter member)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true || Member(member) != member) return false;
        if (member.HasStatus(StatusId.HPPenalty)) return true;
        if (Core.EnemyActions.IncomingDamage.SelfProtectionLasts(member, 2.5f) &&
            !(member is ISimPartyMember covered && P6?.UpcomingDamage(covered.Role) is { Action: ActionId.FlashGale })) return true;
        if (P6 is { Opened: true, Cleared: false, Expired: false } ending &&
            (member.HasStatus(StatusId.MagicNumber) || ending.MagicNumbersResolved == 2 || ending.FirstRebirthPending())) return true;
        if (PartyRecovery.Critical(member)) return false;
        if (Intermission is { Elapsed: >= P3.TopIntermission.SnipersAt }) return true;
        if (HelloWorld is { Elapsed: < 1.4f } && member is ISimPartyMember returning && !returning.Role.IsTank())
            return true;
        if (Phase == TopZone.P1)
        {
            if (pantokrator == null && loop is { Elapsed: >= 8.9f and < 16 } &&
                member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f &&
                (member.HasStatusFromAnySource(74) || member.HasStatusFromAnySource(89) || member.HasStatusFromAnySource(1191) ||
                 member.HasStatusFromAnySource(2674) || member.HasStatusFromAnySource(2675))) return true;
            if (loop != null && State != null && route == null && loop.Elapsed > State.Waves[^1].BlasterAt + .7f)
                return true;
            if (loop is { Elapsed: >= 47.9f and < 68.5f } &&
                (loop.Elapsed > 56.95f || !member.HasStatus(StatusId.Looper) &&
                    State != null && member is ISimPartyMember soaker && State.Loop.Number(soaker.Role) != 2))
                return true;
            if (pantokrator is { } rotation && rotation.Elapsed >= new TopMissileWave(0).HitAt &&
                rotation.Elapsed < new TopMissileWave(3).HitAt &&
                member.Health + member.ConfirmedShieldHp > member.MaxHealth * .60f &&
                member.ActiveStatusSnapshot.Any(s => s.StatusId is 1873 or 1934 or 1917)) return true;
            if (pantokrator is { } lastWave && lastWave.Elapsed >= new TopMissileWave(3).HitAt + 1 &&
                lastWave.Elapsed < TopPantokrator.LastCannon && member is ISimPartyMember ranged && !ranged.Role.IsTank() &&
                Boss != null && numbers.Hit(new(ActionId.WaveCannonKyrios), Boss) is { } cannon &&
                member.Health > cannon.For(member) * (1 + Core.EnemyActions.IncomingDamage.Variance)) return true;
            if (pantokrator is { } pant && pant.Elapsed >= TopPantokrator.FirstCannon)
            {
                if (pant.Elapsed >= TopPantokrator.LastCannon) return true;
                if (member is ISimPartyMember cannonSeat && !cannonSeat.Role.IsTank() && State != null &&
                    State.CannonTargets.Take(3).Contains(cannonSeat.Role)) return true;
                if (member.ActiveStatusSnapshot.Any(s => s.StatusId is 409 or 82 or 1836)) return true;
            }
            if (pantokrator == null && loop is { Elapsed: >= 21 and < 56.9f } &&
                member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f) return true;
        }
        if (Twins is { } twins)
        {
            var ratio = (member.Health + member.ConfirmedShieldHp) / (double)member.MaxHealth;
            if (twins.Elapsed is >= 49 and < 54.4f && ratio >= .45) return true;
            if (twins.Limitless?.MemoryResolved == true && (ratio >= .30 || twins.Elapsed < 130)) return true;
            if (twins.Elapsed is >= 60.8f and < 64.2f && member is ISimPartyMember stacking && !stacking.Role.IsTank())
                return true;
            if (member is ISimPartyMember seat && seat.Role.IsTank())
            {
                if (twins.Elapsed < TopP2Twins.TargetableAt && ratio > .55) return true;
                if (twins.Elapsed is >= 17 and < 20 && ratio > .6 || twins.Elapsed is >= 23 and < 27.3f && ratio > .48)
                    return true;
                if (twins.Elapsed is >= 27.3f and < 34 && numbers.NextSwing(member) is not { In: < 8 } && ratio >= .25)
                    return true;
                if (twins.Elapsed is >= 64 and < 84)
                {
                    var next = numbers.NextSwing(member);
                    if (next == null && ratio > .30) return true;
                    if (next is { } swing && ratio > .55 &&
                        numbers.Hit(new(swing.Action), swing.Owner) is { } hit &&
                        member.Health > hit.For(member) * (1 + Core.EnemyActions.IncomingDamage.Variance)) return true;
                }
                if (twins.Elapsed is >= 99 and < 107 && ratio >= .5) return true;
            }
        }
        if (Phase == TopZone.P3 && HelloWorld == null && Intermission == null && Monitors == null &&
            Boss is { Targetable: true } finalBoss && ((IPartyEnmitySource)this).EnmityHolder(finalBoss) != member &&
            member.Health + member.ConfirmedShieldHp >= member.MaxHealth * .45f) return true;
        if (Monitors is { Elapsed: >= P3.TopMonitors.FireAt + 1 } monitors &&
            (monitors.Elapsed >= P3.TopMonitors.EnrageCastAt + 1 ||
             Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) != member ||
             monitors.Elapsed >= 14 && member.Health + member.ConfirmedShieldHp > member.MaxHealth * .55f))
            return true;
        if (HelloWorld is { Elapsed: >= 42 and < 49 } && member is ISimPartyMember tank && tank.Role.IsTank() &&
            numbers.NextSwing(member) is not { In: < 8 } && member.Health > member.MaxHealth * .25f)
            return true;
        if (HelloWorld is { } hello && member is ISimPartyMember hwSeat && !hwSeat.Role.IsTank())
        {
            var effective = member.Health + member.ConfirmedShieldHp;
            var clock = hello.Elapsed;
            var sinceBlast = clock - P3.TopHelloWorldState.Application - P3.TopHelloWorldState.FirstBlast;
            if (sinceBlast is >= 0 and < 72 && effective >= member.MaxHealth * .4f &&
                sinceBlast % P3.TopHelloWorldState.Interval is >= 5.8f and < 13 &&
                (member.HasStatusFromAnySource(150) || member.HasStatusFromAnySource(297) ||
                 member.HasStatusFromAnySource(1917))) return true;
            if (clock >= 116 && effective >= member.MaxHealth * .45f) return true;
        }
        if (P5 is { } phase && P5Practice == null)
        {
            var effective = member.Health + member.ConfirmedShieldHp;
            if (phase.Elapsed is >= TopP5.BlindFaithAt and < TopP5.CheckAt &&
                effective >= member.MaxHealth * .75f) return true;
            if (phase.Elapsed is >= TopP5.OmegaAt + TopP5OmegaScenario.TargetableAgainAt and < TopP5.BlindFaithAt - 8 &&
                member is ISimPartyMember lastRay && !lastRay.Role.IsTank() && effective >= member.MaxHealth * .4f) return true;
            if (phase.Elapsed >= TopP5.RayTimes[^1] + 6 && phase.Elapsed < TopP5.BlindFaithAt - 2 &&
                member != phase.Holder && effective >= member.MaxHealth * .5f) return true;
        }
        if (P6 is not { Opened: true, Cleared: false, Expired: false } final) return false;
        if (member is not ISimPartyMember finalSeat) return false;
        var upcoming = final.UpcomingDamage(finalSeat.Role);
        var health = member.Health + member.ConfirmedShieldHp;
        if (upcoming is { Action: ActionId.FlashGale } gale && Boss is { } caster &&
            numbers.Hit(new(gale.Action), caster) is { } galeHit &&
            member.Health > galeHit.For(member) * (1 + Core.EnemyActions.IncomingDamage.Variance) &&
            health > member.MaxHealth * .55f) return true;
        if (upcoming != null) return false;
        if (finalSeat.Role.IsTank()) return health > member.MaxHealth * .55f &&
            final.Elapsed is >= 21 and < 34 or >= 55 and < 73 or >= 98 and < 107 or >= 132 and < 147;
        if (final.Elapsed is >= 93 and < 103 && health > member.MaxHealth * .25f &&
            member.HasStatusFromAnySource(150)) return true;
        return health > member.MaxHealth * .42f &&
            final.Elapsed is >= 14 and < 34 or >= 45 and < 73 or >= 91 and < 107 or >= 125 and < 148 or >= 159 and < 171;
    }

    int ICombatEncounter90.ReservedHealingCharges(SimCharacter source)
    {
        if (numbers?.ConfirmsIncomingDamage != true) return 0;
        if (source.Proxy?.ClassJob == 24)
        {
            if (Twins is { TargetReturnsIn: > 0, Elapsed: < 48.5f }) return 1;
            return ((ICombatEncounter90)this).ReserveHealingResource(source) ? 3 : 0;
        }
        if (source.Proxy?.ClassJob != 28) return 0;
        if (P4 is { Elapsed: < 15 } || P5Practice == null && P5 is { Elapsed: < 13 }) return 3;
        if (P4 is { Elapsed: < 32 } || P5Practice == null && P5 is { Elapsed: < TopP5.DeltaAt + 1 }) return 2;
        if (P6 is { Opened: true, Elapsed: >= 60 and < 78 }) return 3;
        if (P6 is { Opened: true, Elapsed: >= 78 and < 84 or >= 123 and < 150 }) return 2;
        return ((ICombatEncounter90)this).ReserveHealingResource(source) ? 1 : 0;
    }

    bool ICombatEncounter90.ReserveHealingResource(SimCharacter source)
    {
        if (numbers?.ConfirmsIncomingDamage != true) return false;
        if (source.Proxy?.ClassJob == 28)
            return Phase == TopZone.P1 && (pantokrator is { Elapsed: < 22 } || loop is { Elapsed: < 42 }) ||
                Twins is { Elapsed: < 19 or >= 67 and < 116 } || Intermission != null ||
                HelloWorld is { Elapsed: >= 12 and < P3.TopHelloWorldState.SecondBlastFromPull or >= 78 and < 118 } ||
                Monitors != null ||
                P4 is { Elapsed: < 49 } ||
                P6 is { Opened: true, Elapsed: < 125 or >= 135 and < 201 } ||
                P5 is { } phase && (VersionLead(phase) is > 0 and <= 35 ||
                    phase.Active is TopP5DeltaScenario && phase.SegmentElapsed is > 7 and < 39 ||
                    P5Practice == null && (phase.Elapsed is > TopP5.SigmaAt - 25 and < TopP5.SigmaAt ||
                        phase.Elapsed is > TopP5.OmegaAt - 25 and < TopP5.OmegaAt ||
                        phase.Elapsed is > TopP5.BlindFaithAt - 25 and < TopP5.CheckAt));
        return Phase == TopZone.P1 && (loop is { Elapsed: < 56.9f } || pantokrator is { Elapsed: < 36 }) ||
            Twins is { Elapsed: < TopP2Twins.SynergyAt or >= 38 and < 54.4f } || Intermission != null || HelloWorld is { Elapsed: < 1.4f or >= 59 and < 99 } ||
            P4 != null || P5 is { Active: not null } ||
            P6 is { Opened: true, Elapsed: >= 100 and < 118 or >= 165 and < 183.5f };
    }

    (SimEnemy Owner, uint Action, float In)? ICombatEncounter90.AssignedHit(SimCharacter member)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true ||
            Member(member) != member || member is not ISimPartyMember seat || member.HasStatus(StatusId.HPPenalty)) return null;
        var swing = numbers.NextSwing(member);
        if (Boss is not { IsActive: true } boss) return swing;
        // The last close tether snaps before the stacks. Cover the entire
        // sequence while the party is still together, using live debuffs.
        if (HelloWorld is { } hello && !seat.Role.IsTank() &&
            TopHelloWorldState.Application + TopHelloWorldState.LinesAt(3) - hello.Elapsed is > 0 and <= 9 and var lead &&
            (member.HasStatus(StatusId.CriticalSynchronization) || member.HasStatus(StatusId.HWPrepRemoteTether)))
            return (boss, ActionId.CriticalSynchronizationBug, lead);
        if (Phase == TopZone.P1 && loop != null && State != null && member.HasStatus(StatusId.Looper))
        {
            var wave = State.Waves[State.Loop.Number(seat.Role) - 1];
            if (loop.Elapsed >= wave.ShowAt && loop.Elapsed < wave.TowerAt &&
                (swing == null || wave.TowerAt - loop.Elapsed < swing.Value.In))
                return (boss, ActionId.StorageViolationSolo, wave.TowerAt - loop.Elapsed);
        }
        if (P4 is { } phase)
            for (var round = 0; round < 3; round++)
            {
                var spread = TopP4.BaitAt(round) + .54f + TopActions.WaveCannonP4Protean.Timing.DamageDelay;
                if (phase.Elapsed >= spread - 2.5f && phase.Elapsed < spread)
                    return (boss, ActionId.WaveCannonP4Protean, spread - phase.Elapsed);
                var stack = TopP4.StackAt(round) + TopActions.WaveCannonP4Stack.Timing.DamageDelay;
                if (phase.Elapsed >= spread && phase.Elapsed < stack)
                    return (boss, ActionId.WaveCannonP4Stack, stack - phase.Elapsed);
            }
        if (P5 is { Active: TopP5SigmaScenario { LastState: { } sigma } } dynamis)
        {
            var clock = dynamis.SegmentElapsed;
            if (clock is >= 21.9f and < 31.02f)
            {
                if (sigma.WaveCannonTargets.Contains(seat.Role))
                    return (boss, ActionId.WaveCannonAoe, 31.02f - clock);
                if (clock < 30.93f) return (boss, ActionId.HyperPulseSigma, 30.93f - clock);
            }
            if (clock is >= 35 and < 43.68f && member.HasStatus(StatusId.Looper))
                return (boss, ActionId.StorageViolationSolo, 43.68f - clock);
            if (clock is >= 59 and < 67.97f && sigma.HandBait.Contains(seat.Role))
                return (boss, ActionId.HyperPulseSigma, 67.97f - clock);
        }
        if (P6 is { Opened: true, Cleared: false, Expired: false } final &&
            final.UpcomingDamage(seat.Role) is { } next) return (boss, next.Action, next.In);
        return swing;
    }

    private float VersionLead(TopP5 phase) => phase.Active switch
    {
        TopP5DeltaScenario => 7f - phase.SegmentElapsed,
        TopP5SigmaScenario => 8.75f - phase.SegmentElapsed,
        TopP5OmegaScenario => 6.15f - phase.SegmentElapsed,
        null when P5Practice == null && phase.Elapsed < TopP5.DeltaAt => TopP5.DeltaAt + 7 - phase.Elapsed,
        null when P5Practice == null && phase.Elapsed < TopP5.SigmaAt => TopP5.SigmaAt + 8.75f - phase.Elapsed,
        null when P5Practice == null && phase.Elapsed < TopP5.OmegaAt => TopP5.OmegaAt + 6.15f - phase.Elapsed,
        _ => float.MaxValue
    };

    private uint? AssignedDebuff(SimCharacter source)
    {
        if (numbers?.ConfirmsIncomingDamage != true || source is not ISimPartyMember seat ||
            source.Proxy is not { } proxy || Boss == null) return null;
        var role = currentWorld!.Party.SwapJobSeat(seat.Role);
        var job = CombatJobCatalog.Find(proxy.ClassJob)?.Role;
        var lead = P5 == null ? float.MaxValue : VersionLead(P5);
        var version = lead is > .55f and < 9.6f;
        var blind = P5 is { Elapsed: >= TopP5.BlindFaithAt and < TopP5.CheckAt - 1 };
        if (P6 is { Opened: true, Cleared: false, Expired: false } final)
        {
            var clock = final.Elapsed;
            if (job == "caster" && clock is >= 5 and < 10 or >= 113 and < 116 && !Boss.HasStatusFromAnySource(1203))
                return 7560;
            if (job == "melee" && !Boss.HasStatusFromAnySource(1195) &&
                (role == PartyRole.MeleeDpsA && clock is >= 5 and < 10 or >= 113 and < 116 ||
                 role == PartyRole.MeleeDpsB && clock is >= 79 and < 82 or >= 179 and < 182))
                return 7549;
        }
        if (job == "caster" && !Boss.HasStatusFromAnySource(1203) &&
            (version || pantokrator is { Elapsed: >= 13 and < 16 } || HelloWorld is { Elapsed: >= 2 and < 6 or >= 109 and < 114 })) return 7560;
        if (job == "melee" && !Boss.HasStatusFromAnySource(1195) &&
            (role == PartyRole.MeleeDpsA && (version || blind || HelloWorld is { Elapsed: >= 109 and < 114 } || pantokrator is { Elapsed: >= 17 and < 20 } ||
                P4 is { Elapsed: >= 12 and < 16 }) ||
             role == PartyRole.MeleeDpsB && (pantokrator is { Elapsed: >= 29 and < 32 } ||
                P4 is { Elapsed: >= 23 and < 27 } || lead is > 1 and < 6))) return 7549;
        return null;
    }

    IEnumerable<EncounterSupport90> ICombatEncounter90.SupportFor(SimCharacter source)
    {
        if (currentWorld == null || currentWorld.Events.Elapsed < PullAt) yield break;
        var now = currentWorld.Events.Elapsed;
        foreach (var request in PlannedSupport(source))
            if (!supportReleases.TryGetValue((source, request.Action), out var time) || now - time >= 3.5f)
                yield return request;
    }

    private IEnumerable<EncounterSupport90> PlannedSupport(SimCharacter source)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true || source.Proxy is not { } actor ||
            currentWorld?.Party.IsBotDriven(source) != true || Member(source) != source ||
            source is not ISimPartyMember seat) yield break;
        var role = currentWorld.Party.SwapJobSeat(seat.Role);
        if (actor.ClassJob == 34 && !source.HasStatusFromAnySource(3853) && !source.HasStatusFromAnySource(3854))
        {
            var encounter = (ICombatEncounter90)this;
            if (encounter.AssignedHit(source) is { In: > .6f and < 3.6f } ||
                currentWorld.Children.OfType<SimEnemy>().Any(enemy =>
                    enemy.Proxy is { Exists: true, IsCasting: true } cast && cast.EntityId == enemy.EntityId &&
                    cast.CastActionId == enemy.Casting.ActionId && cast.TotalCastTime - cast.CurrentCastTime is > .6f and < 3.25f &&
                    encounter.ForecastRaidwide(cast.CastActionId) != 0))
                yield return new(36962, WeaveOnly: true);
        }
        if (Phase == TopZone.P4 && P4 == null && actor.ClassJob == 28 &&
            ((ICombatEncounter90)this).TargetReturnsIn is >= 3 and <= 6)
            yield return new(186);
        if (P4 is { } waveCannons)
        {
            var clock = waveCannons.Elapsed;
            var south = new Vector3(0, 0, 8);
            if (role == PartyRole.MainTank && clock is >= 12 and < 15 or >= 49 and < 52 ||
                role == PartyRole.OffTank && clock is >= 24 and < 27)
                yield return new(7535);
            if (role == PartyRole.MainTank && clock is >= 1 and < 4.5f ||
                role == PartyRole.OffTank && clock is >= 35.5f and < 39)
                yield return new(TankPartyDefense(actor.ClassJob));
            switch (actor.ClassJob)
            {
                case 24:
                    if (clock is >= 6 and < 8.5f && currentWorld.Party.ActiveMembers().Any(p =>
                            p.Health < p.MaxHealth * .85f || p.ConfirmedShieldHp < p.MaxHealth * .1f) ||
                        clock is >= 21 and < 23 ||
                        clock is >= 43.5f and < 46 &&
                        currentWorld.Party.ActiveMembers().Any(p => p.Health < p.MaxHealth * .85f))
                        yield return new(133);
                    if (clock is >= 26.9f and < 29.6f &&
                        currentWorld.Party.ActiveMembers().Count(p => p.Health < p.MaxHealth * .85f) >= 3)
                        yield return new(133);
                    if (clock is >= 12 and < 14.6f or >= 33 and < 36) yield return new(3569, south);
                    if (clock is >= 25 and < 28) yield return new(7433);
                    if (clock is >= 16 and < 19 or >= 36 and < 39 or >= 41 and < 44 ||
                        clock is >= 26 and < 29 && !WaitingForRegroup(source, 16534))
                        yield return new(16534);
                    if (clock is >= 36.5f and < 38.3f &&
                        currentWorld.Party.ActiveMembers().Count(p => p.Health + p.ConfirmedShieldHp < p.MaxHealth * .75f) >= 2)
                        yield return new(124);
                    break;
                case 28:
                    if (clock is >= 2 and < 5 || clock >= TopP4.BaitAt(1) && clock < TopP4.StackAt(1) - 1.5f)
                        yield return new(166);
                    if (clock is >= 4 and < 6.5f) yield return new(16542);
                    if (clock is >= 17 and < 19 or >= 27 and < 29 or >= 37 and < 39 ||
                        clock is >= 6 and < 8.5f or >= 49 and < 52 && currentWorld.Party.ActiveMembers().Any(p =>
                            p.FindStatus(297, source.GameObjectId) is not { } shield ||
                            shield.RemainingTime <= (clock < 10 ? TopP4.FirstProtean : 57) - clock ||
                            p.ConfirmedShieldHp < p.MaxHealth * .075f))
                        yield return new(186);
                    if (clock is >= 12 and < 15 or >= 45 and < 49) yield return new(188, south);
                    if (clock is >= 16 and < 19 or >= 37 and < 40) yield return new(16537);
                    if (clock is >= 19 and < 22) yield return new(16545);
                    if (clock is >= 22 and < 25 or >= 32 and < 35) yield return new(16546);
                    if (clock is >= 26 and < 31) yield return new(25868);
                    if (clock >= TopP4.StackAt(1) - 2.8f && clock < TopP4.StackAt(1) - .75f &&
                        currentWorld.Party.ActiveMembers().Count(p => p.Health + p.ConfirmedShieldHp < p.MaxHealth * .65f) >= 2 ||
                        clock is >= 30.8f and < 34) yield return new(3583);
                    if (clock is >= 41 and < 44) yield return new(16543);
                    break;
                case 40:
                    if (clock is >= 12 and < 15 or >= 46 and < 49) yield return new(24298);
                    if (clock is >= 20 and < 23 or >= 32 and < 35) yield return new(24299);
                    if (clock is >= 23 and < 26) yield return new(24311);
                    if (clock is >= 28 and < 31) yield return new(24310);
                    break;
            }
            yield break;
        }
        if (Monitors is { } monitors)
        {
            var clock = monitors.Elapsed;
            if (role == PartyRole.OffTank && clock is >= 3 and < 7) yield return new(7535);
            if (clock is >= 10.6f and < 13 && TankMitigation(actor.ClassJob, true) is > 0 and var guard &&
                Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) == source)
                yield return new(guard);
            if (actor.ClassJob == 28 && clock is >= .25f and < 3.5f) yield return new(186);
            if (actor.ClassJob == 24 && clock is >= 10.8f and < 13.6f) yield return new(16534);
            if (actor.ClassJob == 28 && clock is >= 10.8f and < 13.6f) yield return new(3583);
            if (actor.ClassJob == 40 && clock is >= 10.8f and < 13.6f) yield return new(24299);
            yield break;
        }
        if (Twins is { } twins)
        {
            var clock = twins.Elapsed;
            if (actor.ClassJob == 24)
            {
                if (clock is >= 7 and < 9.5f && currentWorld.Party.Get(PartyRole.MainTank) is { } main)
                    yield return new(25861, Recipient: main);
                if (clock is >= 9.5f and < 12 && currentWorld.Party.Get(PartyRole.OffTank) is { } other)
                    yield return new(7432, Recipient: other);
                if (clock is >= 56.9f and < 59.3f && currentWorld.Party.Get(PartyRole.MainTank) is { } returningMain &&
                    returningMain.FindStatus(158, source.GameObjectId) == null) yield return new(137, Recipient: returningMain);
                if (clock is >= 59.4f and < 61.5f && currentWorld.Party.Get(PartyRole.OffTank) is { } returningOther &&
                    returningOther.FindStatus(158, source.GameObjectId) == null) yield return new(137, Recipient: returningOther);
                if (clock is >= 67 and < 70 && twins.FirstM != null && twins.Holder(twins.FirstM) is { } longSeries)
                    yield return new(25861, Recipient: longSeries);
                if (clock is >= 70 and < 72 && twins.FirstM != null && twins.Holder(twins.FirstM) is { } lateTank)
                    yield return new(7432, Recipient: lateTank);
            }
            if (TankMitigation(actor.ClassJob, true) is > 0 and var personal)
            {
                if (clock is >= 9 and < 11.5f) yield return new(TankMitigation(actor.ClassJob, false));
                if (clock is >= TopP2Twins.SolarRayAt + 2 and < 15 or >= 63 and < 66 or >= 94.3f and < 97)
                    yield return new(personal);
                if (clock is >= 84 and < 88) yield return new(7531);
                if (role == PartyRole.MainTank && clock is >= 11.5f and < 15 or >= 72 and < 75 ||
                    role == PartyRole.OffTank && clock is >= 20 and < 23 or >= 81 and < 84)
                    yield return new(7535);
                if (actor.ClassJob == 19 && clock is >= 19.5f and < 22 or >= 73 and < 76) yield return new(personal);
                if (role == PartyRole.MainTank && clock is >= 86 and < 89 ||
                    role == PartyRole.OffTank && clock is >= 12 and < 15 or >= 106 and < 110)
                    yield return new(TankPartyDefense(actor.ClassJob));
                if (actor.ClassJob == 19 && clock is >= 91 and < 94) yield return new(22);
                if (actor.ClassJob == 21 && clock is >= 91 and < 94) yield return new(40);
            }
            switch (actor.ClassJob)
            {
                case 24:
                    if (clock is >= 46 and < 48.5f) yield return new(7433);
                    if (clock is >= 49 and < 52.5f) yield return new(133);
                    if (clock is >= 54.4f and < 56.25f) yield return new(16534);
                    if (clock is >= 103 and < 106) yield return new(25862, Vector3.Zero);
                    if (clock is >= 100 and < 103) yield return new(3569, Vector3.Zero);
                    if (clock is >= 104 and < 107) yield return new(16536);
                    if (clock is >= 107 and < 110) yield return new(7433);
                    if (clock is >= 111.8f and < 114.3f) yield return new(16534);
                    if (clock is >= 114 and < 116.5f) yield return new(124);
                    if (twins.Limitless?.MemoryResolved == true && clock is >= 122 and < 125 &&
                        currentWorld.Party.ActiveMembers().Any(m => m.Health < m.MaxHealth * .15f))
                        yield return new(133);
                    break;
                case 28:
                    if (clock is >= 7.9f and < 10.5f) yield return new(16542);
                    if (clock is >= 13 and < 16 && currentWorld.Party.Get(PartyRole.OffTank) is { } partner)
                        yield return new(7434, Recipient: partner);
                    if (clock is >= 17 and < 20) yield return new(16537);
                    if (clock is >= 10.7f and < 13 or >= 53.7f and < 55.5f or >= 80 and < 82.5f or
                        >= 115 and < 117.5f) yield return new(186);
                    if (clock is >= 57 and < 60) yield return new(16542);
                    if (clock is >= 61.5f and < 65 && !WaitingForRegroup(source, 3583) &&
                        currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .75f) >= 3)
                        yield return new(3583);
                    if (clock is >= 101 and < 104) yield return new(16545);
                    if (twins.Limitless?.MemoryResolved == true && clock < 130) yield return new(16537);
                    if (clock is >= 85 and < 88) yield return new(25868);
                    if (clock is >= 113.5f and < 116) yield return new(188, Vector3.Zero);
                    if (clock is >= 108 and < 111 or >= 115 and < 118) yield return new(16546);
                    break;
                case 40:
                    if (clock is >= 9 and < 12 or >= 52 and < 55 or >= 105 and < 109) yield return new(24298);
                    if (clock is >= 16 and < 19 or >= 79 and < 82) yield return new(24302);
                    if (clock is >= 99 and < 102) yield return new(24310);
                    if (clock is >= 103 and < 105.5f) yield return new(24311);
                    break;
            }
            if (clock is >= 108 and < 111 && RangedMitigation(actor.ClassJob) is > 0 and var ranged)
                yield return new(ranged);
            yield break;
        }
        if (HelloWorld is { } hello)
        {
            var clock = hello.Elapsed;
            var beforeSecondBlast = P3.TopHelloWorldState.SecondBlastFromPull - clock;
            if (clock is >= 1.4f and < 4 && currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .8f) >= 3)
            {
                if (actor.ClassJob == 24) yield return new(16534);
                if (actor.ClassJob == 28) yield return new(3583);
            }
            if (actor.ClassJob == 24 && Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) is { } tank)
            {
                if (clock is >= 10 and < 13 or >= 77 and < 80) yield return new(25861, Recipient: tank);
                if (clock is >= 16 and < 19 or >= 35 and < 38 or >= 58 and < 61 or >= 98 and < 101 or >= 106 and < 109)
                    yield return new(7432, Recipient: tank);
            }
            if (TankPartyDefense(actor.ClassJob) is > 0 and var partyDefense)
            {
                if (role == PartyRole.OffTank && clock is >= 1 and < 5 or >= 106 and < 110 ||
                    role == PartyRole.MainTank && clock is >= 28 and < 31)
                    yield return new(partyDefense, WeaveOnly: true);
                if (role == PartyRole.MainTank && clock is >= 4 and < 7 or >= 108 and < 112 ||
                    role == PartyRole.OffTank && clock is >= 92 and < 96)
                    yield return new(7535, WeaveOnly: true);
            }
            switch (actor.ClassJob)
            {
                case 19 or 21 or 32 or 37 when Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) == source:
                    if (clock is >= 8 and < 11 or >= 100 and < 103) yield return new(7531);
                    if (clock is >= 14 and < 17 or >= 54 and < 57 or >= 101 and < 104)
                        yield return new(TankMitigation(actor.ClassJob, true));
                    if (actor.ClassJob == 21 && clock is >= 99 and < 103 && source.Health < source.MaxHealth * .8f)
                        yield return new(3552);
                    if (clock is >= 117.5f and < 119) yield return new(SecondaryDefense(actor.ClassJob));
                    if (clock is >= 34 and < 37) yield return new(TankMitigation(actor.ClassJob, false));
                    break;
                case 24:
                    if (clock is >= 11 and < 14 or >= 103 and < 106) yield return new(3569, Vector3.Zero);
                    if (beforeSecondBlast is > 9 and <= 13 &&
                        currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .8f) >= 3 &&
                        source.FindStatus(150, source.GameObjectId) == null) yield return new(133);
                    if (clock is >= 41 and < 45) yield return new(25862, Vector3.Zero);
                    if (clock is >= 46 and < 49) yield return new(16536);
                    if (clock is >= 107 and < 110) yield return new(7433);
                    if (clock is >= 9.8f and < 12.7f or >= 34 and < 37 or >= 56 and < 59 or >= 77 and < 80 or
                        >= 98 and < 101 or >= 117.5f and < 119) yield return new(16534);
                    break;
                case 28:
                    if (clock is >= 4 and < 7 or >= 108 and < 111) yield return new(16542);
                    if (beforeSecondBlast is > 6.5f and <= 13.5f &&
                        currentWorld.Party.ActiveMembers().Count(m =>
                            m.FindStatus(297, source.GameObjectId) is not { } shield ||
                            shield.RemainingTime <= beforeSecondBlast + 1) >= 3)
                        yield return new(186);
                    if (beforeSecondBlast is > 1.5f and <= 6) yield return new(188, Vector3.Zero);
                    if (clock is >= 1 and < 3.8f or >= 106 and < 109) yield return new(186);
                    if (clock is >= 109 and < 113) yield return new(188, Vector3.Zero);
                    if (clock is >= 9.6f and < 12 or >= 117.5f and < 119) yield return new(3583);
                    if (clock is >= 33 and < 36 or >= 97 and < 100) yield return new(16543);
                    if (clock is >= 67 and < 70) yield return new(16545);
                    if (clock is >= 70 and < 73) yield return new(25868);
                    if (clock is >= 73 and < 76 or >= 77.5f and < 80) yield return new(16546);
                    break;
                case 40:
                    if (clock is >= 2 and < 5 or >= 46 and < 49 or >= 107 and < 110) yield return new(24298);
                    if (clock is >= 5 and < 8 or >= 68 and < 71) yield return new(24302);
                    if (clock is >= 44 and < 46) yield return new(24310);
                    if (clock is >= 66 and < 68) yield return new(24311);
                    break;
                case 23 or 31 or 38:
                    if (clock is >= 29 and < 32 or >= 88 and < 91) yield return new(RangedMitigation(actor.ClassJob));
                    break;
            }
            yield break;
        }
        if (P6 is { Opened: true, Cleared: false, Expired: false } final)
        {
            var clock = final.Elapsed;
            switch (actor.ClassJob)
            {
                case 19 or 21 or 32 or 37:
                    // The ten-second debuff must reach the 88.84 / 122.51 snapshots.
                    // Retry past the invulnerability weave if the first slot was busy.
                    if (role == PartyRole.MainTank && clock is >= 79.2f and < 87.7f ||
                        role == PartyRole.OffTank && clock is >= 113 and < 121.4f)
                        yield return new(CombatEnemyAreaMitigation.Action);
                    if (clock is >= 25 and < 27 ||
                        role == PartyRole.MainTank && clock is >= 147 and < 151 ||
                        role == PartyRole.OffTank && clock is >= 115 and < 119) yield return new(7531);
                    if (clock is >= 37 and < 40 or >= 151 and < 154)
                        yield return new(SecondaryDefense(actor.ClassJob));
                    if (clock is >= 40 and < 42.9f or >= 119.5f and < 122 or >= 154 and < 156.8f)
                        yield return new(TankMitigation(actor.ClassJob, true));
                    if (clock is >= 110 and < 113) yield return new(TankMitigation(actor.ClassJob, false));
                    if (clock is >= 80 and < 87) yield return new(Invulnerability(actor.ClassJob));
                    if (clock is >= 90 and < 93 && source.Health < source.MaxHealth * .65f && actor.ClassJob == 21)
                        yield return new(3552);
                    // A barrier issued before the two proteans is spent before the charge.
                    if (role == PartyRole.OffTank && actor.ClassJob is 19 or 21 && clock is >= 83.25f and < 87.7f)
                        yield return new(TankPartyDefense(actor.ClassJob));
                    if (role == PartyRole.MainTank && clock is >= 30 and < 33 or >= 137 and < 140 ||
                        role == PartyRole.OffTank && (clock is >= 173 and < 178 ||
                            actor.ClassJob is 32 or 37 && clock is >= 75 and < 78))
                        yield return new(TankPartyDefense(actor.ClassJob), WeaveOnly: true);
                    if (role == PartyRole.MainTank && clock is >= 4 and < 7 or >= 150 and < 154 ||
                        role == PartyRole.OffTank && clock is >= 36 and < 40 or >= 179 and < 182)
                        yield return new(7535, WeaveOnly: true);
                    break;
                case 24:
                    if (clock is >= 1 and < 4 or >= 94 and < 97 or >= 185 and < 189) yield return new(3569, Vector3.Zero);
                    var tank = currentWorld.Party.ActiveMembers().FirstOrDefault(m => m.Proxy?.ClassJob == 21)
                        ?? currentWorld.Party.Get(PartyRole.MainTank);
                    if (tank != null)
                    {
                        if (clock is >= 38 and < 41 or >= 117 and < 120) yield return new(25861, Recipient: tank);
                        if (clock is >= 36 and < 39 or >= 115 and < 118)
                            yield return new(7432, Recipient: tank);
                        if (clock is >= 151 and < 154)
                            yield return new(7432, Recipient: currentWorld.Party.Get(PartyRole.OffTank) ?? tank);
                        if (clock is >= 90 and < 93 && tank.Health < tank.MaxHealth * .5f)
                            yield return new(140, Recipient: tank);
                    }
                    if (clock is >= 103 and < 106) yield return new(16536);
                    if (clock is >= 111 and < 114 or >= 173 and < 176) yield return new(7433);
                    if (clock is >= 179 and < 182.2f) yield return new(25862, Vector3.Zero);
                    if (clock is >= 13 and < 15 or >= 44.4f and < 47 or >= 83.4f and < 86 or >= 90 and < 92.5f or
                        >= 117 and < 119.5f or >= 124 and < 126 or >= 158.1f and < 161 or >= 183 and < 186)
                        yield return new(16534);
                    break;
                case 28:
                    bool NeedsBarrier(float through) => currentWorld!.Party.ActiveMembers().Any(m =>
                        m is ISimPartyMember slot && !slot.Role.IsTank() &&
                        (m.FindStatus(297, source.GameObjectId) is not { } barrier ||
                         barrier.RemainingTime <= through - clock || m.ConfirmedShieldHp < m.MaxHealth * .075f));
                    if (clock is >= 180.35f and < 185) yield return new(25868);
                    if (clock is >= 81.4f and < 82.6f or >= 182.4f and < 183.9f) yield return new(7561);
                    if (clock is >= 187 and < 196) yield return new(166);
                    if (clock is >= 4 and < 8.5f && NeedsBarrier(13) ||
                        clock is >= 82.65f and < 85.5f && NeedsBarrier(88.84f) ||
                        clock is >= 107 and < 110 && NeedsBarrier(117) ||
                        clock is >= 132 and < 138 && NeedsBarrier(157.1f) ||
                        clock is >= 56 and < 60 or >= 193 and < 196)
                        yield return new(186);
                    if (clock is >= 7 and < 11 or >= 109 and < 114 or >= 169 and < 172) yield return new(16542, WeaveOnly: true);
                    if (clock is >= 71 and < 76) yield return new(16538);
                    if (clock is >= 37 and < 40) yield return new(188, new(-6, 0, 6));
                    if (clock is >= 78 and < 81 or >= 112 and < 115) yield return new(188, new(0, 0, 5));
                    if (clock is >= 150 and < 153)
                    {
                        var dive = TopP6Ai.Point(final.SecondDiveDirection, 5);
                        yield return new(188, new(dive.X, 0, dive.Y));
                    }
                    if (clock is >= 191.8f and < TopP6.FlareHit - 1.5f)
                    {
                        var stack = TopP6Ai.FlareStack(currentWorld.Party, final.Flares);
                        yield return new(188, new(stack.X, 0, stack.Y));
                    }
                    if (clock is >= 12.6f and < 16 or >= 83.25f and < 86 or >= 117 and < 120) yield return new(3583);
                    if (clock is >= 14 and < 18 or >= 158 and < 162) yield return new(16543, WeaveOnly: true);
                    if (clock is >= 84 and < 87.7f &&
                        currentWorld.Party.ActiveMembers().Any(p => p.Health + p.ConfirmedShieldHp < p.MaxHealth))
                        yield return new(16543);
                    if (clock is >= 35 and < 38 or >= 170 and < 173) yield return new(16545);
                    if (clock is >= 38 and < 40) yield return new(25868);
                    if (clock is >= 40 and < 43 or >= 48 and < 51 or >= 174 and < 176.4f or >= 185 and < 188)
                        yield return new(16546);
                    if (clock is >= 83.5f and < 86.5f or >= 117 and < 120 or >= 183.5f and < 186.3f ||
                        clock is >= 171 and < 174 && NeedsBarrier(182))
                        yield return new(186);
                    break;
                case 40:
                    if (clock is >= 3 and < 6 or >= 37 and < 40 or >= 74 and < 77 or >= 107 and < 110 or >= 148 and < 151 or >= 184 and < 187)
                        yield return new(24298);
                    if (clock is >= 20 and < 23 or >= 84 and < 87 or >= 169 and < 171.5f) yield return new(24302);
                    if (clock is >= 40 and < 43 or >= 171.5f and < 175) yield return new(24311);
                    if (clock is >= 27 and < 30 or >= 153 and < 156) yield return new(24310);
                    break;
                case 23 or 31 or 38:
                    if (clock is >= 75 and < 78 or >= 174 and < 176.4f)
                        yield return new(RangedMitigation(actor.ClassJob));
                    break;
            }
            yield break;
        }
        if (Phase == TopZone.P5 && P5 is { } dynamis)
        {
            var lead = VersionLead(dynamis);
            var clock = dynamis.SegmentElapsed;
            foreach (var request in RaySupport(dynamis, source, actor.ClassJob)) yield return request;
            if (P5Practice == null && dynamis.Elapsed is >= 252 and < 256.3f)
            {
                if (actor.ClassJob == 24)
                {
                    if (dynamis.Elapsed < 253.5f) yield return new(7561);
                    if (dynamis.Elapsed >= 254 && currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .8f) >= 2)
                    {
                        yield return new(16534);
                        yield return new(133);
                    }
                }
                if (actor.ClassJob == 28) yield return new(3583);
            }
            if (P5Practice == null && dynamis.Elapsed is >= 79.7f and < 83 or >= 168 and < 171)
            {
                if (actor.ClassJob == 24 && currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .8f) >= 3)
                    yield return new(16534);
                if (actor.ClassJob == 28)
                {
                    yield return new(16542);
                    yield return new(16543);
                }
            }
            if (P5Practice == null && dynamis.Elapsed is >= 86 and < 93 or >= 175 and < 182 &&
                currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .85f) >= 3)
            {
                if (actor.ClassJob == 24)
                {
                    yield return new(16534);
                    if (source.FindStatus(150, source.GameObjectId) == null) yield return new(133);
                }
                if (actor.ClassJob == 28) yield return new(3583);
            }
            var raidwide = lead is > .7f and < 7.5f;
            var blind = P5Practice == null && dynamis.Elapsed is >= TopP5.BlindFaithAt and < TopP5.CheckAt;
            if (lead is > .7f and < 14.4f || blind)
            {
                if (TankPartyDefense(actor.ClassJob) is > 0 and var group &&
                    (actor.ClassJob is 19 or 21 || lead < 10 || blind))
                    yield return new(group);
                if (RangedMitigation(actor.ClassJob) is > 0 and var ranged) yield return new(ranged);
            }
            if (raidwide || blind)
            {
                if (role == PartyRole.MainTank && lead is > 2 and <= 6 ||
                    role == PartyRole.OffTank && (lead is > 1 and <= 3 && !Boss!.ActiveStatusSnapshot.Any(s => s.StatusId == 1193) || blind))
                    yield return new(7535);
                switch (actor.ClassJob)
                {
                    case 24:
                        if (P5Practice != null || dynamis.Active is TopP5DeltaScenario or TopP5OmegaScenario || blind)
                            yield return new(16536);
                        if (lead is >= 3 and <= 5 || blind) yield return new(3569, Vector3.Zero);
                        break;
                    case 28:
                        if (lead > 4) yield return new(166);
                        if (P5Practice != null || dynamis.Active is TopP5SigmaScenario || blind) yield return new(25868);
                        if (lead > 1 && !source.HasStatusFromAnySource(299)) yield return new(188, Vector3.Zero);
                        if ((lead is > 2.2f and < 6 || blind && dynamis.Elapsed < TopP5.CheckAt - 2.2f) &&
                            currentWorld.Party.ActiveMembers().Count(m => m.FindStatus(297, source.GameObjectId) == null) >= 3)
                            yield return new(186, BarrierFor: blind && Boss != null &&
                                numbers.Hit(TopActions.BlindFaith, Boss) is { } hit
                                ? (hit, TopP5.CheckAt - dynamis.Elapsed + TopActions.BlindFaith.Timing.DamageDelay) : null);
                        if (lead is > .8f and < 3.5f) yield return new(16538);
                        break;
                    case 40:
                        yield return new(24298);
                        yield return new(24310);
                        break;
                }
            }
            if (lead is < -.1f and > -5.5f)
            {
                if (actor.ClassJob == 24) { yield return new(16534); yield return new(133); }
                if (actor.ClassJob == 28) { yield return new(3583); yield return new(16537); }
                if (actor.ClassJob == 40) yield return new(24299);
            }
            if (dynamis.Active is TopP5DeltaScenario)
            {
                if (actor.ClassJob == 24)
                {
                    if (clock is >= 21 and < 24) yield return new(133);
                    if (clock is >= 30 and < 33) yield return new(25862, Vector3.Zero);
                    if (clock is >= 36 and < 40 or >= 42 and < 45) yield return new(16534);
                }
                if (actor.ClassJob == 28)
                {
                    if (clock is >= 21 and < 24 or >= 33 and < 36) yield return new(186);
                    if (clock is >= 28 and < 31) yield return new(16545);
                    if (clock is >= 33 and < 36 or >= 42 and < 45) yield return new(16546);
                    if (clock is >= 36 and < 39) yield return new(188, Vector3.Zero);
                }
            }
            if (dynamis.Active is TopP5OmegaScenario)
            {
                if (actor.ClassJob == 24)
                {
                    if (clock is >= 42 and < 45) yield return new(25862, Vector3.Zero);
                    if (clock is >= 47 and < 50) yield return new(7433);
                    if (clock is >= 49 and < 52 or >= 62 and < 63.5f) yield return new(16534);
                }
                if (actor.ClassJob == 28)
                {
                    if (clock is >= 43 and < 46) yield return new(16545);
                    if (clock is >= 49 and < 52 or >= 62 and < 63.5f) yield return new(16546);
                }
            }
            if (dynamis.Active is TopP5SigmaScenario)
            {
                var injured = currentWorld.Party.ActiveMembers().Count(m =>
                    m.Health + m.ConfirmedShieldHp < m.MaxHealth * .75f);
                if (actor.ClassJob == 24)
                {
                    if (clock is >= 33.7f and < 36.5f && injured >= 2) yield return new(16534);
                    if (clock is >= 37 and < 39.8f && injured >= 2) yield return new(124);
                    if (clock is >= 46.5f and < 49.5f && injured >= 2) yield return new(133);
                    if (clock is >= 50 and < 53.5f &&
                        currentWorld.Party.ActiveMembers().Count(m => m.Health < m.MaxHealth * .75f) >= 2)
                    {
                        yield return new(16534);
                        yield return new(124);
                    }
                }
                if (actor.ClassJob == 28)
                {
                    if (clock is >= 47.5f and < 52.5f && injured >= 2) yield return new(16543);
                    if (clock is >= 16.5f and < 19.5f or >= 36.5f and < 39 or >= 48 and < 50)
                        yield return new(186);
                    if (clock is >= 34 and < 36.5f && injured >= 2) yield return new(3583);
                }
                if (actor.ClassJob == 40 && clock is >= 34 and < 37 && injured >= 2) yield return new(24299);
            }
            if (Boss?.Targetable != true) yield break;
            if (TankMitigation(actor.ClassJob, true) is > 0 and var shortAction)
            {
                if (dynamis.NeedsSwap(source)) yield break;
                if (dynamis.Active is TopP5OmegaScenario && dynamis.Holder == source &&
                    dynamis.SegmentElapsed is >= 14 and < 18) yield return new(shortAction);
            }
            yield break;
        }
        if (Intermission is { } intermission)
        {
            var lead = P3.TopIntermission.SnipersAt - intermission.Elapsed;
            if (actor.ClassJob == 24 && lead is > 21 and <= 26 &&
                currentWorld.Party.ActiveMembers().Any(m => m.Health < m.MaxHealth * .95f))
            {
                yield return new(16534);
                if (!source.HasStatusFromAnySource(150)) yield return new(133);
            }
            if (actor.ClassJob == 28 && lead is > 21 and <= 23) yield return new(186);
            if (role == PartyRole.MainTank && lead is > 12 and <= 16) yield return new(TankPartyDefense(actor.ClassJob));
            if (lead is > 8 and <= 10)
            {
                if (RangedMitigation(actor.ClassJob) is > 0 and var ranged) yield return new(ranged);
                if (actor.ClassJob == 40) yield return new(24298);
            }
            yield break;
        }
        if (Phase != TopZone.P1) yield break;
        if (pantokrator == null)
        {
            if (loop == null) yield break;
            var clock = loop.Elapsed;
            if (route == null && State != null && clock > State.Waves[^1].BlasterAt + .7f) yield break;
            if (clock is >= 1 and < 20 && Boss != null && ((IPartyEnmitySource)this).EnmityHolder(Boss) is { } main)
            {
                if (clock is >= 1 and < 4 && role.IsTank()) yield return new(7531, WeaveOnly: true);
                if (main == source && clock is >= 2 and < 5 && TankMitigation(actor.ClassJob, true) is > 0 and var shortAction)
                    yield return new(shortAction);
                if (actor.ClassJob == 24 && clock is >= 1 and < 4) yield return new(25861, Recipient: main);
                if (actor.ClassJob == 24 && clock is >= 13 and < 16) yield return new(7432, Recipient: main);
            }
            if (actor.ClassJob == 24)
            {
                if (clock is >= 15 and < 17.6f &&
                    currentWorld.Party.ActiveMembers().Any(m => m.Health + m.ConfirmedShieldHp < m.MaxHealth * .75f) ||
                    route != null && clock is >= 59 and < 61) yield return new(133);
                if (clock is >= 37 and < 39) yield return new(7433);
                if (clock is >= 39 and < 42 or >= 48 and < 51 || route != null && clock is >= 61 and < 63.9f)
                    yield return new(16534);
            }
            if (actor.ClassJob == 28)
            {
                // The fairy returns before the first Whispering Dawn at 36s.
                if (clock is >= .35f and < 2.2f) yield return new(3587, WeaveOnly: true);
                if (clock is >= 15 and < 17.6f) yield return new(186);
                if (clock is >= 36 and < 39) yield return new(16537);
                if (clock is >= 39 and < 42 or >= 48 and < 51) yield return new(3583);
                if (clock is >= 46 and < 49) yield return new(16543);
            }
            yield break;
        }
        var time = pantokrator.Elapsed;
        var first = new TopMissileWave(0).HitAt;
        switch (actor.ClassJob)
        {
            case 19 or 21 or 32 or 37:
                if (role == PartyRole.MainTank && time is >= 14 and < 17 ||
                    role == PartyRole.OffTank && time is >= 27 and < 30) yield return new(7535);
                if (role == PartyRole.MainTank && time is >= 21 and < 23 ||
                    role == PartyRole.OffTank && time is >= 31 and < 34) yield return new(TankPartyDefense(actor.ClassJob));
                if (time is >= 43 and < 45 && actor.ClassJob is 19 or 21) yield return new(actor.ClassJob == 19 ? 30u : 43u);
                if (time is >= 40 and < 42 && actor.ClassJob is not (19 or 21)) yield return new(7531);
                if (time is >= 43.3f and < 46) yield return new(TankMitigation(actor.ClassJob, true));
                break;
            case 24:
                if (time is >= 1 and < 3.7f) yield return new(133);
                if (time is >= 3.7f and < 6.4f) yield return new(16534);
                if (time is >= 9 and < 12) yield return new(3569, Vector3.Zero);
                if (time >= first - 1.6f && time < first + 1.6f) yield return new(25862, Vector3.Zero);
                if (time >= first + 1.6f && time < first + 5) yield return new(16536);
                if (time is >= 18 and < 21 or >= 24 and < 27 or >= 30 and < 33 or >= 36 and < 39) yield return new(16534);
                if (time is >= 29.8f and < 33) yield return new(7433);
                break;
            case 28:
                if (time is >= 2.2f and < 5) yield return new(186);
                if (time is >= 8 and < 11) yield return new(166);
                if (time >= first - 4 && time < first - .5f) yield return new(16545);
                if (time is >= 19 and < 22) yield return new(188, Vector3.Zero);
                if (time is >= 25 and < 28) yield return new(16542);
                if (time is >= 30 and < 34) yield return new(3583);
                if (time >= first - 1 && time < first + 2) yield return new(25868);
                if (time >= first && time < first + 2.2f || time >= first + 11 && time < first + 13.2f)
                    yield return new(16546);
                break;
            case 40:
                if (time is >= 2.5f and < 5) yield return new(24302);
                if (time is >= 5 and < 7.5f) yield return new(24310);
                if (time is >= 7.5f and < 10) yield return new(24298);
                if (time is >= 10 and < 13) yield return new(24311);
                break;
            case 23 or 31 or 38:
                if (time >= first + 4 && time < first + 7)
                    yield return new(RangedMitigation(actor.ClassJob));
                break;
        }
    }
}
