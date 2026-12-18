using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong;

// What the visible actors do in retail, from one FFLogs kill (`DragonsongChoreography.Data.cs`, written by
// Tools/FFLogsChoreo): every cast by a boss, knight or NPC with where it stood and faced. A scenario
// resolves its mechanics with invisible helpers; this puts the actors on the stage around them: the ones
// the scenario doesn't spawn warp in at their logged spot (once their model has loaded), fade out when
// they have nothing to do for a while, warp out and back in when the log moves
// them, and every actor casts its logged visual and ability casts (shown only, no effect) at the logged
// times, except those the scenario already casts from that actor. The scenario's own actors are never
// moved: its mechanics aim from where it put them. Thordan's leaps are action 25540 (animation 3210).
// UNVERIFIED: one kill's positions and times; actors outside the logged casts never appear.
public static partial class DragonsongChoreography
{
    public readonly record struct Cue(float T, uint Npc, int Instance, uint Action, float Cast, float X, float Z, float Rotation);

    // The room allowlist is built from this assembly, including the visual-only
    // follow-ups that have no corresponding EnemyAction. Enumerate after type init.
    private static readonly IEnumerable<uint> ChoreographyActionIds = RecordedActions();
    private static IEnumerable<uint> RecordedActions()
    {
        foreach (var cues in new[] { P2, P3, P4, P4_5, P5, P6, P7 })
            foreach (var cue in cues)
                if (cue.Action != 0) yield return cue.Action;
    }

    // The director's mid-phase arena layout changes (log time; the old DSR's environment table,
    // Scenarios/Dsr/DsrPhaseEnvironment.cs). Each phase's opening layout is DragonsongZone's.
    public readonly record struct LayoutCue(float T, uint Arg1, uint Arg2);

    public static readonly LayoutCue[] P2Layouts = [new(23.29f, 0, 0x25), new(92.01f, 0, 0x2F), new(154.11f, 0, 0x39)];
    public static readonly LayoutCue[] P6Layouts = [new(134.85f, 1, 0x3C)];

    // Actors several of which share a type and that the scenarios place themselves (drakes, spheres,
    // comets, orbs, adds).
    private static readonly HashSet<uint> ScenarioOwned = [BNpcBaseId.NidhoggDrake, BNpcBaseId.Brightsphere, BNpcBaseId.HolyComet,
        BNpcBaseId.AzurePrice, BNpcBaseId.GildedPrice, BNpcBaseId.ScarletPrice, BNpcBaseId.MeteorCircle];

    private static readonly Dictionary<uint, uint> NameIds = new()
    {
        [BNpcBaseId.SerAdelphel] = BNpcNameId.SerAdelphel, [BNpcBaseId.SerGrinnaux] = BNpcNameId.SerGrinnaux,
        [BNpcBaseId.SerCharibert] = BNpcNameId.SerCharibert, [BNpcBaseId.KingThordan] = BNpcNameId.KingThordan,
        [BNpcBaseId.KingThordanP5] = BNpcNameId.KingThordan, [BNpcBaseId.SerJanlenoux] = BNpcNameId.SerJanlenoux,
        [BNpcBaseId.SerVellguine] = BNpcNameId.SerVellguine, [BNpcBaseId.SerPaulecrain] = BNpcNameId.SerPaulecrain,
        [BNpcBaseId.SerIgnasse] = BNpcNameId.SerIgnasse, [BNpcBaseId.SerHermenost] = BNpcNameId.SerHermenost,
        [BNpcBaseId.SerGuerrique] = BNpcNameId.SerGuerrique, [BNpcBaseId.SerZephirin] = BNpcNameId.SerZephirin,
        [BNpcBaseId.SerNoudenet] = BNpcNameId.SerNoudenet, [0x315E] = 3643, [BNpcBaseId.Nidhogg] = BNpcNameId.Nidhogg,
        [BNpcBaseId.LeftEye] = BNpcNameId.LeftEye, [BNpcBaseId.RightEye] = BNpcNameId.RightEye,
        [BNpcBaseId.Haurchefant] = BNpcNameId.Haurchefant, [0x333E] = 11313, [0x333F] = 11312, [0x35C9] = 4130,
        [BNpcBaseId.Vedrfolnir] = BNpcNameId.Vedrfolnir, [BNpcBaseId.Darkscale] = BNpcNameId.Darkscale,
        [BNpcBaseId.Vidofnir] = BNpcNameId.Vidofnir, [BNpcBaseId.NidhoggP6] = BNpcNameId.Nidhogg,
        [BNpcBaseId.HraesvelgrP6] = BNpcNameId.Hraesvelgr, [BNpcBaseId.DragonKingThordan] = BNpcNameId.DragonKingThordan,
    };

    // Let room validation see the same cast list, including the allies with
    // direct sheet IDs. No independent list of permitted extras.
    private static readonly IEnumerable<uint> ChoreographyBNpcBaseIds = NameIds.Keys;
    private static readonly IEnumerable<uint> ChoreographyBNpcNameIds = NameIds.Values;

    // Allies (the P4 NPCs) are friendly.
    private static readonly HashSet<uint> Allies = [BNpcBaseId.Haurchefant, 0x333E, 0x333F, 0x35C9];

    // How each model warps in and out, from the old DSR's scenes (Scenarios/Dsr): Darkscale and Vidofnir
    // take the second warp pair, the allies the untargetable warp_end (7756 deactive_warp_end); the rest
    // the plain pair. UNVERIFIED against retail packets.
    private static (ushort Start, ushort End) Warp(uint npc) => npc switch
    {
        BNpcBaseId.Darkscale or BNpcBaseId.Vidofnir => (ActionTimelineId.WarpStart2, ActionTimelineId.WarpEnd2),
        _ when Allies.Contains(npc) => (ActionTimelineId.WarpStart, DeactiveWarpEnd),
        _ => (ActionTimelineId.WarpStart, ActionTimelineId.WarpEnd),
    };

    private const ushort DeactiveWarpEnd = 7756;

    private const float MoveThreshold = 1.5f;
    private const float WarpLead = 0.8f;
    // A spawned actor with no logged cast for this long leaves (FadeOut) a little after its last one
    // and comes back fresh before the next.
    private const float IdleGap = 15f;
    private const float LeaveAfter = 3f;
    // Models start loading before their scheduled reveal.
    private const float SpawnLead = 1.2f;

    public sealed class Stage
    {
        private readonly Dictionary<uint, SimEnemy> spawned = [];
        private readonly Dictionary<uint, HashSet<uint>> skip = [];
        private readonly Dictionary<uint, Func<SimEnemy?>> ownLookups = [];
        private SimWorld world = null!;
        private long generation;
        private bool active;
        private sealed class Appearance { public long Revision; }
        private static readonly ConditionalWeakTable<SimEnemy, Appearance> appearances = new();

        // An actor the scenario spawns and places itself; `castsItself` are the actions it already
        // casts from it.
        public Stage Own(uint npc, Func<SimEnemy?> actor, params uint[] castsItself)
        {
            ownLookups[npc] = actor;
            skip[npc] = [.. castsItself];
            return this;
        }

        // An actor the scenario stages where this can't reach it: left out entirely.
        public Stage Ignore(uint npc)
        {
            ignored.Add(npc);
            return this;
        }

        private readonly HashSet<uint> ignored = [];

        public Stage CastsItself(uint npc, params uint[] actions)
        {
            if (!skip.TryGetValue(npc, out var set)) skip[npc] = set = [];
            set.UnionWith(actions);
            return this;
        }

        // Several such actors kept together (found by type).
        public Stage Own(uint[] npcs, Func<IEnumerable<SimEnemy?>> actors, params uint[] castsItself)
        {
            foreach (var npc in npcs)
                Own(npc, () => actors().FirstOrDefault(a => a?.BNpcBaseId == npc), castsItself);
            return this;
        }

        // Plays `cues` (and `layouts`) with log time T at scenario time T - offset, for T in [from, to).
        public void Play(SimWorld worldParam, IEnumerable<Cue> cues, float offset, float from = 0f, float to = float.MaxValue,
            IEnumerable<LayoutCue>? layouts = null)
        {
            Clear();
            world = worldParam;
            active = true;
            var startsAt = world.Events.Elapsed;
            var ownerGeneration = generation;
            var ownerContext = world.DamageContext;
            void Schedule(float delay, Action action) => world.Events.Add(delay, () =>
            {
                if (active && generation == ownerGeneration && world.DamageContext == ownerContext) action();
            });
            var layoutList = (layouts ?? []).OrderBy(l => l.T).ToArray();
            // A direct jump needs the last layout before this block, too.
            if (layoutList.LastOrDefault(l => l.T < from) is var initial && initial.T > 0)
                Schedule(0f, () => world.Map.DirectorUpdate(DragonsongZone.LayoutUpdate, initial.Arg1, initial.Arg2));
            foreach (var layout in layoutList)
                if (layout.T >= from && layout.T < to)
                    Schedule(MathF.Max(0f, layout.T - offset), () => world.Map.DirectorUpdate(DragonsongZone.LayoutUpdate, layout.Arg1, layout.Arg2));
            var list = cues.Where(c => c.T >= from && c.T < to && !ScenarioOwned.Contains(c.Npc) && !ignored.Contains(c.Npc)).OrderBy(c => c.T).ToList();
            var lastSpot = new Dictionary<uint, Vector3>();
            var lastAt = new Dictionary<uint, float>();
            foreach (var cue in list)
            {
                var at = MathF.Max(0.05f, cue.T - offset);
                var spot = new Vector3(cue.X, 0, cue.Z);
                var npc = cue.Npc;
                var mine = ownLookups.ContainsKey(npc);
                if (!mine)
                {
                    if (lastAt.TryGetValue(npc, out var previous) && at - previous > IdleGap)
                    {
                        Schedule(previous + LeaveAfter, () => Leave(npc));
                        lastSpot.Remove(npc);
                    }
                    var warp = Warp(npc);
                    if (!lastSpot.TryGetValue(npc, out var was))
                        Schedule(MathF.Max(0f, at - WarpLead - SpawnLead), () => Appear(npc, spot, cue.Rotation, revealBy: startsAt + at - WarpLead));
                    else if (Vector3.Distance(was, spot) > MoveThreshold)
                    {
                        Schedule(MathF.Max(0f, at - 2 * WarpLead), () => Hide(Actor(npc)));
                        Schedule(MathF.Max(0f, at - WarpLead), () =>
                        {
                            if (Actor(npc) is not { } actor) return;
                            actor.SetPosition(new Placement(spot, cue.Rotation));
                            Reveal(actor, warp.End, world.Events.Elapsed, world.Events.LastDue);
                        });
                    }
                    lastSpot[npc] = spot;
                    lastAt[npc] = at + cue.Cast;
                }
                if (skip.TryGetValue(npc, out var already) && already.Contains(cue.Action)) continue;
                var action = cue.Action;
                Schedule(at, () =>
                {
                    if (Actor(npc) is not { IsActive: true } a || !a.IsAlive() || a.IsCasting) return;
                    if (!mine) a.SetRotation(cue.Rotation);
                    a.Cast(Actions.Shown(action, 0.6f));
                });
            }
            // Inside the window only, so a leave never keeps a finished run open (Clear despawns the rest).
            foreach (var (npc, at) in lastAt)
                if (at + LeaveAfter < to - offset)
                    Schedule(at + LeaveAfter, () => Leave(npc));
        }

        public SimEnemy? Actor(uint npc)
            => ownLookups.TryGetValue(npc, out var f) ? f() : spawned.GetValueOrDefault(npc);

        public void Reveal(SimEnemy? actor)
        {
            if (!active || actor is null) return;
            Reveal(actor, Warp(actor.BNpcBaseId).End, world.Events.Elapsed, world.Events.LastDue);
        }

        // Warps a scenario's actor out with its model's own warp_start (it stays, hidden, for a later Reveal).
        public static void Hide(SimEnemy? actor)
        {
            if (actor is not { IsActive: true }) return;
            appearances.GetValue(actor, static _ => new()).Revision++;
            actor.PlayActionTimeline(Warp(actor.BNpcBaseId).Start);
        }

        private void Appear(uint npc, Vector3 spot, float rotation, float revealBy)
        {
            if (spawned.ContainsKey(npc)) return;
            var ally = Allies.Contains(npc);
            if (DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(npc, NameId: NameIds.GetValueOrDefault(npc), Level: Level,
                    EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown, IsHostile: !ally,
                    Placement: new Placement(spot, rotation))) is { } actor)
            {
                spawned[npc] = actor;
                Reveal(actor, Warp(npc).End, revealBy, world.Events.LastDue);
            }
        }

        private void Reveal(SimEnemy actor, ushort timeline, float notBefore, float deadline)
        {
            if (!active) return;
            var ownerWorld = world;
            var ownerContext = world.DamageContext;
            var ownerGeneration = generation;
            var life = actor.LifeRevision;
            var appearance = appearances.GetValue(actor, static _ => new());
            var revision = ++appearance.Revision;
            void AwaitModel()
            {
                if (!active || generation != ownerGeneration || !ReferenceEquals(world, ownerWorld)
                    || world.DamageContext != ownerContext || !actor.IsActive || !actor.IsAlive()
                    || actor.LifeRevision != life || appearance.Revision != revision) return;
                var now = world.Events.Elapsed;
                if (now > deadline) return;
                if (now >= notBefore && actor.Proxy is { Exists: true, IsModelReady: true })
                {
                    actor.PlayActionTimeline(timeline);
                    return;
                }
                if (now >= deadline) return;
                world.Events.Add(MathF.Min(deadline - now, MathF.Max(.05f, notBefore - now)), AwaitModel);
            }
            AwaitModel();
        }

        private void Leave(uint npc)
        {
            if (spawned.Remove(npc, out var actor) && actor.IsActive)
            {
                appearances.GetValue(actor, static _ => new()).Revision++;
                if (DragonsongPhaseActors.Owns(world, actor))
                {
                    actor.SetTargetable(false);
                    Hide(actor);
                }
                else actor.FadeOut();
            }
        }

        public void Clear()
        {
            active = false;
            generation++;
            foreach (var a in spawned.Values)
                if (!DragonsongPhaseActors.Owns(world, a)) a.Despawn();
            spawned.Clear();
        }
    }
}
