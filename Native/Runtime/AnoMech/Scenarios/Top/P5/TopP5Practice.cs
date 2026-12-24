using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;

namespace AnoMech.Scenarios.Top.P5;

internal enum TopP5Strategy { Standard, Mlm }

// Only direct entries use the nearest observed HP and gauge at the fragment's
// clock origin. The continuous route carries its live boss and party throughout.
internal sealed record TopP5Practice(TopCheckpoint Checkpoint, string Id, string Name, string Strategy,
    uint InitialHealth, float Gauge, float Departure, float Duration, int LastTransfer)
{
    internal static readonly TopP5Practice Delta = new(TopCheckpoint.P5Delta, "TopRun.P5.Delta",
        "P5 一运 · 德尔塔单练", "近禁 1、远禁 2 · 近传攻击 1/2、远传攻击 3/4 · 其余锁 1/2",
        12_640_579, .634f, TopP5DeltaScenario.UntargetableAt, 67, 1);
    internal static readonly TopP5Practice Sigma = new(TopCheckpoint.P5Sigma, "TopRun.P5.Sigma",
        "P5 二运 · 西格玛单练", "Standard · 预置六人一层潜能量",
        9_217_657, 1.446f, TopP5SigmaScenario.UntargetableAt, 73.4f, 2);
    internal static readonly TopP5Practice Omega = new(TopCheckpoint.P5Omega, "TopRun.P5.Omega",
        "P5 三运 · 欧米茄单练", "Standard · 预置四人一层、四人两层潜能量",
        6_917_964, 2.308f, TopP5OmegaScenario.UntargetableAt, 64, 4);

    internal static readonly TopP5Practice[] All = [Delta, Sigma, Omega];

    internal static TopP5Practice? For(TopCheckpoint checkpoint) => checkpoint switch
    {
        TopCheckpoint.P5Delta => Delta,
        TopCheckpoint.P5Sigma => Sigma,
        TopCheckpoint.P5Omega => Omega,
        _ => null
    };
}
