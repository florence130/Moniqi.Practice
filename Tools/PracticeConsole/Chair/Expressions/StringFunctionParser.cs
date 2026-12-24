using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Triggernometry.Expressions.Maths;
using Triggernometry.Expressions.String.Utils;
using Triggernometry.Localization;
using static Triggernometry.Expressions.String.Utils.ArgHelper;
using static Triggernometry.Expressions.String.Utils.ErrorHelper;
using static Triggernometry.Expressions.String.Utils.ParserCommon;

namespace Triggernometry.Expressions.String.Parsers
{
    internal static class StringFunctionParser
    {
        /// <summary> Regex matching: name(arg)?:val </summary>
        internal static Regex rexFunc
            = new Regex(@"^(?<name>[^(:]+)(?:\((?<arg>[^)]*)\))? *:(?<val>.*)$", RegexOptions.Compiled);

        internal static string TryParse(string operand)
        {
            Match funcMatch = rexFunc.Match(operand);
            if (!funcMatch.Success)
                throw new Exception(I18n.Translate("internal/StringFunctionParser/invalidsyntax",
                    "Invalid function expression syntax: '{0}'", operand));

            var funcNameLower = funcMatch.Groups["name"].Value.ToLower().TrimEx();
            var sourceString = funcMatch.Groups["val"].Value;
            var args = SplitArguments(funcMatch.Groups["arg"].Value);

            void CheckArgCountLocal(string argCountRule)
            {
                CheckArgCount(argCountRule, args.Length, funcNameLower);
            }

            switch (funcNameLower)
            {
                case "toupper":
                    CheckArgCountLocal("0");
                    return sourceString.ToUpper();

                case "tolower":
                    CheckArgCountLocal("0");
                    return sourceString.ToLower();

                case "tofullwidth":
                    CheckArgCountLocal("0");
                    return sourceString.ToFullWidth();

                case "tohalfwidth":
                    CheckArgCountLocal("0");
                    return sourceString.ToHalfWidth();

                case "tosimpcn":
                    CheckArgCountLocal("0");
                    return sourceString.ToSimplifiedChinese();
                case "totradcn":
                    CheckArgCountLocal("0");
                    return sourceString.ToTraditionalChinese();

                case "toxivchar": // old name
                case "toblackchar":
                    CheckArgCountLocal("0-1");
                    var combineDigits = GetArgument(args, 0)?.ParseData<bool>() ?? false;
                    return sourceString.ToXivBlackBoxChar(combineDigits);

                case "towhitechar":
                    CheckArgCountLocal("0");
                    return sourceString.ToXivWhiteBoxChar();

                case "repeat": // repeat(times, joiner = "")
                    CheckArgCountLocal("1-2");
                    {
                        if (!int.TryParse(args[0], NSFloat, InvClt, out int times))
                        {
                            throw ParseTypeError(I18n.TranslateWord("times"), args[0], I18n.TranslateWord("int"));
                        }
                        string joiner = GetArgument(args, 1, "");
                        if (times < -256 || times > 256) throw new FormatException();
                        if (times == 0)
                        {
                            return "";
                        }
                        else
                        {
                            if (times < 0)
                            {
                                times = -times;
                                sourceString = new string(sourceString.Reverse().ToArray());
                            }
                            StringBuilder sb = new StringBuilder(sourceString);
                            string repeatedUnit = joiner + sourceString;
                            for (int repeatCount = 1; repeatCount < times; repeatCount++)
                            {
                                sb.Append(repeatedUnit);
                            }
                            return sb.ToString();
                        }
                    }

                case "replace": // replace(oldStr, newStr = "", isLooped = false)
                    CheckArgCountLocal("1-3");
                    {
                        string oldStr = args[0];
                        if (oldStr == "")
                            throw InvalidValueError(funcNameLower, "oldString", oldStr);

                        string newStr = GetArgument(args, 1, "");
                        if (newStr == oldStr) { }

                        string isLoopedStr = GetArgument(args, 2, "false");
                        if (!bool.TryParse(isLoopedStr, out bool isLooped))
                        {
                            throw ParseTypeError("isLooped", isLoopedStr, I18n.TranslateWord("bool"));
                        }
                        if (newStr.Contains(oldStr) && isLooped)
                        {
                            throw InfiniteRepeatError(newStr, oldStr);
                        }

                        var result = sourceString.Replace(oldStr, newStr);
                        while (result.Contains(oldStr) && isLooped)
                        {
                            result = result.Replace(oldStr, newStr);
                        }
                        return result;
                    }

                case "dictreplace":
                    foreach (var pair in args)
                    {
                        var mapping = SplitArguments(pair, separator: "=");
                        if (mapping.Length != 2 || mapping[0].Length == 0) throw new FormatException();
                        sourceString = sourceString.Replace(mapping[0], mapping[1]);
                    }
                    return sourceString;
                case "substring":
                    CheckArgCountLocal("1-2");
                    int start = int.Parse(args[0], NSFloat, InvClt);
                    if (start < 0) start += sourceString.Length;
                    return args.Length == 1 ? sourceString.Substring(start) :
                        sourceString.Substring(start, int.Parse(args[1], NSFloat, InvClt));
                case "slice":  // slice(slices = ":")
                    CheckArgCountLocal("0-1");
                    {
                        string slicesStr = GetArgument(args, 0, ":");
                        var indices = ParseSlices(slicesStr, sourceString.Length, null, startIndex: 0);
                        StringBuilder sb = new StringBuilder();
                        foreach (int index in indices)
                        {
                            sb.Append(sourceString[index]);
                        }
                        return sb.ToString();

                    }
                case "pick": // pick(index, splitter = ",")
                    CheckArgCountLocal("1-2");
                    {
                        string separator = GetArgument(args, 1, ",");
                        string[] strArray = SplitArguments(sourceString, separator: separator);
                        if (!int.TryParse(args[0], NSFloat, InvClt, out int index))
                            throw ParseTypeError(I18n.TranslateWord("index"), args[0], I18n.TranslateWord("int"));

                        int normIndex = index < 0 ? index + strArray.Length : index;
                        return normIndex >= 0 && normIndex < strArray.Length
                            ? strArray[normIndex] : "";
                    }

                case "args": // for testing the argument splitting: ${f:args(...):}
                    return "(" + string.Join(")\n(", args) + ")";

                case "i":
                case "indexof":      // indexof(stringtosearch)
                case "lastindexof":  // lastindexof(stringtosearch)
                    CheckArgCountLocal("1");
                    {
                        int index = funcNameLower.StartsWith("i") ? sourceString.IndexOf(args[0]) : sourceString.LastIndexOf(args[0]);
                        return I18n.ThingToString(index);
                    }

                case "indicesof":
                    CheckArgCountLocal("1-3");
                    {
                        string targetStr = args[0];
                        int subLength = targetStr.Length;
                        int totalLength = sourceString.Length;
                        string joiner = GetArgument(args, 1, defaultValue: ",");
                        string slicesStr = GetArgument(args, 2, defaultValue: ":");
                        var indices = ParseSlices(slicesStr, totalLength - subLength + 1, null, startIndex: 0);
                        StringBuilder sb = new StringBuilder();
                        foreach (int idx in indices)
                        {
                            // Compare the original text range ordinally without creating a substring.
                            if (string.CompareOrdinal(sourceString, idx, targetStr, 0, subLength) == 0)
                            {
                                if (sb.Length > 0)
                                    sb.Append(joiner);
                                sb.Append(idx);
                            }
                        }
                        return sb.ToString();

                    }
                case "compare": // compare(stringtocompare) or compare(stringtocompare, ignorecase)
                    CheckArgCountLocal("1-2");
                    string ignoreCaseStr = GetArgument(args, 1, "true");
                    if (!bool.TryParse(ignoreCaseStr, out bool ignoreCase))
                    {
                        throw ParseTypeError("ignoreCase", ignoreCaseStr, I18n.TranslateWord("bool"));
                    }
                    return string.Compare(sourceString, args[0], ignoreCase).ToString();

                case "versioncompare": // ${f:versioncompare(1.2.0.0):1.1.8.0} = -1
                    CheckArgCountLocal("1");
                    Version srcVersion = Version.TryParse(sourceString, out Version v)
                        ? v : throw ParseTypeError(I18n.TranslateWord("string"), sourceString, I18n.TranslateWord("version"));
                    Version tgtVersion = Version.TryParse(args[0], out v)
                        ? v : throw ParseTypeError(I18n.TranslateWord("string"), args[0], I18n.TranslateWord("version"));
                    return I18n.ThingToString(srcVersion.CompareTo(tgtVersion));

                case "contain":
                    CheckArgCountLocal("1");
                    return sourceString.Contains(args[0]) ? "1" : "0";

                case "startwith":
                    CheckArgCountLocal("1");
                    return sourceString.StartsWith(args[0]) ? "1" : "0";

                case "endwith":
                    CheckArgCountLocal("1");
                    return sourceString.EndsWith(args[0]) ? "1" : "0";

                case "equal":
                    CheckArgCountLocal("1");
                    return args[0] == sourceString ? "1" : "0";

                case "ifcontain":
                    CheckArgCountLocal("3");
                    return sourceString.Contains(args[0]) ? args[1] : args[2];

                case "ifstartwith":
                    CheckArgCountLocal("3");
                    return sourceString.StartsWith(args[0]) ? args[1] : args[2];

                case "ifendwith":
                    CheckArgCountLocal("3");
                    return sourceString.EndsWith(args[0]) ? args[1] : args[2];

                case "ifequal":
                    CheckArgCountLocal("3");
                    return args[0] == sourceString ? args[1] : args[2];

                case "format" when args.Length == 2 && args[0] == "System.Double":
                    return double.Parse(sourceString, InvClt).ToString(args[1], InvClt);
            }
            return null;
        }
    }
}
