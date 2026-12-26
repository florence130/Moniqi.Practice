using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P7DragonKing;

// The Dragon-king on the FFLogs P7 timeline with BossMod's P7 rules (see the state): Exaflare's Edge
// (three starts, each then forward and both sides 7y a step until out of range, 6y radius), Flames/Ice of
// Ascalon, Trinity twice after each mechanic (3y dark on first enmity, light on second, both
// on the nearest player), Akh Morn's Edge towers (4y; the axis one the tanks', the two others shared;
// an empty one wipes), Gigaflare's Edge three times, then Morn Afah's Edge in numerical continuous
// practice. The numerical towers share each impact across the actual occupants.
public sealed class DragonsongP7Scenario : IScenario
{
    public string Name => "Dragon-king Thordan";
    public IPhase Phase => DragonsongZone.DragonKing;
    // Video 2's audio fingerprinted against the track (31 aligned peak pairs over 888-1111s): 907
    // starts 2.1s after P7 0, so the block opens on silence.
    public float BgmSecondsAtStart => -2.1f;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP7MoguAi()];

    internal bool UnsafeExaflareJump(float clock, SimCharacter player, SimEnemy target)
        => target == thordan && state.Cycles.Any(cycle =>
            DragonsongP7MoguAi.UnsafeExaflareJump(cycle, clock, player.Position - target.Position, target.HitboxRadius));

    public object SettingsOverrides => overrides;
    private readonly DragonsongP7StateOverrides overrides = new();

    private const float TowerRadius = 4f;

    private SimWorld world = null!;
    private DragonsongP7State state = null!;
    private SimEnemy? thordan;
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongHelpers helpers = new();
    private SimCharacter? trackedTank;
    private float facingLockedUntil;
    private PartyRole mechanicsHolder;
    private PartyRole? lastTrinityHolder;
    private bool firstSwordClean;
    private Dictionary<PartyRole, SimCharacter> assignedPlayers = [];
    private DragonsongP7MoguAi? strategy;
    private readonly SimEnemy?[] swords = new SimEnemy?[3];
    private bool swordCastReleased;
    private int firstSwordMask;
    private bool SwordPhaseActive => thordan is { Targetable: true } && thordan.IsAlive() &&
        DragonsongFight.Of(world)?.Progression is { IsCurrent: true, Defeated: false, Failed: false };

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        state = new DragonsongP7State(world.Rng, overrides);
        trackedTank = null;
        facingLockedUntil = 0;
        mechanicsHolder = PartyRole.MainTank;
        lastTrinityHolder = null;
        Array.Clear(swords);
        firstSwordMask = 0;
        swordCastReleased = false;
        strategy = selectedAi == 0 ? new DragonsongP7MoguAi { FirstTank = () => FirstTank } : null;
        world.Events.Add(0f, () =>
        {
            thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.DragonKingThordan, NameId: BNpcNameId.DragonKingThordan, Level: Level,
                Targetable: false, Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(Vector3.Zero, state.Cycles[0].StartingFacing)));
            helpers.Spawn(world, 30);
            WhenDrawn(world.Events.Elapsed + 10f);
        });
    }

    private void WhenDrawn(float deadline)
    {
        if (thordan is not { IsActive: true, PacketSpawnFailed: false } || world.Events.Elapsed >= deadline)
        {
            world.Fail("P7 龙王模型未能加载，已暂停练习，请重新开始本阶段。", freeze: true);
            return;
        }
        if (thordan.Proxy is not { Exists: true, IsModelReady: true })
        {
            world.Events.Add(.05f, () => WhenDrawn(deadline));
            return;
        }
        if (thordan.Dead) return;
        thordan.PlayActionTimeline(ActionTimelineId.WarpEnd);
        thordan.ActorControl.PopIn(0);
        thordan.SetTargetable(true);
        strategy?.Run(state, world);
        TrackTank();
        // The Dragon-king's other logged casts (Akh Morn's Edge's swings among them).
        stage.Own(BNpcBaseId.DragonKingThordan, () => thordan, ActionId.ExaflaresEdge, ActionId.Trinity, ActionId.AkhMornsEdge, ActionId.GigaflaresEdge, ActionId.MornAfahsEdge)
            .Play(world, DragonsongChoreography.P7, offset: 0f, to: state.KillAt);
        DragonsongFight.Clock(world, 0f);
        if (DragonsongFight.Of(world) is { } fight)
        {
            fight.SetFinalOutputDeadline(state.MornAfahAt);
            fight.SetFinalImpacts(state);
            fight.SecondGigaflareAt = state.Cycles[1].GigaflareAt[0];
            DragonsongFight.ReserveSoil(world, state.Cycles[2].TowerAt[0]);
        }
        for (var c = 0; c < state.Cycles.Count; c++)
            Stage(state.Cycles[c], c, last: c == state.Cycles.Count - 1);
        if (DragonsongFight.Of(world)?.Progression is { IsCurrent: true })
            world.Events.Add(state.MornAfahAt, StartFinalSwords);
        else
            world.Events.Add(state.KillAt, () => thordan?.Defeat());
        // The first cycle's three blade lines (video 2: P7 3.1, 24.3, 48.9; the later cycles have none).
        world.Events.Add(3.1f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.EdgeSorrow, BNpcNameId.DragonKingThordan));
        world.Events.Add(24.3f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.EdgeResentment, BNpcNameId.DragonKingThordan));
        world.Events.Add(48.9f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.EdgeRegret, BNpcNameId.DragonKingThordan));
        world.Events.Add(state.EndAt, () => { });
    }

    // Movement forecasting also reads this property. Only the encounter updates enmity.
    internal PartyRole FirstTank
    {
        get
        {
            if (thordan != null && DragonsongFight.Of(world)?.Holder(thordan) is ISimPartyMember held &&
                ReferenceEquals(Member(held.Role), held)) return held.Role;
            return Member(mechanicsHolder) != null ? mechanicsHolder : OtherTank(mechanicsHolder);
        }
    }

    private static PartyRole OtherTank(PartyRole role) => role == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;

    public void Tick(float delta, float elapsed) => TrackTank();

    private void TrackTank()
    {
        if (thordan is not { IsActive: true, Targetable: true, Dead: false }) return;
        var first = FirstTank;
        var tank = Member(first) == null ? null : DragonsongFight.Tank(world, thordan, first);
        var locked = world.Events.Elapsed < facingLockedUntil;
        var unlocking = !locked && facingLockedUntil > 0f;
        // Provoke changes the visible target immediately. The cast keeps its
        // own heading, and a self-targeted release can clear the target again.
        if (unlocking || trackedTank != tank)
        {
            thordan.SetTarget(tank, follow: false);
            trackedTank = tank;
        }
        if (locked) return;
        if (unlocking && tank != null)
            thordan.SetRotation(thordan.Placement().Face(tank.Position).Rotation);
        facingLockedUntil = 0f;
        thordan.KeepFacing(tank);
    }

    private float LockFacing(float duration)
    {
        if (thordan == null) return MathF.PI;
        var facing = Member(FirstTank) is { } tank ? thordan.Placement().Face(tank.Position).Rotation : thordan.Rotation;
        facingLockedUntil = world.Events.Elapsed + duration;
        thordan.KeepFacing(null);
        thordan.SetRotation(facing);
        return facing;
    }

    private void SwapAfterCast()
    {
        if (strategy == null) return;
        // A handoff after the last Trinity already put the other tank in front.
        if (lastTrinityHolder is { } previous && previous != FirstTank) return;
        var next = OtherTank(FirstTank);
        if (DragonsongFight.Of(world) == null)
        {
            if (Member(next) is { } tank && world.Party.IsBotDriven(tank)) mechanicsHolder = next;
            return;
        }
        strategy.Provoke(world, next, () => thordan);
    }

    private void Stage(DragonsongP7Cycle cycle, int cycleIndex, bool last)
    {
        // Exaflares.
        world.Events.Add(cycle.ExaflareCastAt, () =>
        {
            cycle.SnapshotExaflares(LockFacing(cycle.ExaflareTurnAt - cycle.ExaflareCastAt));
            thordan?.Cast(Actions.Shown(ActionId.ExaflaresEdge, 1.1f));
            var starts = cycle.Spots;
            for (var i = 0; i < starts.Length; i++)
                helpers.At(starts[i], cycle.ExaflareRotation(i))?.Cast(Actions.ExaflaresEdgeFirst);
            if (cycleIndex > 0) SwapAfterCast();
        });
        for (var k = 1; k < 6; k++)
        {
            var step = k;
            world.Events.Add(cycle.Step(step), () =>
            {
                foreach (var at in cycle.Explosions(step)) helpers.At(at)?.Cast(Actions.ExaflaresEdgeRest);
            });
        }
        Sword(cycle.InOut1At, cycle.Ice[0]);
        world.Events.Add(cycle.TrinityA[0] - 2.5f, () => PlanCycleTrinitySupport(world, () => thordan, cycleIndex));
        TrinityPair(cycle.TrinityA);

        // Towers.
        var soilQueued = false;
        world.Events.Add(cycle.AkhMornCastAt, () =>
        {
            if (DragonsongFight.Of(world) is { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight)
                fight.AkhMornTankWindow = (world.Events.Elapsed + (cycle.TowerAt[0] - cycle.AkhMornCastAt) - 2.5f,
                    world.Events.Elapsed + (cycle.TowerAt[^1] - cycle.AkhMornCastAt) + 1.2f);
            // The cast animation supplies three local hops and returns to the actor's centre.
            // Its facing must match the same triangle used by the tower checks.
            cycle.SnapshotTowers(LockFacing(cycle.TowerTurnAt - cycle.AkhMornCastAt));
            thordan?.Cast(Actions.Shown(ActionId.AkhMornsEdge, 1.1f));
            SwapAfterCast();
            if (!last) soilQueued = TryPlanTowerSoil(world, () => thordan);
            var spots = cycle.TowerSpots;
            var landings = new[] { (Spot: spots[1], Action: ActionId.AkhMornsEdgeTower, Delay: .9f),
                (Spot: spots[0], Action: ActionId.AkhMornsEdgeSecondTower, Delay: 1.9f),
                (Spot: spots[2], Action: ActionId.AkhMornsEdgeTankTower, Delay: 2.9f) };
            foreach (var (spot, action, delay) in landings)
                helpers.At(spot)?.Cast(TowerAction(action, delay));
        });
        world.Events.Add(cycle.AkhMornCastAt + 2.5f, () => PlanAkhMornDefense(world, () => thordan, cycleIndex, soilQueued));
        for (var h = 1; h < cycle.TowerHits; h++)
        {
            world.Events.Add(cycle.TowerAt[h], () => RepeatTowers(cycle));
        }
        Sword(cycle.InOut2At, cycle.Ice[1]);
        world.Events.Add(cycle.TrinityB[0] - 2.5f, () => PlanPostAkhMornTrinitySupport(world, () => thordan, cycleIndex));
        TrinityPair(cycle.TrinityB);
        if (last) return;

        // The three separate impacts fit in one Bell. Centering it keeps both successive safe spots
        // in the original field while the party moves between them.
        world.Events.Add(cycle.GigaflareAt[0] - 4.5f, () =>
        {
            if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight ||
                !fight.ObservesRaidwide(world, 6f, actionId: ActionId.GigaflaresEdgeAoe[0])) return;
            PlanGigaflareMitigation(world, () => thordan, cycle.Start == 0);
            if (cycle.Start > 0 && DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } ot &&
                fight.RechargingAt(ot, DragonsongFight.Move.Reprisal, world.Events.Elapsed + 4f))
                DragonsongFight.Plan(world, 4f, PartyRole.MainTank, DragonsongFight.Move.Reprisal, () => thordan, patience: 3f);
            if (cycle.Start == 0)
            {
                DragonsongFight.Plan(world, 1.5f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerBig, () => thordan, patience: 3.5f);
                DragonsongFight.Plan(world, 2.5f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => thordan, patience: 8.5f);
            }
            DragonsongFight.Plan(world, 0, PartyRole.RegenHealer, cycle.Start == 0 ? DragonsongFight.Move.LiturgyOfTheBell : DragonsongFight.Move.Asylum, () => thordan, patience: 5.5f);
            DragonsongFight.Plan(world, 2.2f, PartyRole.RegenHealer, DragonsongFight.Move.Plenary, () => thordan, patience: 5.0f);
        });
        // Gigaflares.
        world.Events.Add(cycle.GigaflareCastAt, () =>
        {
            cycle.SnapshotGigaflares(LockFacing(cycle.GigaflareTurnAt - cycle.GigaflareCastAt));
            thordan?.Cast(Actions.Shown(ActionId.GigaflaresEdge, 1.1f));
            SwapAfterCast();
            // The three helper bars start together (8.7/12.7/16.7s). Mogu
            // part 6, 11:01–11:10 shows successive markers during the main
            // cast. Approximate their spacing independently of the impacts.
            for (var i = 0; i < 3; i++)
                helpers.At(cycle.Gigaflare(i))?.Cast(Actions.GigaflaresEdgeAoe with
                {
                    ActionId = ActionId.GigaflaresEdgeAoe[i],
                    Cast = Actions.GigaflaresEdgeAoe.Cast with { OmenDelay = DragonsongP7Cycle.GigaflareOmenDelay(i) },
                });
        });
        Sword(cycle.InOut3At, cycle.Ice[2]);
        TrinityPair(cycle.TrinityC);
    }

    internal bool ExecutingFinalSwords => SwordPhaseActive && (swordCastReleased || thordan!.Casting.ActionId == ActionId.MornAfahsEdge);

    private void StartFinalSwords()
    {
        if (!SwordPhaseActive) return;
        DragonsongZone.Talk(world, thordan, BattleTalkLine.MornAfahsEdge, BNpcNameId.DragonKingThordan);
        var spots = DragonsongP7Cycle.Triangle(LockFacing(DragonsongP7State.FirstSwordDelay + 3 * DragonsongP7State.SwordInterval));
        thordan!.Cast(Actions.Shown(ActionId.MornAfahsEdge));
        for (var i = 0; i < spots.Length; i++)
        {
            swords[i] = helpers.At(spots[i]);
            swords[i]?.Cast(Actions.Shown(ActionId.MornAfahsEdgeFirst + (uint)i));
        }
        firstSwordClean = false;
        assignedPlayers = world.Party.FilledSlots().Where(s => s.member is SimPlayer or SimNetworkPuppet && !world.Party.IsBotDriven(s.member))
            .ToDictionary(s => s.role, s => s.member);
        strategy?.PositionForSwords(world, spots);
    }

    public void OnActionResolved(ActionResolved hit)
    {
        DragonsongFight.Of(world)?.ObservePendingHit(hit, world.Events.Elapsed);
        if (hit.Action.ActionId is not (ActionId.AkhMornsEdgeTower or ActionId.AkhMornsEdgeSecondTower or
            ActionId.AkhMornsEdgeTankTower or ActionId.AkhMornsEdgeTowerRest or ActionId.AkhMornsEdgeTankTowerRest)) return;
        // Inspect exactly the occupants of this damage snapshot, including the opening
        // cast's 0.3s gap between the end of the bar and the visible release.
        if (hit.Hits.Count == 0)
        {
            helpers.At(hit.Origin.Position)?.Cast(new EnemyAction(ActionId.AkhMornsEdgeFail)
            {
                Effects = [EnemyActionEffects.Damage(Severity.Lethal)],
                DeathExplanation = "死亡轮回有空塔",
            });
        }
    }

    public void OnDamageApplied(DamageApplied hit)
    {
        if (hit.ActionId == ActionId.GigaflaresEdgeAoe[1]) DragonsongFight.Of(world)?.RetirePendingHit(hit);
        if (hit.Target.Actor == thordan && hit.Context == world.DamageContext && hit.ActualDelta > 0 &&
            hit.Source?.Actor is ISimPartyMember member && Core.UserActions.LimitBreakHandler.IsMeleeThree(hit.ActionId))
            Core.DiagnosticLog.Info($"[FinalLimitBreak] action={hit.ActionId} seat={member.Role} source={hit.Source.Actor.EntityId:X8} target={hit.Target.Actor.EntityId:X8} before={hit.HealthBefore} after={hit.HealthAfter} damage={hit.ActualDelta}.");
    }

    public void OnActionReleased(ActionReleased release)
    {
        if (release.Sequence == 0 || !SwordPhaseActive || release.Caster.Casting.ActionExecutionId != release.ExecutionId) return;
        if (release.Caster == thordan && release.Action.ActionId == ActionId.MornAfahsEdge)
            swordCastReleased = true;
        var index = Array.IndexOf(swords, release.Caster as SimEnemy);
        if (release.Caster is not SimEnemy || index < 0 || release.Action.ActionId != ActionId.MornAfahsEdgeFirst + (uint)index) return;
        var bit = 1 << index;
        if ((firstSwordMask & bit) != 0 || !swordCastReleased) return;
        firstSwordMask |= bit;
        if (firstSwordMask != 7) return;
        ResolveSwords(0);
        if (SwordPhaseActive) strategy?.AdvanceSwords();
        for (var wave = 1; wave <= 2; wave++)
        {
            var next = wave;
            world.Events.Add(wave * DragonsongP7State.SwordInterval, () => ResolveSwords(next));
        }
    }

    internal static (bool Clean, PartyRole? Missing) SwordEvidence(int wave, bool firstClean, PartyRole[] order,
        PartyRole[] alive, PartyRole[][] towers)
    {
        if (wave is not (0 or 1) || wave == 1 && !firstClean || order.Length != 8 || towers.Length != 3 ||
            order.Distinct().Count() != 8 || order.Any(role => (uint)role >= 8) || alive.Length != 8 - wave * 3 ||
            !alive.ToHashSet().SetEquals(order.Skip(wave * 3))) return default;
        PartyRole? missing = null;
        for (int i = 0; i < towers.Length; i++)
        {
            var expected = order[wave * 3 + i];
            if (towers[i].Length == 1 && towers[i][0] == expected) continue;
            if (towers[i].Length != 0 || missing.HasValue) return default;
            missing = expected;
        }
        return (missing == null, missing);
    }

    private void ResolveSwords(int wave)
    {
        if (!SwordPhaseActive) return;
        var alive = Alive().ToArray();
        var soaked = new List<SimCharacter[]>();
        foreach (var sword in swords)
        {
            if (sword is not { IsActive: true }) return;
            if (wave > 0) sword.Cast(Actions.Shown(ActionId.MornAfahsEdgeRest));
            soaked.Add(alive.Where(m => Vector3.DistanceSquared(Flat(m), Flat(sword)) <= TowerRadius * TowerRadius).ToArray());
        }
        PartyRole? missed = null;
        if (strategy != null && wave is 0 or 1)
        {
            static PartyRole Seat(SimCharacter member) => member is ISimPartyMember seat ? seat.Role : (PartyRole)255;
            var evidence = SwordEvidence(wave, firstSwordClean, strategy.SwordOrder, alive.Select(Seat).ToArray(),
                soaked.Select(t => t.Select(Seat).ToArray()).ToArray());
            if (wave == 0) firstSwordClean = evidence.Clean;
            if (evidence.Missing is { } role && world.Party.Get(role) is { } player && ReferenceEquals(assignedPlayers.GetValueOrDefault(role), player) &&
                alive.Contains(player) && !world.Party.IsBotDriven(player)) missed = role;
        }
        Core.DiagnosticLog.Info($"[MornAfah] wave={wave + 1} occupants={string.Join('/', soaked.Select(t => t.Length))}");
        for (var i = 0; i < soaked.Count; i++)
        {
            var action = wave == 0 ? ActionId.MornAfahsEdgeFirst + (uint)i : ActionId.MornAfahsEdgeRest;
            foreach (var member in soaked[i]) member.Sacrifice(action, "soaked Morn Afah's Edge");
        }
        if (soaked.Any(tower => tower.Length == 0))
        {
            var empty = soaked.FindIndex(tower => tower.Length == 0);
            swords[empty]!.Cast(Actions.Shown(ActionId.MornAfahsEdgeEmpty));
            foreach (var member in Alive().ToArray()) member.Die(ActionId.MornAfahsEdgeEmpty, "an execution tower was empty");
            if (missed is { } seat) world.SimEvents.Meter.Pull?.ReportMissedTower((int)seat, world.Events.Elapsed);
            DragonsongFight.Of(world)?.Progression?.Fail("Morn Afah's Edge: an execution tower was empty.");
        }
        else if (!Alive().Any())
            DragonsongFight.Of(world)?.Progression?.Fail("Morn Afah's Edge: all party members fell to the swords.");
    }

    internal static void PlanCycleTrinitySupport(SimWorld world, Func<SimEnemy?> king, int cycleIndex)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight) return;
        var now = world.Events.Elapsed;
        if (cycleIndex == 0)
        {
            // Both tanks press 20s Rampart at ~18.0s, covering both TrinityA 0 hits and all five Akh Morn 1 hits (~32.3..37.4s),
            // and returning by ~108.0s before Cycle 1 Akh Morn 2 Hit 1 (~111.2s).
            foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
                if (DragonsongFight.AutomaticPartyMember(world, role) is { } tank &&
                    !fight.RechargingAt(tank, DragonsongFight.Move.Rampart, now + 3.5f))
                    DragonsongFight.Plan(world, 1.5f, role, DragonsongFight.Move.Rampart, king, patience: 2.5f);
        }
        else if (cycleIndex == 2 && DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } offTank &&
            !fight.RechargingAt(offTank, DragonsongFight.Move.Rampart, now + 5.5f))
        {
            // The second Trinity lands at ~182.2s and the seventh tank tower at
            // ~198.3s. Use the off-tank's saved 20s Rampart for both windows.
            DragonsongFight.Plan(world, 4.1f, PartyRole.OffTank, DragonsongFight.Move.Rampart, king, patience: 1.8f);
        }
        if (DragonsongFight.AutomaticPartyMember(world, PartyRole.RegenHealer) is { } regen &&
            !fight.RechargingAt(regen, DragonsongFight.Move.TankShield, now + 2f) &&
            world.Party.GetByJobSeat(PartyRole.MainTank)?.FindStatus(1218, regen.GameObjectId) == null)
            DragonsongFight.Plan(world, .4f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, king, PartyRole.MainTank, patience: 3f);
    }

    internal static void PlanPostAkhMornTrinitySupport(SimWorld world, Func<SimEnemy?> king, int cycleIndex)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight) return;
        var now = world.Events.Elapsed;
        if (cycleIndex == 1 && DragonsongFight.AutomaticPartyMember(world, PartyRole.MainTank) is { } mt &&
            !fight.RechargingAt(mt, DragonsongFight.Move.Short, now + .8f))
            DragonsongFight.Plan(world, .5f, PartyRole.MainTank, DragonsongFight.Move.Short, king, patience: 3f);
        if (DragonsongFight.AutomaticPartyMember(world, PartyRole.RegenHealer) is { } regen &&
            !fight.RechargingAt(regen, DragonsongFight.Move.TankShield, now + .8f) &&
            world.Party.GetByJobSeat(PartyRole.MainTank)?.FindStatus(1218, regen.GameObjectId) == null)
            DragonsongFight.Plan(world, .2f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, king, PartyRole.MainTank, patience: 3f);
    }

    internal static PartyRole FinalTowerSupportTarget(bool mainReady, bool offReady) =>
        !mainReady && offReady ? PartyRole.MainTank : PartyRole.OffTank;

    internal static bool TryPlanTowerSoil(SimWorld world, Func<SimEnemy?> king)
    {
        // The first two tower trains finish within 14s of cast start. Waiting for the later
        // defense wave can push Soil's 30s recast past the first Gigaflare impact.
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight ||
            DragonsongFight.AutomaticPartyMember(world, PartyRole.ShieldHealer) is not SimPartyNpc { ClassJob: 28 } scholar ||
            fight.RechargingAt(scholar, DragonsongFight.Move.HealerField, world.Events.Elapsed + 8.9f)) return false;
        DragonsongFight.Plan(world, 0, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, king, patience: 9.5f);
        return true;
    }

    internal static void PlanAkhMornDefense(SimWorld world, Func<SimEnemy?> king, int cycleIndex, bool soilQueued = false)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight) return;
        var now = world.Events.Elapsed;
        void TryPlan(float offset, PartyRole role, DragonsongFight.Move move, PartyRole? on = null, float patience = 4.5f)
        {
            if (DragonsongFight.AutomaticPartyMember(world, role) is not { } actor) return;
            var job = actor is SimPartyNpc bot ? bot.ClassJob : actor.Proxy?.ClassJob ?? 0;
            if (DragonsongFight.Kit.For(job, move) == null ||
                fight.RechargingAt(actor, move, now + offset + MathF.Max(0f, patience - .6f))) return;
            DragonsongFight.Plan(world, offset, role, move, king, on, patience);
        }

        var soloRear = DragonsongP7MoguAi.SoloRear(world, cycleIndex);
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            if (role == soloRear) continue;
            if (DragonsongFight.AutomaticPartyMember(world, role) is not { } tank) continue;
            var job = tank is SimPartyNpc bot ? bot.ClassJob : tank.Proxy?.ClassJob ?? 0;
            if (job is 32 or 37) TryPlan(1.6f, role, DragonsongFight.Move.SecondaryDefense);
            if (job == 32) TryPlan(2.4f, role, DragonsongFight.Move.TankCover, role);
            if (job == 19 && role == PartyRole.MainTank && cycleIndex == 0) TryPlan(1.8f, role, DragonsongFight.Move.Bulwark);
        }
        var reprisalTank = DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } otReprisal &&
            !fight.RechargingAt(otReprisal, DragonsongFight.Move.Reprisal, now + 4.5f)
            ? PartyRole.OffTank : PartyRole.MainTank;
        if (!soilQueued) TryPlan(.5f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, patience: 6.5f);
        // Hit 1 impact lands at offset ~+4.83s and Hit 7 (Cycle 2) lands at ~+12.07s, so 10s debuffs/mitigations go out at +3.0s (covering through +13.0s).
        if (cycleIndex == 0)
        {
            // A central Asylum covers the inward regroup and is back for Gigaflare II.
            TryPlan(.1f, PartyRole.RegenHealer, DragonsongFight.Move.Asylum, patience: 4f);
            TryPlan(3.0f, reprisalTank, DragonsongFight.Move.Reprisal);
            TryPlan(3.0f, PartyRole.CasterDps, DragonsongFight.Move.Addle);
            TryPlan(3.0f, PartyRole.MeleeDpsA, DragonsongFight.Move.Feint);
        }
        else if (cycleIndex == 1)
        {
            TryPlan(3.0f, reprisalTank, DragonsongFight.Move.Reprisal);
            TryPlan(1.4f, PartyRole.RegenHealer, DragonsongFight.Move.HealerBig);
            TryPlan(1.6f, PartyRole.ShieldHealer, DragonsongFight.Move.Illumination);
            TryPlan(3.0f, PartyRole.MeleeDpsB, DragonsongFight.Move.Feint);
        }
        else
        {
            TryPlan(3.0f, reprisalTank, DragonsongFight.Move.Reprisal);
            TryPlan(1.6f, PartyRole.PhysRangedDps, DragonsongFight.Move.RangedParty);
            TryPlan(1.8f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerBig);
            TryPlan(3.0f, PartyRole.MeleeDpsA, DragonsongFight.Move.Feint);
        }

        if (soloRear is { } rear)
        {
            var front = rear == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
            TryPlan(2.65f, rear, DragonsongFight.Move.Invulnerability, patience: 1.45f);
            TryPlan(4.2f, rear, DragonsongFight.Move.TankCover, front);
            TryPlan(11.6f, rear, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(12.2f, rear, DragonsongFight.Move.Equilibrium);
            TryPlan(.1f, front, DragonsongFight.Move.Rampart, patience: 5.5f);
            TryPlan(.9f, front, DragonsongFight.Move.Major, patience: 3.5f);
            TryPlan(1.7f, front, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(2.4f, front, DragonsongFight.Move.Bulwark);
            TryPlan(3.5f, front, DragonsongFight.Move.Short);
            TryPlan(6.2f, front, DragonsongFight.Move.Equilibrium);
            TryPlan(.6f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, front, patience: 1.8f);
            TryPlan(2.5f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, front);
            TryPlan(3.0f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, front);
            return;
        }

        // Shared rear tower on the first train and on explicitly pinned 3/3/2 drills.
        if (cycleIndex == 0)
        {
            TryPlan(.2f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(1.2f, PartyRole.MainTank, DragonsongFight.Move.Rampart, patience: 5.0f);
            // Bloodwhetting needs to land before hit one. A late weave at +3.8s
            // left the first hit uncovered and the tank short on the fifth.
            TryPlan(2.65f, PartyRole.MainTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(5.8f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            TryPlan(1.2f, PartyRole.OffTank, DragonsongFight.Move.Rampart, patience: 5.0f);
            TryPlan(1.8f, PartyRole.OffTank, DragonsongFight.Move.Bulwark, patience: 5.0f);
            TryPlan(3.8f, PartyRole.OffTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(3.0f, PartyRole.OffTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(5.8f, PartyRole.OffTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);
            // Give Holy Sheltron the first 50 Oath. After hit one, a Paladin
            // with another 50 can cover the other tank through the four repeats.
            var interventionPlanned = DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } coveringTank &&
                (coveringTank is SimPartyNpc paladin ? paladin.ClassJob : coveringTank.Proxy?.ClassJob) == 19 &&
                !fight.RechargingAt(coveringTank, DragonsongFight.Move.TankCover, now + 6.9f);
            if (interventionPlanned)
                TryPlan(5.1f, PartyRole.OffTank, DragonsongFight.Move.TankCover, PartyRole.MainTank, patience: 2.4f);
            // A Rampart carried on cooldown from P6 needs a fallback. A Rampart
            // just used for Trinity is also recharging, but already covers this
            // train. Keep the major cooldown for the second train in that case.
            if (DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } firstOffTank &&
                !firstOffTank.ActiveStatuses.Any(status => status.StatusId == 1191) &&
                fight.RechargingAt(firstOffTank, DragonsongFight.Move.Rampart, now + 5.0f))
                TryPlan(1.0f, PartyRole.OffTank, DragonsongFight.Move.Major, patience: 5.0f);

            // Intervention and the Warrior's own recovery cover the main tank's repeats.
            // Stacking Aquaveil there left the Paladin exposed to the fifth hit before the next heal.
            // Check Oath at the weave, not when the tower cast starts. A ready recast
            // alone does not mean the Paladin can pay for both defensive actions.
            var generation = fight.PhaseGeneration;
            world.Events.Add(2.5f, () =>
            {
                if (!ReferenceEquals(DragonsongFight.Of(world), fight) || generation != fight.PhaseGeneration) return;
                var protectPaladin = interventionPlanned &&
                    DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } off &&
                    fight.CanFundFirstTowerIntervention(off) &&
                    DragonsongFight.AutomaticPartyMember(world, PartyRole.MainTank) is { } main &&
                    (main is SimPartyNpc warrior ? warrior.ClassJob : main.Proxy?.ClassJob) == 21 &&
                    !fight.RechargingAt(main, DragonsongFight.Move.Short, now + 4f);
                DragonsongFight.Plan(world, 0f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, king,
                    protectPaladin ? PartyRole.OffTank : PartyRole.MainTank, patience: 4.5f);
            });
            TryPlan(2.8f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, PartyRole.OffTank);
            TryPlan(.6f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, PartyRole.OffTank, patience: 1.4f);
        }
        else if (cycleIndex == 1)
        {
            TryPlan(1.0f, PartyRole.MainTank, DragonsongFight.Move.Major, patience: 5.0f);
            TryPlan(1.4f, PartyRole.MainTank, DragonsongFight.Move.Rampart, patience: 6.5f);
            TryPlan(1.8f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle, patience: 11.5f);
            TryPlan(3.0f, PartyRole.MainTank, DragonsongFight.Move.Bulwark, patience: 5.0f);
            TryPlan(4.0f, PartyRole.MainTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(6.2f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            // OffTank uses fresh 30% Major + Short + Protraction here and saves returned 20% Rampart for all 7 hits of Cycle 2.
            TryPlan(1.0f, PartyRole.OffTank, DragonsongFight.Move.Major, patience: 5.0f);
            TryPlan(3.0f, PartyRole.OffTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(4.0f, PartyRole.OffTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(6.2f, PartyRole.OffTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            TryPlan(3.0f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, PartyRole.OffTank);
            TryPlan(3.0f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, PartyRole.OffTank);
            TryPlan(.6f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, PartyRole.OffTank, patience: 1.4f);
        }
        else
        {
            var mtHasInvuln = DragonsongFight.AutomaticPartyMember(world, PartyRole.MainTank) is { } mt2 &&
                !fight.RechargingAt(mt2, DragonsongFight.Move.Invulnerability, now + 5.5f);
            // P6 Cauterize can leave only the off-tank's Holmgang ready for the final tower.
            var otHasInvuln = DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } ot2 &&
                !fight.RechargingAt(ot2, DragonsongFight.Move.Invulnerability, now + 5.5f);
            var supportTarget = FinalTowerSupportTarget(mtHasInvuln, otHasInvuln);
            TryPlan(1.0f, PartyRole.MainTank, DragonsongFight.Move.Rampart, patience: 10.5f);
            TryPlan(1.4f, PartyRole.MainTank, DragonsongFight.Move.Major, patience: 5.0f);
            if (mtHasInvuln)
            {
                // Damage lands at +4.6..+12.1s. A prompt Holmgang at +1.7 expired before
                // the last impact at 20 Hz. Allow both application delay and a full final hit.
                TryPlan(2.65f, PartyRole.MainTank, DragonsongFight.Move.Invulnerability, patience: 4.5f);
                TryPlan(4.15f, PartyRole.MainTank, DragonsongFight.Move.TankCover, PartyRole.OffTank, patience: 5.0f);
                TryPlan(11.6f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle, patience: 5.0f);
                TryPlan(12.2f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);
            }
            else
            {
                TryPlan(2.2f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle);
                TryPlan(4.15f, PartyRole.MainTank, DragonsongFight.Move.Short, patience: 4.5f);
                TryPlan(6.8f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);
            }

            TryPlan(1.0f, PartyRole.OffTank, DragonsongFight.Move.Rampart, patience: 6.5f);
            TryPlan(1.4f, PartyRole.OffTank, DragonsongFight.Move.Major, patience: 5.0f);
            TryPlan(2.4f, PartyRole.OffTank, DragonsongFight.Move.Bulwark, patience: 6.5f);
            TryPlan(2.4f, PartyRole.OffTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(2.65f, PartyRole.OffTank, DragonsongFight.Move.Invulnerability, patience: 4.5f);
            if (supportTarget == PartyRole.MainTank && DragonsongFight.AutomaticPartyMember(world, PartyRole.OffTank) is { } cover &&
                (cover is SimPartyNpc bot ? bot.ClassJob : cover.Proxy?.ClassJob) == 21)
                TryPlan(4.15f, PartyRole.OffTank, DragonsongFight.Move.TankCover, supportTarget, patience: 4.5f);
            else
                TryPlan(4.15f, PartyRole.OffTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(6.8f, PartyRole.OffTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            TryPlan(4.15f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, mtHasInvuln ? PartyRole.OffTank : PartyRole.MainTank);
            TryPlan(2.4f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, supportTarget);
            TryPlan(.6f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, supportTarget, patience: 1.4f);
        }

        if (DragonsongFight.AutomaticPartyMember(world, PartyRole.ShieldHealer) is { } shielder &&
            (shielder is SimPartyNpc sBot ? sBot.ClassJob : shielder.Proxy?.ClassJob ?? 0) != 28)
            TryPlan(1.6f, PartyRole.ShieldHealer, DragonsongFight.Move.TankShield, PartyRole.OffTank);
    }

    internal static void PlanTrinityTankDefense(SimWorld world, Func<SimEnemy?> king)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight) return;
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            if (DragonsongFight.AutomaticPartyMember(world, role) is not { } tank) continue;
            var defense = fight.RechargingAt(tank, DragonsongFight.Move.Major, world.Events.Elapsed)
                ? DragonsongFight.Move.Rampart : DragonsongFight.Move.Major;
            DragonsongFight.Plan(world, 0, role, defense, king, patience: 3.5f);
            DragonsongFight.Plan(world, 2.5f, role, DragonsongFight.Move.Short, king, patience: 3f);
        }
    }

    internal static void PlanGigaflareMitigation(SimWorld world, Func<SimEnemy?> king, bool first)
    {
        if (!first)
        {
            DragonsongFight.Plan(world, 0, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, king, patience: 6.5f);
            // Leave a full weave window after the first meteor and before the third.
            DragonsongFight.Plan(world, 5.3f, PartyRole.MainTank, DragonsongFight.Move.TankParty, king, patience: 4.8f);
        }
        DragonsongFight.Plan(world, first ? 2f : 4f, first ? PartyRole.PhysRangedDps : PartyRole.CasterDps,
            first ? DragonsongFight.Move.RangedParty : DragonsongFight.Move.Addle, king, patience: 2f);
        DragonsongFight.Plan(world, 4f, first ? PartyRole.MainTank : PartyRole.OffTank, DragonsongFight.Move.Reprisal, king, patience: 3f);
    }

    private SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;
    private IEnumerable<SimCharacter> Alive() => world.Party.ActiveMembers().Where(m => m.IsAlive());
    private static Vector3 Flat(SimCharacter m) => DragonsongHelpers.Flat(m.Position);

    private void Sword(float at, bool ice)
    {
        // DSW2 P7FlamesIceOfAscalon. The same roll owns the visible sword
        // colour, its self-targeted release and the 8y in/out snapshot.
        const float warning = 6.2f;
        world.Events.Add(at - warning, () =>
        {
            if (thordan is { Targetable: true, Dead: false })
                thordan.AddStatusParam(StatusId.GenericMechanic, ice ? 0x12B : 0x12A, warning);
        });
        world.Events.Add(at, () =>
        {
            if (thordan is not { Targetable: true, Dead: false }) return;
            thordan.RemoveStatus(StatusId.GenericMechanic);
            var helper = helpers.At(Flat(thordan), thordan.Rotation);
            helper?.Cast(ice ? Actions.IceOfAscalon : Actions.FlamesOfAscalon, helper);
        });
    }

    internal static (SimCharacter[] Ranks, SimCharacter? Nearest) TrinityTargets(
        SimWorld world, SimCharacter king, SimCharacter? holder)
    {
        var ranks = PartyEnmity.Ordered(world, holder, king as SimEnemy).Take(2).Select(s => s.member).ToArray();
        var center = Flat(king);
        var nearest = world.Party.ActiveMembers().Where(m => m.IsAlive())
            .MinBy(m => Vector3.DistanceSquared(Flat(m), center));
        return (ranks, nearest);
    }

    private void TrinityPair(float[] hits)
    {
        // The strikes are only 4.02s apart. A five-second warning for the
        // second one must not replace a first hit that has not taken HP yet.
        Trinity(hits[0], hits[0] - 5f);
        Trinity(hits[1], hits[0] + Actions.TrinityLight.Timing.DamageDelay);
    }

    private void Trinity(float hitAt, float warnAt)
    {
        var impact = world.Events.Elapsed + hitAt + Actions.TrinityLight.Timing.DamageDelay;
        world.Events.Add(warnAt, () =>
        {
            if (DragonsongFight.Of(world) is { HasFinalRaidPlan90: true, SourceOwnsActions: true } fight)
                fight.TrinityTankImpactAt = impact;
        });
        world.Events.Add(hitAt - 1.07f, () => thordan?.Cast(Actions.Shown(ActionId.Trinity)));
        world.Events.Add(hitAt, () =>
        {
            if (thordan is not { Targetable: true, Dead: false }) return;
            // Mogu 06:22. Take all three targets together. The nearest can also be
            // first or second in enmity if the assigned bait did not come in.
            lastTrinityHolder = FirstTank;
            var (ranks, nearest) = TrinityTargets(world, thordan, Member(lastTrinityHolder.Value));
            if (ranks.Length > 0) helpers.At(Flat(ranks[0]))?.Cast(Actions.TrinityDark, ranks[0]);
            if (ranks.Length > 1) helpers.At(Flat(ranks[1]))?.Cast(Actions.TrinityLight, ranks[1]);
            if (nearest != null) helpers.At(Flat(nearest))?.Cast(Actions.TrinityBoth, nearest);
        });
    }

    private static EnemyAction TowerAction(uint action, float omenDelay = 0f)
    {
        var tankTower = action is ActionId.AkhMornsEdgeTankTower or ActionId.AkhMornsEdgeTankTowerRest;
        // The three opening casts have bars. Subsequent hits are instant.
        // Omen presentation must not change the timing of a damage snapshot.
        var release = action is ActionId.AkhMornsEdgeTowerRest or ActionId.AkhMornsEdgeTankTowerRest
            ? 0f : CastSpec.ActionEffectOffset;
        return new EnemyAction(action)
        {
            Cast = new() { OmenDelay = omenDelay },
            Timing = new() { DamageDelay = release + (tankTower ? .179f : .224f) },
            Effects = [tankTower ? EnemyActionEffects.Damage(Severity.TankBuster)
                : EnemyActionEffects.Damage(split: Distribution.Stack(2, Severity.TankBuster))],
            DeathExplanation = tankTower ? "死亡轮回后方重伤塔" : "死亡轮回普通塔分摊",
        };
    }

    private void RepeatTowers(DragonsongP7Cycle cycle)
    {
        foreach (var spot in cycle.TowerSpots)
        {
            var tanks = spot == cycle.TankTower;
            helpers.At(spot)?.Cast(TowerAction(tanks ? ActionId.AkhMornsEdgeTankTowerRest : ActionId.AkhMornsEdgeTowerRest));
        }
    }

    public void OnRunEnd(SimWorld worldParam)
    {
        helpers.Clear();
        stage.Clear();
    }
}
