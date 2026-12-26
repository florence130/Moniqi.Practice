using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruIceSequence : IWorldEventListener, IDisposable
{
    private const uint GaiaFirstNpcYellId = 18312, GaiaSecondNpcYellId = 18313;
    // Swelling Frost is the real 10-yalm radial knockback. Practice protection must
    // preserve this displacement because it places the player for the crystal phase.
    private static readonly EnemyAction Frost = new(40225)
    {
        Effects = [Push((ctx, target) => AtOrigin(target, ctx.Caster.Position) ? null : 10f, 30, pushDelay: 0f), ApplyStatus(1150, 16f)],
        KeepPracticeKnockback = true
    };
    private static readonly EnemyAction IceAge = new(40259) { Effects = [Damage(Severity.Lethal)] };
    private static readonly EnemyAction Blizzard = new(40262) { Area = new() { Size = MathF.PI / 18 }, Effects = [Damage(), ApplyImpactStatus(2911, 180f)], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Storm = new(40256) { Effects = [Damage(), ApplyImpactStatus(2911, 180f)], Timing = new() { DamageDelay = .8f } };
    private const int RayCount = 3;
    private const float RaySpacing = 2.05f;
    internal const float RayAimAt = 42.39f;
    internal const float BaitsEndAt = 47.2f;
    private sealed class RayVolley(SimEnemy crystal, SimCharacter target, SimTether? tether = null)
    {
        internal readonly SimEnemy Crystal = crystal;
        internal SimCharacter? Target => tether == null ? target : tether.IsActive ? tether.B : null;
        internal int Scheduled = RayCount;
        internal readonly List<SimCharacter> InFlight = [];
    }
    private readonly List<RayVolley> rayVolleys = [];
    private readonly Dictionary<PartyRole, int> divertedBaits = [];
    private const uint RayVoidzone = 0x1EA1CB;
    private const ushort Bleeding = 2951;
    private readonly List<(Vector3 Center, float ActiveAt, SimEventObject? Visual)> pools = [];
    private readonly List<SimStatus> bleeds = [];
    private readonly Dictionary<Guid, ActionResolved> pendingSnapshots = [];
    private static readonly EnemyAction Ray = new(40257) { Effects = [Damage()], Timing = new() { DamageDelay = .4f } };
    // MMW/Mogu P2 at 34:25. Each diagonal bait helps the next clockwise light.
    private static readonly int[] Clocks = [0, 2, 5, 3, 6, 4, 7, 1];
    private static readonly Vector3[] AssignedLights = Clocks.Select(clock => FruPositioning.Clock((clock + 1) & 6, 15)).ToArray();
    private readonly FruPositioning? movement;
    private readonly bool freshUsurper;
    private readonly SimWorld world;
    private readonly FruEncounterRules rules;
    private readonly FruMechanicActors actors;
    private readonly List<SimTether> tethers = [];
    private readonly List<SimEnemy> lights = [], darks = [];
    private SimEnemy? veil;
    private readonly SimEnemy gaia, usurper;
    private readonly List<SimEventObject> iceFragments = [];
    private enum CenterIce { Absent, Intact, Cracked }
    private CenterIce centerIce;
    private bool lightBaitsFinished;
    private bool disposed;
    internal FruDamageReceipts Receipts { get; }

    private static Vector3 FrostSpot(PartyRole role) => FruPositioning.Clock(Clocks[(int)role], 3);
    private static bool AtOrigin(SimCharacter target, Vector3 origin)
        => Vector2.DistanceSquared(new(target.Position.X, target.Position.Z), new(origin.X, origin.Z)) < 1e-6f;

    internal static void StageFrost(SimWorld world, float deadline)
    {
        world.Teaching.Explain(0, MathF.Max(0, deadline - world.Events.Elapsed), "冰晶击退", "靠近场中，按八方站位吃击退。",
            role => $"站在中心偏{FruConstants.OctantName(Clocks[(int)role])}约 3 米处，向外击退。");
        new FruPositioning(world).Move(FrostSpot, arriveBy: deadline);
    }

    internal FruIceSequence(SimWorld world, FruEncounterRules rules, bool moveParty = false, float sinceZeroRelease = 0f, bool freshUsurper = false, SimEnemy? original = null)
    {
        movement = moveParty ? new(world) : null;
        this.world = world;
        this.freshUsurper = freshUsurper;
        this.rules = rules;
        actors = new(world);
        Receipts = new(world, rules);
        var helper = actors.Helper(new(Vector3.Zero, 0), FruConstants.BNpcNameId.Usurper);
        movement?.Move(FrostSpot, arriveBy: world.Events.Elapsed + MathF.Max(0, 2.31f - sinceZeroRelease));
        void At(float fromZero, Action action) => actors.At(MathF.Max(0, fromZero - sinceZeroRelease), action);
        usurper = original ?? SpawnUsurper(actors);
        if (original != null)
        {
            actors.Adopt(original);
            original.Follow(null);
            original.SetTarget(null);
            original.SetTargetable(false);
            original.SetEnemyListMode(EnemyListMode.Never);
            original.ActorControl.SetInCombat(false);
            if (original.FindStatus(FruConstants.TransfigurationStatus)?.Stacks != FruConstants.UsurperLightTransformation)
            {
                original.ActorControl.Transform(FruConstants.UsurperLightBNpcState);
                original.AddStatusParam(FruConstants.TransfigurationStatus, FruConstants.UsurperLightTransformation);
            }
        }
        gaia = SpawnGaia(actors, arriving: true);
        actors.PlayTracks(1.25f, (gaia, FruConstants.TimelineId.GaiaArrival));
        Receipts.BindGaia(gaia);
        FruZone.BattleTalk(world, 18, FruConstants.RyneBattleTalk);
        At(2.31f, () =>
        {
            helper.Cast(Frost);
            usurper.AddStatus(1150);
            world.Map.SetWeather(FruConstants.WeatherId.IceFreeze, 1.2f);
            world.Map.AddEffect(FruConstants.MapEffect.FreezeFloor, FruConstants.MapEffect.P2Platform);
            world.Map.AddEffect(FruConstants.MapEffect.IceShow, FruConstants.MapEffect.GaiaIceAura);
            world.Map.AddEffect(FruConstants.MapEffect.IceShow, FruConstants.MapEffect.IceCenterPiece);
            centerIce = CenterIce.Intact;
        });
        At(4.5f, () => GaiaTalk(19));
        At(10f, () => GaiaTalk(20));
        At(15f, () =>
        {
            GaiaTalk(21);
            world.Map.SetWeather(FruConstants.WeatherId.TimeStop, .8f);
        });
        At(19f, SpawnCrystals);
        At(25.92f, () => veil?.Cast(IceAge));
        for (int wave = 0; wave < 7; wave++) At(31f + 5.38f * wave, DarkBlizzards);
        for (int wave = 0; wave < 3; wave++)
        {
            bool lastBait = wave == 2;
            At(32.02f + 3.32f * wave, () => LightStorms(lastBait));
        }
        At(RayAimAt, AimRays);
        At(BaitsEndAt, () => { lightBaitsFinished = true; AssistRemainingLights(); });
        At(61.98f, () =>
        {
            foreach (var dark in darks) dark.SetTargetable(false);
            RegroupForJunction();
        });
        At(62.07f, Icecrusher);
    }

    internal static SimEnemy SpawnGaia(FruMechanicActors owner, bool arriving = false) => owner.Spawn(new(17830,
        NameId: FruConstants.GaiaBattleTalk, Level: 100, IsHostile: false, Engaged: false,
        Visibility: arriving ? SpawnVisibility.HiddenUntilShown : SpawnVisibility.Visible,
        EnemyList: EnemyListMode.Never, Placement: new(new Vector3(0, 0, 10), MathF.PI)));

    // A presentation actor only. The Veil owns the center hitbox and every damage receipt.
    internal static SimEnemy SpawnUsurper(FruMechanicActors owner) => owner.Spawn(UsurperConfig);
    internal static EnemySpawnConfig UsurperConfig => new(FruConstants.BNpcBaseId.UsurperP2,
        NameId: FruConstants.BNpcNameId.Usurper, Level: 100, Engaged: false, EnemyList: EnemyListMode.Never,
        LayoutId: FruConstants.LayoutId.UsurperP2, Placement: new(Vector3.Zero, MathF.PI),
        ModelCharaId: FruConstants.ModelCharaId.UsurperLight, ModelState: 4,
        Statuses: [new(FruConstants.TransfigurationStatus, FruConstants.UsurperLightTransformation)]);

    private void ClearCenterIce()
    {
        if (centerIce == CenterIce.Absent) return;
        world.Map.AddEffect(FruConstants.MapEffect.IceAuraEnd, FruConstants.MapEffect.GaiaIceAura);
        if (centerIce == CenterIce.Intact)
            world.Map.AddEffect(FruConstants.MapEffect.IcePieceEnd, FruConstants.MapEffect.IceCenterPiece);
        centerIce = CenterIce.Absent;
    }

    internal (SimEnemy Gaia, SimEnemy Usurper) TakeJunctionActors()
    {
        RegroupForJunction();
        ClearCenterIce();
        usurper.RemoveStatus(1150);
        world.Map.AddEffect(FruConstants.MapEffect.ThawFloor, FruConstants.MapEffect.P2Platform);
        actors.Release(gaia);
        actors.Release(usurper);
        return (gaia, usurper);
    }

    private void RegroupForJunction()
    {
        // Once the last cone is over, opposite diagonal baits are still 20.8y
        // apart. Stack before the first healing cast in the transition.
        movement?.Move(_ => Vector3.Zero, arriveBy: world.Events.Elapsed + 2.2f);
    }

    private void GaiaTalk(uint line) => FruZone.BattleTalk(world, line, FruConstants.GaiaBattleTalk, gaia);

    private SimEnemy Crystal(EdenActor kind, Vector3 position, int instance = 0)
    {
        uint name = kind switch
        {
            EdenActor.Light => FruConstants.BNpcNameId.CrystalOfLight,
            EdenActor.Dark => FruConstants.BNpcNameId.CrystalOfDarkness,
            EdenActor.Veil => FruConstants.BNpcNameId.IceVeil,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var actor = actors.Spawn(new((uint)kind, NameId: name, Level: 100, Targetable: true,
            Placement: new Placement(position, 0).Face(Vector3.Zero), MaxHealth: FruEncounterRules.Maximum(kind)));
        Receipts.Bind(new(kind, instance), actor);
        return actor;
    }

    private void SpawnCrystals()
    {
        FruMechanicActors.Reveal(gaia);
        veil = Crystal(EdenActor.Veil, Vector3.Zero);
        veil.AddStatus(775, 0f);
        world.Map.SetWeather(FruConstants.WeatherId.IceVeil, 1.0f);
        tethers.Add(world.Tether(gaia, veil, 112));
        for (int i = 0; i < 4; i++)
        {
            var light = Crystal(EdenActor.Light, FruMirrorLayout.Position(2 * i) * .75f, i);
            var dark = Crystal(EdenActor.Dark, FruMirrorLayout.Position(2 * i + 1) * .4f, i);
            lights.Add(light);
            darks.Add(dark);
            tethers.Add(world.Tether(light, veil, 8));
            tethers.Add(world.Tether(dark, veil, 8));
        }
        world.Teaching.Explain(0, 32f, "冰晶转场", "机制位决定攻击光水晶或引导暗水晶。", role =>
        {
            var clock = Clocks[(int)role];
            return $"你分在{FruConstants.OctantName(clock)}侧，" + ((clock & 1) == 0
                ? "面向场外，先站光水晶右侧，左右交替躲三轮圈，再从左往右放三次射线。"
                : "把暗水晶扇形引向场外，判定后回位，协助攻击顺时针相邻的光水晶。");
        });
        GaiaTalk(22);
        FruZone.PlayMusic(world, FruConstants.BgmId.Ice);
        FruEncounterScenario.NotifyRoomCue("IceBgm");
        movement?.Move(role => role switch
        {
            // Assize reaches the four lights before the healer moves out to bait Blizzard.
            PartyRole.RegenHealer => new Vector3(-3.38f, 0, 4.54f),
            PartyRole.CasterDps => new Vector3(14, 0, -2.5f),
            PartyRole.PhysRangedDps => freshUsurper ? Vector3.Zero : new Vector3(-2, 0, -14),
            _ => CrystalSpot(role, dodge: false)
        });
        actors.At(5f, () => movement?.Move(role => CrystalSpot(role, false),
            role => role == PartyRole.RegenHealer, world.Events.Elapsed + 5f));
        actors.At(7f, () => movement?.Move(role => CrystalSpot(role, false),
            role => role == PartyRole.CasterDps || !freshUsurper && role == PartyRole.PhysRangedDps, world.Events.Elapsed + 4.5f));
        // The fresh party has two real 15-yalm dance attacks before the first Blizzard bait.
        // The four light crystals lie on that radius. Leave center after Tillana and run northwest.
        if (freshUsurper) actors.At(10f, () => movement?.Move(role => CrystalSpot(role, false),
            role => role == PartyRole.PhysRangedDps, world.Events.Elapsed + 1.9f));
    }

    private Vector3 CrystalSpot(PartyRole role, bool dodge)
    {
        int clock = Clocks[(int)role];
        bool cone = (clock & 1) != 0;
        if (!cone && lights[clock / 2].Dead)
        {
            var inward = FruPositioning.Clock(clock, 6.3f);
            // A kill during the volley cancels the next sidestep. From the outer
            // bait a radial return grazes the first pool, so exit on the clear side.
            return rayVolleys.Any(v => v.Crystal == lights[clock / 2] && v.Scheduled < RayCount)
                ? inward + FruPositioning.Clock(clock + 2, 4f) : inward;
        }
        // The second Storm falls on the left of each light. Sidestep away
        // from it while the dark cone is locked, then resume the radial bait.
        if (cone && divertedBaits.TryGetValue(role, out int lightClock))
        {
            // An intercepted ray can leave a pool on the original diagonal. Bait from
            // the inside exit of that light and step inward to dodge the next cone.
            return FruPositioning.Clock(lightClock, dodge ? 8f : 11f);
        }
        if (cone) return FruPositioning.Clock(clock - (dodge ? .23f : 0), 10.4f);
        return SteeredLightSpot(role, dodge);
    }

    // A client-steered bait can stop short on both sides of the seven-yalm Storm.
    // Keep both endpoints four yalms from the crystal and eight apart across its tangent.
    internal static Vector3 SteeredLightSpot(PartyRole role, bool dodge)
    {
        int clock = Clocks[(int)role];
        return FruPositioning.Clock(clock, 15f) + FruPositioning.Clock(clock + 2, dodge ? -4f : 4f);
    }

    internal static bool OwnLight(PartyRole role, SimEnemy target) => Vector3.DistanceSquared(target.Position, AssignedLights[(int)role]) < 1f;

    // The seat owns its bait, even when helping another pair. Use the actual attacker
    // for reach and keep a melee combo in range before comparing remaining HP.
    internal static SimEnemy? AttackTarget(PartyRole seat, SimCharacter actor, IReadOnlyList<SimEnemy> targets,
        float? actionRange = null)
    {
        bool melee = MeleeApproach.CloseRange(actor);
        float reach = actionRange ?? (melee ? 20f : 25f);
        SimEnemy? assist = null, veil = null;
        bool inMelee = false;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < targets.Count; i++)
        {
            var enemy = targets[i];
            if (enemy.BNpcBaseId is not ((uint)EdenActor.Light or (uint)EdenActor.Veil) || !CombatAttackTarget.Available(enemy)) continue;
            // The encounter exposes the Veil only after all four lights have fallen.
            if (enemy.BNpcBaseId == (uint)EdenActor.Veil) { veil = enemy; continue; }
            if (!CombatAttackTarget.InRange(actor, enemy, reach)) continue;
            if (OwnLight(seat, enemy)) return enemy;
            bool close = melee && CombatAttackTarget.InRange(actor, enemy, 3);
            float distance = Vector3.DistanceSquared(actor.Position, enemy.Position);
            if (assist != null && (close != inMelee ? !close :
                enemy.Health < assist.Health || enemy.Health == assist.Health && distance >= bestDistance)) continue;
            assist = enemy;
            inMelee = close;
            bestDistance = distance;
        }
        return assist ?? veil;
    }

    private void AssistRemainingLights()
    {
        if (!lightBaitsFinished || movement == null) return;
        // The four blizzards point out from the dark crystals. Return along the assigned cardinal
        // until inside their ring, where ranged attacks can reach the remaining lights and the Veil.
        movement.Move(role => FruPositioning.Clock(Clocks[(int)role], 2.2f),
            role => (Clocks[(int)role] & 1) == 0 && lights[Clocks[(int)role] / 2].Dead);
    }

    private SimCharacter? Nearest(SimEnemy crystal) => world.Party.ActiveMembers().MinBy(p => crystal.Placement().DistanceSq(p));

    private void DarkBlizzards()
    {
        if (!darks.Any(c => c.IsAlive() && c.Targetable)) return;
        foreach (var dark in darks.Where(c => c.IsAlive() && c.Targetable))
        {
            if (Nearest(dark) is not { } bait) continue;
            dark.Cast(40258);
            var helper = actors.Helper(dark.Placement().Face(bait.Position), dark.SpawnConfig.NameId);
            helper.Cast(Blizzard);
            actors.At(5f, helper.Despawn);
        }
        bool BaitsDark(PartyRole role) => (Clocks[(int)role] & 1) != 0 &&
            (lightBaitsFinished || !divertedBaits.ContainsKey(role));
        actors.At(.15f, () => movement?.Move(role => CrystalSpot(role, dodge: true), BaitsDark));
        actors.At(3.45f, () => movement?.Move(role => CrystalSpot(role, dodge: false), BaitsDark));
    }

    internal bool BlizzardShielded(SimEnemy target) => (world.Numbers as FruEncounterNumbers)?.BlizzardShielded(target) == true;

    public void OnActionResolved(ActionResolved resolved)
    {
        if (disposed) return;
        if (resolved.Action == Frost)
        {
            // A perfectly centered player has no radial vector. Use their assigned exit
            // only for this degenerate case; the normal push reads the actual position.
            foreach (var target in resolved.Hits)
            {
                if (target is not ISimPartyMember seat || !AtOrigin(target, resolved.Origin.Position)) continue;
                var heading = FrostSpot(seat.Role);
                target.Push(MathF.Atan2(heading.X, heading.Z), 10f, 10f / 30f, keepInPractice: true);
            }
        }
        else if (resolved.ExecutionId is { } id && (resolved.Action == Ray || resolved.Action == Blizzard))
            pendingSnapshots[id] = resolved;
    }

    private void ShieldCrystals(ActionResolved resolved)
    {
        // The invisible helper casts from the dark crystal. Ignore its own hitbox at the apex.
        foreach (var target in resolved.NpcHits)
            if ((ReferenceEquals(target, veil) || lights.Contains(target) ||
                darks.Contains(target) && Vector3.DistanceSquared(target.Position, resolved.Origin.Position) > .01f)
                && (world.Numbers as FruEncounterNumbers)?.MarkBlizzardShield(target) == true)
                world.Announce("罪冰封命中冰晶或冰幕，目标获得减伤。请将暗水晶扇形引向场外。");
    }

    private void LightStorms(bool lastBait)
    {
        foreach (var light in lights.Where(c => c.IsAlive()))
        {
            if (Nearest(light) is not { } bait) continue;
            if (lastBait) rayVolleys.Add(new(light, bait));
            if (movement != null && bait is ISimPartyMember seat && world.Party.IsBotDriven(bait))
            {
                var first = CrystalSpot(seat.Role, false);
                var second = CrystalSpot(seat.Role, true);
                var destination = Vector3.DistanceSquared(bait.Position, first) > Vector3.DistanceSquared(bait.Position, second) ? first : second;
                actors.At(.15f, () => bait.MovePreciselyTo(destination, 6.5f));
            }
            var helper = actors.Helper(light.Placement(), light.SpawnConfig.NameId);
            helper.Cast(Storm, bait.Position);
            actors.At(3.38f, () => { if (light.IsAlive()) light.Cast(40255); });
            actors.At(5f, helper.Despawn);
        }
    }

    internal bool RaysPending => rayVolleys.Any(v => v.InFlight.Count > 0 || v.Scheduled > 0 && v.Crystal.IsAlive() && v.Target != null);

    internal uint PendingRayDamage(SimCharacter target)
    {
        uint damage = 0;
        foreach (var volley in rayVolleys)
        {
            int remaining = volley.InFlight.Count(t => ReferenceEquals(t, target)) +
                (ReferenceEquals(volley.Target, target) && volley.Crystal.IsAlive() ? volley.Scheduled : 0);
            if (remaining > 0 && world.Numbers?.Hit(Ray, volley.Crystal) is { } hit)
                damage += (uint)MathF.Ceiling(hit.For(target) * (1 + IncomingDamage.Variance)) * (uint)remaining;
        }
        return damage;
    }

    private void AimRays()
    {
        // The last Storm baits forecast healing needs. Only the tether fixes the real recipients.
        rayVolleys.Clear();
        foreach (var light in lights.Where(c => c.IsAlive()))
        {
            if (Nearest(light) is not { } bait) continue;
            var link = world.Tether(light, End.Passable(bait), 84, duration: RaySpacing * (RayCount - 1) + Ray.Timing.DamageDelay);
            tethers.Add(link);
            var helper = actors.Helper(light.Placement(), light.SpawnConfig.NameId);
            var volley = new RayVolley(light, bait, link);
            rayVolleys.Add(volley);
            for (int i = 0; i < RayCount; i++)
            {
                int step = i + 1;
                actors.At(RaySpacing * i, () =>
                {
                    volley.Scheduled--;
                    if (!light.IsAlive() || volley.Target is not { } current || !current.IsAlive()) return;
                    helper.Cast(Ray, current);
                    if (current is ISimPartyMember seat && (Clocks[(int)seat.Role] & 1) != 0)
                        divertedBaits[seat.Role] = 2 * lights.IndexOf(light);
                    volley.InFlight.Add(current);
                    actors.At(Ray.Timing.DamageDelay, () => volley.InFlight.Remove(current));
                    // The last Storm has left the bait on the left. Wrap around the
                    // outside of the crystal, then leave the third pool towards center.
                    var next = light.Position + FruPositioning.Clock(2 * lights.IndexOf(light) + (step - 1) * 2, step == 1 ? 3.8f : 4f);
                    actors.At(.1f, () =>
                    {
                        if (light.IsAlive()) movement?.Move(_ => next, role => world.Party.Get(role) == current, world.Events.Elapsed + 1.1f);
                    });
                });
            }
        }
    }

    private void DropRayPool(Vector3 center)
    {
        var visual = world.SpawnEventObject(new EventObjectSpawnConfig
        {
            EObjId = RayVoidzone,
            Placement = new(center, 0),
            EventId = FruConstants.DirectorEventId,
            TargetableStatus = 5
        });
        // The ray snapshots the player, not the helper. Approximate the unlogged
        // arming interval with the same 1.5s grace as Diamond Dust's ground effects.
        pools.Add((center, world.Events.Elapsed + 1.5f, visual));
    }

    internal void Tick()
    {
        if (disposed || pools.Count == 0 || rules.Phase != EdenPhase.Ice) return;
        var now = world.Events.Elapsed;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.PracticeProtected || member.HasStatus(Bleeding)) continue;
            var position = new Vector2(member.Position.X, member.Position.Z);
            foreach (var pool in pools)
            {
                if (now < pool.ActiveAt || Vector2.DistanceSquared(position, new(pool.Center.X, pool.Center.Z)) > 16f) continue;
                ApplyRayBleed(member);
                break;
            }
        }
    }

    private void ApplyRayBleed(SimCharacter member)
    {
        // The route guide reports a lethal DoT. As with other environmental bleeds,
        // approximate the unlogged impact by the next periodic tick without a second ray hit.
        if (ActionActorSnapshot.Capture(member) is not { } target || member.AddStatus(Bleeding, 30f) is not { } bleed) return;
        bleeds.Add(bleed);
        var revision = bleed.Revision;
        var context = world.DamageContext;
        actors.At(3f - world.Events.Elapsed % 3f, () =>
        {
            if (disposed || !target.IsCurrent || context != world.DamageContext || !bleed.IsActive || bleed.Revision != revision ||
                !ReferenceEquals(member.FindStatus(Bleeding), bleed)) return;
            if (member.PracticeProtected) { bleed.Despawn(); return; }
            member.DieOfStatus(Bleeding, "踩到严冬射线残留的冰圈后流血。请在每次射线判定后离开 4 米范围。");
        });
    }

    private void Icecrusher()
    {
        if (veil == null || !veil.IsAlive() || darks.Count != 4) return;
        if (!rules.CrystalsIntact(EdenActor.Dark))
        {
            world.Yell(gaia, GaiaFirstNpcYellId);
            return;
        }
        gaia.Cast(40121, veil);
    }

    public void OnActionReleased(ActionReleased e)
    {
        if (disposed || rules.Phase != EdenPhase.Ice || e.Sequence == 0) return;
        if (pendingSnapshots.Remove(e.ExecutionId, out var resolved))
        {
            if (e.Action == Ray) DropRayPool(resolved.Origin.Position);
            if (e.Action == Blizzard) ShieldCrystals(resolved);
        }
        if (ReferenceEquals(e.Caster, veil) && e.Action == IceAge)
        {
            Core.DiagnosticLog.Info($"[FruIce] Flood of Light: lightsRemaining={lights.Count(light => light.Health > 0)} veilHp={veil!.Health} partyAlive={world.Party.ActiveMembers().Count()}");
            rules.Resolve(40259);
        }
        if (veil == null || !ReferenceEquals(e.Caster, gaia) || e.Action.ActionId != 40121) return;
        var source = ActionActorSnapshot.Capture(gaia);
        var target = ActionActorSnapshot.Capture(veil);
        var context = world.DamageContext;
        actors.At(2f, () =>
        {
            if (rules.VeilExposed && context == world.DamageContext && source is { IsCurrent: true } && target is { IsCurrent: true })
                target.Actor.ApplyDamage(veil.MaxHealth / 2, 40121, source: source.Actor, executionId: e.ExecutionId);
        });
    }

    public void OnDamageApplied(DamageApplied e)
    {
        if (disposed || !Receipts.Accept(e)) return;
        // The two piece_hide tracks both end hidden. Leave the center aura and freeze until the Veil falls.
        // Match Icecrusher's rounded-down half of the odd maximum HP, regardless of who dealt it first.
        if (centerIce == CenterIce.Intact && veil != null && ReferenceEquals(e.Target.Actor, veil) &&
            e.HealthAfter > 0 && veil.MaxHealth - e.HealthAfter >= veil.MaxHealth / 2)
        {
            world.Map.AddEffect(FruConstants.MapEffect.IcePieceBreak, FruConstants.MapEffect.IceCenterPiece);
            centerIce = CenterIce.Cracked;
        }
        if (e.HealthAfter == 0 && e.Target.Actor is SimEnemy { BNpcBaseId: (uint)EdenActor.Dark } dark)
        {
            var fragment = world.SpawnEventObject(new EventObjectSpawnConfig
            {
                EObjId = FruConstants.EObjId.EternalIceFragment,
                Placement = dark.Placement(),
                EventId = FruConstants.DirectorEventId,
                TargetableStatus = 5
            });
            if (fragment != null) iceFragments.Add(fragment);
        }
        if (e.Target.Actor is SimEnemy light && light.BNpcBaseId == (uint)EdenActor.Light && e.HealthAfter == 0)
        {
            var index = lights.IndexOf(light);
            if (lightBaitsFinished) AssistRemainingLights();
            else if (index >= 0) movement?.Move(role => CrystalSpot(role, false), role => Clocks[(int)role] == 2 * index);
        }
        if (rules.VeilExposed && veil?.HasStatus(775) == true)
        {
            veil.RemoveStatus(775);
            if (rules.CrystalsIntact(EdenActor.Dark)) world.Yell(gaia, GaiaSecondNpcYellId);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ClearCenterIce();
        foreach (var tether in tethers) tether.Despawn();
        foreach (var fragment in iceFragments) fragment.Despawn();
        foreach (var pool in pools) pool.Visual?.Despawn();
        foreach (var bleed in bleeds) bleed.Despawn();
        pendingSnapshots.Clear();
        (world.Numbers as FruEncounterNumbers)?.ClearBlizzardShields();
        actors.Dispose();
    }
}
