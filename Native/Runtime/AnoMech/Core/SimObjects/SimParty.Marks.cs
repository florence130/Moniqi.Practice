using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.SimObjects;

public sealed partial class SimParty
{
    private readonly ActorControl signControl = new(() => Natives.BattleCharas.LocalPlayer);
    private readonly Dictionary<Sign, (IBattleCharaProxy Target, ulong Id, object? Owner)> signs = new();

    internal static bool AutomaticMarksEnabled => Plugin.Multiplayer is { InSession: true } room
        ? room.Session.AutomaticMarks : Plugin.Config?.AutomaticMarks != false;

    // A manual sign has no owner. Even an unscoped automatic assignment belongs to this party.
    internal bool ToggleMark(Sign sign, IBattleCharaProxy target, uint? placedBy = null)
        => SetMark(sign, target, owner: null, placedBy);

    public void Mark(Sign sign, SimCharacter target)
    {
        if (Player != null && target.Proxy is { } proxy) SetMark(sign, proxy, owner: this);
    }

    internal bool TryMarkUnassigned(Sign sign, SimCharacter member, object owner)
    {
        if (Player == null || !member.IsAlive() || member.Proxy is not { } target ||
            signs.ContainsKey(sign) || signs.Values.Any(mark => mark.Id == target.GameObjectId.Id)) return false;
        return SetMark(sign, target, owner);
    }

    internal void ClearAutomaticMarks() => ClearOwnedMarks(null);

    internal void ClearOwnedMarks(object? owner)
    {
        foreach (var (sign, mark) in signs)
            if (mark.Owner != null && (owner == null || ReferenceEquals(mark.Owner, owner))) ClearMark(sign);
    }

    internal bool HasMark(Sign sign, SimCharacter member) =>
        signs.TryGetValue(sign, out var mark) && mark.Id == member.GameObjectId.Id &&
        ReferenceEquals(mark.Target, member.Proxy);

    private bool SetMark(Sign sign, IBattleCharaProxy target, object? owner, uint? placedBy = null)
    {
        if (owner != null && !AutomaticMarksEnabled) return false;
        if (!Enum.IsDefined(sign) || !Natives.BattleCharas.LocalPlayer.Exists || !target.Exists ||
            target.EntityId is 0 or 0xE0000000) return false;
        var id = target.GameObjectId;
        if (owner == null && signs.TryGetValue(sign, out var current) && current.Id == id.Id)
        {
            ClearMark(sign, placedBy);
            return true;
        }
        foreach (var (other, marked) in signs)
            if (other != sign && marked.Id == id.Id) ClearMark(other, placedBy);
        signControl.Mark(sign, id, placedBy);
        signs[sign] = (target, id.Id, owner);
        return true;
    }

    public void ClearMark(Sign sign) => ClearMark(sign, null);

    private void ClearMark(Sign sign, uint? placedBy)
    {
        if (!Enum.IsDefined(sign)) return;
        if (signs.Remove(sign) || Player != null) signControl.ClearMark(sign, placedBy);
    }

    public void ClearMarks()
    {
        if (Player != null || signs.Count != 0) signControl.ClearMarks();
        signs.Clear();
    }

    internal void ClearPreparedMarks()
    {
        foreach (var sign in signs.Keys) ClearMark(sign);
    }

    private void RetireStaleMarks()
    {
        foreach (var (sign, marked) in signs)
            if (!marked.Target.Exists || marked.Target.GameObjectId.Id != marked.Id)
                ClearMark(sign);
    }
}
