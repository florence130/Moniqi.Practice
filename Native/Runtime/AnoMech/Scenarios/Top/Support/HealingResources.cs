using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    int ICombatEncounter90.ReservedHealingCharges(SimCharacter source)
    {
        if (numbers?.ConfirmsIncomingDamage != true)
            return 0;
        if (source.Proxy?.ClassJob == 24)
        {
            if (Twins is { TargetReturnsIn: > 0, Elapsed: < 48.5f })
                return 1;
            return ((ICombatEncounter90)this).ReserveHealingResource(source) ? 3 : 0;
        }
        if (source.Proxy?.ClassJob != 28)
            return 0;
        if (P4 is { Elapsed: < 15 } || P5Practice == null && P5 is { Elapsed: < 13 })
            return 3;
        if (P4 is { Elapsed: < 32 } || P5Practice == null && P5 is { Elapsed: < TopP5.DeltaAt + 1 })
            return 2;
        if (P6 is { Opened: true, Elapsed: >= 60 and < 78 })
            return 3;
        if (P6 is { Opened: true, Elapsed: >= 78 and < 84 or >= 123 and < 150 })
            return 2;
        return ((ICombatEncounter90)this).ReserveHealingResource(source) ? 1 : 0;
    }

    bool ICombatEncounter90.ReserveHealingResource(SimCharacter source)
    {
        if (numbers?.ConfirmsIncomingDamage != true)
            return false;
        if (source.Proxy?.ClassJob == 28)
            return Phase == TopZone.P1 && (pantokrator is { Elapsed: < 22 } || loop is { Elapsed: < 42 }) ||
                Twins is { Elapsed: < 19 or >= 67 and < 116 } || Intermission != null ||
                HelloWorld is { Elapsed: >= 12 and < P3.TopHelloWorldState.SecondBlastFromPull or >= 78 and < 118 } ||
                Monitors != null ||
                P4 is { Elapsed: < 49 } ||
                P6 is { Opened: true, Elapsed: < 125 or >= 135 and < 201 } ||
                P5 is { } phase && ReserveForDynamis(phase);
        return Phase == TopZone.P1 && (loop is { Elapsed: < 56.9f } || pantokrator is { Elapsed: < 36 }) ||
            Twins is { Elapsed: < TopP2Twins.SynergyAt or >= 38 and < 54.4f } || Intermission != null || HelloWorld is { Elapsed: < 1.4f or >= 59 and < 99 } ||
            P4 != null || P5 is { Active: not null } ||
            P6 is { Opened: true, Elapsed: >= 100 and < 118 or >= 165 and < 183.5f };
    }

    private bool ReserveForDynamis(TopP5 phase) =>
        VersionLead(phase) is > 0 and <= 35 ||
        phase.Active is TopP5DeltaScenario && phase.SegmentElapsed is > 7 and < 39 ||
        P5Practice == null && (phase.Elapsed is > TopP5.SigmaAt - 25 and < TopP5.SigmaAt ||
            phase.Elapsed is > TopP5.OmegaAt - 25 and < TopP5.OmegaAt ||
            phase.Elapsed is > TopP5.BlindFaithAt - 25 and < TopP5.CheckAt);
}
