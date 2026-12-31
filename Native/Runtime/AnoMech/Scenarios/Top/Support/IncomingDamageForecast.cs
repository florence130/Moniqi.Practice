using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    uint ICombatEncounter90.ForecastRaidwide(uint cast) => cast switch
    {
        ActionId.CosmoMemoryM => ActionId.CosmoMemoryP2,
        ActionId.BlueScreen => ActionId.BlueScreenEffect,
        ActionId.BlindFaith => ActionId.BlindFaithEffect,
        ActionId.HelloWorld or ActionId.CriticalError or ActionId.RunMiDeltaVersion or
            ActionId.RunMiSigmaVersion or ActionId.RunMiOmegaVersion or ActionId.CosmoMemory or ActionId.MagicNumber => cast,
        _ => 0
    };

    (SimEnemy Owner, uint Action, float In)? ICombatEncounter90.AssignedHit(SimCharacter member)
    {
        if (!moveParty || numbers?.ConfirmsIncomingDamage != true ||
            Member(member) != member || member is not ISimPartyMember seat || member.HasStatus(StatusId.HPPenalty))
            return null;
        var swing = numbers.NextSwing(member);
        if (Boss is not { IsActive: true } boss)
            return swing;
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
        if (P4 is { } phase && WaveCannonHit(boss, phase.Elapsed) is { } waveHit)
            return waveHit;
        if (P5 is { } dynamis && SigmaHit(dynamis, boss, member, seat.Role) is { } sigmaHit)
            return sigmaHit;
        if (P6 is { Opened: true, Cleared: false, Expired: false } final &&
            final.UpcomingDamage(seat.Role) is { } next)
            return (boss, next.Action, next.In);
        return swing;
    }

    private static (SimEnemy Owner, uint Action, float In)? WaveCannonHit(SimEnemy boss, float clock)
    {
        for (var round = 0; round < 3; round++)
        {
            var spread = TopP4.BaitAt(round) + .54f + TopActions.WaveCannonP4Protean.Timing.DamageDelay;
            if (clock >= spread - 2.5f && clock < spread)
                return (boss, ActionId.WaveCannonP4Protean, spread - clock);
            var stack = TopP4.StackAt(round) + TopActions.WaveCannonP4Stack.Timing.DamageDelay;
            if (clock >= spread && clock < stack)
                return (boss, ActionId.WaveCannonP4Stack, stack - clock);
        }
        return null;
    }

    private static (SimEnemy Owner, uint Action, float In)? SigmaHit(TopP5 dynamis, SimEnemy boss, SimCharacter member, PartyRole role)
    {
        if (dynamis.Active is not TopP5SigmaScenario { LastState: { } sigma })
            return null;
        var clock = dynamis.SegmentElapsed;
        if (clock is >= 21.9f and < 31.02f)
        {
            if (sigma.WaveCannonTargets.Contains(role))
                return (boss, ActionId.WaveCannonAoe, 31.02f - clock);
            if (clock < 30.93f)
                return (boss, ActionId.HyperPulseSigma, 30.93f - clock);
        }
        if (clock is >= 35 and < 43.68f && member.HasStatus(StatusId.Looper))
            return (boss, ActionId.StorageViolationSolo, 43.68f - clock);
        if (clock is >= 59 and < 67.97f && sigma.HandBait.Contains(role))
            return (boss, ActionId.HyperPulseSigma, 67.97f - clock);
        return null;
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
            source.Proxy is not { } proxy || Boss == null)
            return null;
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
            (version || pantokrator is { Elapsed: >= 13 and < 16 } || HelloWorld is { Elapsed: >= 2 and < 6 or >= 109 and < 114 }))
            return 7560;
        if (job == "melee" && !Boss.HasStatusFromAnySource(1195) &&
            (role == PartyRole.MeleeDpsA && (version || blind || HelloWorld is { Elapsed: >= 109 and < 114 } || pantokrator is { Elapsed: >= 17 and < 20 } ||
                P4 is { Elapsed: >= 12 and < 16 }) ||
             role == PartyRole.MeleeDpsB && (pantokrator is { Elapsed: >= 29 and < 32 } ||
                P4 is { Elapsed: >= 23 and < 27 } || lead is > 1 and < 6)))
            return 7549;
        return null;
    }
}
