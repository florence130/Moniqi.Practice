namespace AnoMech.Scenarios.Tea;

// Menu entries are isolated drills. Control and room entries own the synchronized run.
public sealed class TeaP1OpeningScenario() : TeaRun(TeaControlDuty.P1);
public sealed class TeaP2OpeningScenario() : TeaRun(TeaControlDuty.P2);
public sealed class TeaP4OpeningScenario() : TeaRun(TeaControlDuty.P4);
