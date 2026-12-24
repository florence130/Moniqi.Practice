using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Tea;

// Entry shells keep the remaining TEA phases addressable while their mechanics
// stay explicitly out of scope for this implementation slice.
public sealed class TeaP1OpeningScenario : IScenario
{
    public string Name => "P1 有生命活水（阶段入口）";
    public IPhase Phase => TeaZone.P1;
    public bool SupportsSolo => true;
    public bool CanComplete => false;
    public IReadOnlyList<IScenarioAi> AiStrats => [];
    public void Run(SimWorld world, int? selectedAi) { }
}

public sealed class TeaP2OpeningScenario : IScenario
{
    public string Name => "P2 残暴正义号 / 巡航驱逐者（阶段入口）";
    public IPhase Phase => TeaZone.P2;
    public bool SupportsSolo => true;
    public bool CanComplete => false;
    public IReadOnlyList<IScenarioAi> AiStrats => [];
    public void Run(SimWorld world, int? selectedAi) { }
}

public sealed class TeaP4OpeningScenario : IScenario
{
    public string Name => "P4 完美亚历山大（阶段入口）";
    public IPhase Phase => TeaZone.P4;
    public bool SupportsSolo => true;
    public bool CanComplete => false;
    public IReadOnlyList<IScenarioAi> AiStrats => [];
    public void Run(SimWorld world, int? selectedAi) { }
}
