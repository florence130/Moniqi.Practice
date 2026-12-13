using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// CN party-finder Mogu (莫古力) P6 (frames P6 01m52s-25m22s) on the logged spots:
// - Wyrmsbreath I: anchors D1 at C, H1 at 7:30, H2 at 4:30, each joined by the D2/D3/D4 of the other
//   colour ("每组一冰一火"); tanks share the orbs in the middle, or the solo buster tank goes north-east
//   (north-west) while the other takes the cone in the middle;
// - Mortal Vow: poisoned DPS → MT → ST → D1/D2 → D2/D1, each pair meeting alone ("传毒顺序");
// - Akh Afah: H1's group north, H2's south; Hallowed Wings: the safe quarter, tanks near/far (BossMod);
// - Wroth Flames: the party walks Akh Morn's stack ~7.5y a hit, clear of the Cauterize band and each
//   cross set as it goes off (searched, not read off the frames), then spreads west and stacks east
//   ("面向基准 分散去左 分摊去右") in Hot Tail's/Hot Wing's safe strip;
// - Wyrmsbreath II: fire north-east, ice north-west and south (logged); the double Cauterize: each tank
//   leads a lane, the burnt (Boiling) behind Hraesvelgr, the frozen behind Nidhogg; Touchdown on the
//   north edge.
public sealed class DragonsongP6MoguAi(float offset) : IScenarioAi<DragonsongP6State>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private DragonsongP6State state = null!;
    private AiManager ai = null!;
    private SimWorld world = null!;
    private bool interludeGathered;

    private static readonly PartyRole[] All = Enum.GetValues<PartyRole>();

    public void Run(DragonsongP6State stateParam, SimWorld world)
    {
        state = stateParam;
        this.world = world;
        ai = new AiManager(world);
        interludeGathered = false;
        if (offset < 62f) PlanWyrmsbreath();
        else if (offset < 107f) PlanWrothFlames();
        else PlanTouchdown();
    }

    public void Tick(DragonsongP6State state, SimWorld world, float delta)
    {
        if (interludeGathered || offset < 107f || DragonsongFight.Of(world)?.Progression is not { Defeated: true }) return;
        interludeGathered = true;
        ai.Move(0, () => ByRole(role => new Vector3(((int)role - 3.5f) * 1.2f, 0, 9f)));
    }

    private void Move(float p6Time, Func<PartyRole, Vector3?> at, float? arrival = null, bool sprint = false, float jitter = 0.3f, bool precise = false)
        => ai.Move(MathF.Max(0f, p6Time - offset), () => ByRole(at), jitter: jitter,
            arrivalTime: arrival is { } a ? a - offset : null, sprint: sprint, precise: precise);

    // Straight out from `centre` to `r` from wherever the player stands, so nobody walks through it.
    private Vector3 AwayFrom(PartyRole role, Vector3 centre, float r)
    {
        var at = world.Party.Get(role) is { } m ? DragonsongHelpers.Flat(m.Position) : centre;
        var away = at - centre;
        var to = away.Length() < 1f ? Ring(role, centre, r) : centre + Vector3.Normalize(away) * MathF.Max(r, away.Length());
        return new Vector3(Math.Clamp(to.X, -20f, 20f), 0, Math.Clamp(to.Z, -20f, 20f));
    }

    // Everyone on a ring around a point, by role.
    private static Vector3 Ring(PartyRole role, Vector3 centre, float r) => centre + DragonsongConstants.Bearing((int)role * 45f, r);

    // The holder and the next take the vow at `meet`; the others clear out 10y first, so nobody walks
    // past the pair as it goes off.
    private bool StagesSecondBreath(PartyRole role) => SourceMeleeUptime &&
        world.Party.SwapJobSeat(role) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB && world.Party.Get(role) is SimPlayer player && world.Party.IsBotDriven(player);

    private Vector3 BeforeThirdVow(PartyRole role, Vector3 meet)
    {
        var flat = DragonsongHelpers.Flat(world.Party.Get(role)!.Position) - meet;
        return flat.LengthSquared() < 1f ? Ring(role, meet, 10f) : meet + Vector3.Normalize(flat) * 10f;
    }

    private void VowPass(int pass, Vector3 meet, float? clearAt = null, float? pairAt = null)
    {
        var holder = state.VowChain[pass];
        var next = state.VowChain[pass + 1];
        Move(clearAt ?? PassAt[pass] - 7f, role => role == holder || role == next ? null :
            pass == 2 && StagesSecondBreath(role) ? BeforeThirdVow(role, meet) : AwayFrom(role, meet, 10f), sprint: true);
        Move(pairAt ?? PassAt[pass] - 4f, role => role == holder || role == next ? meet : null, arrival: pairAt is null ? PassAt[pass] - 0.8f : null);
    }

    // -- Block A --

    private bool SourceMeleeUptime => DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP6Healing: true };

    internal static Vector3 WyrmsbreathHoldingSpot(PartyRole role, bool sourceMeleeUptime) => role switch
    {
        PartyRole.MainTank => new Vector3(-6, 0, 0),
        PartyRole.OffTank => new Vector3(6, 0, 0),
        PartyRole.MeleeDpsA when sourceMeleeUptime => new Vector3(-3, 0, 4),
        PartyRole.MeleeDpsB when sourceMeleeUptime => new Vector3(3, 0, 4),
        _ => Ring(role, new Vector3(0, 0, 6), 2f),
    };

    internal static Vector3 MortalVowSpreadSpot(PartyRole role, bool sourceMeleeUptime)
        => DragonsongConstants.Bearing((int)role * 45f + (sourceMeleeUptime ? 22.5f : 0f), 8f);

    internal static Vector3 AkhAfahSpot(PartyRole role, bool selected, PartyRole? jobSeat = null, bool second = false)
    {
        var north = role is PartyRole.MainTank or PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;
        // Both dragons stay at home during the second stack. Their 19y hitboxes sit 44y apart.
        // Stack on the centreline so the current HP target remains in melee reach on either side.
        if (selected && second) return new Vector3(0, 0, north ? -2.8f : 2.8f);
        var centre = new Vector3(0, 0, north ? -5 : 5);
        // Nidhogg leaves after the first stack. The eastern edge of each healer's circle still reaches Hraesvelgr.
        return selected && (jobSeat ?? role) is PartyRole.MainTank or PartyRole.OffTank or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB
            ? centre + new Vector3(2, 0, 0) : Ring(role, centre, 1f);
    }

    private void PlanWyrmsbreath()
    {
        Move(0f, role => WyrmsbreathHoldingSpot(world.Party.SwapJobSeat(role), SourceMeleeUptime));
        ai.Move(MathF.Max(0f, Tethers1At + .2f - offset), () => ByRole(role => Wyrmsbreath1Spot(role)),
            arrivalTime: Breaths1At - .8f - offset, useArrivalTime: member => !(SourceMeleeUptime && member is SimPlayer));
        ai.Move(MathF.Max(0f, Breaths1At + 0.3f - offset),
            () => ByRole(role => MortalVowSpreadSpot(role, SourceMeleeUptime)),
            arrivalTime: VowApplyAt - 0.8f - offset, useArrivalTime: _ => !SourceMeleeUptime);
        bool EarlyScholar(PartyRole role) => SourceMeleeUptime && role == PartyRole.ShieldHealer &&
            world.Party.Get(role) is SimPartyNpc { ClassJob: 28 } scholar && world.Party.IsBotDriven(scholar);
        Move(VowApplyAt + .7f, role => EarlyScholar(role) ? AkhAfahSpot(role, true, world.Party.SwapJobSeat(role)) : null);
        Move(AkhAfah1CastAt + .2f, role => EarlyScholar(role) ? null : AkhAfahSpot(role, SourceMeleeUptime, world.Party.SwapJobSeat(role)), arrival: AkhAfah1At - 1f);
        var firstWingsImpact = world.Events.Elapsed + Wings1At - offset;
        ai.Move(MathF.Max(0, Wings1CastAt + .2f - offset), () => ByRole(role => Wings1Spot(role)),
            arrivalTime: Wings1At - 1.5f - offset, useArrivalTime: member =>
                !SourceMeleeUptime || member is not SimPlayer || !world.Party.IsBotDriven(member) ||
                !CanWalkToFirstWings(member.Position, Wings1Spot(world.Party.PlayerRole), firstWingsImpact - world.Events.Elapsed));
        VowPass(0, Vector3.Zero);
    }

    internal static bool CanWalkToFirstWings(Vector3 position, Vector3 target, float untilHit) =>
        Vector3.Distance(DragonsongHelpers.Flat(position), target) + .3f <= AiManager.SteeredRunSpeed * (untilHit - .9f);

    internal static bool JumpDisplacesMechanic(uint action, float clock, Vector3 position, Vector3 dragon, float radius)
    {
        // Even inside a dragon's hitbox the dive animation briefly stops native steering.
        // Four stack snapshots leave only 1.2 seconds to exit each six-yalm pool.
        if (action is 96 or 7506 or 16478 or 16480 && clock >= AkhMornAt[0] - 1.5f &&
            clock <= AkhMornAt[^1] + AkhMornPoolDelay + .2f) return true;
        if (action is not (96 or 7506 or 16480 or 36951)) return false;
        // Actual client gap closers stop at the target's hitbox. An accepted dive after
        // the steering destination was reached will leave the seat at that new position.
        var delta = position - dragon;
        delta.Y = 0;
        if (delta.Length() <= radius + .25f) return false;
        bool Holds(float start, float snapshot) => clock >= start && clock <= snapshot + .2f;
        return Holds(Tethers1At, Breaths1At) || Holds(VowApplyAt - 6f, VowApplyAt) ||
            Holds(AkhAfah1CastAt, AkhAfah1At) || Holds(Wings1CastAt, Wings1At) ||
            Holds(AkhMornCastAt, FlamesResolveAt) || Holds(PassAt[1] + .4f, AkhAfah2At) ||
            Holds(Wings2CastAt, Wings2At) || Holds(PassAt[2] - 7f, Breaths2At) ||
            Holds(LanesMoveAt, TouchdownAoeAt) || PassAt.Any(at => Holds(at - 4f, at));
    }

    private Vector3 Wyrmsbreath1Spot(PartyRole role)
    {
        if (role is PartyRole.MainTank or PartyRole.OffTank) return TankSpot(role, state.Glow1, solo: new Vector3(12, 0, -14));
        var manual = world.Party.Player is { } player && !world.Party.IsBotDriven(player) ? world.Party.PlayerRole : (PartyRole?)null;
        return FirstBreathTetherSpot(role, state.Tethers1, SourceMeleeUptime, manual);
    }

    internal static Vector3 FirstBreathTetherSpot(PartyRole role, IReadOnlyDictionary<PartyRole, bool> tethers, bool selected, PartyRole? manual)
    {
        PartyRole[] anchors = [PartyRole.MeleeDpsA, PartyRole.RegenHealer, PartyRole.ShieldHealer];
        PartyRole[] partners = [PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
        Vector3[] spots = [new(0, 0, 18), new(-12.7f, 0, 12.7f), new(12.7f, 0, 12.7f)];
        var free = partners.ToList();
        var pairOf = new Dictionary<PartyRole, int>();
        for (var i = 0; i < 3; i++)
        {
            var want = !tethers[anchors[i]];
            var pick = free.Contains(partners[i]) && tethers[partners[i]] == want ? partners[i] : free.First(p => tethers[p] == want);
            free.Remove(pick);
            pairOf[anchors[i]] = i;
            pairOf[pick] = i;
        }
        int? manualPair = manual is { } seat && pairOf.TryGetValue(seat, out var slot) ? slot : null;
        if (selected && manualPair != 0)
        {
            for (var side = 1; side <= 2; side++)
            {
                if (side == manualPair || pairOf[PartyRole.MeleeDpsB] == side) continue;
                (spots[0], spots[side]) = (spots[side], spots[0]);
                break;
            }
        }
        return spots[pairOf[role]];
    }

    // Both glowing: both tanks share in the middle. One glowing: its tank takes the cone in the
    // middle, the other dragon's tank the 15y solo buster out at `solo` (mirrored for the main tank).
    private static Vector3 TankSpot(PartyRole role, DragonGlow glow, Vector3 solo)
    {
        var mt = role == PartyRole.MainTank;
        return glow switch
        {
            DragonGlow.Both => new Vector3(mt ? -0.5f : 0.5f, 0, -1),
            DragonGlow.Nidhogg => mt ? new Vector3(0, 0, -1) : solo,
            _ => mt ? new Vector3(-solo.X, 0, solo.Z) : new Vector3(0, 0, -1),
        };
    }

    // BossMod P6HallowedPlume1: the quarter away from both the wings and the dive; tanks 9y toward or
    // away from Hraesvelgr and 9y apart along it, the rest 9y the other way.
    private Vector3 Wings1Spot(PartyRole role)
    {
        var cx = -11f * state.CauterizeLane;
        var cz = -DragonsongP6ScenarioBase.WingsZ(state.Wings1Left);
        var tank = role is PartyRole.MainTank or PartyRole.OffTank;
        var stayFar = tank == state.Wings1Far;
        var x = cx + (stayFar ? -9f : 9f);
        return tank ? new Vector3(x, 0, cz + (role == PartyRole.MainTank ? -9f : 9f)) : new Vector3(x, 0, cz);
    }

    // -- Block B: Wroth Flames --

    private const float Sprint = 8.3f;

    private void PlanWrothFlames()
    {
        world.Teaching.Explain(FlamesAt - offset, FlamesResolveAt - FlamesAt, "邪念之炎", "分散、双人分摊或无标记。", role => state.Spreading.Contains(role)
            ? "你有分散标记。跟队躲完火球，再去独立标点。" : state.Entangled.Contains(role) ? "你带双人分摊，等无标记搭档集合。" : "你无标记，与分配的双人分摊搭档集合。");
        var leadThird = SourceMeleeUptime && world.Party.PlayerRole != state.AkhMornTarget;
        PartyRole? local = SourceMeleeUptime ? world.Party.PlayerRole : null;
        var plan = (leadThird ? PlanAkhMorn(state, local, requireThirdExit: true) : null) ?? PlanAkhMorn(state, local, requireThirdExit: false)!;
        var stack = plan.Path;
        DragonsongFight.Of(world)?.BindP6SupportPath(world, stack.Take(4).ToArray());
        Move(62f, role => Ring(role, Vector3.Zero, 2f));
        var localRole = world.Party.PlayerRole;
        bool LocalLead(PartyRole role) => SourceMeleeUptime && role == localRole;
        // The approach has over five seconds. Save the local ten-second Sprint for the four pool exits.
        var secondExit = leadThird ? SecondPoolApproach(stack[0], stack[1], plan.ThirdApproach ?? stack[2]) : null;
        var firstApproach = leadThird ? FirstStackExitSide(stack[0], secondExit?.Approach ?? stack[1]) : stack[0];
        Move(HraesvelgrTakesOffAt + TakeOffShows + .1f, role => LocalLead(role) ? firstApproach : null, jitter: 0, precise: true);
        Move(HraesvelgrTakesOffAt + TakeOffShows + .1f, role => LocalLead(role) ? null : stack[0], sprint: true, jitter: .2f);
        if (local == state.AkhMornTarget)
            world.Events.Add(AkhMornAt[0] - 2f - offset, () =>
            {
                if (world.Party.Get(localRole) is { } member && DragonsongFight.Of(world) is { } fight)
                    fight.NavigationSpeed(world, member, Vector3.Distance(stack[0], stack[1]), requestSprint: true);
            });
        for (var k = 1; k < stack.Count; k++)
        {
            var at = stack[k];
            // The local seat needs steering lead to clear six yalms before the pool burns. Keep the bait's
            // lead short enough to leave its pool near the planned centre. NPCs start after the snapshot.
            var lead = localRole == state.AkhMornTarget ? .075f : .35f;
            var departure = k switch
            {
                1 when firstApproach != stack[0] => AkhMornAt[0] - FirstStackDepartureLead,
                2 when secondExit.HasValue => AkhMornAt[1] + .03f,
                1 or 2 => AkhMornAt[k - 1] - lead,
                4 when localRole != state.AkhMornTarget => AkhMornAt[3] - lead,
                3 when localRole != state.AkhMornTarget => MathF.Max(AkhMornAt[2] - lead, plan.FirstCrossAt + .05f),
                _ => plan.Departures[k - 1],
            };
            if (k == 2 && secondExit is { } exit)
                Move(AkhMornAt[1] - .7f, role => LocalLead(role) ? exit.BeforeSnapshot : null,
                    sprint: true, jitter: 0, precise: true);
            if (k == 3 && localRole != state.AkhMornTarget && departure > AkhMornAt[2] - lead)
                Move(AkhMornAt[2] - lead, role => LocalLead(role) && world.Party.Get(role) is { } player
                    ? ThirdPoolExitBeforeCross(player.Position, stack[2], at, state.Orbs[0]) : null,
                    sprint: true, jitter: 0, precise: true);
            var localSpot = k switch
            {
                1 when secondExit is { } second => second.Approach,
                2 when plan.ThirdApproach is { } approach => approach,
                3 when localRole != state.AkhMornTarget => FourthStackExitSide(stack, state.Orbs[1]),
                _ => at,
            };
            Move(departure, role => LocalLead(role) ? localSpot : null, sprint: true, jitter: 0, precise: true);
            Move(plan.Departures[k - 1], role => LocalLead(role) ? null : at, sprint: true, jitter: .2f);
        }
        var spots = plan.Flames;
        Move(OrbCastAt[2] + OrbCast + 0.1f, role => LocalLead(role) ? spots[role] : null, sprint: true, jitter: 0, precise: true);
        Move(OrbCastAt[2] + OrbCast + 0.1f, role => LocalLead(role) ? null : spots[role], jitter: 0.2f);
        // The pair meets between their flame spots as soon as the flames are out; the others clear
        // out once the Akh Morn pools are gone.
        var meet = (spots[state.VowChain[1]] + spots[state.VowChain[2]]) / 2f;
        VowPass(1, meet, clearAt: AkhMornPoolsEndAt + 0.1f, pairAt: FlamesResolveAt + 0.3f);
        bool ReturnAfterVow(PartyRole role) => LocalLead(role) || SourceMeleeUptime &&
            world.Party.SwapJobSeat(role) is PartyRole.MainTank or PartyRole.OffTank or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        Vector3 StackSpot(PartyRole role) => AkhAfahSpot(role, SourceMeleeUptime, world.Party.SwapJobSeat(role), second: true);
        Move(PassAt[1] + .4f, role => ReturnAfterVow(role) ? StackSpot(role) : null, jitter: 0, precise: true);
        Move(AkhAfah2CastAt + .2f, role => ReturnAfterVow(role) ? null : StackSpot(role), arrival: AkhAfah2At - 1f);
    }

    internal sealed record WrothPlan(List<Vector3> Path, List<float> Departures, Dictionary<PartyRole, Vector3> Flames, float FirstCrossAt, Vector3? ThirdApproach = null);

    internal const float FirstStackDepartureLead = .22f;

    internal static Vector3 FirstStackExitSide(Vector3 first, Vector3 next)
    {
        var step = next - first;
        if (step.LengthSquared() < 9f) return first;
        var spot = first + Vector3.Normalize(step) * 3f;
        // The first stack snapshots with the central dive. Keep room for steering before the hit.
        if (MathF.Sign(spot.X) != MathF.Sign(first.X) || MathF.Abs(first.X) < 13.5f) return first;
        spot.X = MathF.CopySign(MathF.Max(13.5f, MathF.Abs(spot.X)), first.X);
        return spot;
    }

    internal static (Vector3 Approach, Vector3 BeforeSnapshot)? SecondPoolApproach(Vector3 first, Vector3 second, Vector3 third)
    {
        var delta = third - second;
        if (delta.LengthSquared() < 6.6f * 6.6f) return null;
        var direction = Vector3.Normalize(delta);
        var approach = second + 2.25f * direction;
        var before = second + 4.5f * direction;
        // Remain in the second stack while the bait stays at its centre. The first pool is already burning.
        if (Vector3.Distance(first, approach) < 6.8f || SegmentDistance(first, approach, third) < 6.6f ||
            MathF.Abs(approach.X) > 20f || MathF.Abs(approach.Z) > 20f) return null;
        return (approach, before);
    }

    internal static Vector3 FourthStackExitSide(IReadOnlyList<Vector3> path, IReadOnlyList<Vector3> secondCross)
    {
        var fourth = path[3];
        var exit = path[4] - fourth;
        if (exit.LengthSquared() < 6.25f) return fourth;
        var spot = fourth + Vector3.Normalize(exit) * 2.5f;
        if (Vector3.Dot(spot - fourth, fourth - path[2]) < 0 ||
            path.Take(2).Any(pool => SegmentDistance(pool, path[2], spot) < 6.6f) ||
            path.Take(3).Any(pool => SegmentDistance(pool, spot, path[4]) < 6.6f)) return fourth;
        static bool Clear(float from, float to, float axis) => MathF.Max(from, to) < axis - 3.5f || MathF.Min(from, to) > axis + 3.5f;
        return secondCross.All(orb => Clear(spot.X, path[4].X, orb.X) && Clear(spot.Z, path[4].Z, orb.Z)) ? spot : fourth;
    }

    internal static Vector3? ThirdPoolExitBeforeCross(Vector3 current, Vector3 stack, Vector3 next, IReadOnlyList<Vector3> orbs, float crossClearance = 4.5f)
    {
        var step = next - stack;
        if (step.LengthSquared() < 4f) return null;
        var end = stack + Vector3.Normalize(step) * 2f;
        bool Clear(float from, float to, float axis) => MathF.Max(from, to) < axis - crossClearance || MathF.Min(from, to) > axis + crossClearance;
        return orbs.All(orb => Clear(current.X, end.X, orb.X) && Clear(current.Z, end.Z, orb.Z)) ? end : null;
    }

    internal static Vector3? ThirdStackApproach(Vector3 first, Vector3 second, Vector3 third, Vector3 fourth,
        IReadOnlyList<Vector3> firstCross)
    {
        // The third stack and the first cross snapshot together. A local non-bait can already
        // stand on the exit side while sharing damage. The pool stays at the bait's feet.
        var lead = ThirdPoolExitBeforeCross(third, third, fourth, firstCross, crossClearance: 4f);
        if (lead is not { } point || MathF.Abs(point.X) > 20f || MathF.Abs(point.Z) > 20f ||
            Vector3.Distance(second, point) > 8.1f || SegmentDistance(first, second, point) < 6.6f ||
            SegmentDistance(second, point, fourth) < 6.6f) return null;
        return point;
    }

    // Akh Morn's four stacks and the step after them, as one party: each stack 7.5y on from the last
    // (out of its pool before it burns), clear of the Cauterize band as it goes off, of set 1 after the
    // third hit, set 2 after the fourth, and set 3 at the next stop; never through a burning pool.
    internal static WrothPlan? PlanAkhMorn(DragonsongP6State state, PartyRole? local, bool requireThirdExit)
    {
        var blast = DragonsongActions.FlameBlast;
        var sheet = Natives.Data.Action(blast.ActionId) ?? throw new InvalidOperationException("Flame Blast action data is unavailable.");
        var snapshot = (blast.Cast.CastSecondsOverride ?? MathF.Max(0, sheet.CastSeconds - CastSpec.ActionEffectOffset))
            + blast.Timing.ResolveSnapshotOffset;
        var sets = state.Orbs;
        bool InCross(Vector3 p, int set, float margin) => sets[set].Any(o => MathF.Abs(p.X - o.X) <= 3f + margin || MathF.Abs(p.Z - o.Z) <= 3f + margin);
        bool InArena(Vector3 p) => MathF.Abs(p.X) <= 20f && MathF.Abs(p.Z) <= 20f;
        var set2Z = sets[1].Average(o => o.Z);
        var diveX = 11f * state.WrothLane;
        var side = state.WrothLane < 0 ? 1 : -1;
        var start = new Vector3(side * 20, 0, set2Z > 0 ? -15 : 15);
        var dirs = Enumerable.Range(0, 16).Select(i => DragonsongConstants.Bearing(i * 22.5f, 7.5f)).ToArray();

        // Prefer uptime on the west unless the white dragon dives there. Extend the third exit if
        // the two cross snapshots leave too little room for a 7.5-yalm step.
        var fourthSteps = dirs.Concat(dirs.Select(d => d * (9f / 7.5f))).ToArray();
        var grid = new List<Vector3>();
        for (var x = -20; x <= 20; x++)
            for (var z = -20; z <= 20; z++)
                grid.Add(new Vector3(x, 0, z));

        bool Clear(Vector3 a, Vector3 b, IEnumerable<Vector3> pools)
            => pools.All(p => SegmentDistance(p, a, b) >= 6.6f);

        foreach (var p1 in grid.Where(p => (p.X - diveX) * side > 13f && (!requireThirdExit || Vector3.Distance(p, new(12 * side, 0, 0)) <= 18.5f)).OrderBy(p => Vector3.Distance(p, start)))
            foreach (var d2 in dirs)
            {
                var p2 = p1 + d2;
                if (!InArena(p2)) continue;
                foreach (var d3 in dirs.OrderBy(d => Vector3.Distance(d, d2)))
                {
                    var p3 = p2 + d3;
                    if (!InArena(p3) || InCross(p3, 0, 1.5f) || !Clear(p2, p3, [p1])) continue;
                    foreach (var d4 in fourthSteps.OrderBy(d => Vector3.Distance(d, d3)))
                    {
                        var p4 = p3 + d4;
                        if (!InArena(p4) || !Clear(p3, p4, [p1, p2])) continue;
                        Vector3? thirdApproach = null;
                        if (requireThirdExit)
                        {
                            thirdApproach = ThirdStackApproach(p1, p2, p3, p4, sets[0]);
                            if (!thirdApproach.HasValue) continue;
                        }
                        // Leaving p4 straight after the fourth hit: where the party is when set 2 goes off.
                        foreach (var p5 in grid.Where(p => !InCross(p, 2, 1.5f) && Vector3.Distance(p, p4) <= 17f)
                                     .OrderBy(p => Vector3.Distance(p, p4)))
                        {
                            Vector3[] pools = [p1, p2, p3, p4];
                            if (pools.Any(p => Vector3.Distance(p, p5) < 6.8f) || !Clear(p4, p5, [p1, p2, p3])) continue;
                            // Sprinting off p4 straight after the fourth hit: where the party is as set 2 goes off.
                            var dir5 = Vector3.Normalize(p5 - p4);
                            var atSet2 = p4 + dir5 * MathF.Min(Vector3.Distance(p4, p5), (OrbCastAt[1] + snapshot - AkhMornAt[3] - 0.1f) * Sprint);
                            if (InCross(atSet2, 1, 1.5f)) continue;
                            if (FlamesSpots(state, local, pools, p5) is not { } flames) continue;
                            var departures = new List<float> { AkhMornAt[0] + 0.05f, AkhMornAt[1] + 0.05f, AkhMornAt[2] + 0.05f, AkhMornAt[3] + 0.05f };
                            return new WrothPlan([p1, p2, p3, p4, p5], departures, flames, OrbCastAt[0] + snapshot, thirdApproach);
                        }
                    }
                }
            }
        if (requireThirdExit) return null;
        // No clean path: hold west of the band (the run will show it).
        return new WrothPlan([start, start, start, start, start], [AkhMornAt[0], AkhMornAt[1], AkhMornAt[2], AkhMornAt[3]],
            FlamesSpots(state, local, [], start) ?? All.ToDictionary(r => r, _ => Vector3.Zero), OrbCastAt[0] + snapshot);
    }

    // Spreads west, stacks east (each Entangled with one unmarked), in Hot Tail's or Hot Wing's safe
    // strip and clear of the Akh Morn pools.
    private static Dictionary<PartyRole, Vector3>? FlamesSpots(DragonsongP6State state, PartyRole? local, IReadOnlyList<Vector3> pools, Vector3 from)
    {
        var meanZ = pools.Count > 0 ? pools.Average(p => p.Z) : 0f;
        float[] zs = state.Tail1 ? [meanZ < 0 ? 12f : -12f, meanZ < 0 ? 15f : -15f, meanZ < 0 ? -12f : 12f] : [0f, 1.5f, -1.5f];
        float[] spreadX = [-18, -12, -6, 0];
        float[] stackX = [9, 18];
        var spreads = state.Spreading.OrderBy(r => r).ToList();
        var entangled = state.Entangled.OrderBy(r => r).ToList();
        var unmarked = All.Where(state.Unmarked).ToList();
        foreach (var z in zs)
            foreach (var mirror in new[] { 1f, -1f })
            foreach (var dx in new[] { 0f, 2f, -2f })
            {
                var spots = new Dictionary<PartyRole, Vector3>();
                for (var i = 0; i < spreads.Count && i < 4; i++) spots[spreads[i]] = new Vector3(mirror * spreadX[i] + dx, 0, z);
                for (var i = 0; i < entangled.Count && i < 2; i++)
                {
                    spots[entangled[i]] = new Vector3(mirror * stackX[i] + dx, 0, z);
                    if (i < unmarked.Count) spots[unmarked[i]] = new Vector3(mirror * stackX[i] + dx, 0, z);
                }
                foreach (var r in All.Where(r => !spots.ContainsKey(r))) spots[r] = new Vector3(dx, 0, z);
                if (spots.Values.All(s => MathF.Abs(s.X) <= 20f && pools.All(p => Vector3.Distance(p, s) >= 7f && SegmentDistance(p, from, s) >= 6.6f)) &&
                    (local is not { } seat || pools.Count == 0 || AssignReachableFlameSlot(spots, state.Spreading, seat, from, state.Tail1)))
                    return spots;
            }
        return null;
    }

    // full277-seed2026-b: native steering covered about 3.5y/s on the diagonal even with Sprint.
    // Keep the original assignments if reachable. Otherwise exchange complete slots of the same type.
    internal static bool AssignReachableFlameSlot(Dictionary<PartyRole, Vector3> spots, IReadOnlyList<PartyRole> spreads,
        PartyRole local, Vector3 from, bool tail)
    {
        var original = spots[local];
        if (Reachable(original)) return true;
        var spread = spreads.Contains(local);
        var choices = spots.Where(pair => spreads.Contains(pair.Key) == spread && Reachable(pair.Value))
            .OrderBy(pair => Vector3.DistanceSquared(from, pair.Value)).ToArray();
        if (choices.Length == 0) return false;
        var replacement = choices[0].Value;
        foreach (var role in All)
        {
            var current = spots[role];
            if (current == original) spots[role] = replacement;
            else if (current == replacement) spots[role] = original;
        }
        return true;

        bool Reachable(Vector3 goal)
        {
            // Allow 0.5s for steering, frame alignment and the previous cross. Leave a yalm
            // inside the safe strip at the snapshot and reach the assigned spot before debuffs expire.
            const float speed = AiManager.SteeredRunSpeed;
            var leave = OrbCastAt[2] + OrbCast + .1f + .5f;
            var distance = Vector3.Distance(from, goal);
            if (distance > (FlamesResolveAt - leave) * speed) return false;
            var travel = (Tail1CastAt + TailAoeCast - leave) * speed;
            var atHit = distance <= travel ? goal : Vector3.Lerp(from, goal, travel / distance);
            return tail ? MathF.Abs(atHit.Z) >= 9f : MathF.Abs(atHit.Z) <= 3f;
        }
    }

    private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        var t = len < 1e-4f ? 0f : Math.Clamp(Vector3.Dot(p - a, ab) / len, 0f, 1f);
        return Vector3.Distance(p, a + ab * t);
    }

    // -- Block C --

    private void PlanTouchdown()
    {
        Move(107f, role => Ring(role, Vector3.Zero, 6f));
        Move(Wings2CastAt + 0.2f, role => Wings2Spot(role), arrival: Wings2At - 1.5f);
        VowPass(2, Vector3.Zero);
        Move(PassAt[2] + .4f, role => StagesSecondBreath(role) ? Vector3.Zero : null, jitter: 0, precise: true);
        Move(Tethers2At + 0.2f, role => Wyrmsbreath2Spot(role), arrival: Breaths2At - 0.8f);
        float reveal = BothTakeOffAt + TakeOffShows;
        Move(Breaths2At + .3f, role => role is PartyRole.MainTank or PartyRole.OffTank
            ? LaneSpot(role) : LaneSpot(role) with { X = 0 }, arrival: reveal - .2f);
        Move(reveal + .1f, role => role is PartyRole.MainTank or PartyRole.OffTank ? null : LaneSpot(role),
            arrival: PyreticAt - 1f, jitter: 0, precise: true);
        // Still under Pyretic until 152.1s.
        Move(PyreticEndAt + .2f, role => SourceMeleeUptime && role == world.Party.PlayerRole ? TouchdownSpot(role) : null, jitter: 0, precise: true);
        Move(PyreticEndAt + .2f, role => SourceMeleeUptime && role == world.Party.PlayerRole ? null : TouchdownSpot(role), arrival: TouchdownAoeAt - 1f);
        var holder = state.VowChain[3];
        var next = state.VowChain[4];
        Move(TouchdownAoeAt + 0.3f, role => role == holder || role == next ? new Vector3(0, 0, -12) : null, arrival: PassAt[3] - 0.8f);
        // rtKv3Z9FkG87AWDH/3 moves south after Touchdown. At z=8 both landing hitboxes
        // are in melee reach. Both lanes stay outside the 5y Vow transfer radius.
        bool Early(PartyRole role) => role != holder && role != next && (SourceMeleeUptime || MathF.Abs(TouchdownSpot(role).X) >= 7f);
        Vector3? BurnSpot(PartyRole role) => SourceMeleeUptime && DragonsongFight.Of(world)?.Progression?.Defeated != true
            ? new Vector3(MathF.CopySign(7f, TouchdownSpot(role).X), 0, 8f) : null;
        Move(TouchdownAoeAt + .5f, role => Early(role) ? BurnSpot(role) : null, arrival: PassAt[3] + 2.1f);
        Move(PassAt[3] + .2f, role => Early(role) ? null : BurnSpot(role), arrival: PassAt[3] + 5.2f);
        // Once the dragons fall, the party waits through the interlude where P7 opens (its formation
        // around 9y south), so a full run doesn't start P7 from the Touchdown spots at the north edge.
        if (DragonsongFight.Of(world)?.Progression is not { IsCurrent: true })
            Move(HraesvelgrFallsAt + 3f, role => new Vector3(((int)role - 3.5f) * 1.2f, 0, 9f));
    }

    // BossMod P6HallowedPlume2: the strip left by the wings and the tail/wing; tanks in the middle and
    // 20y toward or away from Hraesvelgr, the rest 20y the other way.
    private Vector3 Wings2Spot(PartyRole role) => Wings2Spot(role, state.Tail2, state.Wings2Left, state.Wings2Far, SourceMeleeUptime);

    internal static Vector3 Wings2Spot(PartyRole role, bool tail, bool left, bool far, bool selected)
    {
        var z = -(tail ? 15.75f : 2f) * MathF.Sign(DragonsongP6ScenarioBase.WingsZ(left));
        var tank = role is PartyRole.MainTank or PartyRole.OffTank;
        var stayFar = tank == far;
        var x = stayFar ? -20f : 20f;
        // The two tanks keep over twelve yalms between plume centres on either side assignment.
        if (role == PartyRole.MainTank) x = selected ? MathF.CopySign(7.75f, x) : 0f;
        else if (selected && !tank) x = MathF.CopySign(7.75f, x);
        return new Vector3(x, 0, z);
    }

    private Vector3 Wyrmsbreath2Spot(PartyRole role)
    {
        // Fire and ice take the north, so the tanks hold the middle and the solo buster goes south-east
        // (south-west), 15y clear of everyone and out of the other dragon's cone.
        if (role is PartyRole.MainTank or PartyRole.OffTank)
        {
            var mt = role == PartyRole.MainTank;
            return state.Glow2 switch
            {
                DragonGlow.Both => new Vector3(mt ? -0.5f : 0.5f, 0, 0),
                DragonGlow.Nidhogg => mt ? Vector3.Zero : new Vector3(16, 0, 9),
                _ => mt ? new Vector3(-16, 0, 9) : Vector3.Zero,
            };
        }
        var manual = world.Party.Player is { } player && !world.Party.IsBotDriven(player) ? world.Party.PlayerRole : (PartyRole?)null;
        return SecondBreathTetherSpot(role, state.Tethers2, SourceMeleeUptime, manual, world.Party);
    }

    private static readonly Vector3[] SecondFireSpots = [new(1.5f, 0, -18.4f), new(8.4f, 0, -16.2f), new(14.4f, 0, -11.6f)];
    private static readonly Vector3[] SecondIceSpots = [new(-6.9f, 0, -17.5f), new(-13.8f, 0, -12.4f), new(0, 0, 18.5f)];

    internal static Vector3 SecondBreathTetherSpot(PartyRole role, IReadOnlyDictionary<PartyRole, bool> tethers, bool selected, PartyRole? manual, SimParty? party = null)
    {
        bool IsMelee(PartyRole seat) => (party?.SwapJobSeat(seat) ?? seat) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        var fire = tethers[role];
        var spots = fire ? SecondFireSpots : SecondIceSpots;
        var seats = tethers.Where(pair => pair.Value == fire).Select(pair => pair.Key).Order().ToArray();
        if (selected)
        {
            bool Reachable(int slot) => Vector3.Distance(spots[slot], fire ? Hraesvelgr : Nidhogg) + .3f <= 22f;
            for (var i = 0; i < seats.Length; i++)
            {
                if (seats[i] == manual || !IsMelee(seats[i]) || Reachable(i)) continue;
                for (var j = 0; j < seats.Length; j++)
                {
                    if (!Reachable(j) || seats[j] == manual || IsMelee(seats[j])) continue;
                    (seats[i], seats[j]) = (seats[j], seats[i]);
                    break;
                }
            }
        }
        return spots[Array.IndexOf(seats, role)];
    }

    // Tanks lead their assigned sides. Each debuffed player reads which dragon is in that lane.
    private Vector3 LaneSpot(PartyRole role)
    {
        if (role == PartyRole.MainTank) return new Vector3(-9, 0, -18);
        if (role == PartyRole.OffTank) return new Vector3(9, 0, -18);
        var fire = state.Tethers2[role];
        var index = state.Tethers2.Where(p => p.Value == fire).Select(p => p.Key).OrderBy(r => r).ToList().IndexOf(role);
        return new Vector3((fire ? -8f : 8f) * state.FinalNidhoggSide, 0, -13f + index * 4f);
    }

    // The north edge, far from both landings.
    private Vector3 TouchdownSpot(PartyRole role) => SourceMeleeUptime
        ? new Vector3(MathF.CopySign(6.8f, LaneSpot(role).X), 0, -19.5f)
        : new Vector3(-17.5f + (int)role * 5f, 0, -19.5f);

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(All.Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
