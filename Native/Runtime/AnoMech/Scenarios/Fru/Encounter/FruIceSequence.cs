using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruIceSequence : IWorldEventListener, IDisposable
{
    private const uint GaiaFirstNpcYellId = 18312, GaiaSecondNpcYellId = 18313;
    private static readonly EnemyAction Frost = new(40225) { Effects = [Push(10, 30), ApplyStatus(1150, 16f)] };
    private static readonly EnemyAction IceAge = new(40259) { Effects = [Damage(Severity.Lethal)] };
    private static readonly EnemyAction Blizzard = new(40262) { Area = new() { Size = MathF.PI / 18 }, Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Storm = new(40256) { Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private const int RayCount = 3;
    private const float RaySpacing = 2.05f;
    private sealed class RayVolley(SimEnemy crystal, SimCharacter target)
    {
        internal readonly SimEnemy Crystal = crystal;
        internal readonly SimCharacter Target = target;
        internal int Scheduled = RayCount;
        internal int InFlight;
    }
    private readonly List<RayVolley> rayVolleys = [];
    private static readonly EnemyAction Ray = new(40257) { Effects = [Damage()], Timing = new() { DamageDelay = .4f } };
    private static readonly int[] Clocks = [2, 0, 5, 3, 4, 6, 7, 1];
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

    internal FruIceSequence(SimWorld world, FruEncounterRules rules, bool moveParty = false, float sinceZeroRelease = 0f, bool freshUsurper = false, SimEnemy? original = null)
    {
        movement = moveParty ? new(world) : null;
        this.world = world;
        this.freshUsurper = freshUsurper;
        this.rules = rules;
        actors = new(world);
        Receipts = new(world, rules);
        var helper = actors.Helper(new(Vector3.Zero, 0), FruConstants.BNpcNameId.Usurper);
        movement?.Move(role => FruPositioning.Clock(Clocks[(int)role], 3));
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
        gaia = SpawnGaia(actors);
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
        At(4.5f, () =>
        {
            gaia.WhenSpawned(() => gaia.PlayActionTimeline(FruConstants.TimelineId.GaiaArrival));
            GaiaTalk(19);
        });
        At(10f, () => GaiaTalk(20));
        At(15f, () =>
        {
            GaiaTalk(21);
            gaia.PlayActionTimeline(FruConstants.TimelineId.GaiaTimeMagic);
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
        At(42.39f, AimRays);
        At(47.2f, () => { lightBaitsFinished = true; AssistRemainingLights(); });
        At(61.98f, () => { foreach (var dark in darks) dark.SetTargetable(false); });
        At(62.07f, Icecrusher);
    }

    internal static SimEnemy SpawnGaia(FruMechanicActors owner) => owner.Spawn(new(17830,
        NameId: FruConstants.GaiaBattleTalk, Level: 100, IsHostile: false, Engaged: false,
        EnemyList: EnemyListMode.Never, Placement: new(new Vector3(0, 0, 10), MathF.PI)));

    // A presentation actor only. The Veil owns the center hitbox and every damage receipt.
    internal static SimEnemy SpawnUsurper(FruMechanicActors owner) => owner.Spawn(new(FruConstants.BNpcBaseId.UsurperP2,
        NameId: FruConstants.BNpcNameId.Usurper, Level: 100, Engaged: false, EnemyList: EnemyListMode.Never,
        LayoutId: FruConstants.LayoutId.UsurperP2, Placement: new(Vector3.Zero, MathF.PI),
        ModelCharaId: FruConstants.ModelCharaId.UsurperLight, ModelState: 4,
        Statuses: [new(FruConstants.TransfigurationStatus, FruConstants.UsurperLightTransformation)]));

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
        ClearCenterIce();
        usurper.RemoveStatus(1150);
        actors.Release(gaia);
        actors.Release(usurper);
        return (gaia, usurper);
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
        world.Teaching.Explain(0, 32f, "冰晶转场", "机制位决定攻击光水晶或引导暗水晶。", role => (Clocks[(int)role] & 1) == 0
            ? "打光水晶，躲脚下。" : "向外引导暗水晶，判定后回位。");
        GaiaTalk(22);
        FruZone.PlayMusic(world, FruConstants.BgmId.Ice);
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
        if (!cone && lights[clock / 2].Dead) return FruPositioning.Clock(clock, 6.3f);
        if (cone) return FruPositioning.Clock(clock + (dodge ? .23f : 0), 10.4f);
        if (world.Party.Get(role) is SimPlayer player && world.Party.IsBotDriven(player))
            return SteeredLightSpot(role, dodge);
        // Baits must clear the previous puddle while staying within weapon swing range of their crystal.
        return FruPositioning.Clock(clock + (dodge ? .28f : -.28f), 16.4f);
    }

    // A client-steered bait can stop short on both sides of the seven-yalm Storm.
    // Keep both endpoints four yalms from the crystal and eight apart across its tangent.
    internal static Vector3 SteeredLightSpot(PartyRole role, bool dodge)
    {
        int clock = Clocks[(int)role];
        return FruPositioning.Clock(clock, 15f) + FruPositioning.Clock(clock + 2, dodge ? 4f : -4f);
    }

    internal static SimEnemy? LightForSeat(PartyRole seat, IReadOnlyList<SimEnemy> targets)
    {
        int clock = seat switch
        {
            PartyRole.MainTank or PartyRole.CasterDps => 2,
            PartyRole.OffTank or PartyRole.PhysRangedDps => 0,
            PartyRole.MeleeDpsA or PartyRole.ShieldHealer => 4,
            _ => 6
        };
        var assigned = FruPositioning.Clock(clock, 15);
        return targets.Where(t => t.BNpcBaseId == (uint)EdenActor.Light).MinBy(t => Vector3.DistanceSquared(t.Position, assigned));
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
        foreach (var dark in darks.Where(c => c.IsAlive() && c.Targetable))
        {
            if (Nearest(dark) is not { } bait) continue;
            dark.Cast(40258);
            var helper = actors.Helper(dark.Placement().Face(bait.Position), dark.SpawnConfig.NameId);
            helper.Cast(Blizzard);
            actors.At(5f, helper.Despawn);
        }
        static bool BaitsDark(PartyRole role) => (Clocks[(int)role] & 1) != 0;
        actors.At(.15f, () => movement?.Move(role => CrystalSpot(role, dodge: true), BaitsDark));
        actors.At(3.45f, () => movement?.Move(role => CrystalSpot(role, dodge: false), BaitsDark));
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

    internal bool RaysPending => rayVolleys.Any(v => v.InFlight > 0 || v.Scheduled > 0 && v.Crystal.IsAlive());

    internal uint PendingRayDamage(SimCharacter target)
    {
        uint damage = 0;
        foreach (var volley in rayVolleys)
        {
            if (!ReferenceEquals(volley.Target, target)) continue;
            int remaining = volley.InFlight + (volley.Crystal.IsAlive() ? volley.Scheduled : 0);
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
            tethers.Add(world.Tether(light, bait, 84));
            var helper = actors.Helper(light.Placement(), light.SpawnConfig.NameId);
            var volley = new RayVolley(light, bait);
            rayVolleys.Add(volley);
            for (int i = 0; i < RayCount; i++) actors.At(RaySpacing * i, () =>
            {
                volley.Scheduled--;
                if (!light.IsAlive() || !bait.IsAlive()) return;
                helper.Cast(Ray, bait);
                volley.InFlight++;
                actors.At(Ray.Timing.DamageDelay, () => volley.InFlight--);
            });
        }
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
        actors.Dispose();
    }
}
