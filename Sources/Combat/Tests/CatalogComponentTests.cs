using AnoMech.Core.Combat;
using System.Text.Json;

internal static class CatalogComponentTests
{
    public static void Run(Action<bool, string> check, CombatActionCatalog catalog)
    {
        check(catalog.TryGet(120, out var cure) && cure!.Effects.Length == 1 && cure.SecondaryEffects is { Length: 1 },
            "Cure source separates primary healing and exact additional description");
        var globals = new Dictionary<uint, int> { [68] = 24, [72] = 90 };
        check(cure!.Effects[0].TryResolvePotency(globals, out var potency, out _) && potency == 500,
            "Cure primary CN90 potency remains sourced from its own conditional expression");
        check(cure.SecondaryEffects![0].Key == CombatSecondaryEffects.CureFreecure &&
            cure.SecondaryEffects[0].Source.RawExpression == CombatSecondaryEffects.CureFreecureDescription,
            "Cure Freecure recognition requires the complete retained condition chance duration and MP-free description");
        check(CombatHealerJobs.ActionRejection(24, 24, 90, true, true, 2, cure, globals) != null,
            "extracting a primary component does not authorize a partial Cure response");
        check(CombatHealerJobs.ActionRejection(24, 24, 90, true, true, 2, cure, globals,
            [CombatSecondaryEffects.CureFreecure]) == null, "Cure admission requires explicit active runtime companion coverage");
        var tail = cure.SecondaryEffects[0];
        foreach (var invalid in new[] {
            tail with { Key = CombatSecondaryEffects.UnknownDescription },
            tail with { Source = tail.Source with { RawExpression = tail.Source.RawExpression.Replace("15%", "16%") } },
            tail with { Source = tail.Source with { RowId = 135 } },
            tail with { Source = tail.Source with { GameVersion = "different" } } })
            check(CombatSecondaryEffects.Rejection(cure with { SecondaryEffects = [invalid] },
                [CombatSecondaryEffects.CureFreecure, CombatSecondaryEffects.UnknownDescription]) != null,
                "unknown altered or mismatched companion component cannot be whitelisted: " + invalid.Key + "/" + invalid.Source.RowId + "/" + invalid.Source.GameVersion);
        check(CombatSecondaryEffects.Rejection(cure with { SecondaryEffects = [tail, tail] },
            [CombatSecondaryEffects.CureFreecure]) != null, "duplicated secondary keys are rejected");

        var dir = Path.Combine(Path.GetTempPath(), "MoniqiCatalogComponents-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            object Row(uint id, string description) => new {
                Id = id, Name = "synthetic parser fixture", DescriptionMacro = description,
                Fields = new { IsPvP = false, ActionCombo = 0, Range = 30, CastType = 1, EffectRange = 0,
                    CanTargetSelf = true, CanTargetParty = true, CanTargetHostile = false }
            };
            var input = Path.Combine(dir, "input.json"); var output = Path.Combine(dir, "output.json");
            File.WriteAllText(input, JsonSerializer.Serialize(new { GameVersion = "synthetic", Rows = new[] {
                Row(100, "恢复目标的体力　恢复力：200\n未知追加效果"),
                Row(120, "恢复目标的体力　恢复力：500" + CombatSecondaryEffects.CureFreecureDescription),
                Row(101, "恢复目标的体力　恢复力：<sheet(Action,1)>"),
                Row(102, "恢复目标的体力　恢复力：100"),
                Row(103, "令目标体力持续恢复　恢复力：100　持续时间：15秒\n未知追加效果") } }));
            BuildCatalog.Write(input, output);
            var first = File.ReadAllText(output); var parsed = CombatActionCatalog.FromJson(first);
            BuildCatalog.Write(input, output);
            check(File.ReadAllText(output) == first, "catalog generation is deterministic for identical input");
            parsed.TryGet(100, out var unknown);
            check(unknown!.Effects.Length == 1 && unknown.SecondaryEffects![0].Source.RawExpression == "\n未知追加效果" &&
                CombatSecondaryEffects.Rejection(unknown, [CombatSecondaryEffects.UnknownDescription]) != null,
                "generic parser retains unknown tail verbatim and never admits it by caller whitelist");
            parsed.TryGet(120, out var known);
            check(CombatSecondaryEffects.Rejection(known!, [CombatSecondaryEffects.CureFreecure]) == null,
                "complete known synthetic trailing expression is recognized independently of primary parsing");
            parsed.TryGet(101, out var invalidPotency);
            check(invalidPotency!.Effects.Length == 0, "unsupported primary macro cannot be inferred from secondary parsing");
            parsed.TryGet(102, out var plain);
            check(plain!.Effects.Length == 1 && plain.SecondaryEffects == null && CombatSecondaryEffects.Rejection(plain, null) == null,
                "simple direct effects preserve their no-secondary contract");
            parsed.TryGet(103, out var periodic);
            check(periodic!.Effects.Length == 0, "periodic descriptions with additional tails remain unresolved");
        }
        finally
        {
            File.Delete(Path.Combine(dir, "input.json")); File.Delete(Path.Combine(dir, "output.json")); Directory.Delete(dir);
        }
    }
}
