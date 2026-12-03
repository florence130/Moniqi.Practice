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
    private static readonly EnemyAction Frost = new(40225) { Effects = [Push(10, 30), ApplyStatus(1150, 16f)] };
    private static readonly EnemyAction IceAge = new(40259) { Effects = [Damage(Severity.Lethal)] };
    private static readonly EnemyAction Blizzard = new(40262) { Area = new() { Size = MathF.PI / 18 }, Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Storm = new(40256) { Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Ray = new(40257) { Effects = [Damage()], Timing = new() { DamageDelay = .4f } };
    private static readonly int[] Clocks = [2, 0, 5, 3, 4, 6, 7, 1];
    private readonly FruPositioning? movement;
    private readonly bool freshUsurper;
    private readonly SimWorld world;
    private readonly FruEncounterRules rules;
    private readonly FruMechanicActors actors;
    private readonly List<SimTether> tethers = [];
    private readonly List<SimEnemy> lights = [], darks = [];
    private SimEnemy? veil, gaia;
    private bool lightBaitsFinished;
    private bool disposed;
    internal FruDamageReceipts Receipts { get; }

    internal FruIceSequence(SimWorld world, FruEncounterRules rules, bool moveParty = false, float sinceZeroRelease = 0f, bool freshUsurper = false)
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
        At(2.31f, () => helper.Cast(Frost));
        At(19f, SpawnCrystals);
        At(25.92f, () => veil?.Cast(IceAge));
        for (int wave = 0; wave < 7; wave++) At(31f + 5.38f * wave, DarkBlizzards);
        for (int wave = 0; wave < 3; wave++) At(32.02f + 3.32f * wave, LightStorms);
        At(42.39f, AimRays);
        At(47.2f, () => { lightBaitsFinished = true; AssistRemainingLights(); });
        At(61.98f, () => { foreach (var dark in darks) dark.SetTargetable(false); });
        At(62.07f, Icecrusher);
    }

    private SimEnemy Crystal(EdenActor kind, Vector3 position, int instance = 0)
    {
        var actor = actors.Spawn(new((uint)kind, Level: 100, Targetable: true,
            Placement: new Placement(position, 0).Face(Vector3.Zero), MaxHealth: FruEncounterRules.Maximum(kind)));
        Receipts.Bind(new(kind, instance), actor);
        return actor;
    }

    private void SpawnCrystals()
    {
        veil = Crystal(EdenActor.Veil, Vector3.Zero);
        veil.AddStatus(775, 0f);
        for (int i = 0; i < 4; i++)
        {
            var light = Crystal(EdenActor.Light, FruMirrorLayout.Position(2 * i) * .75f, i);
            var dark = Crystal(EdenActor.Dark, FruMirrorLayout.Position(2 * i + 1) * .4f, i);
            lights.Add(light);
            darks.Add(dark);
            tethers.Add(world.Tether(light, veil, 8));
            tethers.Add(world.Tether(dark, veil, 8));
        }
        gaia = actors.Spawn(new(17830, NameId: FruConstants.BNpcNameId.Gaia, Level: 100, IsHostile: false,
            EnemyList: EnemyListMode.Never, Placement: new Placement(new(0, 0, 10), MathF.PI)));
        Receipts.BindGaia(gaia);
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
        // Baits must clear the previous puddle while staying within weapon swing range of their crystal.
        return FruPositioning.Clock(clock + (dodge ? .28f : -.28f), 16.4f);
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

    private void LightStorms()
    {
        foreach (var light in lights.Where(c => c.IsAlive()))
        {
            if (Nearest(light) is not { } bait) continue;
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

    private void AimRays()
    {
        foreach (var light in lights.Where(c => c.IsAlive()))
        {
            if (Nearest(light) is not { } bait) continue;
            tethers.Add(world.Tether(light, bait, 84));
            var helper = actors.Helper(light.Placement(), light.SpawnConfig.NameId);
            for (int i = 0; i < 3; i++) actors.At(2.05f * i, () => { if (light.IsAlive() && bait.IsAlive()) helper.Cast(Ray, bait); });
        }
    }

    private void Icecrusher()
    {
        if (gaia == null || veil == null || !veil.IsAlive() || darks.Count != 4 || !rules.CrystalsIntact(EdenActor.Dark)) return;
        gaia.Cast(40121, veil);
    }

    public void OnActionReleased(ActionReleased e)
    {
        if (disposed || rules.Phase != EdenPhase.Ice || e.Sequence == 0) return;
        if (ReferenceEquals(e.Caster, veil) && e.Action == IceAge) rules.Resolve(40259);
        if (gaia == null || veil == null || !ReferenceEquals(e.Caster, gaia) || e.Action.ActionId != 40121) return;
        var source = ActionActorSnapshot.Capture(gaia);
        var target = ActionActorSnapshot.Capture(veil);
        var context = world.DamageContext;
        actors.At(2f, () =>
        {
            if (rules.VeilExposed && context == world.DamageContext && source is { IsCurrent: true } && target is { IsCurrent: true })
                target.Actor.ApplyDamage(1_256_902, 40121, source: source.Actor, executionId: e.ExecutionId);
        });
    }

    public void OnDamageApplied(DamageApplied e)
    {
        if (disposed || !Receipts.Accept(e)) return;
        if (e.Target.Actor is SimEnemy light && light.BNpcBaseId == (uint)EdenActor.Light && e.HealthAfter == 0)
        {
            var index = lights.IndexOf(light);
            if (lightBaitsFinished) AssistRemainingLights();
            else if (index >= 0) movement?.Move(role => CrystalSpot(role, false), role => Clocks[(int)role] == 2 * index);
        }
        if (rules.VeilExposed && veil?.HasStatus(775) == true) veil.RemoveStatus(775);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var tether in tethers) tether.Despawn();
        actors.Dispose();
    }
}
