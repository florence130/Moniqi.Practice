using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Navigation requests only. The attack still snapshots actual positions, including the human seat.
internal sealed class FruPositioning(SimWorld world)
{
    internal static bool CanTimePartyCast(SimWorld world, SimCharacter member) => !member.MovementLocked &&
        (member is SimPartyNpc { NavigationEnabled: true } || member is SimPlayer { PlanSteeredArrival: true } && world.Party.IsBotDriven(member)) &&
        member.Proxy is { } actor && (actor.ClassJob is 34 or 39 || CombatJobCatalog.Find(actor.ClassJob)?.Role is "caster" or "healer");

    internal static bool CanTimeRecordedCast(SimWorld world, SimCharacter member)
        => world.Numbers is FruEncounterNumbers or P5ParadiseRegained.FruParadiseRegainedNumbers { Encounter: FruEncounterNumbers } &&
            world.PrepareEnemyDamageAbsorption != null && world.Party.IsBotDriven(member) &&
            (member.Proxy?.ClassJob is 24 or 28 or 35 or 39 ||
             member.Proxy is { ClassJob: 25 or 27 or 42, Level: 100 }) && member is not SimPartyNpc { NavigationEnabled: false };

    internal static Vector3 Clock(float octant, float radius)
    {
        float angle = octant * MathF.PI / 4;
        return new(radius * MathF.Sin(angle), 0, -radius * MathF.Cos(angle));
    }

    private static bool AtPoint(SimCharacter member, Vector3 point) =>
        Vector2.DistanceSquared(new(member.Position.X, member.Position.Z), new(point.X, point.Z)) <= .05f * .05f;

    private static bool HasActiveRoute(SimCharacter member) => member.MoveDestination is { } goal &&
        (member is not SimPlayer || !AtPoint(member, goal));

    internal void Move(Func<PartyRole, Vector3> destination, Func<PartyRole, bool>? included = null, float? arriveBy = null, bool retry = false)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (!member.IsAlive() || member.MovementLocked || member is SimPartyNpc { NavigationEnabled: false }) continue;
            var driven = world.Party.IsBotDriven(member);
            if (!driven && (member is not SimPlayer || !world.Teaching.Enabled) || included != null && !included(role)) continue;
            var point = destination(role);
            if (retry && (!driven || member.IsForcedMoving || member.IsIntercepting || HasActiveRoute(member) || AtPoint(member, point))) continue;
            if (!retry && member is SimPlayer) world.Teaching.Point(role, point, arriveBy);
            if (!driven) continue;
            member.MovePreciselyTo(point, AiManager.RunSpeed);
            if (arriveBy is not { } deadline || member.MoveDestination == null) continue;
            member.CastMoveDeadline = deadline;
            member.CastMoveSpeed = AiManager.RunSpeed;
            var remaining = world.Party.CastRemainingForNavigation(member);
            if (remaining > 0) member.TryPauseNavigationForCast(world.Events.Elapsed, remaining);
        }
    }

    // First position per seat between +3.5 and +4.8s of Pandora in 6MaK/6. The
    // cinematic returns the party at (0,14). The players close the gap on engagement.
    private static readonly Vector3[] PandoraOpeningPositions =
    [
        new(-.16f, 0, 6.10f), new(.02f, 0, -1.91f), new(-.12f, 0, 6.27f), new(-.16f, 0, 7.35f),
        new(-.10f, 0, 7.38f), new(-.13f, 0, 6.71f), new(-.40f, 0, 5.06f), new(-.13f, 0, 6.25f)
    ];

    // First party samples around +1 s in 6MaK1w4hXbt3cZvQ/6, relative to the arena centre.
    private static readonly Vector3[] FatebreakerOpeningPositions =
    [
        new(.50f, 0, -4.39f), new(-.01f, 0, 8.02f), new(.24f, 0, 5.58f), new(-.04f, 0, 11.91f),
        new(.87f, 0, 1.64f), new(.24f, 0, -3.79f), new(.02f, 0, 4.78f), new(.14f, 0, 11.04f)
    ];

    private bool OpeningPainter(PartyRole role) => role == PartyRole.CasterDps &&
        world.Party.Get(role) is (SimPlayer or SimPartyNpc { SimulatedWalk.AssignToOwner: true }) and { Proxy: { ClassJob: 42, Level: 100 } };

    internal void PrepareFatebreaker(float pullAt) => Move(role =>
        OpeningPainter(role) ? new Vector3(8.14f, 0, 3.96f) : FatebreakerOpeningPositions[(int)role],
        role => world.Party.Get(role) is { } member && !MeleeApproach.CloseRange(member), arriveBy: pullAt);

    internal void ApproachFatebreaker() => Move(_ => new Vector3(6.43f, 0, -5.87f), included: OpeningPainter);

    // Either tank can acquire the first swings. Keep both in the north lane
    // until Cyclonic or Mirror Image gives them separate mechanic assignments.
    internal static Vector3 TankLane(PartyRole role, float depth) =>
        new(role == PartyRole.MainTank ? .5f : -.5f, 0, -depth);

    internal static void StageOpening(SimWorld world, SimEnemy boss, EdenPhase phase)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (!MeleeApproach.CloseRange(member) || MechanicOwnsMovement(member)) continue;
            if (phase is EdenPhase.Fatebreaker or EdenPhase.Usurper)
            {
                var reach = MathF.Min(4.25f, boss.HitboxRadius + member.HitboxRadius + 2.2f);
                var offset = role.IsTank() ? TankLane(role, reach) : new Vector3((int)role % 2 == 0 ? -1 : 1, 0, reach);
                MeleeApproach.Stage(world, member, boss.Position + offset);
            }
            else MeleeApproach.Recover(world, member, boss);
        }
    }

    internal void HoldDiamondDustFacing(Vector3 gaze, float elapsed)
    {
        var remaining = P2DiamondDust.FruP2DiamondDustState.IceStart - elapsed;
        if (remaining <= 0) return;
        foreach (var member in world.Party.AllMembers())
        {
            if (!world.Party.IsBotDriven(member) || !member.IsAlive() || member.MovementLocked ||
                member.IsForcedMoving || member.IsIntercepting) continue;
            var away = member.Position - gaze;
            float facing = MathF.Atan2(away.X, away.Z);
            if (member is SimPlayer player)
            {
                player.PrepareAiFacing(facing, 0, remaining);
                if (player.HoldingAiFacing) player.TurnTo(facing);
            }
            else member.SimulatedWalk?.AssignFacing(facing, world.Events.Elapsed, remaining);
        }
    }

    // A facing hold can outlive its walk order. Interception owns the route even without a destination.
    internal static bool MechanicOwnsMovement(SimCharacter member) =>
        member.MovementLocked || member.IsForcedMoving || member.IsIntercepting ||
        member is SimPlayer { HoldingAiFacing: true } || member.HasStatus(FruConstants.StatusId.ThinIce);

    // Called only between scripted assignments. Retry from the actual position after
    // a cast, displacement or lost order, without replacing an active mechanic route.
    internal void RecoverMelee(SimEnemy boss, SimEnemy? alternate = null)
    {
        if (alternate != null && !CombatAttackTarget.Available(alternate)) alternate = null;
        if (!CombatAttackTarget.Available(boss))
        {
            if (alternate == null) return;
            boss = alternate;
            alternate = null;
        }
        foreach (var (_, member) in world.Party.FilledSlots())
            if (!MechanicOwnsMovement(member)) MeleeApproach.Recover(world, member, boss, alternate);
    }

    internal void EngagePandora() => Move(role => PandoraOpeningPositions[(int)role], arriveBy: world.Events.Elapsed + 3.8f);

    // MMW/Moogle Part 1, 04:30 and 11:00. Both casters use the same eight clock spots.
    private static readonly int[] CyclonicClock = [0, 2, 6, 4, 5, 3, 7, 1];
    private static float CyclonicGap(PartyRole role) =>
        (CyclonicClock[(int)role] + (role.IsDps() ? .5f : -.5f) + 8) % 8;

    private static bool CyclonicInner(PartyRole role) =>
        role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;

    internal static string CyclonicInstruction(PartyRole role, bool pairs, bool image, bool onDps)
    {
        int clock = CyclonicClock[(int)role];
        var partner = FruConstants.SeatName(Enum.GetValues<PartyRole>().Single(other =>
            other != role && CyclonicGap(other) == CyclonicGap(role)));
        var turn = role.IsDps() ? "顺" : "逆";
        string start = $"先在{(image ? "分身" : "首领")}{FruConstants.OctantName(clock)}侧引扇，锁定后{turn}时针挪半格。后两轮各顺时针转半格。";
        if (!pairs) return start + $"雷属性八人分散，和 {partner} 错开内外，你走{(CyclonicInner(role) ? "内" : "外")}圈。";
        return start + (role.IsDps() == onDps ? $"你有分摊圈，和 {partner} 进同一空隙。" : $"{partner} 有分摊圈，去同一空隙帮忙分摊。");
    }

    internal void RegroupForImage(float deadline) =>
        Move(role => Clock(CyclonicClock[(int)role], CyclonicInner(role) ? 6 : 7.5f), arriveBy: deadline);

    internal void Cyclonic(bool pairs, int wave, float? arriveBy = null, bool image = false, bool retry = false)
    {
        Move(role =>
        {
            float radius = pairs ? 6.75f : CyclonicInner(role) ? 6 : 13.5f;
            float octant = wave == 0 ? CyclonicClock[(int)role] : CyclonicGap(role) + (wave - 1) * .5f;
            return Clock(octant, radius);
        }, arriveBy: arriveBy, retry: retry);
    }

    // First Powder Mark, 6MaK1w4hXbt3cZvQ/6. The first two waypoints are the
    // positions approaching Utopian Sky and at the eight-target Concitation release.
    private static readonly Vector3[] AfterCyclonic = [
        new(-.07f, 0, -5.96f), new(-.04f, 0, -3.18f), new(-3.28f, 0, .57f), new(.02f, 0, 6.10f),
        new(-2.64f, 0, 3.14f), new(-1.41f, 0, 2.37f), new(-3.73f, 0, -2.51f), new(5.11f, 0, -.05f) ];
    private static readonly Vector3[] Concitation = [
        new(7.45f, 0, -8.46f), new(1.24f, 0, -13.34f), new(-2.02f, 0, 1.08f), new(-.07f, 0, 3.01f),
        new(-9.47f, 0, 9.94f), new(8.21f, 0, 8.23f), new(-3.70f, 0, -3.47f), new(10.31f, 0, -.01f) ];
    // ST exchanges clock spots with D4. A small inward adjustment towards the other
    // tank keeps the two tanks nearest each other but outside the 10y explosions.
    private static readonly int[] FogClock = [0, 1, 6, 4, 5, 3, 7, 2];
    private static Vector3 FogSpot(PartyRole role) => role switch
    {
        PartyRole.MainTank => new(1.03f, 0, -18.23f),
        PartyRole.OffTank => new(12.05f, 0, -13.41f),
        _ => Clock(FogClock[(int)role], 18)
    };

    // Nearest position samples to the +85.363 Passage of Arms party application in 6MaK/6.
    private static readonly Vector3[] AfterBound = [
        new(-.22f, 0, 1.64f), new(.05f, 0, .53f), new(.07f, 0, 3.91f), new(.02f, 0, 5.30f),
        new(.85f, 0, 4.11f), new(-.05f, 0, 4.59f), new(2.62f, 0, 2.49f), new(.08f, 0, 3.59f) ];
    internal void RegroupAfterBound(float deadline) => Move(role => AfterBound[(int)role], arriveBy: deadline);

    internal void RegroupAfterCyclonic(float deadline) => Move(role => AfterCyclonic[(int)role], arriveBy: deadline);
    internal void GatherForConcitation(FruMechanicActors actors, float deadline)
    {
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            var spot = Concitation[(int)seat];
            bool melee = seat.IsTank() || seat is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
            // Keep melee reach until departure is necessary. The shield still snapshots
            // at the original destination, including the two tanks baiting Burn Mark.
            var travel = Vector3.Distance(member.Position, spot) / AiManager.RunSpeed;
            var delay = melee ? MathF.Max(0, deadline - world.Events.Elapsed - travel - .20f) : 0;
            actors.At(delay, () => Move(_ => spot, role => role == seat, deadline));
        }
    }
    internal void BaitFirstBurn(float deadline)
    {
        world.Teaching.Explain(0, 3.3f, "乐园绝技 · 雾龙", "ST 与 D4 临时换位，双坦引导爆印。", role =>
            $"去{FruConstants.OctantName(FogClock[(int)role])}场边观察分身。" +
            (role.IsTank() ? "双坦互为最近，保持十米以上间隔。" : "远离双坦，避免引到爆印。"));
        Move(FogSpot, arriveBy: deadline);
    }

    internal void ShowFogAxes(int safeAxis)
    {
        world.Teaching.Explain(0, 1.9f, "乐园绝技 · 找安全轴", "有举剑分身的一轴向内走，安全轴留在场边。", role =>
            FogClock[(int)role] % 4 == safeAxis ? "你和对侧都安全，留在场边。" : "你或对侧有举剑分身，向内移动到标点。");
        Move(role => Clock(FogClock[(int)role], 10), role => FogClock[(int)role] % 4 != safeAxis);
    }

    // After the second Burn Mark, 6MaK/6 at +152 s. Mirror across X for the opposite tower side.
    private static readonly Vector3[] AfterTowers = [
        new(2.9f, 0, 5), new(3.9f, 0, -1.5f), new(-8.4f, 0, -4.2f), new(-5.8f, 0, 0),
        new(-5.2f, 0, -1.1f), new(-5.4f, 0, 1.3f), new(-4.9f, 0, .5f), new(-8.3f, 0, 5.7f) ];

    internal void RegroupAfterTowers(int towerSide, float deadline) => Move(role =>
    {
        var point = AfterTowers[(int)role];
        return new(-towerSide * point.X, 0, point.Z);
    }, arriveBy: deadline);

    internal void CloseOnCastingBoss(SimEnemy boss)
    {
        // No positional hazards follow the final P2/P3 cast. Keep the active boss
        // as the origin because Darkest Dance can leave Oracle on either side.
        var origin = boss.Placement();
        Move(role => role switch
        {
            PartyRole.MainTank => origin.MoveForward(2.2f).Position,
            PartyRole.OffTank => origin.MoveForward(1.6f).MoveRight(1).Position,
            PartyRole.MeleeDpsA => origin.MoveForward(-2.2f).Position,
            PartyRole.MeleeDpsB => origin.MoveRight(2.2f).Position,
            _ => origin.MoveForward(-4).Position
        }, arriveBy: world.Events.Elapsed + 5f);
    }

    internal static int FogExit(int safeAxis, PartyRole role)
    {
        // MT takes A, 1, D or 4 (N through SW counterclockwise). ST takes the opposite.
        int mt = safeAxis == 0 ? 0 : safeAxis + 4;
        return FirstLightParty(role) ? mt : (mt + 4) % 8;
    }

    internal void Utopian(int safeAxis, bool stacks)
    {
        world.Teaching.Explain(0, 6f, "乐园绝技", "四四分摊或组内分散。", role =>
        {
            var side = FruConstants.OctantName(FogExit(safeAxis, role));
            string position = role switch
            {
                PartyRole.MainTank or PartyRole.OffTank => "贴外沿",
                PartyRole.RegenHealer or PartyRole.ShieldHealer => "站内侧",
                PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => "偏顺时针",
                _ => "偏逆时针"
            };
            return $"你在{(FirstLightParty(role) ? "MT" : "ST")}组，走{side}侧安全轴。" +
                (stacks ? "火属性四人分摊，和本组集合。" : $"雷属性八人分散，你{position}。");
        });
        Move(role =>
        {
            int index = (int)role;
            int within = index / 2;
            float octant = FogExit(safeAxis, role);
            if (stacks) return Clock(octant, 15);
            float offset = within switch { 2 => .4f, 3 => -.4f, _ => 0 };
            return Clock(octant + offset, within == 1 ? 13 : 19);
        });
    }

    // West column reads top to bottom, then east column in the same order.
    private static readonly PartyRole[] FallPriority =
        [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.MainTank, PartyRole.OffTank,
         PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];

    internal static bool FirstLightParty(PartyRole role) =>
        role is PartyRole.MainTank or PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;

    internal static Vector3 AkhMornLightParty(PartyRole role) =>
        FirstLightParty(role) ? new(-4.6f, 0, 0) : new(4.6f, 0, 0);

    private static Vector3 FallColumn(PartyRole role)
    {
        int index = Array.IndexOf(FallPriority, role);
        return new(index < 4 ? -6 : 6, 0, (index % 4 - 1.5f) * 3);
    }

    internal void LineUpForFall()
    {
        world.Teaching.Explain(0, 10.5f, "堕罪之囚 · 双竖排", "西列 H1 H2 MT ST，东列 D1 D2 D3 D4。", role =>
        {
            var index = Array.IndexOf(FallPriority, role);
            return $"你在{(index < 4 ? "西" : "东")}列从北数第 {index % 4 + 1} 位。1、3 线北，2、4 线南，先内后外。";
        });
        Move(FallColumn);
    }

    private static Vector3 FallBait(int index) => new(0, 0, (index % 2 == 0 ? -1 : 1) * (index < 2 ? 4.5f : 7f));

    internal void RevealFallLine(SimCharacter[] marks, bool[] fire, int index)
    {
        int Revealed(PartyRole role) => Array.IndexOf(marks, world.Party.Get(role), 0, index + 1);
        world.Teaching.Explain(0, 3.3f, "堕罪之囚 · 双竖排", $"第 {index + 1} 根是{(fire[index] ? "火" : "雷")}线。", role =>
        {
            int mark = Revealed(role);
            return mark < 0 ? "暂未连线，留在原列等后续点名。" :
                $"你持第 {mark + 1} 根{(fire[mark] ? "火" : "雷")}线，去{(mark % 2 == 0 ? "北" : "南")}组{(mark < 2 ? "内" : "外")}侧。";
        }, role => Revealed(role) is >= 0 and var mark ? FallBait(mark) : FallColumn(role));
        Move(_ => FallBait(index), role => world.Party.Get(role) == marks[index]);
    }

    internal void Fall(SimCharacter[] marks, bool[] fire, int? swapHalf = null)
    {
        // Read each column from north to south. Excess supports cross south from
        // the bottom, excess DPS cross north from the top. Face inward for left/right.
        var helpers = FallPriority.Where(role => world.Party.Get(role) is { } actor && !marks.Contains(actor)).ToArray();
        int Mark(PartyRole role) => Array.IndexOf(marks, world.Party.Get(role));
        int Helper(PartyRole role) => Array.IndexOf(helpers, role);
        int Half(PartyRole role) => Mark(role) is >= 0 and var mark ? mark % 2 : Helper(role) / 2;
        if (swapHalf == null)
            world.Teaching.Explain(0, 14f, "堕罪之囚 · 双竖排", "同侧第一根判定后，持线人交换内外。", role =>
            {
                int half = Half(role);
                string duty = Mark(role) is >= 0 and var mark ? $"你持第 {mark + 1} 根线，单数北、双数南，先站{(mark < 2 ? "内" : "外")}侧" :
                    $"没连线的先数西列再数东列，各列从北往南。前两人去北、后两人去南。你排第 {Helper(role) + 1}，面向场中站{(Helper(role) % 2 == 0 ? "左" : "右")}边";
                string Bait(int i) => fire[i] ? "火线集合" : "雷线分开";
                return $"{duty}。去{(half == 0 ? "北" : "南")}组，{Bait(half)}，持线人换内外后{Bait(half + 2)}。";
            });
        Move(role =>
        {
            int half = Half(role);
            int active = half + (swapHalf.HasValue ? 2 : 0);
            if (Mark(role) == active) return FallBait(half);
            if (Mark(role) >= 0 || fire[active]) return FallBait(half + 2);
            return FallBait(half) + new Vector3((Helper(role) % 2 == half ? 1 : -1) * 2.5f, 0, 0);
        }, role => swapHalf == null || Half(role) == swapHalf);
    }
}
