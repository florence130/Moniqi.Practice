using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;
using AnoMech.Multiplayer;

namespace AnoMech.Core.Game;

// Local reads require a raidboss subscriber. Room hosts also produce a seat-based stream
// for peers, regardless of the host's overlay settings.
internal sealed class RaidbossLog(SimWorld world)
{
    private readonly Queue<string> lines = new();
    private int serial, chars, epoch;
    private long requestedUntil;
    private bool Subscribed => Environment.TickCount64 < Volatile.Read(ref requestedUntil);
    internal SessionMode RoomMode { get; set; } = SessionMode.Local;
    internal bool Enabled => RoomMode == SessionMode.Host || (RoomMode == SessionMode.Local && Subscribed);
    private int sent;
    internal bool HasRoomEvents => RoomMode == SessionMode.Host && serial > sent;
    internal void Request() => Volatile.Write(ref requestedUntil, Environment.TickCount64 + 4000);
    internal void Clear() { lines.Clear(); epoch++; serial = chars = sent = 0; RoomMode = SessionMode.Local; }
    internal RaidbossEvents? Read(string run, uint zone) => Subscribed && (RoomMode != SessionMode.Peer || serial > 0) ? new() { run = run + "/" + epoch, zone = zone, last = serial, scene = 1, lines = lines.ToArray() } : null;

    private static string Id(SimCharacter? actor) => (actor?.EntityId ?? 0xE0000000u).ToString("X8");
    private string Name(SimCharacter? actor) => actor switch
    {
        SimPlayer when RoomMode == SessionMode.Host => Plugin.Multiplayer?.OwnRoomName ?? "冒险者",
        SimNetworkPuppet peer => peer.DisplayName,
        SimPartyNpc npc => npc.DisplayName, SimEnemy enemy => enemy.DisplayName, _ => actor?.Proxy?.Name ?? ""
    };
    private static string F(float number) => number.ToString("F4", CultureInfo.InvariantCulture);
    private void Add(string type, params string[] fields)
    {
        var line = type + "|" + DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture) + "|" +
            string.Join("|", fields.Select(f => (f ?? "").Replace('|', ' ').Replace('\n', ' ').Replace('\r', ' '))) + "|";
        Append(line, serial + 1);
    }

    private void Append(string line, int number)
    {
        lines.Enqueue(line); chars += line.Length; serial = number;
        while (lines.Count > 192 || chars > 18000) chars -= lines.Dequeue().Length;
    }

    // Room actors are references to seats or spawned objects. Never forward a character name or player ID.
    private static string? Translate(string line, Func<uint, uint> map, bool sending)
    {
        if (string.IsNullOrEmpty(line) || line.Length > 2048 || line.Contains('\r') || line.Contains('\n')) return null;
        var fields = line.Split('|');
        if (fields.Length < 4 || fields[^1] != "") return null;
        // Practice-only scene records carry numeric fields, never log text or names.
        if (fields[0].StartsWith('M') && fields.Skip(2).SkipLast(1).Any(f =>
            f.Length is 0 or > 20 || f.Any(c => !char.IsAsciiHexDigit(c) && c != '-' && c != '.'))) return null;
        (int first, int second, bool named, int length) = fields[0] switch
        {
            "20" => (2, 6, true, 14), "21" or "22" => (2, 6, true, 48),
            "25" => (2, 4, true, 7), "34" => (2, 4, true, 8), "35" => (2, 4, true, 10),
            "26" or "30" => (5, 7, true, 13), "27" => (2, 0, true, 9),
            "263" => (2, 0, false, 9), "271" => (2, 0, false, 10), "273" => (2, 0, false, 9),
            "M0" => (0, 0, false, 5), "M1" or "M2" or "M3" => (2, 0, false, 9),
            "M4" => (2, 3, false, 5), "M5" or "M6" => (2, 0, false, 6),
            "M7" => (0, 0, false, 5),
            _ => (0, 0, false, 0)
        };
        if (fields.Length != length) return null;
        bool Remap(int index)
        {
            if (!uint.TryParse(fields[index], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id)) return false;
            var mapped = map(id);
            if (named && !PacketActor.IsSpawned(sending ? mapped : id)) fields[index + 1] = "";
            fields[index] = mapped.ToString("X8");
            return true;
        }
        if ((first != 0 && !Remap(first)) || (second != 0 && !Remap(second))) return null;
        fields[1] = sending ? "" : DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        return string.Join('|', fields);
    }

    internal RoomEvents? DrainRoom(Guid pull, Func<uint, uint> actorOf)
    {
        if (!HasRoomEvents || pull == Guid.Empty) return null;
        var batch = lines.TakeLast(serial - sent).Select(line => Translate(line, actorOf, true) ?? "").ToArray();
        sent = serial;
        return new(pull, serial, batch);
    }

    internal void ImportRoom(RoomEvents batch, Guid pull, Func<uint, uint> entityOf)
    {
        if (RoomMode != SessionMode.Peer || pull == Guid.Empty || batch.Pull != pull || batch.Last <= serial ||
            batch.Lines is not { Length: > 0 and <= 192 } || batch.Last < batch.Lines.Length) return;
        int start = batch.Last - batch.Lines.Length;
        if (start > serial) { lines.Clear(); chars = 0; }
        for (int i = Math.Max(0, serial - start); i < batch.Lines.Length; i++)
        {
            var line = Translate(batch.Lines[i], entityOf, false);
            if (line == null) { lines.Clear(); chars = 0; serial = start + i + 1; continue; }
            Append(line, start + i + 1);
        }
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

    // Additional practice data stays in the same ordered, bounded stream as casts.
    // The desktop strips the M records before broadcasting to raidboss.
    internal void MapEffect(uint flags, byte index) => Add("M0", flags.ToString("X8"), index.ToString("X2"));
    internal void SceneActor(SimEnemy actor, bool spawn)
    {
        if (actor.BNpcBaseId == 0x233C || actor.EntityId is 0 or 0xE0000000) return;
        var p = world.Coordinates.ToGlobal(actor.Position);
        Add(spawn ? "M1" : "M3", Id(actor), actor.BNpcBaseId.ToString("X"), F(p.X), F(p.Z), F(p.Y), F(actor.Rotation));
    }
    internal void SceneObject(SimEventObject actor)
    {
        var p = world.Coordinates.ToGlobal(actor.Position);
        Add("M2", actor.EntityId.ToString("X8"), actor.EObjRowId.ToString("X"), F(p.X), F(p.Z), F(p.Y), F(actor.Rotation));
    }
    internal void Target(SimEnemy actor, SimCharacter? target) => Add("M4", Id(actor), Id(target));
    internal void Timeline(SimEnemy actor, ushort id) => Add("M5", Id(actor), actor.BNpcBaseId.ToString("X"), id.ToString("X4"));
    internal void Yell(SimEnemy actor, uint id) => Add("M6", Id(actor), actor.SpawnConfig.NameId.ToString("X4"), id.ToString("X4"));
    internal void Talk(uint name, uint text) => Add("M7", name.ToString("X4"), text.ToString("X4"));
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

