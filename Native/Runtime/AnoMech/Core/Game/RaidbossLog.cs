using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Core.Game;

// Only the subscribed raidboss page receives these lines. ACT already observes actor spawns,
// party zone changes and combatant memory through its normal plugin.
internal sealed class RaidbossLog(SimWorld world)
{
    private readonly Queue<string> lines = new();
    private int serial, chars, epoch;
    private long requestedUntil;
    internal bool Enabled => Environment.TickCount64 < Volatile.Read(ref requestedUntil);
    internal void Request() => Volatile.Write(ref requestedUntil, Environment.TickCount64 + 4000);
    internal void Clear() { lines.Clear(); epoch++; serial = chars = 0; }
    internal RaidbossEvents? Read(string run, uint zone) => Enabled ? new() { run = run + "/" + epoch, zone = zone, last = serial, lines = lines.ToArray() } : null;

    private static string Id(SimCharacter? actor) => (actor?.EntityId ?? 0xE0000000u).ToString("X8");
    private static string Name(SimCharacter? actor) => actor switch
    {
        SimPartyNpc npc => npc.DisplayName, SimEnemy enemy => enemy.DisplayName, _ => actor?.Proxy?.Name ?? ""
    };
    private static string F(float number) => number.ToString("F4", CultureInfo.InvariantCulture);
    private void Add(string type, params string[] fields)
    {
        var line = type + "|" + DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture) + "|" +
            string.Join("|", fields.Select(f => (f ?? "").Replace('|', ' ').Replace('\n', ' ').Replace('\r', ' '))) + "|";
        lines.Enqueue(line); chars += line.Length; serial++;
        while (lines.Count > 192 || chars > 18000) chars -= lines.Dequeue().Length;
    }

    internal void Cast(SimEnemy caster, uint id, string ability, SimCharacter? target, Vector3? ground, float duration, float heading)
    {
        var p = world.Coordinates.ToGlobal(caster.Position);
        target ??= ground.HasValue ? null : caster;
        Add("20", Id(caster), Name(caster), id.ToString("X"), ability, Id(target), Name(target), F(duration), F(p.X), F(p.Z), F(p.Y), F(heading));
        var at = ground.HasValue ? world.Coordinates.ToGlobal(ground.Value) : p;
        Add("263", Id(caster), id.ToString("X"), F(at.X), F(at.Z), F(at.Y), F(heading));
    }

    internal void Ability(SimEnemy caster, uint id, SimCharacter? target, IEnumerable<SimCharacter> recipients, uint sequence)
    {
        var hits = recipients.Distinct().ToArray();
        if (hits.Length == 0) hits = [target ?? caster];
        var p = world.Coordinates.ToGlobal(caster.Position);
        for (int i = 0; i < hits.Length; i++)
        {
            var hit = hits[i]; var q = world.Coordinates.ToGlobal(hit.Position);
            var fields = new string[45];
            fields[0] = Id(caster); fields[1] = Name(caster); fields[2] = id.ToString("X"); fields[3] = Natives.Data.ActionName(id);
            fields[4] = Id(hit); fields[5] = Name(hit); fields[28] = F(q.X); fields[29] = F(q.Z); fields[30] = F(q.Y); fields[31] = F(hit.Rotation);
            fields[38] = F(p.X); fields[39] = F(p.Z); fields[40] = F(p.Y); fields[41] = F(caster.Rotation);
            fields[42] = sequence.ToString("X8"); fields[43] = i.ToString("X"); fields[44] = hits.Length.ToString("X");
            Add(hits.Length == 1 ? "21" : "22", fields);
        }
    }

    internal void PositionAndModel(SimEnemy actor, byte state)
    {
        var p = world.Coordinates.ToGlobal(actor.Position);
        Add("271", Id(actor), F(actor.Rotation), "", "", F(p.X), F(p.Z), F(p.Y));
        Add("273", Id(actor), "003F", state.ToString("X"), "0", "0", "0");
    }
    internal void Status(SimCharacter who, SimStatus status, bool gained, SimCharacter? source)
    {
        var sourceId = (status.ShownSource ?? status.SourceObject).ObjectId;
        if (source == null && sourceId != 0 && sourceId != 0xE0000000)
            source = world.Party.ActiveMembers().Concat(world.Children.OfType<SimEnemy>()).FirstOrDefault(a => a.EntityId == sourceId);
        Add(gained ? "26" : "30", status.StatusId.ToString("X"), Natives.Data.StatusName(status.StatusId), F(status.RemainingTime),
            source == null && sourceId != 0 ? sourceId.ToString("X8") : Id(source), Name(source), Id(who), Name(who),
            status.Stacks.ToString("X2"), who.Proxy?.MaxHealth.ToString() ?? "", source?.Proxy?.MaxHealth.ToString() ?? "");
    }
    internal void Marker(SimCharacter who, uint marker) => Add("27", Id(who), Name(who), "", "", marker.ToString("X4"), "0");
    internal void Tether(SimCharacter from, SimCharacter to, ushort id) => Add("35", Id(from), Name(from), Id(to), Name(to), "", "", id.ToString("X4"));
    internal void Targetable(SimEnemy actor, bool visible) => Add("34", Id(actor), Name(actor), Id(actor), Name(actor), visible ? "01" : "00");
    internal void Death(SimCharacter who) => Add("25", Id(who), Name(who), "E0000000", "");
}

