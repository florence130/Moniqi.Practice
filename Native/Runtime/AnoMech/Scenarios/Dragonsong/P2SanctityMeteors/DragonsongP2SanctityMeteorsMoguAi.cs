using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityMeteors.DragonsongP2SanctityMeteorsState;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

public sealed class DragonsongP2SanctityMeteorsMoguAi : IScenarioAi<DragonsongP2SanctityMeteorsState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private const float SwapAt = PreyAt + .8f;
    private const float CloseForStormAt = StormAt - 3.5f;
    private readonly Dictionary<SimCharacter, (long Life, Vector3 Destination)> orders = [];
    private readonly Dictionary<PartyRole, int> quadrant = [];
    private readonly HashSet<PartyRole> prey = [];
    private Dictionary<PartyRole, Vector3> firstTowers = [];
    private readonly Dictionary<PartyRole, float> orbitStart = [];
    private readonly Dictionary<PartyRole, int> dropped = [];
    private readonly HashSet<Guid> resolutions = [];
    private readonly HashSet<SimEnemy> observedComets = [];
    private SimWorld world = null!;
    private DamageEventContext context = null!;
    private bool active;
    private bool stormsDone;
    private bool firstTowersDone;
    private bool finalTowersDone;
    private float startedAt;
    private float zonesEnd;
    private float pushAt;
    private float firstTowerCastEnd;

    internal void FinishFinalTowers() => finalTowersDone = true;
    private SimEnemy? resistanceCaster;
    private long resistanceRevision;
    private readonly Dictionary<SimCharacter, long> resistanceLives = [];

    public void Run(DragonsongP2SanctityMeteorsState state, SimWorld world)
    {
        if (active) End();
        this.world = world;
        startedAt = world.Events.Elapsed;
        if (world.SimEvents.Listener is DragonsongP2SanctityMeteorsScenario or DragonsongRun { Opening: DragonsongP2SanctityMeteorsScenario })
            world.Events.Add(0f, () =>
            {
                foreach (var (role, member) in world.Party.FilledSlots())
                    if (member is not SimNetworkPuppet && CanDrive(member)) member.SetPosition(LineupSpot(role));
            });
        world.Teaching.Explain(0f, PreyAt + .1f, "圣杖 · 陨石预站位", "白球结束后，两人一组在四个正点并排等点名。",
            role => $"去 {"ABCD"[HomePoint(role)]} 点，与搭档并排。", role => LineupSpot(role));
        world.Teaching.Explain(PreyAt + .1f, StormAt - PreyAt, "圣杖 · 陨石分组", "对点不换。相邻时，B、D 中有陨石的一组与 A、C 中没有陨石的一组互换。", TowerInstruction);
        world.Teaching.Explain(StormAt + .1f, FirstTowersAt - StormAt, "圣杖 · 第一轮塔", "陨石优先，其次 DPS，最后坦奶。外塔按面向场外的中、左、右选。", TowerInstruction);
        world.Teaching.Explain(FirstTowersAt + .1f, LastTowersAt - FirstTowersAt - .1f, "圣杖 · 击退与第二轮塔", "按换位后的分组踩塔。外圈看读条开防击退，内圈对准目标塔。", TowerInstruction);
        zonesEnd = world.Events.Elapsed + VoidzonesEndAt;
        pushAt = float.PositiveInfinity;
        context = world.DamageContext;
        active = true;
        stormsDone = firstTowersDone = finalTowersDone = false;
        resistanceCaster = null;
        quadrant.Clear(); prey.Clear(); firstTowers.Clear(); orbitStart.Clear(); dropped.Clear();
        resolutions.Clear(); observedComets.Clear();
        DragonsongFight.WatchKnockback(world, BNpcBaseId.SerGrinnaux, ActionId.FaithUnmoving, ShouldResist);
    }

    public void End()
    {
        foreach (var member in orders.Keys.ToArray()) Retire(member);
        active = false;
        quadrant.Clear(); prey.Clear(); firstTowers.Clear(); orbitStart.Clear(); dropped.Clear();
        resolutions.Clear(); observedComets.Clear();
        ClearResistance();
    }

    public void Tick(DragonsongP2SanctityMeteorsState state, SimWorld world, float delta)
    {
        if (!active || !ReferenceEquals(this.world, world)) return;
        if (world.DamageContext != context) { End(); return; }
        foreach (var member in orders.Keys.ToArray())
            if (!CanDrive(member) || orders[member].Life != member.LifeRevision) Retire(member);
        ObservePrey();
        var elapsed = world.Events.Elapsed - startedAt;
        if (elapsed < SwapAt)
        {
            foreach (var (role, member) in world.Party.FilledSlots())
                if (CanDrive(member)) Move(member, LineupSpot(role), PreyAt - elapsed);
            return;
        }
        if (prey.Count != 2) return;
        var enemies = world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.IsAlive()).ToArray();
        var first = enemies.Where(e => Casting(e, ActionId.ConvictionMeteorAoe)).ToArray();
        // The native cast bar can disappear a frame before ActionResolved. Keep the eight observed
        // assignments so the resolution still starts both comet routes on that frame.
        if (!firstTowersDone && first.Length == 8 && firstTowers.Count != 8)
        {
            firstTowers = AssignFirstTowers(quadrant, prey, first.Select(e => Flat(e.Position)).ToArray());
            if (firstTowers.Count == 8) BalancePairedOuterTowers();
            firstTowerCastEnd = world.Events.Elapsed + first.Min(Remaining);
        }
        if (!firstTowersDone && first.Length != 8 && (world.Events.Elapsed < firstTowerCastEnd - .35f || world.Events.Elapsed > firstTowerCastEnd + .35f))
            firstTowers.Clear();
        var final = enemies.Where(e => Casting(e, ActionId.ConvictionFinalAoe)).ToArray();
        ObserveResistance(enemies);
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } member) continue;
            bool drive = CanDrive(member);
            if (!drive && !(member is SimPlayer && member.IsAlive() && world.Teaching.Enabled)) continue;
            Vector3? desired = null;
            var budget = float.PositiveInfinity;
            if (finalTowersDone && final.Length == 0)
            {
                desired = DragonsongP2UltimateEndMoguAi.GatherAtA;
                budget = 4f;
            }
            else if (!stormsDone && elapsed < CloseForStormAt)
            {
                desired = LineupSpot(role, quadrant[role]);
                budget = CloseForStormAt - elapsed;
            }
            else if (!stormsDone)
            {
                var bearing = quadrant[role] * 90;
                desired = StormShare(bearing, prey.Any(marked => IsSupport(marked) == IsSupport(role)),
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
                var expected = LastTower(role);
                desired = final.MinBy(e => Vector3.DistanceSquared(e.Position, expected))!.Position;
                budget = final.Min(Remaining) - .3f;
                if (firstTowers[role].Length() < 12f)
                {
                    if (world.Events.Elapsed <= pushAt) desired = Bearing(Angle(expected), 2f);
                    else if (member.IsForcedMoving) continue;
                }
                else if (world.Events.Elapsed < zonesEnd)
                {
                    var bearing = Angle(member.Position);
                    var arc = Signed(Angle(expected), bearing);
                    desired = Bearing(bearing + Math.Clamp(arc, -15f, 15f), 20.3f);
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
            if (prey.Count != 0)
                foreach (var member in orders.Keys.ToArray()) Retire(member);
            prey.Clear(); quadrant.Clear(); firstTowers.Clear();
            return;
        }
        if (prey.SetEquals(visible)) return;
        foreach (var member in orders.Keys.ToArray()) Retire(member);
        firstTowers.Clear();
        prey.Clear(); prey.UnionWith(visible);
        quadrant.Clear();
        foreach (var (role, point) in MeteorGroups(visible)) quadrant.Add(role, point);
    }

    private static int HomePoint(PartyRole role) => role switch
    {
        PartyRole.MainTank or PartyRole.MeleeDpsA => 0,
        PartyRole.ShieldHealer or PartyRole.CasterDps => 1,
        PartyRole.OffTank or PartyRole.MeleeDpsB => 2,
        _ => 3
    };

    internal static Vector3 LineupSpot(PartyRole role, int? point = null)
    {
        var q = point ?? HomePoint(role);
        var across = q % 2 == 0 ? Vector3.UnitX : Vector3.UnitZ;
        return Bearing(q * 90f, 9.5f) + across * (IsSupport(role) ? 1.25f : -1.25f);
    }

    internal static IReadOnlyDictionary<PartyRole, int> MeteorGroups(IReadOnlyCollection<PartyRole> marked)
    {
        var points = new[] { 0, 1, 2, 3 };
        var markedPoints = marked.Select(HomePoint).ToArray();
        if (markedPoints[0] % 2 != markedPoints[1] % 2)
        {
            var moving = markedPoints.Single(p => p % 2 == 1);
            var vacant = (markedPoints.Single(p => p % 2 == 0) + 2) % 4;
            (points[moving], points[vacant]) = (points[vacant], points[moving]);
        }
        return Enum.GetValues<PartyRole>().ToDictionary(r => r, r => points[HomePoint(r)]);
    }

    private string TowerInstruction(PartyRole role)
    {
        if (!quadrant.TryGetValue(role, out var point)) return "观察陨石点名，A、C 或 B、D 对点不换。";
        var group = $"{(point == HomePoint(role) ? "留在" : "整组换到")} {"ABCD"[point]} 点";
        if (!stormsDone) return $"{group}分摊冰圈，{(prey.Contains(role) ? "你有陨石，优先外塔。" : "观察外塔数量。")}";
        if (!firstTowersDone)
        {
            if (!firstTowers.TryGetValue(role, out var tower)) return "等待八座塔出现。";
            if (tower.Length() < 12) return "外塔留给搭档，面向场中先看左内塔，没有就补空塔。";
            var offset = Signed(Angle(tower), point * 90);
            var side = MathF.Abs(offset) < 1 ? "中" : offset < 0 ? "左" : "右";
            return $"面向场外踩{side}塔，{(prey.Contains(role) ? "塔判定后顺时针放陨石。" : "准备防击退。")}";
        }
        if (prey.Contains(role)) return $"贴边顺时针放七颗陨石，读条时开防击退，去对面 {"ABCD"[(point + 2) % 4]} 点正塔。";
        var destination = TakesDiagonal(role) ? $"{point + 1} 号斜塔" : $"{"ABCD"[point]} 点正塔";
        return firstTowers[role].Length() < 12 ? $"场中对准{destination}，冰火圈消失后原地等，让击退送你进塔。" : $"开防击退，沿外圈去{destination}。";
    }

    internal static Dictionary<PartyRole, Vector3> AssignFirstTowers(IReadOnlyDictionary<PartyRole, int> groups,
        IReadOnlySet<PartyRole> marked, IReadOnlyList<Vector3> towers)
    {
        var assigned = new Dictionary<PartyRole, Vector3>();
        var inner = towers.Where(at => at.Length() < 12).ToList();
        var missing = new List<(PartyRole Role, int Quadrant)>();
        for (var q = 0; q < 4; q++)
        {
            var members = groups.Where(p => p.Value == q).Select(p => p.Key)
                .OrderBy(r => marked.Contains(r) ? 0 : IsSupport(r) ? 2 : 1).ToArray();
            var outer = towers.Where(at => at.Length() > 12 && Delta(Angle(at), q * 90) <= 30.5f)
                .OrderBy(at => Delta(Angle(at), q * 90) < 1 ? 0 : Signed(Angle(at), q * 90) < 0 ? 1 : 2).ToArray();
            if (members.Length != 2 || outer.Length is < 1 or > 2) return [];
            assigned[members[0]] = Bearing(Angle(outer[0]), 20);
            if (outer.Length == 2) assigned[members[1]] = Bearing(Angle(outer[1]), 20);
            else missing.Add((members[1], q));
        }
        if (missing.Count != inner.Count) return [];
        foreach (var (role, q) in missing)
        {
            var left = inner.FindIndex(at => Delta(Angle(at), q * 90 + 45) < 1);
            if (left < 0) continue;
            assigned[role] = Bearing(Angle(inner[left]), 4);
            inner.RemoveAt(left);
        }
        foreach (var (role, q) in missing.Where(m => !assigned.ContainsKey(m.Role)))
        {
            var fill = inner.OrderBy(at => Delta(Angle(at), q * 90)).ThenBy(Angle).First();
            assigned[role] = Bearing(Angle(fill), 4);
            inner.Remove(fill);
        }
        return assigned;
    }

    private void BalancePairedOuterTowers()
    {
        var a = prey.First();
        var b = prey.Last();
        if (Delta(Angle(firstTowers[a]), Angle(firstTowers[b])) > 121f) return;
        foreach (var runner in prey)
        {
            var partner = quadrant.Single(p => p.Key != runner && p.Value == quadrant[runner]).Key;
            var opposite = runner == a ? b : a;
            if (firstTowers[partner].Length() < 12f ||
                Delta(Angle(firstTowers[partner]), Angle(firstTowers[opposite])) < 179f ||
                world.Party.Get(runner) is not { } carrier || !CanDrive(carrier) ||
                world.Party.Get(partner) is not { } buddy || !CanDrive(buddy)) continue;
            (firstTowers[runner], firstTowers[partner]) = (firstTowers[partner], firstTowers[runner]);
            return;
        }
    }

    public void Observe(ActionResolved resolved)
    {
        if (!active || world.DamageContext != context || resolved.Caster is not SimEnemy actor) return;
        if (resolved.ExecutionId is { } execution && !resolutions.Add(execution)) return;
        var action = resolved.Action.ActionId;
        if (actor.BNpcBaseId == BNpcBaseId.SerGrinnaux && action == ActionId.FaithUnmoving)
            pushAt = world.Events.Elapsed + resolved.Action.Timing.DamageDelay;
        else if (actor.BNpcBaseId == BNpcBaseId.Helper && action == ActionId.HiemalStormAoe) stormsDone = true;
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

    private bool ShouldResist(PartyRole role) => active &&
        firstTowers.TryGetValue(role, out var tower) && tower.Length() >= 12;

    private void ObserveResistance(SimEnemy[] enemies)
    {
        var caster = enemies.FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.SerGrinnaux && Casting(e, ActionId.FaithUnmoving));
        if (caster is null || Remaining(caster) > 2 || DragonsongFight.Of(world) is { SourceOwnsActions: true }) return;
        if (!ReferenceEquals(caster, resistanceCaster) || resistanceRevision != caster.Casting.Revision)
        {
            ClearResistance();
            resistanceCaster = caster;
            resistanceRevision = caster.Casting.Revision;
        }
        var revision = resistanceRevision;
        foreach (var member in world.Party.ActiveMembers().Where(CanDrive))
        {
            if (member is not ISimPartyMember seat || !ShouldResist(seat.Role) ||
                resistanceLives.TryGetValue(member, out var previous) && previous == member.LifeRevision) continue;
            var life = resistanceLives[member] = member.LifeRevision;
            var expires = world.Events.Elapsed + 3;
            member.RegisterKnockbackImmunity(this, () => active && world.DamageContext == context &&
                member.LifeRevision == life && CanDrive(member) && ShouldResist(seat.Role) &&
                DragonsongFight.Of(world) is not { SourceOwnsActions: true } &&
                caster.IsActive && caster.Casting.Revision == revision && world.Events.Elapsed < expires);
        }
    }

    private void ClearResistance()
    {
        foreach (var member in resistanceLives.Keys) member.UnregisterKnockbackImmunity(this);
        resistanceLives.Clear();
        resistanceCaster = null;
    }

    private Vector3 CometSpot(PartyRole role, float start, int index)
    {
        var other = orbitStart.FirstOrDefault(p => p.Key != role);
        var step = Math.Clamp((Clockwise(other.Value - start) - 20f) / (CometDrops - 1), 15f, 22.5f);
        var lead = Signed(start, quadrant[role] * 90f) < -1f ? 20f : 0f;
        return Bearing(start + lead + index * step, 20);
    }

    private bool TakesDiagonal(PartyRole role) => !prey.Contains(role) &&
        (IsSupport(role) || prey.Any(r => quadrant[r] == quadrant[role]));

    private Vector3 LastTower(PartyRole role) => Bearing(quadrant[role] * 90 +
        (prey.Contains(role) ? 180 : TakesDiagonal(role) ? 45 : 0), OuterTower);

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
