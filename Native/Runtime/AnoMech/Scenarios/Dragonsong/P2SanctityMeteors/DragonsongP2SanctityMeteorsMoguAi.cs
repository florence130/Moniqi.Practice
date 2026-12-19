using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityMeteors.DragonsongP2SanctityMeteorsState;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

public sealed class DragonsongP2SanctityMeteorsMoguAi : IScenarioAi<DragonsongP2SanctityMeteorsState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private readonly Dictionary<SimCharacter, (long Life, Vector3 Destination)> orders = [];
    private readonly Dictionary<PartyRole, int> quadrant = [];
    private readonly HashSet<PartyRole> prey = [];
    private readonly Dictionary<PartyRole, Vector3> firstTowers = [];
    private readonly Dictionary<PartyRole, float> orbitStart = [];
    private readonly Dictionary<PartyRole, int> dropped = [];
    private readonly Dictionary<PartyRole, Vector3> finalTowers = [];
    private readonly HashSet<Guid> resolutions = [];
    private readonly HashSet<SimEnemy> observedComets = [];
    private SimWorld world = null!;
    private DamageEventContext context = null!;
    private bool active;
    private bool stormsDone;
    private bool firstTowersDone;
    private bool finalTowersDone;
    private float zonesEnd;
    private float firstTowerCastEnd;

    internal void FinishFinalTowers() => finalTowersDone = true;
    private SimEnemy? resistanceCaster;
    private long resistanceRevision;

    public void Run(DragonsongP2SanctityMeteorsState state, SimWorld world)
    {
        if (active) End();
        this.world = world;
        world.Teaching.Explain(PreyAt, LastTowersAt - PreyAt, "至圣 · 陨石与塔", "可能被点陨石，也可能负责接塔。", role => state.IsPrey(role)
            ? "陨石点名，先踩塔再沿外圈放陨石。" : "无陨石，踩塔避开陨石路线，准备击退。");
        zonesEnd = world.Events.Elapsed + VoidzonesEndAt;
        context = world.DamageContext;
        active = true;
        stormsDone = firstTowersDone = finalTowersDone = false;
        resistanceCaster = null;
        quadrant.Clear(); prey.Clear(); firstTowers.Clear(); orbitStart.Clear(); dropped.Clear();
        finalTowers.Clear(); resolutions.Clear(); observedComets.Clear();
        DragonsongFight.WatchKnockback(world, BNpcBaseId.SerGrinnaux, ActionId.FaithUnmoving);
    }

    public void End()
    {
        foreach (var member in orders.Keys.ToArray()) Retire(member);
        active = false;
        quadrant.Clear(); prey.Clear(); firstTowers.Clear(); orbitStart.Clear(); dropped.Clear();
        finalTowers.Clear(); resolutions.Clear(); observedComets.Clear(); resistanceCaster = null;
    }

    public void Tick(DragonsongP2SanctityMeteorsState state, SimWorld world, float delta)
    {
        if (!active || !ReferenceEquals(this.world, world)) return;
        if (world.DamageContext != context) { End(); return; }
        foreach (var member in orders.Keys.ToArray())
            if (!CanDrive(member) || orders[member].Life != member.LifeRevision) Retire(member);
        ObservePrey();
        if (prey.Count != 2) return;
        var enemies = world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.IsAlive()).ToArray();
        var first = enemies.Where(e => Casting(e, ActionId.ConvictionMeteorAoe)).ToArray();
        // The native cast bar can disappear a frame before ActionResolved. Keep the eight observed
        // assignments so the resolution still starts both comet routes on that frame.
        if (!firstTowersDone && first.Length == 8 && firstTowers.Count != 8)
        {
            AssignFirstTowers(first);
            firstTowerCastEnd = world.Events.Elapsed + first.Min(Remaining);
        }
        if (!firstTowersDone && first.Length != 8 && (world.Events.Elapsed < firstTowerCastEnd - .35f || world.Events.Elapsed > firstTowerCastEnd + .35f))
            firstTowers.Clear();
        var final = enemies.Where(e => Casting(e, ActionId.ConvictionFinalAoe)).ToArray();
        ObserveResistance(enemies);
        // Start approaching the final towers while the navigator still avoids the active ground effects.
        if (firstTowersDone && final.Length == 8 && finalTowers.Count == 0)
            AssignFinalTowers(final.Min(Remaining));
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } member) continue;
            bool drive = CanDrive(member);
            if (!drive && !(member is SimPlayer && member.IsAlive() && world.Teaching.Enabled)) continue;
            Vector3? desired = null;
            var budget = float.PositiveInfinity;
            if (finalTowersDone && final.Length == 0)
            {
                var caster = world.Party.SwapJobSeat(role) is PartyRole.RegenHealer or PartyRole.ShieldHealer or PartyRole.CasterDps;
                desired = new Vector3(0, 0, caster ? -4f : -14f);
                budget = 4f;
            }
            else if (!stormsDone)
            {
                var bearing = quadrant[role] * 90;
                var selectedLocal = member is SimPlayer && DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
                desired = StormShare(bearing, selectedLocal && prey.Any(marked => IsSupport(marked) == IsSupport(role)),
                    firstTowers.GetValueOrDefault(role));
            }
            else if (!firstTowersDone && firstTowers.TryGetValue(role, out var tower))
            {
                desired = tower;
                budget = first.Length > 0 ? first.Min(Remaining) - .3f : 0f;
            }
            else if (firstTowersDone && prey.Contains(role) && dropped.GetValueOrDefault(role) < CometDrops && orbitStart.TryGetValue(role, out var start))
            {
                desired = CometSpot(role, start, dropped.GetValueOrDefault(role));
            }
            else if (firstTowersDone && final.Length == 8)
            {
                var expected = finalTowers.GetValueOrDefault(role, LastTower(role));
                desired = final.MinBy(e => Vector3.DistanceSquared(e.Position, expected))!.Position;
                budget = final.Min(Remaining) - .3f;
                if (world.Events.Elapsed < zonesEnd)
                {
                    // Inner soakers line up the push from the safe centre. Outer soakers stay on the rim.
                    if (firstTowers[role].Length() < 12f) desired = Bearing(Angle(expected), 2f);
                    else
                    {
                        var bearing = Angle(member.Position);
                        var arc = Signed(Angle(expected), bearing);
                        desired = Bearing(bearing + Math.Clamp(arc, -15f, 15f), 20.3f);
                    }
                }
            }
            if (member is SimPlayer && desired is { } point) world.Teaching.Point(role, point);
            if (!drive) continue;
            if (desired is { } at) Move(member, at, budget);
            else if (!firstTowersDone && stormsDone) Retire(member);
        }
    }

    // Only the sharing partner can take a lead. Keep the ice bait fixed, and remain inside the Stake donut.
    internal static Vector3 StormShare(int bearing, bool canLead, Vector3 tower) =>
        Bearing(bearing, canLead && Vector3.DistanceSquared(tower, Bearing(bearing, 20)) < .01f ? 14.3f : 11.5f);

    private void ObservePrey()
    {
        if (firstTowersDone) return;
        var visible = Enum.GetValues<PartyRole>().Where(role => world.Party.Get(role)?.FindStatus(StatusId.Prey) is { Hidden: false }).ToArray();
        if (visible.Length != 2 || IsSupport(visible[0]) != IsSupport(visible[1]))
        {
            foreach (var member in orders.Keys.ToArray()) Retire(member);
            prey.Clear(); quadrant.Clear(); firstTowers.Clear();
            return;
        }
        if (prey.SetEquals(visible)) return;
        prey.Clear(); prey.UnionWith(visible);
        (PartyRole Support, PartyRole Dps)[] pairs =
        [
            (PartyRole.MainTank, PartyRole.MeleeDpsA), (PartyRole.ShieldHealer, PartyRole.CasterDps),
            (PartyRole.OffTank, PartyRole.MeleeDpsB), (PartyRole.RegenHealer, PartyRole.PhysRangedDps),
        ];
        var quadrants = new[] { 0, 1, 2, 3 };
        var a = Array.FindIndex(pairs, p => p.Support == visible[0] || p.Dps == visible[0]);
        var b = Array.FindIndex(pairs, p => p.Support == visible[1] || p.Dps == visible[1]);
        if ((quadrants[a] + 2) % 4 != quadrants[b])
        {
            var other = Array.IndexOf(quadrants, (quadrants[a] + 2) % 4);
            (quadrants[b], quadrants[other]) = (quadrants[other], quadrants[b]);
        }
        if (quadrants[a] % 2 == 1) quadrants = quadrants.Select(q => (q + 1) % 4).ToArray();
        quadrant.Clear();
        for (var i = 0; i < pairs.Length; i++)
        {
            quadrant[pairs[i].Support] = quadrants[i];
            quadrant[pairs[i].Dps] = quadrants[i];
        }
    }

    private void AssignFirstTowers(SimEnemy[] towers)
    {
        var inner = towers.Where(e => Flat(e.Position).Length() < 12).Select(e => Flat(e.Position)).ToList();
        var missing = new List<(PartyRole Role, int Quadrant)>();
        for (var q = 0; q < 4; q++)
        {
            var members = quadrant.Where(p => p.Value == q).Select(p => p.Key)
                .OrderBy(r => prey.Contains(r) ? 0 : IsSupport(r) ? 2 : 1).ThenBy(r => r).ToArray();
            var outer = towers.Where(e => Flat(e.Position).Length() > 12 && Delta(Angle(e.Position), q * 90) <= 30.5f)
                .OrderBy(e => Delta(Angle(e.Position), q * 90) < 1 ? 0 : Signed(Angle(e.Position), q * 90) < 0 ? 1 : 2).ToArray();
            if (members.Length != 2 || outer.Length is < 1 or > 2) { firstTowers.Clear(); return; }
            firstTowers[members[0]] = Bearing(Angle(outer[0].Position), 20);
            if (outer.Length == 2) firstTowers[members[1]] = Bearing(Angle(outer[1].Position), 20);
            else missing.Add((members[1], q));
        }
        if (missing.Count != inner.Count) { firstTowers.Clear(); return; }
        var best = float.PositiveInfinity;
        Vector3[]? selected = null;
        void Assign(int index, List<Vector3> remaining, List<Vector3> choices, float cost)
        {
            if (index == missing.Count)
            {
                if (cost < best) { best = cost; selected = choices.ToArray(); }
                return;
            }
            foreach (var at in remaining.OrderBy(Angle))
            {
                var q = missing[index].Quadrant;
                var penalty = Delta(Angle(at), q * 90 + 45) < 1 ? 0 : Delta(Angle(at), q * 90 - 45) < 1 ? 1 : 10;
                Assign(index + 1, remaining.Where(p => p != at).ToList(), [.. choices, at], cost + penalty);
            }
        }
        Assign(0, inner, [], 0);
        if (selected is null) { firstTowers.Clear(); return; }
        for (var i = 0; i < missing.Count; i++) firstTowers[missing[i].Role] = Bearing(Angle(selected[i]), 4);
    }

    public void Observe(ActionResolved resolved)
    {
        if (!active || world.DamageContext != context || resolved.Caster is not SimEnemy actor) return;
        if (resolved.ExecutionId is { } execution && !resolutions.Add(execution)) return;
        var action = resolved.Action.ActionId;
        if (actor.BNpcBaseId == BNpcBaseId.Helper && action == ActionId.HiemalStormAoe) stormsDone = true;
        else if (actor.BNpcBaseId == BNpcBaseId.Helper && action == ActionId.ConvictionMeteorAoe && firstTowers.Count == 8)
        {
            firstTowersDone = true;
            foreach (var role in prey)
                if (!orbitStart.ContainsKey(role)) orbitStart[role] = Angle(firstTowers[role]);
        }
    }

    public void Observe(ActionReleased released)
    {
        if (!active || world.DamageContext != context || !firstTowersDone ||
            released.Caster is not SimEnemy { BNpcBaseId: BNpcBaseId.HolyComet } actor ||
            released.Action.ActionId != ActionId.HolyCometAoe || !observedComets.Add(actor)) return;
        var owner = prey.Where(r => world.Party.Get(r) is { } m && m.IsAlive())
            .OrderBy(r => Vector3.DistanceSquared(world.Party.Get(r)!.Position, actor.Position)).ToArray();
        if (owner.Length > 0) dropped[owner[0]] = dropped.GetValueOrDefault(owner[0]) + 1;
    }

    private void ObserveResistance(SimEnemy[] enemies)
    {
        var caster = enemies.FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.SerGrinnaux && Casting(e, ActionId.FaithUnmoving));
        if (caster is null || Remaining(caster) > 2 || DragonsongFight.Of(world) is { SourceOwnsActions: true }) return;
        if (ReferenceEquals(caster, resistanceCaster) && resistanceRevision == caster.Casting.Revision) return;
        resistanceCaster = caster;
        resistanceRevision = caster.Casting.Revision;
        var revision = resistanceRevision;
        var expires = world.Events.Elapsed + 3;
        var token = new object();
        foreach (var member in world.Party.ActiveMembers().Where(CanDrive))
        {
            if (member is not ISimPartyMember seat || !firstTowers.TryGetValue(seat.Role, out var tower) || tower.Length() < 12) continue;
            member.RegisterKnockbackImmunity(token, () => active && world.DamageContext == context && CanDrive(member) &&
                caster.IsActive && caster.Casting.Revision == revision && world.Events.Elapsed < expires);
        }
    }

    private Vector3 CometSpot(PartyRole role, float start, int index)
    {
        var other = orbitStart.FirstOrDefault(p => p.Key != role);
        var step = Math.Clamp((Clockwise(other.Value - start) - 20f) / (CometDrops - 1), 15f, 22.5f);
        return Bearing(start + index * step, 20);
    }

    private void AssignFinalTowers(float remaining)
    {
        foreach (var role in Enum.GetValues<PartyRole>()) finalTowers[role] = LastTower(role);
        if (world.Party.Player is not { } player || !CanDrive(player) || !prey.Contains(player.Role) ||
            orbitStart.Count != 2 || DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true }) return;
        var local = player.Role;
        var lastComet = CometSpot(local, orbitStart[local], CometDrops - 1);
        var available = MathF.Min(remaining, LastTowersAt - CometAt(CometDrops - 1));
        var partners = world.Party.AllMembers().OfType<SimPartyNpc>().Where(m => CanDrive(m) && !prey.Contains(m.Role))
            .Select(m => (m.Role, Flat(m.Position), finalTowers[m.Role]));
        if (ReachableExchange(lastComet, finalTowers[local], available, remaining, partners) is { } swap)
            (finalTowers[local], finalTowers[swap]) = (finalTowers[swap], finalTowers[local]);
    }

    // Both destinations are real towers. A comet carrier is committed through the seventh drop;
    // the unmarked partner can already be travelling once the ice stops hurting.
    internal static PartyRole? ReachableExchange(Vector3 lastComet, Vector3 original, float carrierSeconds,
        float partnerSeconds, IEnumerable<(PartyRole Role, Vector3 Position, Vector3 Tower)> partners)
    {
        const float runSpeed = 6f;
        var carrierReach = MathF.Max(0, carrierSeconds - .4f) * runSpeed;
        if (Vector3.Distance(lastComet, original) <= carrierReach) return null;
        var partnerReach = MathF.Max(0, partnerSeconds - .4f) * runSpeed;
        return partners.Where(p => Vector3.Distance(lastComet, p.Tower) <= carrierReach &&
                Vector3.Distance(p.Position, original) <= partnerReach)
            .OrderBy(p => Vector3.DistanceSquared(lastComet, p.Tower)).ThenBy(p => p.Role)
            .Select(p => (PartyRole?)p.Role).FirstOrDefault();
    }

    private Vector3 LastTower(PartyRole role)
    {
        var c = quadrant[role] * 90;
        if (prey.Contains(role)) return Bearing(c + 180, OuterTower);
        var sameQuadrant = prey.Any(r => quadrant[r] == quadrant[role]);
        return sameQuadrant || !IsSupport(role) ? Bearing(c + 45, OuterTower) : Bearing(c, OuterTower);
    }

    private bool CanDrive(SimCharacter member) => member.IsAlive() && world.Party.IsBotDriven(member) && member is not SimPartyNpc { NavigationEnabled: false };
    private void Move(SimCharacter member, Vector3 at, float budget)
    {
        var distance = Vector3.Distance(Flat(member.Position), at);
        if (distance < .15f || member.MoveDestination is { } previous && Vector3.Distance(previous, at) < .1f) return;
        // The local steering must clear the seven-yalm ice zone before the tower bar expires.
        var escapingIce = stormsDone && !firstTowersDone && member is SimPlayer &&
            DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
        var sprint = escapingIce || budget < distance / AiManager.RunSpeed;
        var speed = AiManager.TravelSpeed(world, member, distance, sprint);
        member.MovePreciselyTo(at, speed);
        orders[member] = (member.LifeRevision, at);
    }
    private void Retire(SimCharacter member)
    {
        if (orders.Remove(member, out var order) && member.LifeRevision == order.Life && member.MoveDestination is { } destination && Vector3.Distance(destination, order.Destination) < .01f)
            member.StopMoving();
    }
    private static bool Casting(SimEnemy actor, uint action) => actor.Proxy is { IsCasting: true } proxy && proxy.CastActionId == action;
    private static float Remaining(SimEnemy actor) => MathF.Max(0, actor.Casting.Total - actor.Proxy!.CurrentCastTime);
    private static Vector3 Flat(Vector3 at) => new(at.X, 0, at.Z);
    private static float Angle(Vector3 at) => Clockwise(MathF.Atan2(at.X, -at.Z) * 180 / MathF.PI);
    private static float Clockwise(float value) => (value % 360 + 360) % 360;
    private static float Signed(float a, float b) => ((a - b) % 360 + 540) % 360 - 180;
    private static float Delta(float a, float b) => MathF.Abs(Signed(a, b));
}
