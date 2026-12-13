using System.Text.Json;
using AnoMech.Core.Combat;

internal static class LiveProfileComparison
{
    public static void Run(Action<bool, string> check)
    {
        const string path = "Evidence/control-v2/native-combat-profile-live.json";
        using var records = JsonDocument.Parse(File.ReadAllText(path));
        var last = records.RootElement.EnumerateArray().Last();
        using var payload = JsonDocument.Parse(last.GetProperty("Message").GetString()!);
        var combat = payload.RootElement.GetProperty("CombatStats");
        var snapshot = combat.GetProperty("Snapshot");
        int N(string name) => snapshot.GetProperty(name).GetInt32();
        var weapon = snapshot.GetProperty("EquippedWeapon");
        check(N("ClassJobId") == 28 && N("EffectiveLevel") == 90 && combat.GetProperty("Gnum68").GetInt32() == 28 &&
            combat.GetProperty("Gnum72").GetInt32() == 90, "live profile reference is SCH90 with matching actually-read globals");
        var profile = new CombatNumericProfile(payload.RootElement.GetProperty("GameVersion").GetString()!, path,
            N("EffectiveLevel"), 390, 400, 1900, N("HealingMagicPotency"), weapon.GetProperty("SheetMagicDamage").GetInt32(),
            115, 195, N("Determination"), N("Tenacity"), false, 1.3m);
        var result = Level90HealingCandidate.Calculate(450, profile);
        check(result.Supported && result.Baseline == 10562 && result.Minimum == 10245 && result.Maximum == 10878,
            "captured SCH90 profile candidate predicts baseline10562 interval10245..10878 under explicit weapon/trait assumptions");
        const int historicalResponse = 10423;
        check(historicalResponse >= result.Minimum && historicalResponse <= result.Maximum && !result.NativeValidated,
            "older process response lies in candidate interval but is not paired validation");
        File.WriteAllText("Sources/Combat/live-profile-healing-comparison.json", JsonSerializer.Serialize(new {
            ProfileSource = path, ProfileCapturedAt = snapshot.GetProperty("CapturedAt").GetString(),
            Formula = Level90HealingCandidate.SourceRevision, Profile = profile, Potency = 450,
            Result = result, HistoricalResponse = historicalResponse,
            HistoricalSource = "Tools/ActionObservationAudit/actual-self-physick190-report.json",
            HistoricalProcessId = 4732, SameCapture = false, NativeValidated = false,
            Assumptions = new[] { "SheetMagicDamage122 is provisionally used because no level sync is active; effective weapon damage still needs confirmation",
                "Healing trait1.3 is supplied explicitly, not measured in CombatStats", "ClassJob28 mind weapon modifier115 comes from CN ClassJob sheet",
                "No heal buff, critical hit, pet scaling, target modifier or item-level sync is modelled" },
            Breakpoints = new { HealingPercent = 989, DeterminationPerThousand = 1100, WeaponPerHundred = 166,
                AfterPotencyHealingDetermination = 4895, AfterWeapon = 8125, AfterTrait = 10562 },
            RequiredNextEvidence = "New ordinary Physick response paired with this process/profile and buff state; multiple samples needed before calibration"
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
