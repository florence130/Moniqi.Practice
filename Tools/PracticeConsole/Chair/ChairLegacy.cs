using System.Linq;
using System.Xml.Linq;
using static Moniqi.Desktop.ChairProfile;

namespace Moniqi.Desktop
{
    // Read Triggernometry 2.1 fields into the same in-memory instructions as newer exports.
    // No mutations of the source document, script engine, plugin calls or XML serialization.
    internal static class ChairLegacy
    {
        internal static string Options(XDocument source) => source.Descendants("Action")
            .Where(a => Attr(a, "ActionType") == "ExecuteScript")
            .Select(a => Attr(a, "ExecScriptExpression")).Single(s => s.Contains("new OptionCbx("));

        internal static XElement Condition(XElement node)
        {
            if (node == null || !Enabled(node)) return null;
            if (node.Name != "ConditionSingle")
                return new XElement(node.Name, new XAttribute("Grouping", Attr(node, "Grouping")),
                    node.Elements().Where(Enabled).Select(Condition));
            return new XElement(node.Name, new XAttribute("L", Attr(node, "ExpressionL")),
                new XAttribute("R", Attr(node, "ExpressionR")), new XAttribute("TypeL", Attr(node, "ExpressionTypeL")),
                new XAttribute("TypeR", Attr(node, "ExpressionTypeR")), new XAttribute("Op", Attr(node, "ConditionType")));
        }

        internal static XElement Action(XElement source)
        {
            string kind = Attr(source, "ActionType");
            string target = kind switch
            {
                "Variable" => "VariableScalar", "ListVariable" => "VariableList", "TableVariable" => "VariableTable",
                "DictVariable" => "VariableDict", "UseTTS" => "PlaySpeech", "LogMessage" => "LogMessage",
                "NamedCallback" => "NamedCallback", "TextAura" => "OverlayText", "Loop" => "Loop",
                "Trigger" => "TriggerOperation", "" => "Beep", _ => "Placeholder"
            };
            var a = new XElement("Action" + target, Condition(source.Element("Condition")));
            void Field(string name, string from)
            {
                if (source.Attribute(from) is XAttribute value) a.SetAttributeValue(name, value.Value);
            }
            Field("ExecDelay", "ExecutionDelayExpression");
            switch (kind)
            {
                case "Variable": case "ListVariable": case "TableVariable": case "DictVariable":
                    Field("Operation", kind + "Op"); Field("Name", kind + "Name"); Field("TargetVar", kind + "Target");
                    string value = kind + (kind == "DictVariable" ? "Value" : "Expression");
                    Field("Value", value); Field("ValueType", value + "Type");
                    Field("Index", kind + "Index"); Field("X", kind + "X"); Field("Y", kind + "Y");
                    Field("Key", kind + "Key"); Field("KeyType", kind + "KeyType"); Field("Count", kind + "Length");
                    if (Attr(a, "Operation") == "SortNumericAsc")
                    {
                        a.SetAttributeValue("Operation", "SortAsc"); a.SetAttributeValue("ValueType", "Numeric");
                    }
                    break;
                case "UseTTS": Field("Message", "UseTTSTextExpression"); break;
                case "LogMessage": Field("Message", "LogMessageText"); Field("ProcessAsLogline", "LogProcess"); break;
                case "NamedCallback": Field("Name", "NamedCallbackName"); Field("Parameter", "NamedCallbackParam"); break;
                case "TextAura":
                    Field("Text", "TextAuraExpression");
                    if (Attr(source, "TextAuraOp") == "DeactivateAura") a.SetAttributeValue("Operation", "Deactivate");
                    break;
                case "Loop":
                    Field("LoopDelay", "LoopDelayExpression"); Field("Step", "LoopIncrExpression"); Field("Start", "LoopInitExpression");
                    a.Add(Condition(source.Element("LoopCondition")),
                        new XElement("LoopActions", source.Element("LoopActions").Elements().Where(Enabled).Select(Action)));
                    break;
                case "Trigger": Field("Operation", "TriggerOp"); Field("TriggerId", "TriggerId"); break;
                case "":
                    Field("Frequency", "SystemBeepFreqExpression"); Field("Duration", "SystemBeepLengthExpression");
                    break;
            }
            return a;
        }
    }
}
