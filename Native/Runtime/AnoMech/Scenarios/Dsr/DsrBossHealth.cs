namespace AnoMech.Scenarios.Dsr;

public static class DsrBossHealth
{
    public const string Evidence = "Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight10-boss-hp-candidates.json";
    public const string KnightsEvidence = "Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight1-boss-hp-candidates.json";
    public const string EyesEvidence = "Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight10-p4-hp-candidates.json";
    public const string CoverageGap = "P1双骑士/P2/P3/P4双眼/P5/P6/P7 Boss HP采用FF Logs DOM血条相邻差值推导观测配置，未经原始maxHitPoints复核；P4开场血量是首观察伤害前的候选状态，转伤系数/沙里贝尔/奥尔什方/流星仍未校准。整体数值验证未完成。";
    public static uint? MaxHealth(Rules.Phase phase, string actorKey) => (phase, actorKey) switch
    {
        (Rules.Phase.P1Knights, "SerAdelphel" or "SerGrinnaux") => 3_337_516,
        (Rules.Phase.P2Thordan, "BossP2") => 7_439_000,
        (Rules.Phase.P3Nidhogg, "BossP3") => 6_449_440,
        (Rules.Phase.P4Eyes, "LeftEyeP4") => 3_979_000,
        (Rules.Phase.P4Eyes, "RightEyeP4") => 4_860_608,
        (Rules.Phase.P5Thordan, "BossP5") => 5_821_796,
        (Rules.Phase.P6Dragons, "NidhoggP6" or "HraesvelgrP6") => 4_535_368,
        (Rules.Phase.P7DragonKing, "BossP7") => 12_178_508,
        _ => null,
    };

    public static uint? InitialHealth(Rules.Phase phase, string actorKey) => (phase, actorKey) switch
    {
        (Rules.Phase.P4Eyes, "LeftEyeP4") => 3_979_000,
        (Rules.Phase.P4Eyes, "RightEyeP4") => 2_430_304,
        _ => null,
    };
}

