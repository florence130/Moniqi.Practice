using System.Text.Json;
using System.Text.RegularExpressions;
using AnoMech.Core.Combat;

internal static class BuildCatalog
{
    public static void Write(string input, string output)
    {
        using var raw = JsonDocument.Parse(File.ReadAllText(input));
        var version = raw.RootElement.GetProperty("GameVersion").GetString()!;
        var specs = new List<CombatActionSpec>();
        foreach (var row in raw.RootElement.GetProperty("Rows").EnumerateArray())
        {
            var id = row.GetProperty("Id").GetUInt32();
            var fields = row.GetProperty("Fields");
            if (fields.GetProperty("IsPvP").GetBoolean()) continue;
            var macro = row.GetProperty("DescriptionMacro").GetString() ?? "";
            var plain = Regex.Replace(macro, @"<(?:color|edgecolor)type\(\d+\)>", "").Replace("<br>", "\n");
            var effects = new List<CombatEffectSpec>();
            var secondaryEffects = new List<CombatSecondaryEffectSpec>();
            var gaps = new List<string> { "Potency-to-HP formula and actor stat inputs are not implemented by this catalog" };
            var kind = plain.StartsWith("恢复目标的体力", StringComparison.Ordinal) ? CombatEffectKind.Heal :
                plain.StartsWith("令目标体力持续恢复", StringComparison.Ordinal) ? CombatEffectKind.HealOverTime :
                plain.StartsWith("对目标附加无属性持续伤害状态", StringComparison.Ordinal) ? CombatEffectKind.DamageOverTime : CombatEffectKind.Damage;
            var prefix = kind == CombatEffectKind.Heal ? "恢复目标的体力　恢复力：" :
                kind == CombatEffectKind.HealOverTime ? "令目标体力持续恢复　恢复力：" :
                kind == CombatEffectKind.DamageOverTime ? "对目标附加无属性持续伤害状态\n威力：" : "";
            if (kind == CombatEffectKind.Damage)
            {
                var match = Regex.Match(plain, @"^对目标发动[^\r\n<>]*攻击　威力：");
                if (match.Success) prefix = match.Value;
            }
            if (prefix.Length > 0 && plain.StartsWith(prefix, StringComparison.Ordinal))
            {
                var rest = plain.Substring(prefix.Length);
                var expression = NumericExpression(rest);
                if (expression.Length > 0)
                {
                    var trailing = rest.Substring(expression.Length);
                    var periodic = kind is CombatEffectKind.DamageOverTime or CombatEffectKind.HealOverTime;
                    var duration = Regex.Match(trailing, @"^　持续时间：(\d+)秒$");
                    if (!periodic || duration.Success)
                    {
                        var unresolved = periodic ? new[] { "Periodic status identity, tick alignment and snapshot rules are unresolved" } : Array.Empty<string>();
                        effects.Add(new CombatEffectSpec(kind, expression, CombatDataConfidence.ClientDescription,
                            new CombatSource(version, "ActionTransient", id, "Description", macro),
                            DurationSeconds: duration.Success ? float.Parse(duration.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null,
                            UnresolvedConditions: unresolved));
                        if (!periodic && trailing.Length > 0)
                        {
                            var key = CombatSecondaryEffects.DescriptionKey(id, trailing);
                            secondaryEffects.Add(new CombatSecondaryEffectSpec(key,
                                new CombatSource(version, "ActionTransient", id, "Description", trailing)));
                            gaps.Add(key == CombatSecondaryEffects.UnknownDescription
                                ? "Additional description is retained but unreviewed; primary-only resolution is forbidden"
                                : "Additional effect requires explicit matching runtime coverage: " + key);
                        }
                    }
                }
            }
            if (effects.Count == 0) gaps.Add("Description is not one of the supported unambiguous single-effect forms; no numeric rule inferred");
            if (fields.GetProperty("ActionCombo").GetUInt32() != 0) gaps.Add("Combo predecessor is source-backed but combo potency/effect selection remains unresolved");
            specs.Add(new CombatActionSpec(id, row.GetProperty("Name").GetString()!, effects.ToArray(),
                fields.GetProperty("Range").GetInt32(), fields.GetProperty("CastType").GetByte(), fields.GetProperty("EffectRange").GetByte(),
                fields.GetProperty("CanTargetSelf").GetBoolean(), fields.GetProperty("CanTargetParty").GetBoolean(), fields.GetProperty("CanTargetHostile").GetBoolean(),
                fields.GetProperty("ActionCombo").GetUInt32(), false, gaps.ToArray(),
                secondaryEffects.Count > 0 ? secondaryEffects.ToArray() : null));
        }
        File.WriteAllText(output, JsonSerializer.Serialize(specs, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Console.WriteLine($"Catalog {specs.Count} PvE entries; {specs.Count(s => s.Effects.Length > 0)} source-backed primary effects; " +
            $"{specs.Count(s => s.SecondaryEffects is { Length: > 0 })} require additional-effect coverage; no HP formula inferred");
    }
    private static string NumericExpression(string text)
    {
        var literal = Regex.Match(text, @"^\d+");
        if (literal.Success) return literal.Value;
        if (!text.StartsWith("<if(", StringComparison.Ordinal)) return "";
        var depth = 1;
        for (var i = 4; i < text.Length - 1; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return text[i + 1] == '>' ? text.Substring(0, i + 2) : "";
        }
        return "";
    }
}
