using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

using static AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState;

namespace AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

public sealed class DragonsongP3DiveFromGraceMoguAi : IScenarioAi<DragonsongP3DiveFromGraceState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private sealed class Assignment(SimCharacter member)
    {
        public readonly SimCharacter Member = member;
        public readonly long Life = member.LifeRevision;
        public int Order;
        public JumpKind? Kind;
        public float JumpDue = float.PositiveInfinity;
    }

    private sealed class Tower(SimEnemy actor, int wave, Vector3 position)
    {
        public SimEnemy Actor = actor;
        public long Life = actor.LifeRevision;
        public readonly int Wave = wave;
        public SimEnemy Caster = actor;
        public long CasterLife = actor.LifeRevision;
        public Vector3 Position = position;
        public int Count = 1;
        public long? CastRevision;
        public Guid? Execution;
        public bool Resolved;
        public bool Cancelled;
        public bool RayStarted;
        public bool RayResolved;
    }

    private readonly Dictionary<PartyRole, Assignment> assignments = [];
    private readonly HashSet<PartyRole> jumped = [];
    private readonly List<Tower> towers = [];
    private sealed record ObservedRay(long Life, long Revision, Guid? Execution)
    {
        public bool Resolved;
    }
    private readonly Dictionary<SimEnemy, ObservedRay> observedRays = [];
    private readonly Dictionary<SimCharacter, (long Life, Vector3 Destination)> orders = [];
    private SimWorld world = null!;
    private DamageEventContext context = null!;
    private bool active;
    private int jumpWave;
    private int lastStackWave;
    private int lances;
    private int soulTethers;
    private SimEnemy? openingNidhogg;
    private SimEnemy? wheelCaster;
    private long wheelRevision;
    private long wheelLife;
    private Guid? wheelBarExecution;
    private int wheelStep;
    private (float ImpactAt, float LastSample, float CueRemaining)? wheelImpact;
    private (SimCast? Cast, long Revision) wheelReturnCast;
    private bool firstWheelIn;
    private bool comboReleased;

    public void Run(DragonsongP3DiveFromGraceState state, SimWorld world)
    {
        if (active) End();
        this.world = world;
        world.Teaching.Explain(OrdersAt, DirectionsAt - OrdersAt, "堕天 · 跳跃顺序", "一、二或三号。", role => $"你是 {state.Order[role]} 号，等待方向标记。");
        world.Teaching.Explain(DirectionsAt, TowersAt[2] - DirectionsAt, "堕天 · 方向与踩塔", "原地跳、前跳或后跳。", role => JumpInstruction(state, role));
        context = world.DamageContext;
        active = true;
        assignments.Clear();
        jumped.Clear();
        towers.Clear();
        observedRays.Clear();
        orders.Clear();
        jumpWave = lastStackWave = lances = soulTethers = 0;
        openingNidhogg = null;
        wheelCaster = null;
        wheelRevision = 0;
        wheelReturnCast = default;
        wheelStep = 2;
        wheelImpact = null;
        comboReleased = false;
    }

    public void End()
    {
        foreach (var (member, order) in orders)
            if (member.LifeRevision == order.Life && member.MoveDestination is { } destination && Vector3.Distance(destination, order.Destination) < .01f)
                member.StopMoving();
        orders.Clear();
        active = false;
        assignments.Clear();
        jumped.Clear();
        towers.Clear();
        observedRays.Clear();
        openingNidhogg = null;
        wheelCaster = null;
        wheelImpact = null;
    }

    internal void ObserveOpening(SimEnemy boss)
    {
        if (active && world.DamageContext == context) openingNidhogg = boss;
    }

    public void Tick(DragonsongP3DiveFromGraceState state, SimWorld world, float delta)
    {
        if (!active || !ReferenceEquals(this.world, world)) return;
        if (world.DamageContext != context) { End(); return; }
        foreach (var (member, order) in orders.ToArray())
        {
            if (member.IsAlive() && member.LifeRevision == order.Life && world.Party.IsBotDriven(member) && member is not SimPartyNpc { NavigationEnabled: false }) continue;
            if (member.LifeRevision == order.Life && member.MoveDestination is { } destination && Vector3.Distance(destination, order.Destination) < .01f) member.StopMoving();
            orders.Remove(member);
        }
        ObserveAssignments();
        var enemies = world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.IsAlive()).ToArray();
        ObserveWheel(enemies);
        ObserveTowers(enemies);
        var rays = enemies.Where(ActiveRay).ToArray();
        var links = world.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == TetherId.HolyShieldBash).ToArray();
        var tankLinks = links.Where(t => t.B is ISimPartyMember { Role: PartyRole.MainTank or PartyRole.OffTank }).ToArray();
        var busterCenters = tankLinks.Select(t => Flat(t.B!.Position)).Concat(links.Select(t =>
            t.A is SimEnemy { BNpcBaseId: BNpcBaseId.NidhoggDrake } drake ? Flat(drake.Position) : new Vector3(0, 0, -2))).Distinct().ToArray();
        var lance = enemies.FirstOrDefault(e => Casting(e, ActionId.DrachenlanceAoe))
            ?? enemies.FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.Nidhogg && Casting(e, ActionId.Drachenlance));
        var sourceParty = DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
        var boss = enemies.FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
        var held = boss is { Targetable: true } ? DragonsongFight.Of(world)?.Holder(boss) : null;
        var first = held is ISimPartyMember holder && held.IsAlive() && ReferenceEquals(world.Party.Get(holder.Role), held)
            ? holder.Role : PartyRole.MainTank;
        // The opening and post-tether swings point north in all three clears.
        // The third Geirskogul baits leave a clear lane east for the two swings
        // before Drachenlance. Only react after the drakes actually aim.
        // A boss without visible jump numbers can also be between mechanics.
        // Only the opener's actual Final Chorus starts this formation.
        if (wheelCaster != null || jumpWave != 0 || assignments.Values.Any(a => a.Order != 0))
            openingNidhogg = null;
        var open = boss != null && ReferenceEquals(boss, openingNidhogg);
        var thirdRays = boss != null && lances == 0 && towers.Any(t => t.Wave == 3 && (t.RayStarted || t.RayResolved));
        var burn = boss != null && soulTethers >= 2 && rays.Length == 0 && links.Length == 0;
        var rear = (open || burn) && world.Party.Get(first) is { } tank && !world.Party.IsBotDriven(tank)
            ? NidhoggRearPosition(boss!.Position, boss.Placement().Face(tank.Position).Rotation)
            : Bearing(180, 4f);
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive() || member is SimPartyNpc { NavigationEnabled: false }) continue;
            var driven = world.Party.IsBotDriven(member);
            if (!driven && !(member is SimPlayer && world.Teaching.Enabled)) continue;
            var desired = Destination(role, member, rays, links, out var facing, out var regroup);
            if (open || burn)
                desired = role == first ? Bearing(0, open ? 6.5f : 4f) : rear;
            else if (thirdRays)
                // The two pre-lance swings use the tank's live heading. Keep every
                // other seat behind the boss while the tank opens the east lane.
                desired = role == first ? Bearing(90, 5f) : Bearing(180, 4f);
            var budget = float.PositiveInfinity;
            if (assignments.GetValueOrDefault(role) is { Order: > 0 } assignment && assignment.Order > jumpWave)
                budget = assignment.JumpDue - world.Events.Elapsed - .3f;
            foreach (var tower in towers.Where(t => !t.Cancelled && !t.Resolved && Soaks(role, t) && t.Caster.Proxy is { IsCasting: true }))
                budget = MathF.Min(budget, Remaining(tower.Caster) - .3f);
            foreach (var ray in rays) budget = MathF.Min(budget, Remaining(ray) - .3f);
            if (role is PartyRole.MainTank or PartyRole.OffTank)
            {
                var assigned = TankLine(role, member, links);
                if (assigned != null && !ReferenceEquals(assigned.B, member)) budget = 0;
            }
            if (lance is not null)
            {
                desired = lance.Position - Forward(lance.Casting.Rotation) * 4f;
                facing = null;
                budget = MathF.Min(budget, Remaining(lance) - .3f);
            }
            desired = links.Length > 0 ? AvoidTetherRays(member, desired, rays) : AvoidRays(member, desired, rays);
            if (role is not (PartyRole.MainTank or PartyRole.OffTank))
            {
                desired = AvoidTankBusters(member, desired, rays, tankLinks, busterCenters, out var escape);
                if (escape) budget = 0;
                if (links.FirstOrDefault(t => ReferenceEquals(t.B, member))?.A is { } anchor)
                {
                    var from = Flat(anchor.Position);
                    var current = Flat(member.Position);
                    if (Vector3.DistanceSquared(current, from) < 6.25f || DistanceFromSegmentSquared(from, current, desired) < 2.25f)
                    {
                        var exits = new[] { 3.5f, 6.5f, 9f }.SelectMany(radius => Enumerable.Range(0, 72).Select(i => from + Bearing(i * 5, radius)))
                            .Where(at => at.LengthSquared() <= 361 && rays.All(ray => !OnRay(at, ray)) &&
                                busterCenters.All(center => Vector3.DistanceSquared(at, center) >= 36) &&
                                (Vector3.DistanceSquared(current, from) < 2.25f || DistanceFromSegmentSquared(from, current, at) >= 2.25f)).ToArray();
                        if (exits.Length > 0)
                        {
                            desired = exits.MinBy(at => Vector3.DistanceSquared(at, current));
                            budget = 0;
                        }
                    }
                }
            }
            if (member is SimPlayer) world.Teaching.Point(role, desired);
            if (!driven) continue;
            var caster = sourceParty && member is SimPartyNpc npc &&
                (world.Party.SwapJobSeat(role) is PartyRole.CasterDps or PartyRole.RegenHealer or PartyRole.ShieldHealer || npc.ClassJob == 34);
            var castDeadline = float.PositiveInfinity;
            if (caster && rays.Length == 0 && links.Length == 0 && lance == null && wheelStep == 2 && facing == null && !HoldingJumpFacing(member))
                foreach (var tower in towers.Where(t => !t.Cancelled && !t.Resolved && t.Caster.Proxy is { IsCasting: true } &&
                    t.CastRevision == t.Caster.Casting.Revision && Vector3.DistanceSquared(t.Position, desired) <= 9f))
                    castDeadline = MathF.Min(castDeadline, Remaining(tower.Caster) - .3f);
            // A visible Lance gives the same travel deadline as a tower cast. An assigned
            // directional jump also has a visible countdown; arrive before its facing lock.
            if (caster && rays.Length == 0 && links.Length == 0 && wheelStep == 2 && !HoldingJumpFacing(member))
            {
                if (lance != null)
                    castDeadline = MathF.Min(castDeadline, Remaining(lance) - .3f);
                else if (assignments.TryGetValue(role, out var jumping) && jumping.Order > jumpWave &&
                         (facing != null || jumping.Kind == JumpKind.High) &&
                         !towers.Any(t => !t.Cancelled && !t.Resolved && t.Caster.Proxy is { IsCasting: true }))
                    castDeadline = MathF.Min(castDeadline, jumping.JumpDue - world.Events.Elapsed - 1f);
            }
            var distance = Vector3.Distance(Flat(member.Position), desired);
            if (sourceParty && regroup && wheelStep == 2 && member.MoveDestination is null && member.Casting.IsCasting &&
                wheelReturnCast == (member.Casting, member.Casting.Revision) && rays.Length == 0 && links.Length == 0 && lance == null &&
                !towers.Any(t => !t.Cancelled && !t.Resolved && t.Caster.Proxy is { IsCasting: true }))
            {
                var stationary = member.Casting.Total * (1f - member.Casting.Progress) - .5f;
                if (stationary > 0 && stationary + distance / AiManager.RunSpeed + .3f < budget) continue;
            }
            if (distance > .15f && (member.MoveDestination is not { } previous || Vector3.Distance(previous, desired) > .1f))
            {
                var sprint = budget < distance / 6.5f;
                var speed = AiManager.TravelSpeed(world, member, distance, sprint);
                member.MoveTo(desired, speed, facing);
                orders[member] = (member.LifeRevision, desired);
            }
            else if (distance <= .15f && facing is { } rotation) member.TurnTo(rotation);
            if (caster && orders.TryGetValue(member, out var order) && order.Life == member.LifeRevision &&
                member.MoveDestination is { } movingTo && Vector3.DistanceSquared(movingTo, order.Destination) < .01f)
            {
                member.CastMovePauseRemaining = 0;
                member.CastMoveDeadline = null;
                var remaining = MathF.Min(castDeadline, budget);
                if (float.IsFinite(castDeadline) && remaining > 0 && distance > .15f && Vector3.DistanceSquared(movingTo, desired) < .01f)
                {
                    member.CastMoveDeadline = world.Events.Elapsed + remaining;
                    member.CastMoveSpeed = AiManager.RunSpeed;
                    if (member.Casting.IsCasting)
                        member.TryPauseNavigationForCast(world.Events.Elapsed, member.Casting.Total * (1 - member.Casting.Progress));
                }
            }
        }
    }

    internal bool HoldingThroughThirdRay(SimCharacter member)
    {
        if (!active || world.DamageContext != context || member.MoveDestination != null ||
            !ReferenceEquals(world.Party.GetByJobSeat(PartyRole.CasterDps), member) || !member.IsAlive() ||
            Vector3.DistanceSquared(Flat(member.Position), Bearing(0, 6.5f)) > .0225f) return false;
        var rays = world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.IsAlive() && ActiveRay(e));
        var visible = false;
        foreach (var ray in rays)
        {
            if (OnRay(Flat(member.Position), ray)) return false;
            visible = true;
        }
        return visible;
    }

    private static string JumpInstruction(DragonsongP3DiveFromGraceState state, PartyRole role)
    {
        var jump = state.Kind[role] switch { JumpKind.Forward => "前跳，面朝西", JumpKind.Backward => "后跳，面朝西", _ => "原地跳" };
        if (state.Order[role] == 2)
        {
            var left = state.SecondLeft(role);
            return $"二{(left ? "左" : "右")}，A 分摊后去{(left ? "西北" : "东北")}{jump}。回 A 分摊，再踩第三轮 {(left ? "D" : "B")} 塔并向外引枪。";
        }
        var letter = state.Letter(role) switch { 90 => "B", 180 => "C", _ => "D" };
        if (state.Order[role] == 3)
            return $"三{letter}，A 分摊后踩第一轮 {letter} 塔并向外引枪。第三轮站 {letter} {jump}，分摊结束再回人群。";
        var next = letter == "C" ? "第二次 A 分摊后踩第三轮 C 塔并向外引枪" :
            $"踩第二轮{(letter == "B" ? "东北" : "西北")}塔并向外引枪，再回 A 分摊";
        return $"一{letter}，站 {letter} {jump}，分摊结束再回人群。{next}。";
    }

    internal void RefreshJumpFacing(int order)
    {
        if (!active || world.DamageContext != context) return;
        var sourceParty = DragonsongFight.Of(world) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true };
        // Restore the observed group before any drake samples its target rotation.
        foreach (var (role, assignment) in assignments)
            if (assignment.Order == order && world.Party.Get(role) is { } member &&
                (sourceParty || order == 2 && comboReleased && member.HasTravelToDestination) &&
                member.IsAlive() && world.Party.IsBotDriven(member) && DragonsongHelpers.CanRefreshFacing(member) && HoldingJumpFacing(member))
                member.TurnTo(MoguJumpPositions.Facing);
    }

    internal bool HoldingJumpFacing(SimCharacter member, float castSeconds = 0)
    {
        if (!active || world.DamageContext != context || member is not ISimPartyMember seat ||
            !assignments.TryGetValue(seat.Role, out var assignment) || assignment.Member != member ||
            assignment.Life != member.LifeRevision || assignment.Order <= jumpWave ||
            assignment.Kind is not (JumpKind.Forward or JumpKind.Backward)) return false;
        return assignment.JumpDue - world.Events.Elapsed <= 1f + Math.Max(0, castSeconds);
    }

    private void ObserveAssignments()
    {
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive()) { assignments.Remove(role); continue; }
            if (!assignments.TryGetValue(role, out var assignment) || !ReferenceEquals(assignment.Member, member) || assignment.Life != member.LifeRevision)
                assignments[role] = assignment = new(member);
            for (var order = 1; order <= 3; order++)
                if (member.FindStatus((ushort)(StatusId.FirstInLine + order - 1)) is { Hidden: false } number)
                {
                    assignment.Order = order;
                }
            for (var kind = 0; kind < 3; kind++)
                if (member.FindStatus((ushort)(StatusId.HighJumpTarget + kind)) is { Hidden: false } direction)
                {
                    assignment.Kind = (JumpKind)kind;
                    assignment.JumpDue = world.Events.Elapsed + direction.RemainingTime;
                }
        }
    }

    private void ObserveWheel(SimEnemy[] enemies)
    {
        var caster = enemies.FirstOrDefault(e => e.BNpcBaseId == BNpcBaseId.Nidhogg &&
            (Casting(e, ActionId.GnashAndLash) || Casting(e, ActionId.LashAndGnash)));
        if (caster is not null)
        {
            if (!ReferenceEquals(wheelCaster, caster) || wheelRevision != caster.Casting.Revision || wheelLife != caster.LifeRevision)
            {
                wheelCaster = caster;
                wheelRevision = caster.Casting.Revision;
                wheelLife = caster.LifeRevision;
                wheelBarExecution = caster.Casting.ActionExecutionId;
                wheelReturnCast = default;
                wheelStep = 0;
                wheelImpact = null;
                firstWheelIn = caster.Proxy!.CastActionId == ActionId.LashAndGnash;
                comboReleased = false;
            }
        }
        else if (wheelCaster is not null && (!wheelCaster.IsAlive() || wheelCaster.LifeRevision != wheelLife ||
            wheelCaster.Casting.Revision != wheelRevision))
        {
            wheelStep = 2;
            wheelCaster = null;
            wheelImpact = null;
        }
        if (wheelImpact is { } pending)
        {
            var now = world.Events.Elapsed;
            var rate = Plugin.Game is { } game && ReferenceEquals(game.World, world) ? game.ClockRate : 1f;
            var left = pending.CueRemaining - (rate > 0 ? MathF.Max(0, now - pending.LastSample) / rate : 0);
            wheelImpact = now >= pending.ImpactAt && left <= 0 ? null : (pending.ImpactAt, now, left);
        }
    }

    internal void ObserveCombo(ActionReleased released)
    {
        if (!active || world.DamageContext != context || released.Sequence == 0 ||
            wheelCaster is not { } actor || !ReferenceEquals(actor, released.Caster) || !actor.IsAlive() ||
            actor.LifeRevision != wheelLife || actor.Casting.Revision != wheelRevision) return;
        var id = released.Action.ActionId;
        if (id is ActionId.GnashAndLash or ActionId.LashAndGnash)
        {
            if (released.ExecutionId == wheelBarExecution && (id == ActionId.LashAndGnash) == firstWheelIn)
                comboReleased = true;
            return;
        }
        if (!comboReleased || wheelStep >= 2 || actor.Casting.ActionExecutionId != released.ExecutionId) return;
        if (id == ActionId.EyeOfTheTyrant)
        {
            if (wheelStep == 0) lastStackWave = jumpWave;
            return;
        }
        if (id is not (ActionId.GnashingWheel or ActionId.LashingWheel) ||
            (id == ActionId.LashingWheel) != (wheelStep == 0 ? firstWheelIn : !firstWheelIn)) return;
        if (wheelStep == 0) lastStackWave = jumpWave;
        if (wheelStep == 1 && world.Party.GetByJobSeat(PartyRole.CasterDps) is SimPartyNpc { ClassJob: 25, Casting.IsCasting: true } mage)
            wheelReturnCast = (mage.Casting, mage.Casting.Revision);
        var cue = (id == ActionId.GnashingWheel ? 19f : 21f) / 30f;
        wheelImpact = (released.WorldTime + released.Action.Timing.DamageDelay, released.WorldTime, cue);
        wheelStep++;
    }

    // Native bars run in real time. A visible ray remains dangerous until its own
    // snapshot or cancellation, even when the practice clock runs at another speed.
    private bool ActiveRay(SimEnemy actor)
    {
        if (actor.BNpcBaseId != BNpcBaseId.NidhoggDrake || actor.Proxy is not { Exists: true }) return false;
        if (observedRays.TryGetValue(actor, out var ray) && ray.Life == actor.LifeRevision && ray.Revision == actor.Casting.Revision)
            return !ray.Resolved && ray.Execution == actor.Casting.ActionExecutionId;
        return Casting(actor, ActionId.Geirskogul);
    }

    private void ObserveTowers(SimEnemy[] enemies)
    {
        foreach (var drake in enemies.Where(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake && MathF.Abs(e.Position.Y) < 100f))
            if (towers.LastOrDefault(t => t.Wave == 4 && !t.Cancelled && Vector3.DistanceSquared(t.Position, Flat(drake.Position)) < 4f) is { } landed &&
                !ReferenceEquals(landed.Actor, drake))
            {
                landed.Actor = drake;
                landed.Life = drake.LifeRevision;
            }
        foreach (var actor in enemies.Where(e => e.BNpcBaseId is BNpcBaseId.NidhoggDrake or BNpcBaseId.Helper))
        {
            if (actor.Proxy is not { IsCasting: true } bar) continue;
            var id = bar.CastActionId;
            if (actor.BNpcBaseId == BNpcBaseId.NidhoggDrake && id == ActionId.Geirskogul)
            {
                if (observedRays.TryGetValue(actor, out var ray) && ray.Life == actor.LifeRevision && ray.Revision == actor.Casting.Revision) continue;
                observedRays[actor] = new(actor.LifeRevision, actor.Casting.Revision, actor.Casting.ActionExecutionId);
                if (towers.LastOrDefault(t => ReferenceEquals(t.Actor, actor) && !t.Cancelled) is { } bait) bait.RayStarted = true;
                continue;
            }
            if (id != ActionId.DarkdragonDive && (id < ActionId.DarkdragonDiveForOne || id > ActionId.DarkdragonDiveForFour)) continue;
            // Attach the execution only once. A lingering bar cannot announce a second
            // tower or transfer the old one to a later instant action on this helper.
            if (towers.Any(t => ReferenceEquals(t.Caster, actor) && t.CasterLife == actor.LifeRevision &&
                t.CastRevision == actor.Casting.Revision)) continue;
            var at = Flat(actor.Position);
            var tower = id == ActionId.DarkdragonDive
                ? towers.LastOrDefault(t => t.Wave < 4 && !t.Resolved && !t.Cancelled &&
                    t.CastRevision is null && Vector3.DistanceSquared(t.Position, at) < 4f)
                : null;
            if (tower is null)
            {
                tower = new(actor, id == ActionId.DarkdragonDive ? jumpWave : 4, at);
                towers.Add(tower);
            }
            tower.Caster = actor;
            tower.CasterLife = actor.LifeRevision;
            tower.Position = at;
            tower.Count = id == ActionId.DarkdragonDive ? 1 : (int)(id - ActionId.DarkdragonDiveForOne + 1);
            tower.CastRevision = actor.Casting.Revision;
            tower.Execution = actor.Casting.ActionExecutionId;
        }
        foreach (var tower in towers.Where(t => !t.Cancelled))
        {
            if (!tower.Actor.IsActive || !tower.Actor.IsAlive() || tower.Actor.LifeRevision != tower.Life ||
                !tower.Caster.IsActive || !tower.Caster.IsAlive() || tower.Caster.LifeRevision != tower.CasterLife) tower.Cancelled = true;
            else if (!tower.Resolved && tower.CastRevision is { } revision &&
                (tower.Caster.Casting.Revision != revision || tower.Caster.Casting.ActionExecutionId != tower.Execution ||
                 tower.Caster.Proxy is not { Exists: true })) tower.Cancelled = true;
            if (tower.RayStarted && !tower.RayResolved && !ActiveRay(tower.Actor)) tower.RayStarted = false;
        }
    }

    public void Observe(ActionResolved resolved)
    {
        if (!active || world.DamageContext != context || resolved.Caster is not SimEnemy actor) return;
        var id = resolved.Action.ActionId;
        if (actor.BNpcBaseId == BNpcBaseId.NidhoggDrake && id is ActionId.DarkHighJump or ActionId.DarkSpineshatterDive or ActionId.DarkElusiveJump)
        {
            var jumper = resolved.Hits.Where(m => m is ISimPartyMember seat && assignments.TryGetValue(seat.Role, out var a) && a.Order > 0 && !jumped.Contains(seat.Role))
                .MinBy(m => Vector3.DistanceSquared(m.Position, resolved.Origin.Position));
            if (jumper is not ISimPartyMember member) return;
            var wave = assignments[member.Role].Order;
            jumped.Add(member.Role);
            jumpWave = Math.Max(jumpWave, wave);
            var offset = id == ActionId.DarkHighJump ? 0f : id == ActionId.DarkSpineshatterDive ? 14f : -14f;
            towers.Add(new(actor, wave, Flat(resolved.Origin.Position) + Forward(resolved.Origin.Rotation) * offset));
        }
        else if (actor.BNpcBaseId == BNpcBaseId.NidhoggDrake && id == ActionId.Geirskogul)
        {
            if (!observedRays.TryGetValue(actor, out var ray) || ray.Life != actor.LifeRevision ||
                ray.Revision != actor.Casting.Revision || ray.Execution != actor.Casting.ActionExecutionId ||
                ray.Execution != resolved.ExecutionId || ray.Resolved) return;
            ray.Resolved = true;
            if (towers.LastOrDefault(t => ReferenceEquals(t.Actor, actor) && !t.Cancelled) is { } tower) tower.RayResolved = true;
        }
        else if (actor.BNpcBaseId is BNpcBaseId.NidhoggDrake or BNpcBaseId.Helper &&
            (id == ActionId.DarkdragonDive || id >= ActionId.DarkdragonDiveForOne && id <= ActionId.DarkdragonDiveForFour))
        {
            var tower = towers.LastOrDefault(t => !t.Cancelled && !t.Resolved && ReferenceEquals(t.Caster, actor) &&
                t.CasterLife == actor.LifeRevision && t.CastRevision == actor.Casting.Revision &&
                t.Execution == actor.Casting.ActionExecutionId && t.Execution == resolved.ExecutionId);
            if (tower != null) tower.Resolved = true;
        }
        else if (id == ActionId.DrachenlanceAoe) lances++;
        else if (id == ActionId.SoulTether && actor.BNpcBaseId is BNpcBaseId.Nidhogg or BNpcBaseId.NidhoggDrake) soulTethers++;
    }

    private Vector3 Destination(PartyRole role, SimCharacter member, SimEnemy[] rays, SimTether[] links, out float? facing, out bool regroup)
    {
        regroup = false;
        facing = null;
        var counted = towers.Where(t => t.Wave == 4 && !t.Cancelled).ToArray();
        if (counted.Length > 0)
        {
            if (counted.Any(t => !t.Resolved))
            {
                var home = Home(role);
                var tower = counted.MinBy(t => Vector3.Distance(t.Position, Bearing(45 + home * 90, 11.31f)))!;
                if (counted.Length == 4 && IsMelee(role) && tower.Count == 1)
                {
                    var byQuadrant = Enumerable.Range(0, 4).Select(i => counted.MinBy(t => Vector3.Distance(t.Position, Bearing(45 + i * 90, 11.31f)))!).ToArray();
                    var capacity = byQuadrant.Select(t => Math.Max(0, t.Count - 2)).ToArray();
                    foreach (var from in Enumerable.Range(0, 4).Where(i => byQuadrant[i].Count == 1))
                    {
                        var to = new[] { (from + 1) % 4, (from + 3) % 4, (from + 2) % 4 }.FirstOrDefault(i => capacity[i] > 0, -1);
                        if (to < 0) break;
                        capacity[to]--;
                        if (from == home) { tower = byQuadrant[to]; break; }
                    }
                }
                var inner = role is PartyRole.MainTank or PartyRole.OffTank || IsMelee(role) &&
                    DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
                return Radial(tower.Position, inner ? 8.5f : 13f);
            }
            if (soulTethers >= 2) return Bearing(0, 4);
            if (role is not (PartyRole.MainTank or PartyRole.OffTank) &&
                links.Any(t => ReferenceEquals(t.B, member)))
                return Flat(member.Position);
            if (TankTether(role, member, rays, links) is { } tether) return tether;
            if (IsMelee(role)) return Bearing(90, DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } ? 6.25f : 8.5f);
            var bait = counted.FirstOrDefault(t => Home(role) == Quadrant(t.Position));
            if (bait is not null && (bait.RayResolved || HasTether(bait.Actor, links))) return Flat(member.Position);
            if (bait is not null && !bait.RayResolved && !bait.RayStarted && !HasTether(bait.Actor, links)) return Radial(bait.Position, 13f);
            if (bait is not null && bait.RayStarted && !bait.RayResolved) return Sidestep(bait.Position, 13f);
            return Bearing(90, 8.5f);
        }
        var assignment = assignments.GetValueOrDefault(role);
        if (assignment is { Order: 1 or 3 } && jumped.Contains(role) && lastStackWave < assignment.Order)
            return Bearing(Letter(role), assignment.Order == 1 ? 7.5f : 7.3f);
        var ownTower = towers.LastOrDefault(t => t.Wave < 4 && !t.Cancelled && !t.RayResolved && Soaks(role, t));
        if (ownTower is not null && (ownTower.Wave == 2 || lastStackWave >= ownTower.Wave))
        {
            if (!ownTower.Resolved) return WheelSafe(Radial(ownTower.Position, 7.5f));
            if (!ownTower.RayStarted) return WheelSafe(Radial(ownTower.Position, ownTower.Wave == 2 ? 15 : 11));
            if (ownTower.Wave != 2) return WheelSafe(Sidestep(ownTower.Position, 11));
        }
        if (assignment is { Order: > 0, Kind: not null } && assignment.Order > jumpWave)
        {
            var untilJump = assignment.JumpDue - world.Events.Elapsed;
            var prepare = assignment.Order == 1 ? 10f : assignment.Order == 2 ? 3.4f : 8.5f;
            if (untilJump < prepare)
            {
                if (assignment.Kind != JumpKind.High) facing = MoguJumpPositions.Facing;
                return assignment.Order == 2 ? WheelSafe(Bearing(SecondLeft(role) ? 326 : 38.6f, 11.8f)) : Bearing(Letter(role), assignment.Order == 3 ? 7.3f : 7.5f);
            }
            if (jumpWave == 0 && assignment.Order is 2 or 3 && !comboReleased &&
                assignments.Values.Any(a => a.Order == 1 && a.Kind != null && a.JumpDue - world.Events.Elapsed > 4.5f))
            {
                if (assignment.Order == 2) return new Vector3(SecondLeft(role) ? -6.5f : 6.5f, 0, -5.8f);
                return new Vector3(Letter(role) switch { 270 => -2.2f, 90 => 2.2f, _ => 0 }, 0, -6.5f);
            }
        }
        regroup = true;
        return WheelSafe(Bearing(0, lances > 0 ? 4 : 6.5f));
    }

    private bool Soaks(PartyRole role, Tower tower)
    {
        if (!assignments.TryGetValue(role, out var a) || a.Kind is null) return false;
        var target = tower.Wave switch
        {
            1 when a.Order == 3 => Bearing(Letter(role), 7),
            2 when a.Order == 1 && Letter(role) != 180 => Bearing(Letter(role) == 90 ? 38.6f : 326, 12),
            3 when a.Order == 1 && Letter(role) == 180 => Bearing(180, 7),
            3 when a.Order == 2 => Bearing(SecondLeft(role) ? 270 : 90, 7),
            _ => (Vector3?)null,
        };
        if (target is null) return false;
        return ReferenceEquals(tower, towers.Where(t => t.Wave == tower.Wave && !t.Cancelled).MinBy(t => Vector3.Distance(t.Position, target.Value)));
    }

    private float Letter(PartyRole role)
    {
        var assignment = assignments[role];
        var group = assignments.Where(a => a.Value.Order == assignment.Order).OrderBy(a => a.Key).ToArray();
        return MoguJumpPositions.Letter(assignment.Kind, group.Any(a => a.Value.Kind is JumpKind.Forward or JumpKind.Backward),
            Array.FindIndex(group, a => a.Key == role));
    }

    private bool SecondLeft(PartyRole role)
    {
        return MoguJumpPositions.SecondLeft(assignments[role].Kind, !assignments.Any(a => a.Value.Order == 2 && a.Key < role));
    }

    private Vector3 WheelSafe(Vector3 desired)
    {
        var step = wheelImpact.HasValue ? wheelStep - 1 : wheelStep;
        if (step >= 2 || !comboReleased) return desired;
        var inside = step == 0 ? firstWheelIn : !firstWheelIn;
        var radius = new Vector2(desired.X, desired.Z).Length();
        if (inside && radius > 7.5f) return Radial(desired, 7.5f);
        if (!inside && radius < 9.5f) return Radial(desired, 9.6f);
        return desired;
    }

    private Vector3 AvoidRays(SimCharacter member, Vector3 desired, SimEnemy[] rays)
    {
        if (rays.Length == 0 || rays.All(ray => !OnRay(desired, ray))) return desired;
        var radius = MathF.Max(6.5f, new Vector2(desired.X, desired.Z).Length());
        var candidates = Enumerable.Range(0, 72).Select(i => WheelSafe(Bearing(i * 5, radius)))
            .Where(p => rays.All(ray => !OnRay(p, ray))).ToArray();
        return candidates.Length == 0 ? Flat(member.Position) : candidates.MinBy(p => Vector3.DistanceSquared(p, desired) + .15f * Vector3.DistanceSquared(p, Flat(member.Position)));
    }

    private Vector3 AvoidTetherRays(SimCharacter member, Vector3 desired, SimEnemy[] rays)
    {
        if (rays.Length == 0) return desired;
        var current = Flat(member.Position);
        var escaping = rays.Any(ray => OnRay(current, ray));
        if (!escaping)
            return Enumerable.Range(0, 17).All(i => rays.All(ray => !OnRay(Vector3.Lerp(current, desired, i / 16f), ray))) ? desired : current;
        var radius = MathF.Max(6.5f, new Vector2(desired.X, desired.Z).Length());
        var projected = rays.SelectMany(ray =>
        {
            var forward = Forward(ray.Casting.Rotation);
            var normal = new Vector3(forward.Z, 0, -forward.X);
            var side = Vector3.Dot(current - Flat(ray.Position), normal);
            return new[] { current + normal * (5 - side), current + normal * (-5 - side) };
        });
        var candidates = new[] { radius, 6.5f, 13f, 18f }.Distinct()
            .SelectMany(r => Enumerable.Range(0, 72).Select(i => WheelSafe(Bearing(i * 5, r)))).Concat(projected)
            .Where(p => rays.All(ray => !OnRay(p, ray))).ToArray();
        return candidates.Length == 0 ? current : candidates.MinBy(p => Vector3.DistanceSquared(p, current) + .01f * Vector3.DistanceSquared(p, desired));
    }

    private static bool OnRay(Vector3 position, SimEnemy ray)
    {
        var forward = Forward(ray.Casting.Rotation);
        var relative = position - Flat(ray.Position);
        var along = Vector3.Dot(relative, forward);
        return along >= -.5f && along <= 63 && MathF.Abs(relative.X * forward.Z - relative.Z * forward.X) <= 4.6f;
    }

    private Vector3 AvoidTankBusters(SimCharacter member, Vector3 desired, SimEnemy[] rays, SimTether[] links, Vector3[] centers, out bool escape)
    {
        var current = Flat(member.Position);
        escape = centers.Any(center => Vector3.DistanceSquared(current, center) < 36);
        if (centers.Length == 0) return desired;
        bool Clear(Vector3 at) => centers.All(center => Vector3.DistanceSquared(at, center) >= 36);
        bool PathClear(Vector3 at) => centers.All(center => Vector3.DistanceSquared(current, center) < 36 ||
            DistanceFromSegmentSquared(center, current, at) >= 36) && links.All(t =>
                t.A == null || DistanceFromSegmentSquared(current, Flat(t.B!.Position), Flat(t.A.Position)) >= 1.44f ||
                Vector3.Dot(at - current, Flat(t.A.Position) - Flat(t.B!.Position)) <= 0);
        if (!escape && Clear(desired) && PathClear(desired)) return desired;
        if (!escape && rays.All(ray => !OnRay(current, ray))) return current;
        var circleExits = centers.SelectMany(center => Enumerable.Range(0, 36).Select(i => center + Bearing(i * 10, 6.2f)));
        var candidates = new[] { 8.5f, 13f, 18f }.SelectMany(radius => Enumerable.Range(0, 72).Select(i => Bearing(i * 5, radius))).Concat(circleExits)
            .Where(at => at.LengthSquared() <= 361 && Clear(at) && PathClear(at) && rays.All(ray => !OnRay(at, ray))).ToArray();
        return candidates.Length == 0 ? current : candidates.MinBy(at => Vector3.DistanceSquared(at, current) + .1f * Vector3.DistanceSquared(at, desired));
    }

    private static float DistanceFromSegmentSquared(Vector3 point, Vector3 from, Vector3 to)
    {
        var direction = to - from;
        var lengthSquared = direction.LengthSquared();
        return lengthSquared < .001f ? Vector3.DistanceSquared(point, from) :
            Vector3.DistanceSquared(point, from + direction * Math.Clamp(Vector3.Dot(point - from, direction) / lengthSquared, 0, 1));
    }

    private static SimTether? TankLine(PartyRole role, SimCharacter member, SimTether[] live)
    {
        var held = live.FirstOrDefault(t => ReferenceEquals(t.B, member));
        if (held != null) return held;
        var preferred = role == PartyRole.MainTank ? BNpcBaseId.Nidhogg : BNpcBaseId.NidhoggDrake;
        return live.Where(t => t.B is ISimPartyMember { Role: not (PartyRole.MainTank or PartyRole.OffTank) })
            .OrderByDescending(t => t.A is SimEnemy enemy && enemy.BNpcBaseId == preferred).FirstOrDefault();
    }

    private Vector3? TankTether(PartyRole role, SimCharacter member, SimEnemy[] rays, SimTether[] live)
    {
        if (role is not (PartyRole.MainTank or PartyRole.OffTank)) return null;
        var chase = TankLine(role, member, live);
        if (chase?.A is not SimEnemy source || chase.B is not { } target) return null;
        var drake = source.BNpcBaseId == BNpcBaseId.NidhoggDrake;
        if (ReferenceEquals(target, member))
            return drake ? Flat(source.Position) : new Vector3(0, 0, -2);
        var from = Flat(source.Position);
        var toward = Flat(target.Position) - from;
        var length = toward.Length();
        if (length < .5f) return null;
        var position = Flat(member.Position);
        var clearance = MathF.Min(.35f, .5f / length);
        var projection = Math.Clamp(Vector3.Dot(position - from, toward) / toward.LengthSquared(), clearance, 1 - clearance);
        var candidates = Enumerable.Range(1, 19).Select(i => i / 20f).Where(f => f >= clearance && f <= 1 - clearance).Select(f => from + toward * f)
            .Append(from + toward * projection).Where(p => rays.All(ray => !OnRay(p, ray)) &&
                live.Where(t => !ReferenceEquals(t, chase) && !ReferenceEquals(t.B, member) && t.A != null && t.B != null)
                    .All(t => DistanceFromSegmentSquared(p, Flat(t.A!.Position), Flat(t.B!.Position)) > 1.44f)).ToArray();
        return candidates.Length == 0 ? null : candidates.MinBy(p =>
            Vector3.DistanceSquared(p, drake ? from : position));
    }

    private static bool HasTether(SimEnemy actor, SimTether[] links) => links.Any(t => ReferenceEquals(t.A, actor));
    private static bool Casting(SimEnemy actor, uint id) => actor.Proxy is { Exists: true, IsCasting: true } bar && bar.CastActionId == id;
    private static float Remaining(SimEnemy actor) => MathF.Max(0, actor.Proxy!.TotalCastTime - actor.Proxy.CurrentCastTime);
    private static int Home(PartyRole role) => role switch
    {
        PartyRole.OffTank or PartyRole.CasterDps => 0,
        PartyRole.MeleeDpsB or PartyRole.ShieldHealer => 1,
        PartyRole.MeleeDpsA or PartyRole.RegenHealer => 2,
        _ => 3,
    };
    private static bool IsMelee(PartyRole role) => role is PartyRole.MainTank or PartyRole.OffTank or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
    private static int Quadrant(Vector3 position) => position.X >= 0 ? position.Z < 0 ? 0 : 1 : position.Z >= 0 ? 2 : 3;
    // At four yalms both melee stay within striking distance and outside the tank's front.
    internal static Vector3 NidhoggRearPosition(Vector3 center, float rotation) => Flat(center) - Forward(rotation) * 4f;
    private static Vector3 Forward(float rotation) => new(MathF.Sin(rotation), 0, MathF.Cos(rotation));
    private static Vector3 Flat(Vector3 position) => new(position.X, 0, position.Z);
    private static Vector3 Radial(Vector3 position, float radius) => Flat(position).LengthSquared() > .01f ? Vector3.Normalize(Flat(position)) * radius : Bearing(0, radius);
    private static Vector3 Sidestep(Vector3 position, float radius)
    {
        var angle = MathF.Atan2(position.X, -position.Z) * 180 / MathF.PI;
        return Bearing(angle + (position.X < -.1f ? -30 : 30), radius);
    }
}
