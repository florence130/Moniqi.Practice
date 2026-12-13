using System;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

internal sealed class LastRunHistory
{
    private volatile LastRunSnapshot? last;
    internal LastRunSnapshot? Capture() => last?.Copy();
    internal void Store(LastRunSnapshot snapshot) => last = snapshot.Copy();
}

internal sealed class PullStatistics(string runId, string duty, string phase)
{
    private static readonly string[] Seats = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
    private readonly LastRunRow[] rows = Enumerable.Range(0, 8).Select(i => new LastRunRow { role = i }).ToArray();
    private readonly (float Time, string Cause)?[] deaths = new (float, string)?[8];
    private readonly string startPhase = phase;
    private string currentPhase = phase;
    private float? firstHit;

    private readonly record struct Entry(long Order, float At, int Role, uint Action, uint Target, uint Damage, string Kind, string Text);
    private readonly Entry[] recent = new Entry[64];
    private readonly Entry[] latestSeat = new Entry[8];
    private readonly Entry[] critical = new Entry[16];
    private long order;
    private int criticalIndex;

    private void Record(float time, int role, string kind, string text = "", uint action = 0, uint target = 0, uint damage = 0)
    {
        if (published || !float.IsFinite(time) || terminalAt is float stop && time > stop) return;
        var entry = new Entry(++order, time, role, action, target, damage, kind, text);
        recent[(order - 1) % recent.Length] = entry;
        if (kind == "hit") latestSeat[role] = entry;
        else if (kind is "death" or "failure") critical[criticalIndex++ % critical.Length] = entry;
    }

    private static string ShortText(string value)
    {
        if (value.Length > 48) value = value[..(char.IsHighSurrogate(value[47]) ? 47 : 48)];
        return value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
    }

    private static string ActionLabel(uint id)
    {
        if (id == 0) return "伤害";
        try { return Natives.Data?.ActionName(id) ?? id.ToString(); }
        catch (Exception) { return id.ToString(); }
    }

    // Keep seat coverage and critical events even when a burst fills the entire recent window.
    private LastRunLog[] FreezeLogs(float seconds) => critical.Concat(latestSeat)
        .Concat(recent.OrderByDescending(e => e.Order)).Where(e => e.Order != 0)
        .DistinctBy(e => e.Order).Take(recent.Length).OrderBy(e => e.At).ThenBy(e => e.Order)
        .Select(e => new LastRunLog
        {
            time = Math.Clamp(e.At - (firstHit ?? e.At), 0, seconds), role = e.Role,
            actionId = e.Action, action = ShortText(e.Kind == "hit" ? ActionLabel(e.Action) : e.Text),
            target = e.Target != 0 ? $"#{e.Target:X8}" : e.Kind is "death" or "prevented" ? Seats[e.Role] : "",
            kind = e.Kind, damage = e.Damage
        }).ToArray();

    private string? failure;
    private string? issue;
    private float? terminalAt;
    private bool Terminal => terminalAt.HasValue;
    private bool ambiguous;
    private int? responsible;
    private bool published;
    private (int Role, float Time)? missedTower;
    private const string EmptyTower = "Morn Afah's Edge: an execution tower was empty.";

    internal void ReportMissedTower(int role, float time)
    {
        if (published || Terminal || role is < 0 or > 7) return;
        if (missedTower is { } prior && prior.Time == time && prior.Role != role) role = -1;
        missedTower = (role, time);
    }

    internal void Seat(int role, int job, bool player)
    {
        rows[role].job = job;
        rows[role].player = player;
    }

    internal void Phase(string name)
    {
        if (!Terminal && name is not ("" or "Wipe" or "Clear")) currentPhase = name;
    }

    internal void Hit(int role, int job, bool limitBreak, uint damage, float time, uint action = 0, uint target = 0)
    {
        if (published || terminalAt.HasValue && time > terminalAt.Value) return;
        firstHit ??= time;
        if (limitBreak) return;
        Record(time, role, "hit", action: action, target: target, damage: damage);
        rows[role].damage += damage;
        if (job > 0) rows[role].job = job;
    }

    internal void Death(int role, string cause, float time, bool prevented)
    {
        if (role is < 0 or > 7) return;
        Record(time, role, prevented ? "prevented" : "death", ShortText(Describe(cause)));
        if (!prevented) deaths[role] = (time, cause);
        rows[role].advice = cause switch
        {
            _ when cause.Contains("跌落") || cause.Contains("场外") => "远离场边",
            _ when cause.Contains("面向凝视源") => "背对凝视",
            _ when cause.Contains("分散重叠") => "拉开分散",
            _ when cause.Contains("连线未拉长") => "拉长连线",
            _ when cause.Contains("坦克未处于本侧最前方") => "站本侧最前",
            _ when cause.Contains("元素抗性错误侧") => "核对元素侧",
            _ when IsEnrage(cause) => "优化爆发",
            _ => "复盘致死技能"
        };
    }

    internal void Failed(string reason, bool freeze, float time)
    {
        Record(time, -1, freeze ? "failure" : "issue", ShortText(Describe(reason)));
        if (!freeze) { issue = Describe(reason); return; }
        if (!Terminal && reason == EmptyTower && missedTower is { Role: >= 0 } evidence && evidence.Time == time)
            responsible = evidence.Role;
        reason = Describe(reason);
        if (Terminal && failure != reason) ambiguous = true;
        if (!Terminal) failure = reason;
        terminalAt ??= time;
        // Only a seat-specific rule violation echoed by the encounter at the same instant is evidence.
        if (!(reason.EndsWith("：面向凝视源", StringComparison.Ordinal) ||
            reason.EndsWith("：元素抗性错误侧", StringComparison.Ordinal) || reason.EndsWith("：坦克未处于本侧最前方", StringComparison.Ordinal) ||
            reason == "龙眼球未成熟即接触")) return;
        for (var i = 0; i < deaths.Length; i++)
        {
            if (deaths[i] is not { } death || death.Time != time || death.Cause != reason) continue;
            if (responsible.HasValue && responsible != i) ambiguous = true;
            responsible = i;
        }
    }

    internal void Resume()
    {
        if (published) return;
        terminalAt = null;
        missedTower = null;
        failure = null;
        responsible = null;
        ambiguous = false;
    }

    private static string Describe(string cause) => cause switch
    {
        EmptyTower => "龙王剑塔无人承接",
        "Morn Afah's Edge: all party members fell to the swords." => "龙王剑塔后无人存活",
        "Meteor Impact: a Holy Meteor survived its detonation." => "圣陨石爆炸前未被击破",
        "Haurchefant was defeated before the spear was destroyed." => "长枪击破前奥尔什方已倒下",
        "Pierce: the spear was not defeated before Haurchefant was pierced." => "长枪未及时击破，奥尔什方被贯穿",
        "首领狂暴（40263）。" => "保护目标失败（碎片或暗水晶被击破）",
        "P1: party preparation did not finish; the encounter was not pulled." or
        "P2: party preparation timed out before pull." => "开战前小队准备超时",
        _ when cause.EndsWith("the opening caster did not start a spell within ten seconds.", StringComparison.Ordinal) => "开场十秒内未开始读条",
        _ when cause.Contains("an execution tower was empty", StringComparison.Ordinal) => "龙王剑塔无人承接",
        _ => cause
    };

    private static bool IsEnrage(string text) => text.Contains("狂暴") || text.Contains("enrage", StringComparison.OrdinalIgnoreCase);

    internal LastRunSnapshot? Finish(bool cleared, bool failed, bool wiped, bool exited, bool mistakes, float endTime)
    {
        if (published) return null;
        published = true;
        var (outcome, summary) = Result(cleared, failed, wiped, exited, mistakes, endTime);
        var end = terminalAt ?? endTime;
        var seconds = firstHit.HasValue ? Math.Max(0, end - firstHit.Value) : 0;
        if (!ambiguous && responsible is int seat && failure == Describe(EmptyTower)) rows[seat].advice = "按顺序进塔";
        foreach (var row in rows)
            if (string.IsNullOrEmpty(row.advice)) row.advice = row.job == 0 ? "" : outcome == "enrage" ? "对齐爆发" :
                row.damage == 0 && seconds >= 10 ? "检查目标" : "保持节奏";
        return new LastRunSnapshot { runId = runId, duty = duty, startPhase = this.startPhase, phase = currentPhase,
            outcome = outcome, summary = summary, seconds = seconds, logs = FreezeLogs(seconds),
            logsTruncated = order > recent.Length,
            rows = rows.Select(r => r.Copy()).ToArray() };
    }

    private (string, string) Result(bool cleared, bool failed, bool wiped, bool exited, bool mistakes, float endTime)
    {
        if (cleared) return ("clear", mistakes ? "练习完成，有失误记录" : "练习完成");
        if (failure != null && IsEnrage(failure)) return ("enrage", "首领狂暴，团队未及时击破");
        if (Terminal || failed || wiped)
        {
            if (failure is { Length: > 0 } reason && reason != "小队全灭。")
                return (wiped ? "wipe" : "failed", !ambiguous && responsible is int seat ? $"{reason}（{Seats[seat]}）" : $"{reason}（责任未明）");
            if (wiped || failure == "小队全灭。")
            {
                var causes = deaths.Where(d => d.HasValue && d.Value.Time == (terminalAt ?? endTime)).Select(d => d!.Value.Cause).ToArray();
                if (causes.Length >= 2 && causes.Length == deaths.Count(d => d.HasValue) && causes.All(c => c == causes[0]) && causes[0].Length > 0)
                    return ("wipe", $"小队全灭，共同死因：{Describe(causes[0])}（责任未明）");
                return ("wipe", "小队全灭，原因及责任未明");
            }
            if (issue is { Length: > 0 }) return ("unknown", $"练习失败，责任未明。曾记录：{issue}");
            return ("unknown", "练习失败，原因及责任未明");
        }
        return exited ? ("exited", "场景已退出") : ("stopped", "主动结束练习");
    }
}
