using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.UserActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState;

namespace AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;

// 子言横排法, BV1ML4y1w7S6, 22:17–23:50. Queue order and destinations are relative to Guerrique.
public sealed class DragonsongP5DeathOfTheHeavensAi : IScenarioAi<DragonsongP5DeathOfTheHeavensState>
{
    public string Name => "国服 · 子言横排法";
    public string Group => "CN";

    private const float Spoke = 2.5f;
    private const float SpreadAt = DoomAt + 2.1f;
    internal const float SteeredTwisterDeparture = LightningStormAt + .02f;

    internal static Vector3 MovingTwisterExit(Vector3 spread, int guerriqueSide) =>
        MathF.Abs(spread.X) > 10f
            ? new(-guerriqueSide * 9f, 0, MathF.CopySign(18f, spread.Z))
            : new(guerriqueSide * 8f, 0, MathF.CopySign(19.4f, spread.Z));

    private DragonsongP5DeathOfTheHeavensState state = null!;
    private readonly Vector3?[] salvation = new Vector3?[4];
    private static readonly float[] PoolBearings = [-90f, -141.3f, 141.3f, 90f];
    private PartyRole? leftCircle;
    private float meteorDecision;

    public void Run(DragonsongP5DeathOfTheHeavensState stateParam, SimWorld world)
    {
        state = stateParam;
        Array.Clear(salvation);
        leftCircle = null;
        meteorDecision = 0;
        shot = null;
        casterSnapshot = null;
        released = false;
        var ai = new AiManager(world);
        Vector3 Relative(float right, float forward) => state.Orient(new(state.GuerriqueSide * forward, 0, state.GuerriqueSide * right));
        Vector3 Line(PartyRole role, float forward) => Relative(((int)role - 3.5f) * 2.1f, forward);
        var roles = Enum.GetValues<PartyRole>();
        var order = roles.GroupBy(state.Dooms.Contains).SelectMany(row => row.Select((role, index) => (role, index)))
            .ToDictionary(item => item.role, item => item.index);
        bool Doom(PartyRole role) => state.Dooms.Contains(role);
        bool End(PartyRole role) => order[role] is 0 or 3;
        int Side(PartyRole role) => order[role] < 2 ? -1 : 1;
        Vector3 Spread(PartyRole role) => End(role)
            ? Relative(Side(role) * (Doom(role) ? 13f : 20f), 0)
            : Relative(Side(role) * 12.5f, Doom(role) ? 15.6f : -15.6f);
        Vector3 Regroup(PartyRole role) => Doom(role)
            ? End(role) ? Relative(Side(role) * 9.2f, 0) : Relative(Side(role) * 2.3f, -4.6f)
            : Relative(Side(role) * (End(role) ? 6.5f : 2f), End(role) ? 4.5f : 6f);
        string Rank(PartyRole role) => $"{(Doom(role) ? "死宣" : "无死宣")}左起第 {order[role] + 1} 位";
        world.Teaching.Explain(GuerriqueRevealAt, DoomAt - GuerriqueRevealAt, "二运 · 横排",
            "面对锤骑士，从左到右排成一行。", _ => "按 MT、ST、H1、H2、D1、D2、D3、D4 排队。", role => Line(role, 0));
        world.Teaching.Explain(DoomAt, SpreadAt - DoomAt, "二运 · 分两排", "死宣向前，无死宣向后。",
            role => $"你是{Rank(role)}。{(Doom(role) ? "向前" : "后退")}一步，记住本排次序。",
            role => Line(role, Doom(role) ? 3.5f : -3.5f));
        world.Teaching.Explain(SpreadAt, LightningStormAt - SpreadAt, "二运 · 横排散开",
            "面向锤骑士，两排分别从左向右数。", role => $"{Rank(role)}，去{(Side(role) < 0 ? "左" : "右")}" +
                (End(role) ? Doom(role) ? "侧内点。" : "侧外点放白圈。" : Doom(role) ? "前方场边。" : "后方场边放白圈。"), role => Spread(role));
        var regroupAt = HeavyImpactRingAt[3] + .05f;
        world.Teaching.Explain(LightningStormAt, regroupAt - LightningStormAt, "二运 · 月环与旋风",
            "避开脚下旋风，跟在月环后面回场。", role => Doom(role) ? "穿进锤骑士脚下的安全区，再回场等图形。" : "先横移躲旋风，等月环过去，从后方空隙回场。");
        world.Teaching.Explain(regroupAt, IconsAt - regroupAt, "二运 · 回场诱导", "仍以锤骑士为正前。",
            role => Doom(role) && End(role) ? $"{Rank(role)}，在{(Side(role) < 0 ? "左" : "右")}侧拉远诱导圆圈。"
                : Doom(role) ? "靠中间偏后，给两侧留出距离。" : "回到前排，等圣锁图形。", role => Regroup(role));
        world.Teaching.Explain(IconsAt, GazeAt - IconsAt, "二运 · 圣锁与双凝视",
            "面向锤骑士定方向，站好后背对双凝视。", role => $"{ChainHint(role)}，" +
                (Doom(role) ? "对准白圈，等击退净化死宣。" : "让出白圈，等击退拉断锁链。"),
            role => KnockbackSpot(role));
        ai.Move(0f, () => ByRole(role => Bearing((int)role * 45f, 3f) + new Vector3(0, 0, 3)));
        ai.Move(GuerriqueRevealAt, () => ByRole(role => Line(role, 0)), jitter: 0, precise: true);
        ai.Move(DoomAt + .1f, () => ByRole(role => Line(role, Doom(role) ? 3.5f : -3.5f)), jitter: 0, precise: true);
        ai.Move(SpreadAt, () => ByRole(role => Spread(role)), jitter: 0, precise: true);
        bool SteeredSidestep(PartyRole role) => !Doom(role) &&
            world.Party.Get(role) is SimPlayer player && world.Party.IsBotDriven(player);
        ai.Move(SteeredTwisterDeparture, () => ByRole(role =>
            SteeredSidestep(role) ? state.Orient(MovingTwisterExit(state.Unorient(Spread(role)), state.GuerriqueSide)) : null), jitter: 0, sprint: true, precise: true);
        ai.Move(TwisterSnapshotAt + .05f, () => ByRole(role => Doom(role)
            ? End(role) ? Relative(Side(role) * 9f, 3.5f) : Relative(Side(role) * 5f, 8f)
            : SteeredSidestep(role) ? null : End(role) ? Relative(Side(role) * 19.5f, 3f) : Relative(Side(role) * 12.5f, -12.6f)), jitter: 0, sprint: true);
        ai.Move(HeavyImpactRingAt[1] + .05f, () => ByRole(role =>
            !Doom(role) && End(role) ? Relative(Side(role) * 14.5f, 4f) : null), sprint: true);
        ai.Move(HeavyImpactRingAt[2] + .05f, () => ByRole(role =>
            !Doom(role) ? Relative(Side(role) * 8f, End(role) ? 4f : -8f) : null), jitter: 0, sprint: true, precise: true);
        ai.Move(regroupAt, () => ByRole(role => Regroup(role)), jitter: 0, sprint: true, precise: true);
        ai.Move(IconsAt + 0.2f, () => ByRole(role => KnockbackSpot(role)), jitter: 0, precise: true);
        world.Events.Add(GazeAt - 0.4f, () => FaceAwayFromGazes(world));
        ai.Move(HeavensflameAt + 1.7f, () => ByRole(role =>
            world.Party.Get(role)?.Proxy?.ClassJob == 24 && DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true }
                ? Vector3.Zero : Bearing((int)role * 45f, 3f) + new Vector3(0, 0, 3)));

        // Boss back at the centre: the same tank swap in front of him as after Wrath of the Heavens.
        if (DragonsongFight.Of(world)?.Progression?.HasSurrenderGate != true)
        {
            ai.Move(ReturnAt + 0.6f, () => DragonsongP5Finale.Spots(swapped: false), casterArrivalTime: ReturnAt + 6f);
            foreach (var offset in new[] { 4.1f, 6.1f })
                ai.Move(FinaleHeelCastAt + offset, () => DragonsongP5Finale.Spots(DragonsongFight.Of(world)?.HeelMightHolder != PartyRole.MainTank), sprint: true);
        }
    }

    internal void Finale(SimWorld world)
    {
        var ai = new AiManager(world);
        ai.Move(.6f, () => DragonsongP5Finale.Spots(swapped: false), casterArrivalTime: 6f);
        foreach (var offset in new[] { 4.1f, 6.1f })
                ai.Move(FinaleHeelCastAt - ReturnAt + offset, () => DragonsongP5Finale.Spots(DragonsongFight.Of(world)?.HeelMightHolder != PartyRole.MainTank), sprint: true);
    }

    private sealed record Shot(Vector3 Ground, SimEnemy[] Targets, uint ActionId)
    {
        internal uint Damage => DragonsongLimitBreak.Damage(ActionId);
    }
    private Shot? shot;
    private ActionResolved? casterSnapshot;
    private float impactAt, detonation, acquireUntil;
    private bool released;

    internal void BeginMeteorWindow(SimWorld world, float duration)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight) return;
        detonation = world.Events.Elapsed + duration;
        acquireUntil = world.Events.Elapsed + Math.Min(.75f, duration / 10);
        fight.MeteorStrategy = this;
        meteorDecision = 0;
        Meteors(world, 0);
    }

    internal float TimeToDetonation(SimWorld world) => MathF.Max(0, detonation - world.Events.Elapsed);

    internal SimEnemy? Target(SimWorld world, SimCharacter source, IEnumerable<SimEnemy> candidates, bool melee)
    {
        if (Acquiring(world)) return null;
        return SelectMeteor(world, source, candidates, melee, e => shot?.Targets.Contains(e) == true,
            shot?.Damage ?? 0, Pending(world), TimeToDetonation(world));
    }

    private static SimCharacter? Caster(SimWorld world) => world.Party.LimitBreak.BotUsageDisabled ? null :
        DragonsongFight.AutomaticPartyMember(world, PartyRole.CasterDps);

    private static uint CurrentAction(SimWorld world, SimCharacter caster) =>
        LimitBreakHandler.ActionId(caster.Proxy?.ClassJob ?? 0, world.Party.LimitBreak.FilledBars);

    private bool Acquiring(SimWorld world) => shot == null && !released && world.Events.Elapsed < acquireUntil &&
        Caster(world) is { } caster && CanLandLimitBreak(world, CurrentAction(world, caster));

    private bool CanLandLimitBreak(SimWorld world, uint action) =>
        LimitBreakHandler.IsCasterDamage(action) && Core.Native.Interfaces.Natives.Data.Action(action) is { TargetArea: true } row &&
        row.CastSeconds + DragonsongLimitBreak.CasterDelay(action) < TimeToDetonation(world);

    private static bool Casting(SimWorld world, SimCharacter caster) => world.Party.IsUsingLimitBreak(caster) ||
        caster.Proxy is { IsCasting: true } proxy && LimitBreakHandler.IsCasterDamage(proxy.CastActionId);

    private bool Pending(SimWorld world) => released ? world.Events.Elapsed < impactAt :
        shot != null && Caster(world) is { } caster && (Casting(world, caster) || AssignedLimitBreak(world, caster) != null);

    internal DragonsongMeteorPlan RoomPlan(SimWorld world)
    {
        var aim = Caster(world) is { } caster ? AssignedLimitBreak(world, caster) : null;
        return new(detonation, Acquiring(world), Pending(world), shot?.Damage ?? 0,
            shot?.Targets.Select(t => t.EntityId).ToArray() ?? [],
            aim?.Ground is { } ground ? new DragonsongRoomPoint(ground) : null, aim?.Level ?? 0);
    }

    internal static SimEnemy? SelectMeteor(SimWorld world, SimCharacter source, IEnumerable<SimEnemy> candidates,
        bool melee, Func<SimEnemy, bool> covered, uint shotDamage, bool pending, float remaining)
    {
        var live = candidates.ToArray();
        if (live.Length == 0) return null;
        float Distance(SimEnemy e) => Vector3.Distance(source.Position, e.Position);
        bool Covered(SimEnemy e) => pending && covered(e);
        bool NeedsDamage(SimEnemy e) => !Covered(e) || e.Health > shotDamage;
        var available = live.Where(NeedsDamage).ToArray();
        if (available.Length == 0) return null;
        if (melee) return available.OrderBy(e => Distance(e) > 3 + e.HitboxRadius + source.HitboxRadius)
            .ThenBy(e => !Covered(e) || Distance(e) > 9).ThenBy(Distance).First();
        // Account for tanks and melee already in striking distance. Otherwise the ranged
        // group splits damage with them while a distant meteor survives the last cast.
        var closeAttackers = world.Party.ActiveMembers().Where(member => member.IsAlive() &&
            member is not SimPartyNpc { NavigationEnabled: false } && DragonsongPartyCombat.MeleeOrTank(member)).ToArray();
        double Share(SimEnemy meteor, int extra) => (double)meteor.Health /
            (1 + extra + closeAttackers.Count(member => DragonsongPartyCombat.InMelee(member, meteor)));
        double UncoveredHealth(SimEnemy meteor) => Share(meteor, 0);
        var finalGcd = remaining is > 0f and <= 3f;
        var flankAttacker = remaining is > 0 and <= 5 ? DragonsongFight.AutomaticPartyMember(world, PartyRole.PhysRangedDps) : null;
        var flank = flankAttacker == null || world.Party.IsUsingLimitBreak(flankAttacker) ? null : available
            .Where(e => !Covered(e) && Vector3.Distance(flankAttacker.Position, e.Position) <= 15)
            .OrderByDescending(UncoveredHealth).FirstOrDefault();
        var coverOpposite = flank != null && (ReferenceEquals(source, world.Party.GetByJobSeat(PartyRole.CasterDps)) ||
            ReferenceEquals(source, world.Party.GetByJobSeat(PartyRole.RegenHealer)));
        double Priority(SimEnemy e) => coverOpposite ? Share(e, e == flank ? 1 : 0)
            : finalGcd ? e.Health : UncoveredHealth(e);
        // D3 can finish a nearby flank while the central casters cover the far side.
        if (flank != null && ReferenceEquals(source, flankAttacker)) return flank;
        return available.OrderBy(e => Distance(e) > 24 + e.HitboxRadius)
            .ThenByDescending(Covered).ThenByDescending(Priority).ThenBy(Distance).First();
    }

    private static Shot? FindShot(SimCharacter bot, SimEnemy[] meteors, uint action)
    {
        // On the eight-point ring, the midpoint of the two outermost meteors
        // minimizes the radius needed for the arc. Wider LBs can aim farther out.
        Shot? best = null;
        for (var i = 0; i < meteors.Length; i++)
        for (var j = i; j < meteors.Length; j++)
        {
            var point = (meteors[i].Position + meteors[j].Position) * .5f;
            if (Vector3.Distance(bot.Position, point) > SimParty.CasterLimitBreakRange) continue;
            var circle = new AoeQuery(action, new Placement(point, 0));
            var hits = meteors.Where(e => circle.SignedDistance(e.Position) <= e.HitboxRadius).ToArray();
            if (hits.Length is < 3 or > 4 || best != null && hits.Length <= best.Targets.Length) continue;
            best = new(point, hits, action);
            if (hits.Length == 4) return best;
        }
        return best;
    }

    internal LimitBreakAim? AssignedLimitBreak(SimWorld world, SimCharacter member)
    {
        if (released || shot is not { } plan || !ReferenceEquals(member, Caster(world)) || Casting(world, member) ||
            CurrentAction(world, member) != plan.ActionId || !CanLandLimitBreak(world, plan.ActionId) ||
            Vector3.Distance(member.Position, plan.Ground) > SimParty.CasterLimitBreakRange ||
            plan.Targets.Any(e => !e.IsAlive() || !e.Targetable)) return null;
        return new(Ground: plan.Ground, RequiredBars: world.Party.LimitBreak.FilledBars);
    }

    internal void OnCasterSnapshot(SimWorld world, ActionResolved resolved)
    {
        if (!released && LimitBreakHandler.IsCasterDamage(resolved.Action.ActionId) &&
            ReferenceEquals(resolved.Caster, world.Party.GetByJobSeat(PartyRole.CasterDps)))
            casterSnapshot = resolved;
    }

    internal void OnCasterRelease(ActionReleased release)
    {
        if (release.Sequence == 0 || casterSnapshot is not { } snapshot || snapshot.ExecutionId != release.ExecutionId) return;
        casterSnapshot = null;
        // A manual cast may land somewhere other than the bot's proposed circle.
        // Reserve only the original targets confirmed by this execution.
        shot = new(snapshot.Origin.Position, snapshot.Hits.OfType<SimEnemy>().ToArray(), release.Action.ActionId);
        released = true;
        impactAt = release.WorldTime + DragonsongLimitBreak.CasterDelay(release.Action.ActionId);
        Core.DiagnosticLog.Info($"[DragonsongMeteor] LB {release.Action.ActionId} released by {release.Caster.EntityId:X} at {release.WorldTime:F3}, expected impact {impactAt:F3}.");
    }

    internal void Meteors(SimWorld world, float delta)
    {
        meteorDecision -= delta;
        if (meteorDecision > 0) return;
        meteorDecision = .25f;
        var caster = Caster(world);
        if (released)
        {
            if (world.Events.Elapsed >= impactAt) shot = null;
        }
        else if (caster == null || world.Party.LimitBreakEncounter is not { } encounter) shot = null;
        else if (!Casting(world, caster))
        {
            var action = CurrentAction(world, caster);
            if (!CanLandLimitBreak(world, action)) shot = null;
            else if (AssignedLimitBreak(world, caster) == null || shot?.Targets.Length == 3 && world.Events.Elapsed < acquireUntil)
            {
                var live = encounter.LimitBreakTargets(caster).ToArray();
                shot = live.Length < 3 ? null : FindShot(caster, live, action);
            }
        }
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
        {
            if (shot != null && !released && ReferenceEquals(member, caster))
            {
                if (member.MoveDestination.HasValue) member.StopMoving();
                continue;
            }
            if (DragonsongPartyCombat.Target(world, member) is not { BNpcBaseId: BNpcBaseId.MeteorCircle } meteor) continue;
            var direction = DragonsongHelpers.Flat(member.Position - meteor.Position);
            var melee = DragonsongPartyCombat.MeleeOrTank(member);
            var selectedRanged = !melee && DragonsongFight.Of(world)?.MeteorStrategy == this;
            var reach = melee ? 4f : selectedRanged ? 24f + member.HitboxRadius + meteor.HitboxRadius : 20f;
            if (direction.LengthSquared() <= reach * reach) continue;
            var at = selectedRanged ? Vector3.Zero : meteor.Position + Vector3.Normalize(direction) * 3.5f;
            var travel = Vector3.Distance(member.Position, at);
            var speed = melee && DragonsongFight.Of(world)?.MeteorStrategy == this
                ? AiManager.TravelSpeed(world, member, travel, sprint: travel >= 8f) : AiManager.RunSpeed;
            member.MoveTo(at, speed);
        }
    }

    internal void ObserveSalvation(Vector3[] positions)
    {
        Array.Clear(salvation);
        foreach (var p in positions)
        {
            var angle = BearingOf(p) - state.GuerriqueBearing;
            var slot = Array.FindIndex(PoolBearings, b => MathF.Abs(MathF.IEEERemainder(angle - b, 360)) < 25f);
            if (slot < 0) continue;
            var expected = Bearing(state.GuerriqueBearing + PoolBearings[slot], 20f);
            if (salvation[slot] is not { } old || Vector3.DistanceSquared(p, expected) < Vector3.DistanceSquared(old, expected))
                salvation[slot] = p;
        }
    }

    internal void ObserveCircles(SimWorld world)
    {
        leftCircle = state.Shapes.Where(pair => pair.Value == PlaystationShape.Circle)
            .Select(pair => pair.Key)
            .OrderBy(role => world.Party.Get(role) is { } m ? state.Unorient(m.Position).Z * state.GuerriqueSide : 0)
            .ThenBy(role => role).FirstOrDefault();
    }

    private static float BearingOf(Vector3 p) => MathF.Atan2(p.X, -p.Z) * 180f / MathF.PI;

    private bool FrontCross(PartyRole role) => state.Shapes.Where(p => p.Value == PlaystationShape.Cross).Min(p => p.Key) == role;

    private string ChainHint(PartyRole role) => state.Shapes[role] switch
    {
        PlaystationShape.Circle => leftCircle == role ? "圆圈去左" : "圆圈去右",
        PlaystationShape.Cross => FrontCross(role) ? "叉去正前" : "叉去正后",
        PlaystationShape.Triangle => state.Dooms.Contains(role) ? "三角去右后" : "三角去左前",
        _ => state.Dooms.Contains(role) ? "方块去左后" : "方块去右前"
    };

    private Vector3 KnockbackSpot(PartyRole role)
    {
        var shape = state.Shapes[role];
        var axis = state.GuerriqueBearing;
        if (shape == PlaystationShape.Cross)
            return Bearing(axis + (FrontCross(role) ? 0 : 180), Spoke);
        var index = shape switch
        {
            PlaystationShape.Circle => leftCircle == role ? 0 : 3,
            PlaystationShape.Triangle => 2,
            _ => 1,
        };
        if (salvation[index] is not { } pool)
            return Bearing(axis + PoolBearings[index] + (state.Dooms.Contains(role) ? 0 : 180), Spoke);
        return state.Dooms.Contains(role) ? Bearing(BearingOf(pool), Math.Clamp(pool.Length() - 16f, .5f, 4.5f))
            : Bearing(BearingOf(pool) + 180f, Spoke);
    }

    // The facing that keeps both the eye and King Thordan furthest out of the front 90°.
    internal void FaceAwayFromGazes(SimWorld world, bool refreshManaged = false)
    {
        var eye = DragonsongP5DeathOfTheHeavensScenario.Eye(state);
        var thordan = DragonsongP5DeathOfTheHeavensScenario.ThordanAtEdge(state);
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
        {
            if (refreshManaged && !DragonsongHelpers.CanRefreshFacing(member)) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            var best = Enumerable.Range(0, 72).Select(i => i * MathF.PI / 36f)
                .OrderByDescending(r => MathF.Min(Off(r, eye - p), Off(r, thordan - p))).First();
            member.TurnTo(best);
        }
    }

    private static float Off(float rotation, Vector3 toward)
    {
        var facing = new Vector2(MathF.Sin(rotation), MathF.Cos(rotation));
        var to = Vector2.Normalize(new Vector2(toward.X, toward.Z));
        return MathF.Acos(Math.Clamp(Vector2.Dot(facing, to), -1f, 1f));
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
