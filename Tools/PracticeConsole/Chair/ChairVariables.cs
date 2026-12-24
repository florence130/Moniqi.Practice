using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Triggernometry.Core;
using Triggernometry.Core.Variables;
using Triggernometry.Expressions.Maths;
using Triggernometry.Expressions.String.Utils;
using static Moniqi.Desktop.ChairProfile;

namespace Moniqi.Desktop
{
    internal sealed partial class ChairEngine
    {
        private readonly VariableStore vars = new VariableStore();
        private readonly VariableStore config;
        private const string Origin = "practice";
        private static bool Truth(double value) => !MathParser.IsZero(value);
        private static int Bound(double value) => value >= -256 && value <= 256 ? (int)value : throw new FormatException();
        internal string Scalar(string key) => vars.GetScalarVariable(key)?.Value ?? "";
        private void Set(string key, string value) => vars.Scalar[key] = new VariableScalar(value);
        private static bool Test(XElement group, Context ctx)
        {
            if (group == null || !Enabled(group)) return true;
            if (group.Name != "ConditionSingle")
            {
                bool all = Attr(group, "Grouping") == "And", any = false;
                foreach (var child in group.Elements().Where(x => Enabled(x) && (x.Name == "ConditionSingle" || x.Name == "ConditionGroup")))
                {
                    any = true;
                    if (Test(child, ctx) != all) return !all;
                }
                return !any || all;
            }
            string op = Attr(group, "Op"), left = Attr(group, "L"), right = Attr(group, "R");
            if (op.StartsWith("Numeric", StringComparison.Ordinal))
            {
                double a = ctx.Number(left);
                if (op == "NumericTrue") return Truth(a);
                if (op == "NumericFalse") return !Truth(a);
                double b = ctx.Number(right);
                return op switch
                {
                    "NumericEqual" => !Truth(a - b), "NumericNotEqual" => Truth(a - b),
                    "NumericLess" => a < b, "NumericLessEqual" => a <= b,
                    "NumericGreater" => a > b, "NumericGreaterEqual" => a >= b, _ => false
                };
            }
            string l = Attr(group, "TypeL") == "Numeric" ? ctx.Numeric(left) : ctx.Expand(left);
            string r = Attr(group, "TypeR") == "Numeric" ? ctx.Numeric(right) : ctx.Expand(right);
            return op switch
            {
                "StringEqualCase" => l == r, "StringNotEqualCase" => l != r,
                "StringEqualNocase" => string.Equals(l, r, StringComparison.OrdinalIgnoreCase),
                "StringNotEqualNocase" => !string.Equals(l, r, StringComparison.OrdinalIgnoreCase),
                "RegexMatch" => Pattern(r).IsMatch(l), "RegexNotMatch" => !Pattern(r).IsMatch(l),
                "ListContains" => ctx.Vars.GetListVariable(l, false).IndexOf(r) > 0, _ => false
            };
        }

        private static int[] Order(Context ctx, int count, string spec, Action<int> bind)
        {
            var fields = ArgHelper.SplitArguments(spec);
            int[] indices = Enumerable.Range(0, count).ToArray();
            IOrderedEnumerable<int> sorted = null;
            foreach (var field in fields)
            {
                int colon = field.IndexOf(':');
                bool descending = field.Substring(0, colon).Contains("-");
                bool numeric = field.TrimStart().StartsWith("n", StringComparison.OrdinalIgnoreCase);
                var keys = new IComparable[count];
                foreach (int i in indices)
                {
                    bind(i);
                    string expr = field.Substring(colon + 1).Trim();
                    keys[i] = numeric ? (IComparable)ctx.Number(expr) : ctx.Expand(expr);
                }
                if (sorted == null) sorted = descending ? indices.OrderByDescending(i => keys[i]) : indices.OrderBy(i => keys[i]);
                else sorted = descending ? sorted.ThenByDescending(i => keys[i]) : sorted.ThenBy(i => keys[i]);
            }
            return sorted?.ToArray() ?? indices;
        }

        private void VariableAction(XElement action, Context original)
        {
            var ctx = original.Copy();
            string kind = action.Name.LocalName, op = Attr(action, "Operation"), name = ctx.Expand(Attr(action, "Name"));
            string target = ctx.Expand(Attr(action, "TargetVar")), value = Attr(action, "Value"), key = Attr(action, "Key");
            string index = Attr(action, "Index"), x = Attr(action, "X"), y = Attr(action, "Y");
            string Value() => Attr(action, "ValueType") == "Numeric" ? ctx.Numeric(value) : ctx.Expand(value);
            string Key() => Attr(action, "KeyType") == "Numeric" ? ctx.Numeric(key) : ctx.Expand(key);
            if ((name is "party" or "pname" or "myIdx" && op is not ("Copy" or "Filter")) ||
                target is "party" or "pname" or "myIdx") return;
            if (op == "Build")
            {
                var raw = ParserCommon.ReplaceLineBreak(Value());
                if (kind == "ActionVariableList") vars.List[target] = VariableList.Build(raw.Substring(1), raw[0], Origin);
                if (kind == "ActionVariableDict") vars.Dict[target] = VariableDictionary.Build(raw.Substring(2), raw[0], raw[1], Origin);
                if (kind == "ActionVariableTable") vars.Table[target] = VariableTable.Build(raw.Substring(2), raw[0], raw[1], Origin);
                return;
            }
            switch (kind)
            {
                case "ActionVariableScalar":
                    switch (op)
                    {
                        case "": vars.Scalar.Remove(name); break;
                        case "SetString": Set(name, ctx.Expand(value)); break;
                        case "SetNumeric": Set(name, ctx.Numeric(value)); break;
                        case "Increment": vars.Scalar[name] = new VariableScalar(MathParser.Parse(Scalar(name)) + (value == "" ? 1 : ctx.Number(value))); break;
                        case "UnsetRegex": case "UnsetRegexUniversal":
                            var pattern = Pattern(name);
                            vars.UnsetVariableRegex(vars.Scalar, pattern);
                            if (op == "UnsetRegexUniversal")
                            {
                                vars.UnsetVariableRegex(vars.List, pattern); vars.UnsetVariableRegex(vars.Dict, pattern);
                                vars.UnsetVariableRegex(vars.Table, pattern);
                            }
                            break;
                    }
                    break;
                case "ActionVariableList":
                    if (op == "") { vars.List.Remove(name); return; }
                    var list = vars.GetListVariable(name, true);
                    int pos = index == "" ? 1 : Bound(ctx.Number(index));
                    void Bind(int i) { ctx.Index = i + 1; ctx.Current = list.Peek(i + 1).ToString(); }
                    switch (op)
                    {
                        case "Push": if (list.Size < 256) list.Push(new VariableScalar(Value()), Origin); break;
                        case "Insert": list.Insert(pos, Value(), Origin); break;
                        case "PopFirst": Set(target, list.Pop(pos, Origin).ToString()); break;
                        case "Set": Bind(pos - 1); list.Set(pos, Value(), Origin); break;
                        case "Copy": vars.List[target] = (VariableList)list.Duplicate(); break;
                        case "SortAsc": list.Sort(Attr(action, "ValueType") == "Numeric", true, Origin); break;
                        case "SortByKeys":
                            list.Values = Order(ctx, list.Size, value, Bind).Select(i => list.Values[i]).ToList(); break;
                        case "SetAll": case "Filter":
                            var result = new VariableList();
                            int length = op == "Filter" || index == "" || pos == 0 ? list.Size : pos;
                            for (int i = 0; i < length; ++i)
                            {
                                Bind(i);
                                if (op == "SetAll") result.Push(new VariableScalar(Value()), Origin);
                                else if (Truth(ctx.Number(value))) result.Push(new VariableScalar(ctx.Current), Origin);
                            }
                            vars.List[op == "SetAll" ? name : target] = result;
                            break;
                    }
                    break;
                case "ActionVariableDict":
                    if (op == "") { vars.Dict.Remove(name); return; }
                    var dict = vars.GetDictVariable(name, true);
                    switch (op)
                    {
                        case "Set": dict.SetValue(Key(), Value()); break;
                        case "Merge": vars.GetDictVariable(target, true).Merge(dict, false); break;
                        case "GetEntity":
                            string id = Value();
                            foreach (var property in ArgHelper.SplitArguments(Key())) dict.SetValue(property, Entity(id, property, Array.Empty<string>()));
                            break;
                        case "Filter": case "SetAll":
                            var updated = new VariableDictionary();
                            var data = dict.Values.ToArray();
                            int count = Attr(action, "Count") == "" ? data.Length : Bound(ctx.Number(Attr(action, "Count")));
                            for (int i = 0; i < count; ++i)
                            {
                                ctx.Index = i + 1; ctx.Key = i < data.Length ? data[i].Key : "";
                                ctx.Value = i < data.Length ? data[i].Value.ToString() : "";
                                if (op == "SetAll") updated.SetValue(key == "" ? ctx.Key : Key(), value == "" ? ctx.Value : Value());
                                else if (Truth(ctx.Number(value))) updated.SetValue(ctx.Key, ctx.Value);
                            }
                            vars.Dict[op == "SetAll" ? name : target] = updated;
                            break;
                    }
                    break;
                case "ActionVariableTable":
                    if (op == "") { vars.Table.Remove(name); return; }
                    var table = vars.GetTableVariable(name, true);
                    void BindRow(int i)
                    {
                        ctx.Index = i + 1;
                        ctx.Row = table.Rows[i].Values.Select(cell => cell.ToString()).ToArray();
                    }
                    if (op == "GetAllEntities") { vars.Table[name] = PartyTable(ctx.Expand(x), ctx.Expand(y)); return; }
                    if (op == "SortLine") { table.Rows = Order(ctx, table.Height, y, BindRow).Select(i => table.Rows[i]).ToList(); return; }
                    int col = x == "" ? table.Width : Bound(ctx.Number(x));
                    int row = y == "" || y == ":" ? table.Height : Bound(ctx.Number(y));
                    int offset = row < 0 ? table.Height + row : row - 1;
                    switch (op)
                    {
                        case "Resize": table.Resize(col, row); break;
                        case "RemoveLine": table.RemoveRow(offset); break;
                        case "InsertLine": case "SetLine":
                            string line = Value();
                            var cells = line.Substring(1).Split(line[0]);
                            if (op == "InsertLine") table.InsertRow(offset, cells); else table.SetRow(offset, cells);
                            break;
                        case "Set":
                            table.Resize(Math.Max(col, table.Width), Math.Max(row, table.Height));
                            table.Set(col, row, Value(), Origin); break;
                        case "SlicesSetAll":
                            for (int i = 0; i < table.Height; ++i)
                            {
                                BindRow(i); ctx.Current = ctx.Row[col - 1]; table.Set(col, i + 1, Value(), Origin);
                            }
                            break;
                    }
                    break;
            }
        }
    }
}
