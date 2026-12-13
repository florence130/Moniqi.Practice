using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using LAction = Lumina.Excel.Sheets.Action;

// Turns Moniqi.Trace JSONL recordings into a per-action reference table: server animation lock,
// request/response latency, recast group and total, combo marker, effect entries, statuses gained
// or consumed (with the server confirmation delay), and job gauge deltas. Sheet values sit beside
// the observations so each can be checked against the other.
//
// Usage: TraceAnalyze <gameDir> <outPrefix> <trace.jsonl>...
if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: TraceAnalyze <gameDir> <outPrefix> <trace.jsonl>...");
    return 1;
}

if (!Directory.Exists(Path.Combine(args[0], "sqpack")))
{
    Console.Error.WriteLine($"sqpack not found under: {args[0]}");
    return 1;
}
var game = new GameData(Path.Combine(args[0], "sqpack"), new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
var actions = game.GetExcelSheet<LAction>()!;
var statuses = game.GetExcelSheet<Status>()!;
string ActionName(uint id) => actions.TryGetRow(id, out var row) ? row.Name.ExtractText() : $"#{id}";
string StatusName(uint id) => statuses.TryGetRow(id, out var row) ? row.Name.ExtractText() : $"#{id}";

var uses = new List<Use>();
var rejections = new List<(string File, double T, uint Action, bool LockActive, bool GcdActive)>();
var removals = new List<(string File, double T, string Who, uint Id, double Remaining, bool AtUse)>();
var marks = new List<(string File, double T, string Text)>();

foreach (var path in args.Skip(2))
{
    var file = Path.GetFileName(path);
    var events = File.ReadLines(path).Where(l => l.Length > 0).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
    var self = events.First(e => S(e, "e") == "meta")["entity"]!.GetValue<uint>();
    var requests = new Dictionary<int, JsonObject>();
    var useWindows = new List<(double From, double To)>();
    double lockValue = 0;
    var gcdActive = false;

    for (var i = 0; i < events.Count; i++)
    {
        var e = events[i];
        var kind = S(e, "e");
        var t = D(e, "t");
        switch (kind)
        {
            case "lock": lockValue = D(e, "v"); break;
            case "unlock": lockValue = 0; break;
            case "recast" when I(e, "group") == 57: gcdActive = true; break;
            case "recastEnd" when I(e, "group") == 57: gcdActive = false; break;
            case "request": requests[I(e, "seq")] = e; break;
            case "mark": marks.Add((file, t, S(e, "text"))); break;
            case "press" when !B(e, "accepted") && I(e, "mode") != 255:
                rejections.Add((file, t, U(e, "adjusted"), lockValue > 0, gcdActive));
                break;
            case "effect" when U(e, "src") == self && (I(e, "seq") > 0 || U(e, "action") != 7):
                var use = BuildUse(file, events, i, requests, self);
                uses.Add(use);
                useWindows.Add((use.RequestT ?? use.T, use.T + 0.15));
                break;
        }
    }

    foreach (var e in events.Where(e => S(e, "e") == "status" && S(e, "op") == "-"))
    {
        var t = D(e, "t");
        removals.Add((file, t, S(e, "who"), U(e, "id"), D(e, "remaining"), useWindows.Any(w => t >= w.From && t <= w.To)));
    }
}

Use BuildUse(string file, List<JsonObject> events, int index, Dictionary<int, JsonObject> requests, uint self)
{
    var effect = events[index];
    var t = D(effect, "t");
    var action = U(effect, "action");
    var seq = I(effect, "seq");
    var use = new Use { File = file, T = t, Action = action, Seq = seq, Lock = D(effect, "lock") };

    if (seq > 0 && requests.TryGetValue(seq, out var request))
    {
        use.RequestT = D(request, "t");
        // Degrees between the target's facing and the direction to the player: 0 front, 180 rear.
        if (request["self"] is JsonArray me && request["target"] is JsonArray them)
        {
            var (dx, dz) = (me[0]!.GetValue<double>() - them[0]!.GetValue<double>(), me[1]!.GetValue<double>() - them[1]!.GetValue<double>());
            var r = them[2]!.GetValue<double>();
            var length = Math.Sqrt(dx * dx + dz * dz);
            if (length > 1e-3) use.Angle = Math.Acos(Math.Clamp((dx * Math.Sin(r) + dz * Math.Cos(r)) / length, -1, 1)) * 180 / Math.PI;
        }
        var press = events.Take(index).LastOrDefault(e => S(e, "e") == "press" && B(e, "accepted") && I(e, "mode") != 255
            && (U(e, "adjusted") == action || U(e, "action") == action) && D(e, "t") <= use.RequestT + 0.001);
        if (press != null) { use.PressT = D(press, "t"); use.Queued = use.RequestT - use.PressT > 0.1; }
        var unlock = events.Skip(index).FirstOrDefault(e => S(e, "e") == "unlock");
        if (unlock != null) use.ClientLockSpan = D(unlock, "t") - use.RequestT;
        foreach (var r in events.Where(e => S(e, "e") == "recast" && U(e, "action") == action && Math.Abs(D(e, "t") - use.RequestT.Value) < 0.15))
            use.Recasts.Add((I(r, "group"), D(r, "total")));
    }

    foreach (var target in effect["targets"]!.AsArray())
    {
        var fx = target!["fx"]!.AsArray().Select(f => f!.AsArray().Select(v => v!.GetValue<int>()).ToArray()).ToList();
        use.Targets.Add((target["id"]!.GetValue<uint>(), fx));
    }

    var after = events.Skip(index + 1).TakeWhile(e => D(e, "t") <= t + 0.12).ToList();
    use.ComboAfter = after.Where(e => S(e, "e") == "combo").Select(e => U(e, "action")).Cast<uint?>().FirstOrDefault();

    // Statuses the effect names (StatusGain on target 0x0E / on source 0x0F) are followed until they
    // show up: some appear at once with a negative placeholder duration and are confirmed later by
    // the status list, others only appear when the status list arrives.
    var later = events.Skip(index + 1).TakeWhile(e => D(e, "t") <= t + 3).ToList();
    foreach (var (targetId, fx) in use.Targets)
        foreach (var f in fx.Where(f => f[0] is 14 or 15))
        {
            var statusId = (uint)f[6];
            var who = f[0] == 15 || targetId == self ? "self" : "target";
            var first = later.FirstOrDefault(e => S(e, "e") == "status" && U(e, "id") == statusId && S(e, "who") == who && U(e, "src") == self);
            if (first == null) { use.Statuses.Add(new StatusChange(who, "?", statusId, f[1], 0, true)); continue; }
            var delay = D(first, "t") - t;
            var predicted = S(first, "op") == "+" && D(first, "remaining") < 0;
            var change = new StatusChange(who, S(first, "op") == "~" ? "~" : "+", statusId, I(first, "param"), D(first, "remaining"), true)
            { Shown = predicted ? "predicted" : "server", ShowDelay = delay, EffectParam = f[1] };
            if (predicted)
            {
                var confirm = later.FirstOrDefault(e => S(e, "e") == "status" && S(e, "op") == "~" && U(e, "id") == statusId && S(e, "who") == who
                    && U(e, "src") == self && D(e, "t") > D(first, "t"));
                if (confirm != null) change = change with { ConfirmDelay = D(confirm, "t") - t, ConfirmRemaining = D(confirm, "remaining") };
            }
            use.Statuses.Add(change);
        }
    foreach (var s in after.Where(e => S(e, "e") == "status" && S(e, "op") == "-"))
        use.Statuses.Add(new StatusChange(S(s, "who"), "-", U(s, "id"), I(s, "param"), D(s, "remaining"), U(s, "src") == self));

    var gaugeBefore = events.Take(index).LastOrDefault(e => S(e, "e") == "gauge" && D(e, "t") < (use.RequestT ?? t));
    var gaugeAfter = events.Take(index + 1).Concat(events.Skip(index + 1).TakeWhile(e => D(e, "t") <= t + 0.15))
        .LastOrDefault(e => S(e, "e") == "gauge");
    if (gaugeBefore != null && gaugeAfter != null)
        use.Gauge = GaugeDelta(U(gaugeAfter, "job"), S(gaugeBefore, "raw"), S(gaugeAfter, "raw"));
    return use;
}

// Only the parts of a gauge that an action sets; timers counting down are not changes.
static string? GaugeDelta(uint job, string before, string after)
{
    var a = Convert.FromHexString(before);
    var b = Convert.FromHexString(after);
    if (job == 22)
    {
        var parts = new List<string>();
        var timerBefore = a[0] | a[1] << 8;
        var timerAfter = b[0] | b[1] << 8;
        if (timerAfter > timerBefore + 500) parts.Add($"红莲龙血→{timerAfter / 1000.0:F1}s");
        if (a[2] != b[2]) parts.Add($"状态{a[2]}→{b[2]}");
        if (a[4] != b[4]) parts.Add($"龙眼雷电{a[4]}→{b[4]}");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }
    var changed = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).Select(i => $"[{i}]{a[i]}→{b[i]}").ToList();
    return changed.Count == 0 ? null : string.Join(" ", changed);
}

// ---- Report ----

var md = new StringBuilder();
md.AppendLine("# 技能录制分析");
md.AppendLine();
md.AppendLine($"录制文件：{string.Join("、", args.Skip(2).Select(Path.GetFileName))}");
md.AppendLine();
md.AppendLine("说明：锁=服务器动作锁；延迟=按键→请求 / 请求→回包（毫秒中位数）；复唱=组:总时长（括号内为表值）；连击=回包后客户端连击状态；状态确认=回包到服务器状态列表的延迟。");
md.AppendLine();
md.AppendLine("| 技能 | ID | 次数 | 类型 | 锁 | 延迟 | 复唱 | 连击标记→后续 | 目标数 | 伤害均值 | 状态 | 量谱 |");
md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");

var summaries = new JsonArray();
foreach (var group in uses.GroupBy(u => u.Action).OrderBy(g => g.Min(u => u.T)))
{
    var id = group.Key;
    actions.TryGetRow(id, out var sheet);
    var list = group.ToList();
    var gcd = list.Any(u => u.Recasts.Any(r => r.Group == 57)) || sheet.CooldownGroup == 58;
    var locks = Distinct(list.Select(u => u.Lock.ToString("0.###", CultureInfo.InvariantCulture)));
    var pressLatency = Median(list.Where(u => u.PressT != null && !u.Queued).Select(u => (u.RequestT!.Value - u.PressT!.Value) * 1000));
    var responseLatency = Median(list.Where(u => u.RequestT != null).Select(u => (u.T - u.RequestT!.Value) * 1000));
    var recasts = Distinct(list.SelectMany(u => u.Recasts).Select(r => $"{r.Group}:{r.Total:0.##}"));
    var sheetRecast = $"{sheet.CooldownGroup}:{sheet.Recast100ms / 10.0:0.##}" + (sheet.MaxCharges > 1 ? $"×{sheet.MaxCharges}" : "")
        + (sheet.AdditionalCooldownGroup > 0 ? $"+{sheet.AdditionalCooldownGroup}" : "");
    var markers = Distinct(list.Select(u => u.Targets.SelectMany(x => x.Fx).FirstOrDefault(f => f[0] == 27) is { } m ? (m[1] == 1 ? "续" : "起") : "无"));
    var comboAfter = Distinct(list.Select(u => u.ComboAfter is { } c ? ActionName(c) : "—"));
    var targetCounts = Distinct(list.Select(u => u.Targets.Count.ToString()));
    var damage = list.SelectMany(u => u.Targets.SelectMany(x => x.Fx)).Where(f => f[0] == 3).Select(f => (double)Amount(f)).ToList();
    var statusText = string.Join("；", list.SelectMany(u => u.Statuses).GroupBy(s => (s.Who, s.Op, s.Id)).Select(g =>
    {
        var head = $"{(g.Key.Who == "self" ? "自" : "目标")}{g.Key.Op}{StatusName(g.Key.Id)}({g.Key.Id})";
        if (g.Key.Op is "-" or "?") return head;
        // A server-shown status already counts down from its own application time, which the
        // client never sees; its first remaining value is the closest observable duration.
        var duration = g.Select(s => s.Remaining < 0 ? -s.Remaining : Math.Ceiling(s.Remaining * 10) / 10).Max();
        var shown = g.Select(s => s.Shown).Distinct().Single() == "predicted"
            ? $"预测，确认+{Range(g.Select(s => s.ConfirmDelay))}ms"
            : $"服务器+{Range(g.Select(s => s.ShowDelay))}ms";
        var param = g.Select(s => s.EffectParam).Distinct().ToList();
        return $"{head} {duration:0.#}s {shown}" + (param.Any(p => p != 0) ? $" p0={string.Join("/", param)}" : "");
    }));
    var gauge = Distinct(list.Select(u => u.Gauge).Where(g => g != null)!);

    md.AppendLine($"| {ActionName(id)} | {id} | {list.Count} | {(gcd ? "GCD" : "能力")} | {locks} | {pressLatency:0}/{responseLatency:0} | {recasts} ({sheetRecast}) | {markers}→{comboAfter} | {targetCounts} | {(damage.Count > 0 ? damage.Average().ToString("0") : "—")} | {statusText} | {gauge} |");

    summaries.Add(new JsonObject
    {
        ["action"] = id,
        ["name"] = ActionName(id),
        ["count"] = list.Count,
        ["gcd"] = gcd,
        ["serverLock"] = new JsonArray(list.Select(u => (JsonNode)u.Lock).Distinct().ToArray()),
        ["pressToRequestMs"] = pressLatency,
        ["requestToEffectMs"] = responseLatency,
        ["clientLockSpanMs"] = Median(list.Where(u => u.ClientLockSpan != null).Select(u => u.ClientLockSpan!.Value * 1000)),
        ["queued"] = list.Count(u => u.Queued),
        ["recasts"] = recasts,
        ["sheet"] = new JsonObject
        {
            ["level"] = sheet.ClassJobLevel,
            ["cast"] = sheet.Cast100ms / 10.0,
            ["recast"] = sheet.Recast100ms / 10.0,
            ["cooldownGroup"] = sheet.CooldownGroup,
            ["additionalCooldownGroup"] = sheet.AdditionalCooldownGroup,
            ["maxCharges"] = sheet.MaxCharges,
            ["range"] = sheet.Range,
            ["effectRange"] = sheet.EffectRange,
            ["castType"] = sheet.CastType,
            ["xAxisModifier"] = sheet.XAxisModifier,
            ["comboFrom"] = sheet.ActionCombo.RowId,
            ["preservesCombo"] = sheet.PreservesCombo,
            ["statusGainSelf"] = sheet.StatusGainSelf.RowId,
            ["category"] = sheet.ActionCategory.RowId,
        },
        ["comboMarker"] = markers,
        ["comboAfter"] = comboAfter,
        ["targets"] = targetCounts,
        ["damage"] = damage.Count == 0 ? null : new JsonObject
        {
            ["n"] = damage.Count, ["mean"] = Math.Round(damage.Average()), ["min"] = damage.Min(), ["max"] = damage.Max(),
        },
        ["effectTypes"] = Distinct(list.SelectMany(u => u.Targets.SelectMany(x => x.Fx)).Where(f => f[0] is not (3 or 27))
            .Select(f => $"type{f[0]} p0={f[1]} p4={f[5]} v={f[6]}")),
        ["damageParam2"] = Distinct(list.SelectMany(u => u.Targets.SelectMany(x => x.Fx)).Where(f => f[0] == 3).Select(f => f[3].ToString())),
        ["statuses"] = statusText,
        ["gauge"] = gauge,
        ["uses"] = new JsonArray(list.Select(u => (JsonNode)JsonSerializer.SerializeToNode(u)!).ToArray()),
    });
}

// DRG positionals; recordings made before the recorder logged poses show no angle.
var positionals = new Dictionary<uint, string> { [88] = "背", [25772] = "背", [3556] = "背", [3554] = "侧" };
md.AppendLine();
md.AppendLine("## 身位判定");
md.AppendLine();
md.AppendLine("| 时间 | 文件 | 技能 | 要求 | 请求时角度 | 角度判定 | 加成% |");
md.AppendLine("|---|---|---|---|---|---|---|");
foreach (var u in uses.Where(u => positionals.ContainsKey(u.Action)))
{
    var wanted = positionals[u.Action];
    var hit = u.Angle is not { } a ? "?" : (wanted == "背" ? a >= 135 : a is > 45 and < 135) ? "命中" : "未命中";
    var bonus = u.Targets.FirstOrDefault().Fx?.FirstOrDefault(f => f[0] == 3)?[3];
    md.AppendLine($"| {u.T:0.00} | {u.File[..15]} | {ActionName(u.Action)} | {wanted} | {(u.Angle is { } x ? $"{x:0}°" : "—")} | {hit} | {bonus} |");
}

md.AppendLine();
md.AppendLine("## 被拒绝的按键");
md.AppendLine();
md.AppendLine("| 技能 | 次数 | 动作锁中 | GCD 中 | 其他 |");
md.AppendLine("|---|---|---|---|---|");
foreach (var g in rejections.GroupBy(r => r.Action).OrderByDescending(g => g.Count()))
    md.AppendLine($"| {ActionName(g.Key)} ({g.Key}) | {g.Count()} | {g.Count(r => r.LockActive)} | {g.Count(r => !r.LockActive && r.GcdActive)} | {g.Count(r => !r.LockActive && !r.GcdActive)} |");

md.AppendLine();
md.AppendLine("## 非技能触发的状态消失（自然到期等）");
md.AppendLine();
md.AppendLine("| 时间 | 文件 | 对象 | 状态 | 消失时剩余 |");
md.AppendLine("|---|---|---|---|---|");
foreach (var r in removals.Where(r => !r.AtUse))
    md.AppendLine($"| {r.T:0.00} | {r.File[..15]} | {r.Who} | {StatusName(r.Id)}({r.Id}) | {r.Remaining:0.00} |");

md.AppendLine();
md.AppendLine("## 标记");
md.AppendLine();
foreach (var m in marks) md.AppendLine($"- {m.File[..15]} {m.T:0.00}s：{m.Text}");

File.WriteAllText(args[1] + ".md", md.ToString());
File.WriteAllText(args[1] + ".json", summaries.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
Console.WriteLine($"{uses.Count} uses, {uses.Select(u => u.Action).Distinct().Count()} actions -> {args[1]}.md / .json");
return 0;

static string S(JsonObject e, string k) => e[k]?.GetValue<string>() ?? "";
static double D(JsonObject e, string k) => e[k]?.GetValue<double>() ?? 0;
static int I(JsonObject e, string k) => e[k]?.GetValue<int>() ?? 0;
static uint U(JsonObject e, string k) => e[k]?.GetValue<uint>() ?? 0;
static bool B(JsonObject e, string k) => e[k]?.GetValue<bool>() ?? false;
static string Distinct(IEnumerable<string> values) => string.Join("、", values.Distinct());
static string Range(IEnumerable<double?> values)
{
    var ms = values.Where(v => v != null).Select(v => v!.Value * 1000).ToList();
    if (ms.Count == 0) return "?";
    return ms.Max() - ms.Min() < 20 ? $"{ms.Average():0}" : $"{ms.Min():0}–{ms.Max():0}";
}
static double? Median(IEnumerable<double> values)
{
    var sorted = values.OrderBy(v => v).ToList();
    return sorted.Count == 0 ? null : Math.Round(sorted[sorted.Count / 2], 1);
}
// Param4 0x40 marks Param3 as bits 16-23 of the amount.
static long Amount(int[] fx) => fx[6] + ((fx[5] & 0x40) != 0 ? (long)fx[4] << 16 : 0);

sealed class Use
{
    public string File { get; set; } = "";
    public double T { get; set; }
    public uint Action { get; set; }
    public int Seq { get; set; }
    public double Lock { get; set; }
    public double? RequestT { get; set; }
    public double? PressT { get; set; }
    public bool Queued { get; set; }
    public double? ClientLockSpan { get; set; }
    public double? Angle { get; set; }
    public uint? ComboAfter { get; set; }
    public string? Gauge { get; set; }
    public List<(int Group, double Total)> Recasts { get; } = [];
    public List<(uint Id, List<int[]> Fx)> Targets { get; } = [];
    public List<StatusChange> Statuses { get; } = [];
}

sealed record StatusChange(string Who, string Op, uint Id, int Param, double Remaining, bool FromSelf)
{
    public string? Shown { get; init; }
    public double? ShowDelay { get; init; }
    public int EffectParam { get; init; }
    public double? ConfirmDelay { get; init; }
    public double? ConfirmRemaining { get; init; }
}
