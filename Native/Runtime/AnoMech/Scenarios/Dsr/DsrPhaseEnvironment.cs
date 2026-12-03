using System;
using System.Collections.Generic;
using AnoMech.Core.SimObjects;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed record DsrDirectorCue(float At, uint Category, uint Arg1, uint Arg2 = 0);
internal sealed record DsrEnvironmentPreset(byte? Weather, ushort Bgm, IReadOnlyList<DsrDirectorCue> Cues, string Limitation = "Reference environment; native phase visuals remain unvalidated.");

internal sealed class DsrPhaseEnvironment
{
    internal const uint Layout = 0x80000016, MapChange = 0x8000001F, LockoutTime = 0x80000004, Commence = 0x40000001;
    internal const uint TimeLimitSeconds = 120 * 60;
    private int generation;
    private ushort currentBgm;

    internal static DsrEnvironmentPreset Preset(Rules.Phase phase) => phase switch
    {
        Rules.Phase.P1Knights => new(2, 920, [new(0, Layout, 0, 1), new(0, MapChange, 758)]),
        Rules.Phase.P1PureHeart => new(2, 920, [new(0, Layout, 0, 0x14), new(0, MapChange, 758)],
            "Training preset rebases the observed P1 prison layout to this standalone phase; original transition timing is not asserted."),
        Rules.Phase.P2Thordan => new(45, 921, [new(0, Layout, 0, 0x1E), new(0, MapChange, 765), new(0, LockoutTime, 0x1AF3),
            new(23.29f, Layout, 0, 0x25), new(92.01f, Layout, 0, 0x2F), new(154.11f, Layout, 0, 0x39)]),
        Rules.Phase.P3Nidhogg => new(3, 922, [new(.09f, Layout, 0, 0x48), new(4.10f, MapChange, 758)]),
        Rules.Phase.P4Eyes => new(3, 923, [new(.07f, Layout, 0, 0x5A), new(.10f, MapChange, 758)],
            "P4 weather is explicitly unverified in the reference implementation."),
        Rules.Phase.P5Thordan => new(46, 925, [new(.20f, Layout, 0, 0x64), new(.20f, MapChange, 765)]),
        Rules.Phase.P6Dragons => new(3, 926, [new(.21f, Layout, 1, 0x2D), new(.21f, MapChange, 758), new(134.85f, Layout, 1, 0x3C)]),
        Rules.Phase.P4Rescue => new(null, 924, [], "Hallowed Halls is mapped to the intro revisit; standalone rescue weather/layout remain unknown."),
        Rules.Phase.P7DragonKing => new(null, 907, [], "Revenge Twofold (Orchestral Version) is mapped to Dragon-king Thordan; standalone P7 weather/layout remain unknown."),
        _ => new(null, 0, [], "No source-backed environment preset is available; existing environment is retained."),
    };

    internal static IPhase InitialPhase(DsrStart start)
    {
        var preset = Preset((Rules.Phase)start);
        return new Phase(DsrZone.Instance, start.ToString(), preset.Weather, preset.Bgm);
    }

    internal void Begin(SimWorld world, Rules.Phase phase, bool naturalTransition)
    {
        var epoch = ++generation;
        world.Map.CancelPendingDirectorUpdates();
        var preset = Preset(phase);
        if (!naturalTransition)
        {
            world.Map.DirectorUpdate(Commence, TimeLimitSeconds);
            world.Map.DirectorUpdate(LockoutTime, TimeLimitSeconds);
        }
        if (naturalTransition)
        {
            world.Map.SetPhaseWeather(preset.Weather, false);
            if (preset.Bgm != 0 && preset.Bgm != currentBgm && !Plugin.Config.SuppressBgm) world.PlayBgm(preset.Bgm);
        }
        if (preset.Bgm != 0) currentBgm = preset.Bgm;
        foreach (var cue in preset.Cues)
        {
            world.Events.Add(cue.At, () =>
            {
                if (generation != epoch) return;
                var value = cue.Category == LockoutTime ? (uint)Math.Max(0, TimeLimitSeconds - world.Events.Elapsed) : cue.Arg1;
                world.Map.DirectorUpdate(cue.Category, value, cue.Arg2);
            });
        }
    }

    internal void End(SimWorld world)
    {
        generation++;
        currentBgm = 0;
        world.Map.CancelPendingDirectorUpdates();
    }
}
