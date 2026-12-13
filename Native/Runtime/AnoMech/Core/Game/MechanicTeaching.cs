using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

// Read-only presentation on the encounter clock. Each lesson belongs to the same
// scheduler scope as its mechanic, including when a continuous run retires it early.
internal sealed class MechanicTeaching(SimWorld world)
{
    private sealed record Lesson(int Id, float From, float Until, EventScheduler.Scope? Scope, string Title,
        string Possible, Func<PartyRole, string> Instruction, Func<PartyRole, Vector3?>? Destination);
    private readonly List<Lesson> lessons = [];
    private (float At, float Until, PartyRole Role, Vector3 Position, EventScheduler.Scope? Scope)? move;
    private int serial;
    private readonly List<(PracticeCue Cue, EventScheduler.Scope? Scope)> casts = [];
    internal string RunId { get; private set; } = "";
    internal void BeginRun() { Clear(); serial = 0; RunId = Guid.NewGuid().ToString("N"); }
    internal bool Enabled { get; set; }
    internal bool BriefEnabled { get; set; }

    internal static bool CanPresent(Game game) => game.ActiveScenario != null &&
        game.LastRun is { Paused: false, Ended: false } && !game.World.SimEvents.Meter.Finished &&
        game.Status is SessionStatus.Running or SessionStatus.RunningWithMistake or SessionStatus.Failed;
    private readonly HashSet<int> announced = [];

    internal void DrainBriefings(Action<int, float, string, Func<PartyRole, string>> emit)
    {
        var now = world.Events.Elapsed;
        foreach (var lesson in lessons)
        {
            if (now < lesson.From || now >= lesson.Until || lesson.Scope?.IsCancelled == true || !announced.Add(lesson.Id)) continue;
            emit(lesson.Id, lesson.Until, lesson.Title, lesson.Instruction);
        }
    }

    internal void Explain(float delay, float duration, string title, string possible,
        Func<PartyRole, string> instruction, Func<PartyRole, Vector3?>? destination = null)
    {
        float now = world.Events.Elapsed;
        lessons.RemoveAll(l => l.Until <= now || l.Scope?.IsCancelled == true);
        lessons.Add(new(++serial, now + delay, now + delay + duration, world.Events.CurrentScope, title, possible, instruction, destination));
    }

    internal void Point(PartyRole role, Vector3 destination, float? until = null)
    {
        if (role != world.Party.PlayerRole) return;
        var now = world.Events.Elapsed;
        move = (now, MathF.Max(now + 8f, (until ?? now) + .5f), role, destination, world.Events.CurrentScope);
    }

    internal TeachingFrame? Read()
    {
        if (!Enabled || world.Party.Player is not { } player || !player.IsAlive()) return null;
        var now = world.Events.Elapsed;
        var role = player.Role;
        Lesson? lesson = null;
        foreach (var item in lessons)
            if (item.From <= now && now < item.Until && item.Scope?.IsCancelled != true &&
                (lesson == null || item.From >= lesson.From)) lesson = item;
        Vector3? point = lesson?.Destination?.Invoke(role);
        if (point == null && move is { } m && m.Role == role && now < m.Until && m.Scope?.IsCancelled != true &&
            (lesson == null || m.At + .05f >= lesson.From)) point = m.Position;
        SimEnemy? cast = null;
        if (lesson == null) cast = world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.Targetable && e.IsActive && e.IsCasting);
        if (lesson == null && point == null && cast == null) return null;
        var fallback = cast != null && cast.Casting.TargetId == player.GameObjectId ? "首领正在对你读条。" : "";
        fallback += point.HasValue ? "移动到高亮位置，留意下一次读条。" : "留意读条和场地预兆。";
        return new TeachingFrame { runId = RunId, title = lesson?.Title ?? (cast == null ? "攻略站位" : Natives.Data.ActionName(cast.CastActionId)), possible = lesson?.Possible ?? "",
            instruction = lesson?.Instruction(role) ?? fallback,
            hasPoint = point.HasValue, x = point?.X ?? 0, z = point?.Z ?? 0 };
    }

    internal void CastStarted(string name, float duration, bool targetsPlayer)
    {
        var now = world.Events.Elapsed;
        casts.RemoveAll(c => c.Cue.until + 2 < now || c.Scope?.IsCancelled == true);
        if (casts.Count >= 64) casts.RemoveAt(0);
        casts.Add((new PracticeCue { id = ++serial, cast = true, from = now, until = now + duration,
            title = name, instruction = targetsPlayer ? "首领对你读条，" + name : null }, world.Events.CurrentScope));
    }

    internal void PersonalMarker(string label)
    {
        var now = world.Events.Elapsed;
        casts.RemoveAll(c => c.Cue.until + 2 < now || c.Scope?.IsCancelled == true);
        casts.Add((new PracticeCue { id = ++serial, from = now, until = now + 2, personal = true,
            title = label, instruction = "你被点名，" + label }, world.Events.CurrentScope));
    }

    internal PracticeCueSheet ReadCues()
    {
        var now = world.Events.Elapsed;
        var player = world.Party.Player;
        var items = lessons.Where(l => l.Scope?.IsCancelled != true && l.Until + 2 >= now && l.From <= now + 45)
            .Select(l => new PracticeCue { id = l.Id, from = l.From, until = l.Until, title = l.Title,
                instruction = l.From <= now && player?.IsAlive() == true ? l.Instruction(player.Role) : null })
            .Concat(casts.Where(c => c.Scope?.IsCancelled != true && c.Cue.until + 2 >= now).Select(c => c.Cue))
            .OrderBy(c => c.from).TakeLast(80).ToArray();
        return new PracticeCueSheet { runId = RunId, seconds = now, items = items };
    }

    internal void ClearPoint() => move = null;

    internal void Clear() { lessons.Clear(); announced.Clear(); casts.Clear(); move = null; }
}
