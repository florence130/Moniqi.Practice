using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AnoMech.Core.Combat;

public static class PotencyExpressionEvaluator
{
    private static readonly Regex Comparison = new(@"^\[gnum(\d+)(==|>=|<=|>|<|!=)(\d+)\]$", RegexOptions.CultureInvariant);
    public static bool TryEvaluate(string expression, IReadOnlyDictionary<uint, int> globalNumbers, out int potency, out string reason)
    {
        potency = 0;
        try
        {
            if (expression.Length > 4096) throw new FormatException("Expression too large");
            potency = Evaluate(expression.Trim(), globalNumbers, 0);
            if (potency < 0 || potency > 100000) throw new FormatException("Potency outside supported bounds");
            reason = ""; return true;
        }
        catch (FormatException error) { reason = error.Message; return false; }
    }
    private static int Evaluate(string text, IReadOnlyDictionary<uint, int> globals, int depth)
    {
        if (depth > 24) throw new FormatException("Expression nesting too deep");
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var literal)) return literal;
        if (!text.StartsWith("<if(", StringComparison.Ordinal) || !text.EndsWith(")>", StringComparison.Ordinal)) throw new FormatException("Unsupported potency macro");
        var args = Split(text.Substring(4, text.Length - 6));
        if (args.Count != 3) throw new FormatException("Invalid conditional potency");
        var condition = Comparison.Match(args[0]);
        if (!condition.Success || !uint.TryParse(condition.Groups[1].Value, out var global) || !int.TryParse(condition.Groups[3].Value, out var expected)) throw new FormatException("Unsupported potency condition");
        if (!globals.TryGetValue(global, out var actual)) throw new FormatException("Missing client global number " + global);
        var selected = condition.Groups[2].Value switch { "==" => actual == expected, ">=" => actual >= expected, "<=" => actual <= expected, ">" => actual > expected, "<" => actual < expected, "!=" => actual != expected, _ => false };
        return Evaluate(args[selected ? 1 : 2], globals, depth + 1);
    }
    private static List<string> Split(string text)
    {
        var result = new List<string>(); var depth = 0; var bracket = 0; var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '[') bracket++; else if (text[i] == ']') bracket--;
            else if (bracket == 0 && text[i] == '(') depth++;
            else if (bracket == 0 && text[i] == ')') depth--;
            else if (text[i] == ',' && depth == 0 && bracket == 0) { result.Add(text.Substring(start, i - start)); start = i + 1; }
        }
        if (depth != 0 || bracket != 0) throw new FormatException("Unbalanced potency expression");
        result.Add(text.Substring(start)); return result;
    }
}
