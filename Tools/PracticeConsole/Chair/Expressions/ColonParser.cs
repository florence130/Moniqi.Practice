using System;
using System.Collections.Generic;
using Triggernometry.Core;
using Triggernometry.Core.Variables;
using Triggernometry.Expressions.Maths;
using Triggernometry.Expressions.String.Evaluators;
using Triggernometry.Expressions.String.Models;
using Triggernometry.Expressions.String.Utils;
using Triggernometry.Localization;

namespace Triggernometry.Expressions.String.Parsers
{
    internal static class ColonParser
    {
        internal static string TryParse(string template, Context ctx)
        {
            ctx = ctx ?? Context.Unbound;
            var plug = ctx; // can be null

            var colonPos = template.IndexOf(':');
            if (colonPos == -1) return null;

            var rawPrefix = template.Substring(0, colonPos);
            var prefixLower = rawPrefix.TrimEx().ToLowerInvariant();

            var rawBody = template.Substring(colonPos + 1);
            var body = rawBody.TrimEx();

            // First handle the cases that could not tolerate the general IndexMemberExpression format:
            switch (prefixLower)
            {
                // check if variable exists (combined the logic for all types of variable expressions)
                // evar  = ev, epvar  = epv;    elvar = el, eplvar = epl;
                // etvar = et, eptvar = ept;    edvar = ed, epdvar = epd;
                case "ev": case "evar":  case "epv": case "epvar":
                case "el": case "elvar": case "epl": case "eplvar":
                case "et": case "etvar": case "ept": case "eptvar":
                case "ed": case "edvar": case "epd": case "epdvar":
                    {
                        var isPersistent = prefixLower.StartsWith("ep");
                        var varType = prefixLower[isPersistent ? 2 : 1]; // 'v' 'l' 't' 'd'
                        var varStore = plug?.GetVariableStore(isPersistent);

                        switch (varType)
                        {
                            case 'v': return ContainsKeyResultWithLock(varStore?.Scalar, body);
                            case 'l': return ContainsKeyResultWithLock(varStore?.List, body);
                            case 't': return ContainsKeyResultWithLock(varStore?.Table, body);
                            case 'd': return ContainsKeyResultWithLock(varStore?.Dict, body);
                            default: return "0"; // should not be here
                        }
                    }
                case "env": // folder environment variables
                    return ctx.Environment.TryGetValue(body, out var value) ? value : "";

                // The previous logic EvaluateStringExpression(logger, o, operand) would do nothing,
                // since the inner nested expressions were already evaluated.
                // The logger would also not log when invoking EvaluateStringExpression again,
                // since the inner expressions would not change.
                // Same for the numeric case.
                case "string":  case "s":
                    return rawBody; // not trimmed

                case "numeric": case "n":
                    return I18n.ThingToString(MathParser.Parse(body));

                case "if":
                    return TernaryParser.Parse(body);

                // retrieve scalar variable value
                case "var":   case "v":
                case "pvar":  case "pv":
                case "!var":  case "!v":
                case "!pvar": case "!pv":
                    {
                        string varname = body;
                        ResolveVarAccess(prefixLower, ctx, out var store, out bool mustExist, out _);
                        lock (store.Scalar)
                        {
                            VariableScalar result = GetVariableWithCondition(store, store.Scalar, varname, mustExist);
                            return result.Value;
                        }
                    }
                case "func":
                case "f":
                    {
                        var funcResult = StringFunctionParser.TryParse(rawBody); // use untrimmed body
                        if (funcResult != null)
                        {
                            return funcResult;
                        }
                        break;
                    }
            }

            // The remaining cases follow the general format:
            // operator:operand = operator:Name[Index].Prop(Args)
            // (Index or Prop must be present)

            var expr = new IndexMemberExpression(body);

            switch (prefixLower)
            {
                // retrieve list variable value
                case "lvar":   case "l":
                case "plvar":  case "pl":
                case "!lvar":  case "!l":
                case "!plvar": case "!pl":
                case "?lvar":  case "?l":
                    {
                        Func<VariableList, string> evaluator = ListEvaluator.BuildEvaluator(expr);
                        ResolveVarAccess(prefixLower, ctx, out var store, out bool mustExist, out bool isTemp);
                        if (isTemp)
                        {
                            var vl = VariableList.BuildTemp(expr.Name); // name is actually expression: "1, 2, 3"
                            return evaluator(vl);
                        }
                        lock (store.List)
                        {
                            VariableList vl = GetVariableWithCondition(store, store.List, expr.Name, mustExist);
                            return evaluator(vl);
                        }
                    }

                // retrieve dict variable value
                case "dvar":   case "d":
                case "pdvar":  case "pd":
                case "!dvar":  case "!d":
                case "!pdvar": case "!pd":
                case "?dvar":  case "?d":
                    {
                        Func<VariableDictionary, string> evaluator = DictEvaluator.BuildEvaluator(expr);
                        ResolveVarAccess(prefixLower, ctx, out var store, out bool mustExist, out bool isTemp);
                        if (isTemp)
                        {
                            var vd = VariableDictionary.BuildTemp(expr.Name); // name is actually expression: "a=1, b=2"
                            return evaluator(vd);
                        }
                        lock (store.Dict)
                        {
                            VariableDictionary vd = GetVariableWithCondition(store, store.Dict, expr.Name, mustExist);
                            return evaluator(vd);
                        }
                    }

                // retrieve table variable value
                case "tvar":   case "t":
                case "ptvar":  case "pt":
                case "!tvar":  case "!t":
                case "!ptvar": case "!pt":
                case "?tvar":  case "?t":
                    {
                        Func<VariableTable, string> evaluator = TableEvaluator.BuildEvaluator(expr);
                        ResolveVarAccess(prefixLower, ctx, out var store, out bool mustExist, out bool isTemp);
                        if (isTemp)
                        {
                            var vt = VariableTable.BuildTemp(expr.Name); // name is actually expression
                            return evaluator(vt);
                        }
                        lock (store.Table)
                        {
                            VariableTable vt = GetVariableWithCondition(store, store.Table, expr.Name, mustExist);
                            return evaluator(vt);
                        }
                    }

            }

            return null;
        }

        private static string ContainsKeyResultWithLock<TValue>(IDictionary<string, TValue> dict, string key, object lockObject = null)
        {
            if (dict == null)
            {
                return "0";
            }
            lock (lockObject ?? dict)
            {
                return dict.ContainsKey(key) ? "1" : "0";
            }
        }

        private static void ResolveVarAccess(string prefixLower, Context ctx, out VariableStore store, out bool mustExist, out bool isTemp)
        {
            mustExist = prefixLower.StartsWith("!");
            isTemp = prefixLower.StartsWith("?");
            int pPos = mustExist ? 1 : 0;
            var isPersistent = prefixLower.Length > pPos && prefixLower[pPos] == 'p';
            store = ctx?.GetVariableStore(isPersistent);
        }

        private static T GetVariableWithCondition<T>(VariableStore store, Dictionary<string, T> variables, string varName, bool mustExist)
            where T: class, new()
        {
            return !mustExist
                ? store.GetVariable(variables, varName, false)
                : store.GetVariable(variables, varName) ?? throw new Exception(I18n.Translate("internal/ColonParser/variablenotfound",
                    "Variable '{0}' does not exist.", varName));
        }

    }
}
