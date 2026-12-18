using System;
using System.Collections.Generic;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

internal sealed record SeatBrief(Guid Peer, PartyRole Role, string Instruction);
internal sealed record BriefingMessage(string RunId, int Lesson, float Until, string Title, SeatBrief[] Seats)
    : MpMessage, IHostOnlyMessage;

// The control DTO uses fields. Relay JSON serializes properties only.
internal sealed record ReportRow(int Role, int Job, long Damage, string Advice);
internal sealed record ReportLog(float Time, int Role, uint ActionId, string Action, string Target, string Kind, long Damage)
{
    private static string Text(string? value, int limit)
    {
        var clean = NetGuard.Clean(value);
        var count = Math.Min(limit, clean.Length);
        if (count > 0 && char.IsHighSurrogate(clean[count - 1])) --count;
        return clean[..count];
    }

    internal ReportLog? Normalize() => !float.IsFinite(Time) || Time < 0 || Role is < -1 or > 7 || Damage < 0
        ? null : this with { Action = Text(Action, 96), Target = Text(Target, 64), Kind = Text(Kind, 24) };
}

internal sealed record RunReportMessage(string RunId, string Duty, string Phase, string Outcome, string Summary,
    float Seconds, ReportRow[] Rows, ReportLog[]? Logs = null, bool LogsTruncated = false) : MpMessage, IHostOnlyMessage
{
    public string? StartPhase { get; init; }
    private const int MaxLogs = 64;

    internal static RunReportMessage From(LastRunSnapshot snapshot)
    {
        var source = snapshot.logs ?? [];
        var logs = new List<ReportLog>(Math.Min(source.Length, MaxLogs));
        for (int i = Math.Max(0, source.Length - MaxLogs); i < source.Length; ++i)
            if (source[i] is { } l && new ReportLog(l.time, l.role, l.actionId, l.action, l.target, l.kind, l.damage)
                .Normalize() is { } entry) logs.Add(entry);
        return new(snapshot.runId, snapshot.duty, snapshot.phase, snapshot.outcome, snapshot.summary, snapshot.seconds,
            Array.ConvertAll(snapshot.rows, r => new ReportRow(r.role, r.job, r.damage, r.advice)),
            logs.ToArray(), snapshot.logsTruncated || logs.Count != source.Length) { StartPhase = snapshot.startPhase };
    }

    internal LastRunLog[] ReadLogs()
    {
        if (Logs is not { Length: > 0 }) return [];
        var logs = new List<LastRunLog>(Math.Min(Logs.Length, MaxLogs));
        for (int i = Math.Max(0, Logs.Length - MaxLogs); i < Logs.Length; ++i)
            if (Logs[i]?.Normalize() is { } l)
                logs.Add(new() { time = l.Time, role = l.Role, actionId = l.ActionId, action = l.Action,
                    target = l.Target, kind = l.Kind, damage = l.Damage });
        return logs.ToArray();
    }
}

internal sealed class PeerBriefings
{
    private string? run;
    private PartyRole? seat;
    private readonly HashSet<int> seen = [];
    private bool settled;
    private readonly List<PracticeCue> cues = [];
    internal PracticeCueSheet? Read(float now)
    {
        if (settled || run == null || seat == null) return null;
        cues.RemoveAll(c => now >= c.until);
        return new() { runId = run, seconds = now, items = cues.ConvertAll(c => c.Copy()).ToArray() };
    }

    internal void Begin(string? id, PartyRole? role)
    {
        if (id == run && role == seat) return;
        run = id;
        seat = role;
        seen.Clear();
        cues.Clear();
        settled = false;
    }

    internal void Clear() => Begin(null, null);

    private bool Matches(string id, PartyRole? role) => !settled && !string.IsNullOrEmpty(run) && run == id &&
        role != null && role == seat;

    internal string? Take(BriefingMessage message, Guid peer, PartyRole role, float now)
    {
        if (!Matches(message.RunId, role) || message.Lesson <= 0 || message.Seats is not { Length: > 0 and <= 8 } ||
            !float.IsFinite(message.Until) || now >= message.Until) return null;
        foreach (var item in message.Seats)
            if (item != null && item.Peer == peer && item.Role == role && seen.Add(message.Lesson))
            {
                var text = NetGuard.Clean(item.Instruction);
                cues.RemoveAll(c => c.until <= now);
                if (cues.Count >= 16) cues.RemoveAt(0);
                cues.Add(new() { id = message.Lesson, from = now, until = message.Until, personal = true,
                    title = NetGuard.Clean(message.Title), instruction = text });
                return text;
            }
        return null;
    }

    internal LastRunSnapshot? TakeReport(RunReportMessage report, PartyRole? role)
    {
        if (!Matches(report.RunId, role) || report.Rows is not { Length: <= 8 } ||
            !float.IsFinite(report.Seconds) || report.Seconds < 0) return null;
        var rows = new LastRunRow[report.Rows.Length];
        var roles = 0;
        for (var i = 0; i < rows.Length; ++i)
        {
            var row = report.Rows[i];
            if (row == null || (uint)row.Role >= 8 || row.Damage < 0 || (roles & (1 << row.Role)) != 0) return null;
            roles |= 1 << row.Role;
            rows[i] = new LastRunRow { role = row.Role, job = row.Job, player = (PartyRole)row.Role == role,
                damage = row.Damage, advice = NetGuard.Clean(row.Advice) };
        }
        var logs = report.ReadLogs();
        settled = true;
        return new LastRunSnapshot { runId = report.RunId, duty = NetGuard.Clean(report.Duty),
            startPhase = NetGuard.Clean(report.StartPhase), phase = NetGuard.Clean(report.Phase), outcome = NetGuard.Clean(report.Outcome),
            summary = NetGuard.Clean(report.Summary), seconds = report.Seconds, rows = rows, logs = logs,
            logsTruncated = report.LogsTruncated || logs.Length != (report.Logs?.Length ?? 0) };
    }
}

public sealed partial class MultiplayerManager
{
    private readonly PeerBriefings peerBriefings = new();
    internal PracticeCueSheet? PeerCues => !IsHost && peerRunStarted && !peerRunStartPending
        ? peerBriefings.Read(Plugin.Game.Events.Elapsed) : null;
    private static readonly string[] BriefSeats = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];

    private static void PrintBrief(PartyRole role, string title, string instruction)
    {
        if (!string.IsNullOrWhiteSpace(instruction))
            Plugin.ChatGui.Print($"[机制] {BriefSeats[(int)role]}｜{NetGuard.Clean(title)}　{instruction}");
    }

    private Action<int, float, string, Func<PartyRole, string>>? emitHostBrief;

    private void TickBriefings(bool host)
    {
        var game = Plugin.Game;
        if (!MechanicTeaching.CanPresent(game)) return;
        game.World.Teaching.DrainBriefings(host ? (emitHostBrief ??= HostBrief) : LocalBrief);
    }

    private static void LocalBrief(int id, float until, string title, Func<PartyRole, string> instruction)
    {
        var world = Plugin.Game.World;
        if (world.Teaching.BriefEnabled && world.Party.Player is { } player && player.IsAlive())
            PrintBrief(player.Role, title, instruction(player.Role));
    }

    private void HostBrief(int id, float until, string title, Func<PartyRole, string> instruction)
    {
        var world = Plugin.Game.World;
        List<SeatBrief> seats = [];
        foreach (var (role, peer) in Session.ClaimedBy)
            if (peer != MyPeerId && world.Party.Get(role).IsAlive())
                seats.Add(new(peer, role, instruction(role)));
        if (seats.Count != 0) _ = Send(new BriefingMessage(world.Teaching.RunId, id, until, title, seats.ToArray()));
        LocalBrief(id, until, title, instruction);
    }

    private void ReceiveBriefing(BriefingMessage message)
    {
        if (!running || !peerRunStarted || MyClaimedRole is not { } role) return;
        var game = Plugin.Game;
        var text = peerBriefings.Take(message, MyPeerId, role, peerRunStartPending ? 0 : game.Events.Elapsed);
        if (text != null && game.World.Teaching.BriefEnabled) PrintBrief(role, message.Title, text);
    }

    // Leave is deferred, but some exit paths close the stream on this frame.
    private void SettleHostBeforeExit()
    {
        if (IsHost && running && hostScenarioStarted && Plugin.Game.Mode == SessionMode.Host && Plugin.Game.ActiveScenario != null)
            Plugin.Game.LastRun?.Settle(exited: true);
    }

    private void PublishRunReport(LastRunSnapshot snapshot)
    {
        if (IsHost && running && hostScenarioStarted && snapshot.runId == Plugin.Game.World.Teaching.RunId)
        {
            if (Plugin.Game.ActiveScenario is IRoomCombatScenario) SendPingAndRefreshStatuses();
            _ = Send(RunReportMessage.From(snapshot));
        }
    }
}
