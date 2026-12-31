#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

public abstract partial class PartyCombatController
{
    private readonly Dictionary<SimPartyNpc, float> lastBegin = [];
    private readonly Dictionary<SimPartyNpc, string> lastWhy = [];
    private readonly HashSet<SimPartyNpc> idleLogged = [];
    private float idleCheckAt;
    private const float IdleReport = 4f;

    private sealed class DecisionStats
    {
        internal int Frames, Skipped, Decisions, Declined, Begun, Starved;
        internal float Since = float.NaN;
    }
    private readonly DecisionStats stats = new();
    private void ReportStats(SimWorld world, float now)
    {
        if (float.IsNaN(stats.Since) || now < stats.Since) { stats.Since = now; return; }
        if (now - stats.Since < 10f) return;
        Core.DiagnosticLog.Info($"[PartyCombat] {now - stats.Since:F1}s: frames={stats.Frames} modelFrames={stats.Skipped} " +
            $"decisions={stats.Decisions} declined={stats.Declined} begun={stats.Begun} starvedFrames={stats.Starved}.");
        ReportBossStatuses(world);
        stats.Frames = stats.Skipped = stats.Decisions = stats.Declined = stats.Begun = stats.Starved = 0;
        stats.Since = now;
    }

    private static void ReportBossStatuses(SimWorld world)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().Where(e => e.IsActive && !e.Dead && e.Targetable && e.SpawnConfig.IsHostile))
        {
            var logical = string.Join(",", enemy.ActiveStatuses.Select(s =>
                $"{s.StatusId}@{s.Slot}{(s.Hidden ? "h" : "")}/{(s.ShownSource ?? s.SourceObject).ObjectId:X}"));
            var native = enemy.Proxy is ICombatStatusReadback read && read.ReadCombatStatuses() is { } rows
                ? string.Join(",", rows.Select(r => $"{r.StatusId}/{r.SourceEntityId:X}")) : "unreadable";
            Core.DiagnosticLog.Info($"[BossStatus] {enemy.DisplayName} 0x{enemy.EntityId:X}: logical=[{logical}] native=[{native}]");
        }
    }

    private protected virtual bool? HasSharedTarget(SimWorld world) => null;

    private void ReportIdle(SimWorld world, ReadOnlySpan<SimPartyNpc> members, float now, HashSet<SimPartyNpc> pressed)
    {
        foreach (var bot in pressed) { lastBegin[bot] = now; idleLogged.Remove(bot); }
        if (now < idleCheckAt && idleCheckAt - now < 2f) return;
        idleCheckAt = now + .5f;
        var up = HasSharedTarget(world);
        foreach (var bot in members)
        {
            // Forced marches and other action locks are intentional downtime. Describing
            // an idle model queries its entire hotbar, which is costly during party-wide locks.
            if (bot.Dead || !bot.AiEnabled || bot.ActionsLocked || !world.Party.IsBotDriven(bot) ||
                !lastBegin.TryGetValue(bot, out var since) || since > now ||
                !(up ?? (SelectTarget(world, bot) != null)))
            {
                lastBegin[bot] = now;
                idleLogged.Remove(bot);
                continue;
            }
            if (now - since < IdleReport || !idleLogged.Add(bot)) continue;
            var pendingNote = pending.TryGetValue(bot, out var cast) ? $" pending={cast.Plan.ActionId}" : "";
            Core.DiagnosticLog.Warn($"[PartyCombat] {bot.Role} job={bot.ClassJob} idle {now - since:F1}s with a boss up: " +
                $"busy={bot.Casting.IsBusy} casting={bot.Casting.IsCasting}/{bot.Proxy?.CastActionId} locked={bot.ActionsLocked} " +
                $"lb={world.Party.IsUsingLimitBreak(bot)}{pendingNote} readyIn={readyAt.GetValueOrDefault(bot) - now:F1} " +
                $"moving={Moving(bot)} last={lastWhy.GetValueOrDefault(bot) ?? "none"} model={resolver.DescribeModel(bot) ?? "-"}.");
        }
    }
}
