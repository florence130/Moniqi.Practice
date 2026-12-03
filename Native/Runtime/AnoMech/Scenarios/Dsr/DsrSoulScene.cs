using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSoulScene
{
    private readonly Dictionary<string, SimEnemy> allies = new();
    private readonly List<SimTether> tethers = new();
    private readonly HashSet<string> attempted = new();
    private bool alphinaudAppeared, soulsAppeared, marked, faded;

    public SimEnemy? Actor(string key) => allies.GetValueOrDefault(key) is { IsActive: true, Dead: false, Health: > 0 } actor ? actor : null;
    public SimEnemy? Source(uint oid) => allies.Values.FirstOrDefault(actor => actor.BNpcBaseId == oid && actor.IsActive && !actor.Dead && actor.Health > 0);

    public void Update(DsrEncounter encounter, SimWorld world)
    {
        if (encounter.Phase != Rules.Phase.P4Eyes) return;
        if (encounter.Time >= 6) Spawn("Alphinaud", new(0, 0, 10), MathF.PI);
        if (!alphinaudAppeared && encounter.Time >= 6.3f)
        { alphinaudAppeared = true; Actor("Alphinaud")?.PlayActionTimeline(0x1E4C); }
        if (encounter.Time >= 11.9f)
        { Spawn("Ysayle", new(3, 0, 2), 0); Spawn("Haurchefant", new(-3, 0, 2), 0); }
        if (!marked && encounter.Time >= SoulRules.MarkAt)
        {
            marked = true;
            if (Actor("Haurchefant") is { } h && encounter.SoulMarkedSlot >= 0 &&
                world.Party.Get(encounter.SoulMarkedSlot) is { IsActive: true, Dead: false, Health: > 0 } player)
                tethers.Add(world.Tether(h, player, 0x0C, duration: 5.2f));
            if (Actor("Ysayle") is { } y && Actor("Alphinaud") is { } a)
            { a.AttachLockonVfx(287); tethers.Add(world.Tether(y, a, 0x0C, duration: 5.2f)); }
        }
        if (!soulsAppeared && encounter.Time >= 12.45f)
        { soulsAppeared = true; Actor("Ysayle")?.PlayActionTimeline(0x1E4C); Actor("Haurchefant")?.PlayActionTimeline(0x1E4C); }
        if (!faded && encounter.Time >= 19.3f)
        { faded = true; Actor("Ysayle")?.FadeOut(); Actor("Haurchefant")?.FadeOut(); }

        void Spawn(string key, Vector3 position, float rotation)
        {
            if (!attempted.Add(key)) return;
            var oid = DsrActorSources.Oid(key);
            var actor = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
                Targetable: false, IsHostile: false, EnemyList: EnemyListMode.Never, Placement: new Placement(position, rotation)));
            if (actor != null) allies.Add(key, actor);
            else world.Fail($"DSR soul ally allocation failed: {key}", true);
        }
    }

    public void Clear(SimWorld world)
    {
        foreach (var tether in tethers) tether.Despawn();
        foreach (var actor in allies.Values) { actor.CancelCast(CastCancelReason.Silent); actor.Despawn(); }
        if (attempted.Count > 0)
            foreach (var member in world.Party.AllMembers()) { member.RemoveStatus(2748); member.RemoveStatus(2749); }
        allies.Clear(); tethers.Clear(); attempted.Clear();
        alphinaudAppeared = soulsAppeared = marked = faded = false;
    }
}
