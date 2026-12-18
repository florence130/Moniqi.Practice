using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AnoMech.Core.Native.Implementations;

// The native list can reorder members independently of the simulator's eight seats.
// Only lend it the ranks while it builds the widgets. No simulated values persist in the array.
internal sealed class PartyEnmityRows
{
    private readonly (uint id, int level, int percent)[] saved = new (uint, int, int)[8];
    private int count, leader;
    private bool hidden;

    internal void Apply(ref PartyListNumberArray data, ReadOnlySpan<uint> order)
    {
        if (order.IsEmpty || data.PartyListCount is < 1 or > 8 || count != 0) return;
        var rows = data.PartyMembers[..data.PartyListCount];
        var first = -1;
        for (var i = 0; i < rows.Length; i++)
            if (rows[i].EntityId == order[0]) first = i;
        if (first < 0) return;
        leader = data.EnmityLeaderIndex;
        hidden = data.HideEnmityLeader;
        data.EnmityLeaderIndex = first;
        data.HideEnmityLeader = false;
        count = rows.Length;
        for (var i = 0; i < count; i++)
        {
            ref var row = ref rows[i];
            saved[i] = (row.EntityId, row.EnmityLevel, row.EnmityPercent);
            row.EnmityLevel = order.IndexOf(row.EntityId) + 1;
            row.EnmityPercent = i == first ? 100 : 0;
        }
    }

    internal void Restore(ref PartyListNumberArray data)
    {
        if (count == 0) return;
        data.EnmityLeaderIndex = leader;
        data.HideEnmityLeader = hidden;
        for (var i = 0; i < count; i++)
        {
            ref var row = ref data.PartyMembers[i];
            if (row.EntityId != saved[i].id) continue;
            row.EnmityLevel = saved[i].level;
            row.EnmityPercent = saved[i].percent;
        }
        count = 0;
    }
}

internal sealed unsafe class PartyEnmityDisplay : IDisposable
{
    private const string Addon = "_PartyList";
    private readonly PartyEnmityRows rows = new();
    private readonly uint[] order = new uint[8];
    private int count;
    private uint selected;
    private long nextSample;

    internal PartyEnmityDisplay()
    {
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Addon, Update);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, Addon, Update);
    }

    internal void Tick(Core.Game.Game game, bool finished)
    {
        if (finished || game.ActiveScenario is not IPartyEnmitySource || !game.ZoneReady || game.LastRun is { Ended: true })
        {
            selected = 0;
            SetOrder([]);
            return;
        }
        var target = (Plugin.TargetManager.SoftTarget ?? Plugin.TargetManager.Target)?.EntityId ?? 0;
        var now = Environment.TickCount64;
        if (target == selected && now < nextSample) return;
        selected = target;
        nextSample = now + 100;
        var world = game.World;
        Span<uint> ids = stackalloc uint[8];
        var length = 0;
        if (target is not (0 or 0xE0000000) && world.Children.OfType<SimEnemy>()
            .FirstOrDefault(actor => actor.IsActive && actor.EntityId == target) is { } enemy)
        {
            var seats = game.Mode == SessionMode.Peer ? Plugin.Multiplayer?.PeerEnmity(enemy) ?? [] : PartyEnmity.Seats(world, enemy);
            foreach (var seat in seats)
            {
                if (world.Party.Get(seat) is not { } member || member.EntityId is 0 or 0xE0000000)
                {
                    length = 0;
                    break;
                }
                ids[length++] = member.EntityId;
            }
        }
        SetOrder(ids[..length]);
    }

    private void SetOrder(ReadOnlySpan<uint> ids)
    {
        if (ids.SequenceEqual(order.AsSpan(0, count))) return;
        ids.CopyTo(order);
        count = ids.Length;
        var stage = AtkStage.Instance();
        if (stage == null) return;
        var array = stage->GetNumberArrayData(NumberArrayType.PartyList);
        if (array != null && array->UpdateState == 0) array->UpdateState = 1;
    }

    private void Update(AddonEvent type, AddonArgs args)
    {
        if (count == 0) return;
        var data = PartyListNumberArray.Instance();
        if (data == null) return;
        if (type == AddonEvent.PreRequestedUpdate) rows.Apply(ref *data, order.AsSpan(0, count));
        else rows.Restore(ref *data);
    }

    public void Dispose()
    {
        SetOrder([]);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreRequestedUpdate, Addon, Update);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRequestedUpdate, Addon, Update);
    }
}
