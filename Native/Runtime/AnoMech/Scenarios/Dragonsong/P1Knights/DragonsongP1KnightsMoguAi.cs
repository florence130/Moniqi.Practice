using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

public sealed class DragonsongP1KnightsMoguAi : IScenarioAi<DragonsongP1KnightsState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    // Stand this far from Ser Grinnaux toward the landing spot, so Faith Unmoving's 16y push picks
    // the direction exactly and lands at 17y.
    private const float KnockbackLean = 1f;
    internal const float PlayerKnockbackLean = 2f;
    internal const float PlayerKnockbackTolerance = .3f;
    internal const float TearKnockbackTolerance = .08f;
    private const float SlashStackRadius = 6f;

    private static readonly Vector3 Adelphel = new(-5, 0, 0);
    private static readonly Vector3 Grinnaux = new(5, 0, 0);

    private static readonly Dictionary<PlaystationShape, (float Support, float Dps)> PlaystationBearings = new()
    {
        [PlaystationShape.Cross] = (0f, 180f),
        [PlaystationShape.Square] = (45f, 225f),
        [PlaystationShape.Triangle] = (315f, 135f),
        [PlaystationShape.Circle] = (270f, 90f),
    };

    private DragonsongP1KnightsState state = null!;
    private PartyRole? westCircle;

    internal static PartyRole? InterruptSeat(SimWorld world, float? clock) => clock switch
    {
        >= 72f and < 77f => PartyRole.OffTank,
        >= 90f and < 95f => world.Party.SwapJobSeat(PartyRole.PhysRangedDps),
        >= 109f and < 114f => PartyRole.MainTank,
        _ => null
    };

    // Preparation can run before the first combat tick publishes ownership. Use the same
    // numerical opening positions for movement and arrival throughout that interval.
    internal static void Prepare(SimWorld world, bool mixedRoom = false)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (mixedRoom && !world.Party.IsBotDriven(member)) continue;
            if (Uptime(world.Party.SwapJobSeat(role), selected: true) is not { } position) continue;
            // A room may hand a seat to AI mid-countdown. Leave existing walks and settled seats alone.
            if (mixedRoom && (member.MoveDestination != null || AtOpeningPosition(member, position))) continue;
            member.MovePreciselyTo(position, 6.5f);
        }
    }

    internal static bool PreparationReady(SimWorld world, bool mixedRoom = false)
        => world.Party.AllMembers().Count() == 8 && world.Party.FilledSlots().All(slot =>
            mixedRoom && !world.Party.IsBotDriven(slot.member) || Uptime(world.Party.SwapJobSeat(slot.role), selected: true) is { } position && slot.member.IsAlive() && slot.member.MoveDestination == null &&
            AtOpeningPosition(slot.member, position));

    private static bool AtOpeningPosition(SimCharacter member, Vector3 position)
        => Vector3.DistanceSquared(member.Position, position) <= .01f;

    internal static void StageCountdown(SimWorld world)
    {
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            if (!MeleeApproach.CloseRange(member)) continue;
            var jobSeat = world.Party.SwapJobSeat(seat);
            if (!jobSeat.IsTank() && jobSeat is not (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB))
                jobSeat = (int)seat % 2 == 0 ? PartyRole.MeleeDpsA : PartyRole.MeleeDpsB;
            if (Uptime(jobSeat, selected: true) is { } point) MeleeApproach.Stage(world, member, point);
        }
    }

    public void Run(DragonsongP1KnightsState stateParam, SimWorld world)
    {
        state = stateParam;
        westCircle = null;
        var ai = new AiManager(world);
        void DeadlineMove(float time,Func<IAiMove> positions,float deadline,float jitter=.3f,bool precise=false,float? originalArrival=null,float? meleeDeadline=null,float playerTolerance=.05f)
        {
            var meleeUptime = time >= 38f;
            ai.Move(time,()=>Selected(world)?WithoutMelee(world, positions(),meleeUptime):ByRole(_=>null),jitter,arrivalTime:deadline-.6f,precise:precise);
            if (meleeUptime) ScheduleMeleeDeadline(world, time, positions, meleeDeadline??deadline, playerTolerance);
            ai.Move(time,()=>Selected(world)?ByRole(_=>null):positions(),jitter,arrivalTime:originalArrival??deadline-2f,precise:precise);
        }

        world.Teaching.Explain(0, 16f, "双骑士 · 开场", "把两名骑士拉到场中重叠。", role => role switch
        {
            PartyRole.MainTank => "接右侧战争狂，拉到场中。",
            PartyRole.OffTank => "接左侧光辉剑，拉到场中。",
            _ => "在骑士背后集合，准备分摊。"
        });
        ai.Move(0f, () => ByRole(role=>Uptime(world.Party.SwapJobSeat(role),Selected(world))));
        SimEnemy? Knight(uint baseId) => world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsAlive() && e.BNpcBaseId == baseId);
        SimEnemy? sword = null, axe = null;
        ai.Move(.5f, () => ByRole(role => role switch
        {
            PartyRole.MainTank => new Vector3(-4.5f, 0, -2.5f),
            PartyRole.OffTank => new Vector3(4.5f, 0, -2.5f),
            _ => null
        }), jitter: 0, precise: true);
        world.Events.Add(.5f, () =>
        {
            sword = Knight(BNpcBaseId.SerAdelphel);
            axe = Knight(BNpcBaseId.SerGrinnaux);
            sword?.Follow(world.Party.Get(PartyRole.OffTank));
            axe?.Follow(world.Party.Get(PartyRole.MainTank));
        });
        world.Events.Add(4f, () => { sword?.Follow(null); axe?.Follow(null); });
        Vector3 AxePosition() => axe?.Position ?? Grinnaux;


        // Empty Dimension: everyone within 6y of Ser Grinnaux. The assigned tank steps into the Shield
        // Bash beam between the party and Ser Adelphel, then walks it out to where its 8y charge
        // and the 90° Bladedance cones miss the party, still inside the donut.
        Vector3 StackSide()
        {
            var axis = AxePosition() - (sword?.Position ?? Adelphel);
            var side = new Vector3(-axis.Z, 0, axis.X);
            if (side.LengthSquared() < .001f) return Vector3.UnitZ;
            return Vector3.Normalize(side.Z < 0 ? -side : side);
        }
        world.Teaching.Explain(16f, 12.8f, "盾连 · 苍穹炽炎", "靠近战争狂，避开月环和北侧扇形。",
            role => role == PartyRole.MainTank ? "截住光辉剑的连线，去战争狂北侧开无敌单吃死刑。" : "在战争狂南侧集合，七人分摊。");
        DeadlineMove(16f, () =>
        {
            var center = AxePosition();
            var party = center + StackSide() * 4.5f;
            return ByRole(role => role switch
            {
                var tank when tank == DragonsongFight.P1BashTank(world) => ((sword?.Position ?? Adelphel) + party) / 2,
                _ => party,
            });
        }, deadline: 19f);
        ai.Move(20.5f, () => Single(DragonsongFight.P1BashTank(world), AxePosition() - StackSide() * 5f), jitter: 0f, arrivalTime: 22.6f);

        // Hyperdimensional Slash (Mogu frames P1 03m52s, 04m52s): the first four marked fan out north
        // toward the outer floor flowers while the rest stack south of Ser Grinnaux; the second four fan
        // south and the first four stack north. 40-50° apart, neighbouring lasers miss each other's
        // targets by 5.8y; the cone (±60° around the stack) misses every fan spot; the eight tears keep
        // 16y apart on the walls and 10.8y from the diagonal knockback landings at 17y.
        // UNVERIFIED: which marked player takes which spoke (the guide fixes none).
        void SlashWave(bool first, float showAt, float moveAt, float deadline, float hitAt)
        {
            var marked = first ? state.FirstSlashMarked : state.SecondSlashMarked;
            Vector3 Spot(PartyRole role) => SlashSpot(role, marked, first);
            world.Teaching.Explain(showAt, hitAt - showAt, first ? "多维空间斩 · 第一轮" : "多维空间斩 · 第二轮",
                "所有位置都可能先放直线或先分摊，两轮交换。", role => marked.Contains(role)
                    ? $"你有点名，{(first ? "北" : "南")}侧向外放直线。"
                    : $"{(first ? "南" : "北")}侧集合，四人分摊扇形。", role => Spot(role));
            DeadlineMove(moveAt, () => ByRole(role => Spot(role)), deadline);
        }
        SlashWave(true, 38.4f, 38.6f, 44.2f, 44.87f);
        SlashWave(false, 45.6f, 45.6f, 51.4f, 51.95f);

        ai.Move(52.4f, () => ByRole(_ => Vector3.Zero), jitter: 0f, precise: true);
        DeadlineMove(54.9f, () => ByRole(role => !state.AdelphelAtWall ? null : Bearing(state.AdelphelBearing + 135f,
            Selected(world) && IsSteeredPlayer(world, role) ? PlayerKnockbackLean : KnockbackLean)),
            jitter: 0f, deadline: 57.8f, precise: true, originalArrival: 57.2f, playerTolerance: TearKnockbackTolerance);
        ScheduleShiningBladeRoute(world, ai, stateParam);
        // Native knockback can displace the player while precise navigation is still trying
        // to settle on the 2y lean. Drop that old order as soon as the landing is observable.
        foreach (var from in new[] { 59.9f, 85.8f })
            for (var at = from; at < from + 3.1f; at += .1f)
                world.Events.Add(at, () =>
                {
                    if (Selected(world) && world.Party.Player is { } player && world.Party.IsBotDriven(player) &&
                        player.MoveDestination is { } oldLean && oldLean.LengthSquared() <= 2.5f * 2.5f &&
                        player.Position.LengthSquared() >= 9f * 9f) player.StopMoving();
                });

        for (var at = 68.8f; at < 70.8f; at += .1f)
            world.Events.Add(at, () =>
            {
                if (stateParam.ExecutionReleased) MaintainMeleeRange(world);
            });
        ai.Move(70f, () => Selected(world)
            ? WithoutMelee(world, ByRole(role => Center(role, true, world.Party.SwapJobSeat(role))), stateParam.ExecutionReleased)
            : ByRole(_ => null));
        ai.Move(71f, () => Selected(world)?ByRole(_=>null):ByRole(role=>Center(role)));

        void Hallowing(float at, string owner)
        {
            world.Teaching.Explain(at, 4f, "光辉剑 · 至圣祥光", $"由 {owner} 优先打断。",
                role => role == InterruptSeat(world, at)
                    ? "选中光辉剑，打断至圣祥光。"
                    : $"{owner} 优先打断，留意读条是否中断。");
        }
        Hallowing(72.09f, "ST");
        Hallowing(90.17f, "物理远程");
        Hallowing(109.24f, "MT");

        for (var at = 81.05f; at < 83.15f; at += .1f)
            world.Events.Add(at, () => ObserveCircleSide(world));
        world.Events.Add(83.15f, () => ObserveCircleSide(world, settle: true));
        Vector3? ShapeSpot(PartyRole role) => state.Playstation[role] == PlaystationShape.Circle && westCircle == null
            ? null : Bearing(PlaystationBearing(role), Selected(world) && IsSteeredPlayer(world, role) ? PlayerKnockbackLean : KnockbackLean);
        var shapes = world.Party.PlayerRole switch
        {
            PartyRole.MainTank or PartyRole.OffTank => "十字或方块",
            PartyRole.RegenHealer or PartyRole.ShieldHealer => "十字或三角",
            _ => "方块、三角或圆圈"
        };
        world.Teaching.Explain(81f, 5f, "苍穹刻印 · 图形击退", shapes, role =>
        {
            if (state.Playstation[role] == PlaystationShape.Circle && westCircle == null)
                return "圆圈，两名 DPS 在场中向东、西两侧偏移，先到先得。";
            var symbol = state.Playstation[role] switch { PlaystationShape.Cross => "十字", PlaystationShape.Square => "方块",
                PlaystationShape.Triangle => "三角", _ => "圆圈" };
            return $"{symbol}，从场中向{KnockbackDirections[(int)PlaystationBearing(role) / 45]}偏移，击退拉线。";
        }, ShapeSpot);
        foreach (var circle in new[] { false, true })
            DeadlineMove(circle ? 83.2f : 81.2f, () => ByRole(role =>
                (state.Playstation[role] == PlaystationShape.Circle) == circle ? ShapeSpot(role) : null),
                jitter: 0f, deadline: 85.8f, precise: true, meleeDeadline: 85f, playerTolerance: PlayerKnockbackTolerance);
        bool InterruptTank(PartyRole role) => role is PartyRole.MainTank or PartyRole.OffTank &&
            (world.Party.Get(role) is SimPartyNpc || IsSteeredPlayer(world, role));
        ai.Move(89f, () => ByRole(role => Selected(world) && InterruptTank(role) && sword is { Targetable: true } && sword.IsAlive()
            ? MeleeContact(Center(role, true, world.Party.SwapJobSeat(role))!.Value, sword.Position, 2f) : Center(role, Selected(world), world.Party.SwapJobSeat(role))));
        for (var at = 90.2f; at < 94f; at += .15f)
            world.Events.Add(at, () =>
            {
                if (!Selected(world) || sword is not { IsCasting: true } || sword.Casting.ActionId != ActionId.HoliestHallowing) return;
                foreach (var tank in world.Party.AllMembers().OfType<SimPartyNpc>().Where(t => InterruptTank(t.Role) && t.NavigationEnabled && t.IsAlive()))
                {
                    var contact = MeleeContact(Center(tank.Role, true)!.Value, sword.Position, 2f);
                    if (Vector3.DistanceSquared(tank.Position, contact) > .04f) tank.MovePreciselyTo(contact, AiManager.RunSpeed);
                }
            });
        ai.Move(94f, () => ByRole(role => Selected(world) && InterruptTank(role) ? Center(role, true, world.Party.SwapJobSeat(role)) : null), jitter: 0f);

        world.Teaching.Explain(99.21f, 4.8f, "战争狂 · 钢铁或月环", "看战争狂读条。",
            _ => state.FullDimension ? "全维空间，远离战争狂。" : "无维空间，靠近战争狂。");
        ai.Move(99.25f, () => ByRole(role => Selected(world) && IsLocalMelee(world, role) && world.Party.Get(role) is { } player
            ? LocalDimensionSpot(player.Position, role, state.FullDimension) : null), jitter: 0f, precise: true);
        DeadlineMove(99.25f, () => ByRole(role => Selected(world) && IsLocalMelee(world, role) ? null :
            Bearing((int)role * 45f, state.FullDimension ? 10f : 2f)), deadline: 103f);
        ai.Move(104f, () => ByRole(role=>Center(role,Selected(world),world.Party.SwapJobSeat(role))));
        foreach (var (from, until) in new[] { (0.2f,16f), (29f,38.6f), (70.8f,81.2f), (89.2f,98.6f), (104.2f,134f) })
            for (var at = from; at < until; at += .1f)
                world.Events.Add(at, () => MaintainMeleeRange(world));
    }

    internal static Vector3 LocalDimensionSpot(Vector3 position, PartyRole role, bool full)
    {
        var horizontal = new Vector3(position.X, 0, position.Z);
        var direction = horizontal.LengthSquared() > .01f ? Vector3.Normalize(horizontal) : Bearing((int)role * 45f, 1f);
        return direction * (full ? 10f : 2f);
    }

    private static bool IsSteeredPlayer(SimWorld world, PartyRole role) =>
        world.Party.Get(role) is SimPlayer player && world.Party.IsBotDriven(player);

    private static bool IsLocalMelee(SimWorld world, PartyRole role) =>
        world.Party.SwapJobSeat(role) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB && world.Party.Get(role) is SimPlayer;

    private static IAiMove WithoutMelee(SimWorld world, IAiMove positions, bool exclude)
        => AiMove.Create(Enumerable.Range(0,8).Select(i => exclude && world.Party.SwapJobSeat((PartyRole)i) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB
            ? null : positions[i]).ToArray()).NaturalOrder();

    internal static Vector3 MeleeContact(Vector3 position, Vector3 target, float range)
    {
        var delta = new Vector3(position.X-target.X,0,position.Z-target.Z);
        var distance = delta.Length();
        return distance <= range ? position : target + delta / distance * range;
    }

    internal static bool CanKeepMeleeUntil(Vector3 position, Vector3 contact, Vector3 mechanic, float remaining)
        => float.IsFinite(remaining) && remaining >= .85f +
            (Vector3.Distance(position,contact) + Vector3.Distance(contact,mechanic)) / 6f;

    private static Vector3? CurrentMeleeContact(SimWorld world, SimCharacter member)
    {
        var target = DragonsongPartyCombat.Target(world,member);
        return target is {Targetable:true} && target.IsAlive()
            ? MeleeContact(member.Position,target.Position,MathF.Max(.5f,3f+member.HitboxRadius+target.HitboxRadius-.5f)) : null;
    }

    private static void MaintainMeleeRange(SimWorld world)
    {
        if (!Selected(world)) return;
        foreach (var role in new[] {PartyRole.MeleeDpsA,PartyRole.MeleeDpsB})
            if (world.Party.GetByJobSeat(role) is {} member && member.IsAlive() && member.PlannedDepartureAt == null &&
                CurrentMeleeContact(world,member) is {} contact)
            {
                if (Vector3.DistanceSquared(member.Position,contact) > .01f) member.MovePreciselyTo(contact,6.5f);
                else if (member.MoveDestination != null) member.StopMoving();
            }
    }

    private static void ScheduleMeleeDeadline(SimWorld world,float from,Func<IAiMove> positions,float deadline,float playerTolerance)
    {
        var epoch=world.Events.Elapsed;
        var committed = new HashSet<SimCharacter>();
        for (var at=from;at<=deadline;at+=.1f)
            world.Events.Add(at, () =>
            {
                if (!Selected(world)) return;
                var targets=positions();
                foreach (var jobSeat in new[] {PartyRole.MeleeDpsA,PartyRole.MeleeDpsB})
                {
                    var role = world.Party.SwapJobSeat(jobSeat);
                    if (world.Party.Get(role) is not {} member || !member.IsAlive() || committed.Contains(member) ||
                        targets[(int)role] is not {} point) continue;
                    var destination=new Vector3(point.X,0,point.Y);
                    var remaining=deadline-(world.Events.Elapsed-epoch);
                    if (CurrentMeleeContact(world,member) is {} contact && CanKeepMeleeUntil(member.Position,contact,destination,remaining))
                    {
                        member.PlannedDepartureAt=world.Events.Elapsed+MathF.Max(0,remaining-.85f-Vector3.Distance(contact,destination)/6f);
                        if(Vector3.DistanceSquared(member.Position,contact)>.01f)member.MovePreciselyTo(contact,6.5f);
                        else if(member.MoveDestination != null)member.StopMoving();
                    }
                    else
                    {
                        member.PlannedDepartureAt=null;
                        member.MovePreciselyTo(destination,6.5f,member is SimPlayer ? playerTolerance : .05f);
                        committed.Add(member);
                    }
                }
            });
    }

    private static void ScheduleShiningBladeRoute(SimWorld world, AiManager ai, DragonsongP1KnightsState state)
    {
        var participants = new Dictionary<PartyRole, ActionActorSnapshot>();
        var landed = new Dictionary<PartyRole, ActionActorSnapshot>();
        DragonsongFight? selected = null;
        DamageEventContext? context = null;
        var phaseGeneration = -1;
        Vector3 Waiting() => Bearing(state.AdelphelBearing + 180f, 5f);
        Vector3? Cover(bool tank = false) => !state.FirstChargeReleased ? null :
            Bearing(state.AdelphelBearing + 180f, tank ? 5.5f : 12.4f) + Bearing(state.FirstChargeBearing, tank ? 11f : 8.7f);

        world.Teaching.Explain(52.4f, 2.5f, "光辉剑 · 集合", "观察光辉剑返场的正点。",
            _ => "黑洞放完后回场中，观察光辉剑。", _ => Vector3.Zero);
        world.Teaching.Explain(54.9f, 8.9f, "光辉剑 · 击退", "站到光辉剑对面，准备防击退。",
            _ => "在光辉剑对侧开防击退，等第一冲再选左右。", _ => state.AdelphelAtWall ? Waiting() : null);
        world.Teaching.Explain(63.8f, 2.85f, "光辉剑 · 冲锋", "跟第一冲同侧。",
            _ => "到第一冲同侧的标点后方，避开黑洞和黄圈。", _ => Cover());
        world.Teaching.Explain(66.65f, 2.25f, "光辉剑 · 处刑", "ST 单独引导落地。",
            role => role == PartyRole.OffTank ? "避开最后一冲，向前走，开无敌单吃处刑。" : "留在标点后，远离 ST。",
            role => Cover(role == PartyRole.OffTank));

        bool CurrentSelection() => selected is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            ReferenceEquals(DragonsongFight.Of(world), selected) && selected.PhaseGeneration == phaseGeneration && world.DamageContext == context;
        bool CurrentParticipant(PartyRole role) => CurrentSelection() && participants.TryGetValue(role, out var actor) &&
            actor.IsCurrent && ReferenceEquals(world.Party.Get(role), actor.Actor);
        bool Recovered(PartyRole role) => landed.TryGetValue(role, out var actor) && actor.IsCurrent &&
            ReferenceEquals(world.Party.Get(role), actor.Actor) && world.Party.IsBotDriven(actor.Actor) &&
            (selected == null || CurrentSelection());

        world.Events.Add(54.9f, () =>
        {
            if (state.AdelphelAtWall && DragonsongFight.Of(world) is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } fight)
                fight.BindP1HolyTwoGround(world, Waiting());
        });

        var healingAtFaith = new HashSet<PartyRole>();
        foreach (var admissionTime in new[] { 58.4f, 58.8f, 59.2f, 59.6f, 60f })
            world.Events.Add(admissionTime, () =>
            {
                if (!state.AdelphelAtWall || DragonsongFight.Of(world) is not { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } fight) return;
                selected = fight;
                phaseGeneration = fight.PhaseGeneration;
                context = world.DamageContext;
                foreach (var (role, member) in world.Party.FilledSlots())
                {
                    if (!member.HasConfirmedKnockbackImmunity || new Vector2(member.Position.X, member.Position.Z).Length() > 8f) continue;
                    if (participants.ContainsKey(role))
                    {
                        if (!healingAtFaith.Contains(role) || !CurrentParticipant(role)) continue;
                    }
                    else if (ActionActorSnapshot.Capture(member) is { } actor) participants.Add(role, actor);
                    else continue;
                    if (member is SimPartyNpc && role is (PartyRole.RegenHealer or PartyRole.ShieldHealer) &&
                        member.Casting is { IsCasting: true, ActionId: 124 or 133 or 186 })
                    {
                        healingAtFaith.Add(role);
                        continue;
                    }
                    healingAtFaith.Remove(role);
                    if (!IsLocalMelee(world, role)) member.MovePreciselyTo(Waiting(), AiManager.RunSpeed);
                }
            });

        world.Events.Add(61.1f, () =>
        {
            foreach (var role in participants.Keys.ToArray())
            {
                if (CurrentParticipant(role))
                {
                    var member = participants[role].Actor;
                    if (healingAtFaith.Contains(role) && member.HasConfirmedKnockbackImmunity && member.Position.Length() <= 3f)
                    {
                        member.MovePreciselyTo(Waiting(), AiManager.RunSpeed);
                        continue;
                    }
                    if (IsLocalMelee(world, role) || Vector3.Distance(member.Position, Waiting()) <= .75f) continue;
                }
                participants.Remove(role);
            }
        });

        world.Events.Add(61.45f, () =>
        {
            if (!state.AdelphelAtWall) return;
            var landing = Bearing(state.AdelphelBearing + 135f, 17f);
            foreach (var (role, member) in world.Party.FilledSlots())
                if (world.Party.IsBotDriven(member) && Vector3.Distance(member.Position, landing) <= 1.75f &&
                    ActionActorSnapshot.Capture(member) is { } actor)
                    landed.Add(role, actor);
        });
        ai.Move(61.5f, () => ByRole(role =>
        {
            if (Recovered(role)) return Waiting();
            if (!CurrentParticipant(role) || !IsLocalMelee(world, role)) return null;
            var player = participants[role].Actor;
            if (new Vector2(player.Position.X, player.Position.Z).Length() <= PlayerKnockbackLean + .75f) return Waiting();
            participants.Remove(role);
            return null;
        }), jitter: 0f, precise: true);
        ai.Move(63.8f, () => ByRole(role => CurrentParticipant(role) || Recovered(role) ? Cover() : null), jitter: 0f, precise: true);
        // The last charge snapshots at 66.30. Allow the steered tank enough travel to clear
        // the actual five-yalm buster before its 68.84 snapshot; the party holds its flare dodge.
        void SplitTank(float at, bool steered) => ai.Move(at, () => ByRole(role =>
            role == DragonsongFight.P1ExecutionTank(world) && (CurrentParticipant(role) || Recovered(role)) && IsSteeredPlayer(world, role) == steered
                ? Cover(true) : null), jitter: 0f, precise: true);
        SplitTank(66.65f, true);
        SplitTank(67.3f, false);
    }

    // Tanks in front of their knight, the rest behind both.
    private static bool Selected(SimWorld world)=>DragonsongFight.Of(world) is {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true};

    private static Vector3? Uptime(PartyRole role,bool selected=false) => role switch
    {
        PartyRole.MainTank when selected => new Vector3(4.5f, 0, -2.5f),
        PartyRole.OffTank when selected => new Vector3(-4.5f, 0, -2.5f),
        PartyRole.MainTank => Grinnaux + new Vector3(0, 0, -3),
        PartyRole.OffTank => Adelphel + new Vector3(0, 0, -3),
        PartyRole.MeleeDpsA => new Vector3(-3, 0, 2.5f),
        PartyRole.MeleeDpsB => new Vector3(3, 0, 2.5f),
        PartyRole.RegenHealer => new Vector3(-2, 0, 6),
        PartyRole.ShieldHealer => selected?new Vector3(0,0,2.5f):new Vector3(2, 0, 6),
        PartyRole.PhysRangedDps => new Vector3(-5, 0, 7),
        _ => new Vector3(5, 0, 7),
    };

    private static Vector3 SlashSpot(PartyRole role, IReadOnlyList<PartyRole> marked, bool first)
    {
        var index = marked.ToList().IndexOf(role);
        if (index >= 0) return SlashPosition(first, index);
        // Keep the four cone soakers in their lane order, ready to fan out on the swap.
        var rank = Enum.GetValues<PartyRole>().Count(r => r < role && !marked.Contains(r));
        var side = (first ? 1 : -1) * (1.5f - rank);
        return new Vector3(side, 0, first ? SlashStackRadius : -SlashStackRadius);
    }

    private static readonly string[] KnockbackDirections = ["北", "东北", "东", "东南", "南", "西南", "西", "西北"];

    private void ObserveCircleSide(SimWorld world, bool settle = false)
    {
        if (westCircle.HasValue) return;
        var pair = state.Playstation.Where(p => p.Value == PlaystationShape.Circle).Select(p => p.Key).Order().ToArray();
        if (pair.Length != 2) return;
        foreach (var role in pair)
        {
            if (!role.IsDps() || world.Party.Get(role) is not { } actor || !actor.IsAlive()) continue;
            var pos = actor.Position;
            if (MathF.Abs(pos.X) is < .65f or > 2.5f || MathF.Abs(pos.Z) > .5f) continue;
            westCircle = pos.X < 0 ? role : pair.Single(r => r != role);
            return;
        }
        if (settle) westCircle = pair[0];
    }

    private float PlaystationBearing(PartyRole role)
    {
        var shape = state.Playstation[role];
        if (shape == PlaystationShape.Circle && westCircle.HasValue) return role == westCircle ? 270f : 90f;
        var partner = state.Playstation.First(p => p.Key != role && p.Value == shape).Key;
        // Cross pairs tank (first) with healer; square tank with DPS; triangle healer with DPS.
        var (first, second) = PlaystationBearings[shape];
        return role < partner ? first : second;
    }

    private static Vector3? Center(PartyRole role,bool selected=false,PartyRole? jobSeat=null) => Bearing((int)role * 45f,
        selected&&(jobSeat ?? role) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB?1.25f:3f);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();

    private static IAiMove Single(PartyRole role, Vector3 at) => AiMove.Single(role, new Vector2(at.X, at.Z));
}
