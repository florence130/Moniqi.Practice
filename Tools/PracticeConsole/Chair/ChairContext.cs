using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Triggernometry.Core.Variables;
using Triggernometry.Expressions.Maths;
using Triggernometry.Expressions.String;
using Triggernometry.Expressions.String.Models;
using Triggernometry.Localization;

namespace Triggernometry.Localization
{
    internal static class I18n
    {
        internal static string ThingToString(double value) => ((decimal)value).ToString(CultureInfo.InvariantCulture);
        internal static string TranslateWord(string word) => word;
        internal static string Translate(string key, string format, params object[] args) =>
            args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
    }
}

namespace Triggernometry.Core
{
    // Narrow host for the upstream pure expression evaluator. All values are scoped to one pull.
    public sealed class Context
    {
        internal static Context Unbound => new Context();
        internal static readonly string[] Seats = { "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4" };
        private static readonly string[] Wide = { "ＭＴ", "ＳＴ", "Ｈ１", "Ｈ２", "Ｄ１", "Ｄ２", "Ｄ３", "Ｄ４" };
        internal VariableStore Vars, Config;
        internal Dictionary<string, string> Environment;
        internal Func<string, string, string[], string> Entity;
        internal Match Match;
        internal string Event, Current, Key, Value, Zone;
        internal string[] Row;
        internal int Index, Iterator, Started, Now;
        internal VariableStore GetVariableStore(bool persistent) => persistent ? Config : Vars;
        internal string GetNumGroup(int idx) => Match?.Groups[idx].Value;
        internal string Expand(string value) => value?.IndexOf('$') >= 0 || value?.IndexOf('¤') >= 0
            ? StringParser.Parse(value, this) : value ?? "";
        internal double Number(string value) => MathParser.Parse(Expand(value));
        internal string Numeric(string value) => I18n.ThingToString(Number(value));
        internal Context Copy() => (Context)MemberwiseClone();

        internal string Resolve(string name)
        {
            if (name.IndexOf(':') >= 0) return null;
            switch (name)
            {
                case "_sincems": return (Now - Started).ToString(CultureInfo.InvariantCulture);
                case "_timestampms": return Now.ToString(CultureInfo.InvariantCulture);
                case "_event": return Event;
                case "_ffxivzoneid": return Zone;
                case "_ffxivisglobal": return "0";
                case "_i": return Iterator.ToString(CultureInfo.InvariantCulture);
                case "_row": case "_idx": return Index.ToString(CultureInfo.InvariantCulture);
                case "_this": return Current;
                case "_key": return Key;
                case "_val": return Value;
                case "_me": return Entity("", "name", Array.Empty<string>());
            }
            if (name.StartsWith("_", StringComparison.Ordinal) && (name.Contains("[") || name.Contains(".")))
            {
                var expr = new IndexMemberExpression(name);
                switch (expr.Name)
                {
                    case "_me": case "_entity":
                        return Entity(expr.Name == "_me" ? "" : expr.Index, expr.Member.Name, expr.Member.Args);
                    case "_row": return Row[(int)MathParser.Parse(expr.Index) - 1];
                    case "_role8": case "_role８":
                        int index = Array.IndexOf(Seats, expr.Index);
                        if (index == -1) index = Array.IndexOf(Wide, expr.Index);
                        return index >= 0 ? (index + 1).ToString(CultureInfo.InvariantCulture)
                            : (expr.Name == "_role8" ? Seats : Wide)[(int)MathParser.Parse(expr.Index) - 1];
                }
            }
            if (Match == null) return null;
            var group = Match.Groups[name];
            return group.Success ? group.Value : null;
        }
    }
}
