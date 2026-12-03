using System;
using System.Linq;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrEnvironmentPresentation
{
    internal const uint EyeShowState = 0x00020001;
    internal const uint EyeHideCandidate = 0x00040004;
    internal sealed record EyePlan(byte Index, Vec2 Position, float ShowAt, float ResolveAt);
    public bool RequiresLayoutReset { get; private set; }
    private byte shownIndex;
    public bool NativeValidated => false;
    public string Limitation => "Static resting hide is asset-derived and awaits native visual validation; no server-observed hide state is claimed.";

    internal static EyePlan? Plan(DsrEncounter encounter)
    {
        var phase = encounter.Phase;
        if (phase is not (Rules.Phase.P2Thordan or Rules.Phase.P5Thordan)) return null;
        var resolve = encounter.Timeline.FirstOrDefault(e => e.Kind == "Mechanic" &&
            (phase == Rules.Phase.P2Thordan ? e.Component == "P2SanctityOfTheWard1Gaze" :
                e.Component == "P5DeathOfTheHeavensGaze" && e.Name == "Gaze"));
        if (resolve == null) return null;
        var show = phase == Rules.Phase.P2Thordan ? resolve.At - 9.4f :
            encounter.Timeline.First(e => e.Name == "P5DeathOfTheHeavensGaze").At;
        return new((byte)encounter.GazeEyeIndex, encounter.GazeEyePosition, show, resolve.At);
    }

    public bool TryShow(DsrEncounter encounter, Action<uint, byte> addEffect)
    {
        var plan = Plan(encounter);
        if (RequiresLayoutReset || plan == null || encounter.Time < plan.ShowAt || encounter.Time >= plan.ResolveAt) return false;
        RequiresLayoutReset = true;
        shownIndex = plan.Index;
        addEffect(EyeShowState, plan.Index);
        return true;
    }

    public bool TryClear(Action<uint, byte> addEffect)
    {
        if (!RequiresLayoutReset) return true;
        addEffect(EyeHideCandidate, shownIndex);
        RequiresLayoutReset = false;
        return true;
    }
}

