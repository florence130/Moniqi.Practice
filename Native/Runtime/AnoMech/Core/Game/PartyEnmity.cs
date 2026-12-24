using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

// Only encounters with an owned combat roster supply a holder. Reading the HUD must
// never establish a new tank, consume a Provoke or change a cast snapshot.
internal interface IPartyEnmitySource
{
    SimCharacter? EnmityHolder(SimEnemy enemy);
}

internal enum ThreatChange { Damage, ManualStance, Shirk }

internal interface IPartyEnmityControl : IPartyEnmitySource
{
    void SetEnmityHolder(SimEnemy enemy, SimCharacter member);
    bool CanTakeLead(SimEnemy enemy, SimCharacter member, ThreatChange change) => true;
}

// Damage is a proxy for enmity. The native server's hidden table is unavailable.
// Keep scripted assignments until a manual tank uses a stance or transfers threat.
internal sealed class PartyThreat
{
    private sealed class Table
    {
        private readonly Dictionary<SimCharacter, (long Life, decimal Amount)> entries = [];
        internal bool Interactive { get; private set; }
        internal decimal Read(SimCharacter actor) =>
            entries.TryGetValue(actor, out var row) && row.Life == actor.LifeRevision && actor.IsAlive() ? row.Amount : 0;
        internal void Set(SimCharacter actor, decimal value) => entries[actor] = (actor.LifeRevision, value);
        internal decimal Highest => entries.Keys.Select(Read).DefaultIfEmpty().Max();
        internal void Activate(SimCharacter holder)
        {
            if (Interactive) return;
            // Scripted assignments specify first place but no margin. Preserve that
            // ordering when measured damage starts deciding subsequent changes.
            if (holder.IsAlive() && Read(holder) < Highest) Set(holder, Highest);
            Interactive = true;
        }
    }

    private readonly Dictionary<SimEnemy, Table> enemies = [];
    private readonly HashSet<(SimCharacter Actor, ushort Input)> peerShirks = [];
    private string? phase;
    internal void BeginPhase(string name)
    {
        if (phase == name && name.Length > 0) return;
        Clear();
        phase = name;
    }
    internal void Clear()
    {
        phase = null;
        enemies.Clear();
        peerShirks.Clear();
    }
    private Table For(SimEnemy enemy) => enemies.TryGetValue(enemy, out var table) ? table : enemies[enemy] = new();
    internal decimal Amount(SimEnemy? enemy, SimCharacter actor) =>
        enemy != null && enemies.TryGetValue(enemy, out var table) && table.Interactive ? table.Read(actor) : 0;

    internal void Provoke(SimEnemy enemy, SimCharacter actor)
    {
        var table = For(enemy);
        // Preserve the ordinal lead without inventing a potency bonus.
        table.Set(actor, table.Highest + 1);
    }

    internal void Damage(SimWorld world, SimEnemy enemy, SimCharacter actor, uint damage)
    {
        if (world.SimEvents.Listener is not IPartyEnmityControl encounter || damage == 0 ||
            encounter.EnmityHolder(enemy) is not { } holder) return;
        var table = For(enemy);
        ushort status = actor.Proxy?.ClassJob switch
        {
            19 => 79, 21 => 91, 32 => 743, 37 => 1833, _ => 0
        };
        var stance = status != 0 && actor.FindStatus(status, actor.GameObjectId) != null;
        var automated = world.Party.IsBotDriven(actor);
        // Scripted tanks have an assigned role but no stance button in their timeline.
        // The tenfold damage weighting is an approximation and never changes damage totals.
        var boosted = stance || automated && actor is ISimPartyMember member && member.Role.IsTank();
        if (stance && !automated) table.Activate(holder);
        table.Set(actor, table.Read(actor) + damage * (boosted ? 10m : 1m));
        if (table.Interactive && table.Read(actor) > table.Read(holder) &&
            encounter.CanTakeLead(enemy, actor, stance && !automated ? ThreatChange.ManualStance : ThreatChange.Damage))
            encounter.SetEnmityHolder(enemy, actor);
    }

    internal void Shirk(SimWorld world, SimCharacter actor, SimCharacter target, ushort? peerInput = null)
    {
        if (world.SimEvents.Listener is not IPartyEnmityControl encounter || actor == target ||
            actor.Proxy?.ClassJob is not (19 or 21 or 32 or 37) || !actor.IsAlive() || !target.IsAlive() ||
            !world.Party.AllMembers().Contains(actor) || !world.Party.AllMembers().Contains(target) ||
            peerInput is { } input && (input == 0 || !peerShirks.Add((actor, input)))) return;
        foreach (var (enemy, table) in enemies)
        {
            if (!enemy.IsAlive() || encounter.EnmityHolder(enemy) is not { } holder) continue;
            if (table.Read(actor) == 0) continue;
            table.Activate(holder);
            var share = table.Read(actor) / 4m;
            table.Set(actor, table.Read(actor) - share);
            table.Set(target, table.Read(target) + share);
            var leader = world.Party.ActiveMembers().Where(a => a.IsAlive() && encounter.CanTakeLead(enemy, a, ThreatChange.Shirk))
                .OrderByDescending(table.Read).ThenByDescending(a => ReferenceEquals(a, holder)).FirstOrDefault();
            if (leader != null && leader != holder) encounter.SetEnmityHolder(enemy, leader);
        }
    }
}

internal static class PartyEnmity
{
    internal static IEnumerable<(PartyRole role, SimCharacter member)> Ordered(SimWorld world, SimCharacter? holder, SimEnemy? enemy = null) =>
        world.Party.FilledSlots().Where(slot => slot.member.IsAlive())
            .OrderByDescending(slot => ReferenceEquals(slot.member, holder))
            .ThenByDescending(slot => world.SimEvents.Threat.Amount(enemy, slot.member))
            .ThenByDescending(slot => slot.role.IsTank())
            .ThenByDescending(slot => world.SimEvents.Meter.DamageForSeat((int)slot.role))
            .ThenBy(slot => slot.role);

    internal static byte[] Seats(SimWorld world, SimEnemy enemy)
    {
        if (world.SimEvents.Listener is not IPartyEnmitySource source || world.SimEvents.Meter.Finished ||
            !enemy.Targetable || !enemy.SpawnConfig.IsHostile || !enemy.IsAlive() ||
            source.EnmityHolder(enemy) is not { } holder || !holder.IsAlive()) return [];
        var seats = Ordered(world, holder, enemy).Select(slot => (byte)slot.role).ToArray();
        return seats.Length > 0 && ReferenceEquals(world.Party.Get(seats[0]), holder) ? seats : [];
    }
}
