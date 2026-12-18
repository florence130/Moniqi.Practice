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
// (three starts, each then forward and both sides 7y a step, 1.9s apart, 6y), Flames/Ice of
// Ascalon, Trinity twice after each mechanic (3y dark on the main tank, light on the off tank, both
// on the nearest other), Akh Morn's Edge towers (4y; the axis one the tanks', the two others shared;
// an empty one wipes), Gigaflare's Edge three times, then Morn Afah's Edge in numerical continuous
// practice. UNVERIFIED: the shared towers needing two, non-tanks
// in the tanks' tower dying.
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
    private readonly HashSet<SimCharacter> struck = [];
    private int trinity;
    private bool landingPending;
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
        state = new DragonsongP7State(world.Rng, cycle => DragonsongP7MoguAi.PlanExaflares(cycle) != null, overrides);
        struck.Clear();
        trinity = 0;
        landingPending = true;
        Array.Clear(swords);
        firstSwordMask = 0;
        swordCastReleased = false;
        strategy = selectedAi == 0 ? new DragonsongP7MoguAi() : null;
        strategy?.Run(state, world);

        world.Events.Add(0f, () =>
        {
            thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.DragonKingThordan, NameId: BNpcNameId.DragonKingThordan, Level: Level,
                Targetable: true, Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(Vector3.Zero, 0f)));
            helpers.Spawn(world, 30);
        });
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

    public void Tick(float delta, float elapsed)
    {
        if (landingPending && thordan is { IsActive: true, Proxy: { Exists: true, IsModelReady: true } })
        {
            landingPending = false;
            thordan.PlayActionTimeline(ActionTimelineId.WarpEnd);
            thordan.ActorControl.PopIn(0);
        }
    }

    private void Stage(DragonsongP7Cycle cycle, int cycleIndex, bool last)
    {
        // Exaflares.
        world.Events.Add(cycle.ExaflareCastAt, () =>
        {
            thordan?.Cast(Actions.Shown(ActionId.ExaflaresEdge, 1.1f));
            foreach (var spot in cycle.Spots) helpers.At(spot)?.Cast(Actions.ExaflaresEdgeFirst);
        });
        for (var k = 1; k < 6; k++)
        {
            var step = k;
            world.Events.Add(cycle.Step(step), () =>
            {
                foreach (var at in cycle.Explosions(step)) helpers.At(at)?.Cast(Actions.ExaflaresEdgeRest);
            });
        }
        world.Events.Add(cycle.InOut1At, () => InOut(cycle.Ice[0]));
        world.Events.Add(cycle.TrinityA[0] - 2.5f, () => PlanCycleTrinitySupport(world, () => thordan, cycleIndex));
        foreach (var t in cycle.TrinityA) Trinity(t);

        // Towers.
        var soilQueued = false;
        world.Events.Add(cycle.AkhMornCastAt, () =>
        {
            if (DragonsongFight.Of(world) is { SourceOwnsActions: true, HasFinalRaidPlan90: true } fight)
                fight.AkhMornTankWindow = (world.Events.Elapsed + (cycle.TowerAt[0] - cycle.AkhMornCastAt) - 2.5f,
                    world.Events.Elapsed + (cycle.TowerAt[^1] - cycle.AkhMornCastAt) + 1.2f);
            // The cast animation supplies three local hops and returns to the actor's centre.
            // Its facing must match the same triangle used by the tower checks.
            thordan?.SetRotation(cycle.Up ? MathF.PI : 0f);
            thordan?.Cast(Actions.Shown(ActionId.AkhMornsEdge, 1.1f));
            if (!last) soilQueued = TryPlanTowerSoil(world, () => thordan);
            var spots = cycle.Spots;
            var landings = new[] { (Spot: spots[1], Action: ActionId.AkhMornsEdgeTower, Delay: .9f),
                (Spot: spots[0], Action: ActionId.AkhMornsEdgeSecondTower, Delay: 1.9f),
                (Spot: spots[2], Action: ActionId.AkhMornsEdgeTankTower, Delay: 2.9f) };
            foreach (var (spot, action, delay) in landings)
                helpers.At(spot)?.Cast(new EnemyAction(action) { Cast = new() { OmenDelay = delay }, Timing = new() { DamageDelay = .63f }, Effects = [EnemyActionEffects.Damage()] });
        });
        world.Events.Add(cycle.AkhMornCastAt + 2.5f, () => PlanAkhMornDefense(world, () => thordan, cycleIndex, soilQueued));
        for (var h = 0; h < cycle.TowerHits; h++)
        {
            var hit = h;
            world.Events.Add(cycle.TowerAt[hit], () => Towers(cycle, hit));
        }
        world.Events.Add(cycle.InOut2At, () => InOut(cycle.Ice[1]));
        world.Events.Add(cycle.TrinityB[0] - 2.5f, () => PlanPostAkhMornTrinitySupport(world, () => thordan, cycleIndex));
        foreach (var t in cycle.TrinityB) Trinity(t);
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
            thordan?.Cast(Actions.Shown(ActionId.GigaflaresEdge, 1.1f));
            for (var i = 0; i < 3; i++)
                helpers.At(cycle.Gigaflares[i])?.Cast(Actions.GigaflaresEdgeAoe with { ActionId = ActionId.GigaflaresEdgeAoe[i] });
        });
        world.Events.Add(cycle.InOut3At, () => InOut(cycle.Ice[2]));
        foreach (var t in cycle.TrinityC) Trinity(t);
    }

    internal bool ExecutingFinalSwords => SwordPhaseActive && (swordCastReleased || thordan!.Casting.ActionId == ActionId.MornAfahsEdge);

    private void StartFinalSwords()
    {
        if (!SwordPhaseActive) return;
        var cycle = state.Cycles[^1];
        DragonsongZone.Talk(world, thordan, BattleTalkLine.MornAfahsEdge, BNpcNameId.DragonKingThordan);
        thordan!.SetRotation(cycle.Up ? MathF.PI : 0f);
        thordan.Cast(Actions.Shown(ActionId.MornAfahsEdge));
        var spots = cycle.Spots;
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

    public void OnActionResolved(ActionResolved hit) => DragonsongFight.Of(world)?.ObservePendingHit(hit, world.Events.Elapsed);

    public void OnDamageApplied(DamageApplied hit)
    {
        if (hit.ActionId == ActionId.GigaflaresEdgeAoe[1]) DragonsongFight.Of(world)?.RetirePendingHit(hit);
        if (hit.Target.Actor == thordan && hit.Context == world.DamageContext && hit.ActualDelta > 0 &&
            hit.Source?.Actor is ISimPartyMember member)
        {
            strategy?.RecordBossDamage(member.Role, hit.ActualDelta);
            if (Core.UserActions.LimitBreakHandler.IsMeleeThree(hit.ActionId))
                Core.DiagnosticLog.Info($"[FinalLimitBreak] action={hit.ActionId} seat={member.Role} source={hit.Source.Actor.EntityId:X8} target={hit.Target.Actor.EntityId:X8} before={hit.HealthBefore} after={hit.HealthAfter} damage={hit.ActualDelta}.");
        }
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
        if (DragonsongFight.AutomaticPartyMember(world, PartyRole.RegenHealer) is { } regen &&
            !fight.RechargingAt(regen, DragonsongFight.Move.TankShield, now + 2f) &&
            world.Party.Get(PartyRole.MainTank)?.HasStatus(1218) != true)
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
            world.Party.Get(PartyRole.MainTank)?.HasStatus(1218) != true)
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

        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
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

        // Staggered 30% Major + 20% Rampart + 20% Bulwark rotation across all three cycles so neither Cycle 0 (when P6 Wyrmsbreath II's 120s Major
        // can still be recharging) nor Cycle 1 (when both P6 Cauterize invulnerabilities are still recharging, ~193s < 240s Holmgang / 420s Hallowed)
        // ever lacks heavy tank mitigation, and Paladin preserves 50 Oath Gauge for its own Holy Sheltron:
        // - Cycle 0 (5 hits): Both tanks have 20% Rampart (from TrinityA 0); MainTank adds Thrill + Short + Equilibrium;
        //                     OffTank adds 20% Bulwark (returns by ~120s for Cycle 2) + Short + Aquaveil + Protraction + Benison (both tanks save 30% Major for Cycle 1).
        // - Cycle 1 (6 hits): Both tanks stack fresh 30% Major + returned 20% Rampart + Short (MainTank Equilibrium; OffTank Aquaveil + Protraction + Benison).
        // - Cycle 2 (7 hits): MainTank uses returned Invulnerability (Holmgang 240s) + Nascent Flash (Move.TankCover) onto OffTank + post-hit Thrill/Equilibrium;
        //                     OffTank stacks returned 20% Bulwark + Short + Aquaveil + Protraction + Benison (+ late-returning Rampart / Major if available).
        if (cycleIndex == 0)
        {
            TryPlan(.2f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(1.2f, PartyRole.MainTank, DragonsongFight.Move.Rampart, patience: 5.0f);
            TryPlan(3.8f, PartyRole.MainTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(5.8f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            TryPlan(1.2f, PartyRole.OffTank, DragonsongFight.Move.Rampart, patience: 5.0f);
            TryPlan(1.8f, PartyRole.OffTank, DragonsongFight.Move.Bulwark, patience: 5.0f);
            TryPlan(3.8f, PartyRole.OffTank, DragonsongFight.Move.Short, patience: 4.5f);
            TryPlan(3.0f, PartyRole.OffTank, DragonsongFight.Move.ThrillOfBattle);
            TryPlan(5.8f, PartyRole.OffTank, DragonsongFight.Move.Equilibrium, patience: 5.5f);

            TryPlan(3.8f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, PartyRole.MainTank);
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

            TryPlan(4.0f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, PartyRole.MainTank);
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
                // Hit 1 lands at ~+4.52s (190.86s) and Hit 7 lands at ~+12.06s (198.40s; 7.54s total span).
                // Requesting 10s Holmgang at +1.7s accounts for up to a full GCD + 0.43s application delay while still covering Hit 7,
                // and 8s buffs (Nascent Flash / Holy Sheltron / Aquaveil) at +4.15s (190.49s..198.49s) cover both Hit 1 and Hit 7.
                TryPlan(1.7f, PartyRole.MainTank, DragonsongFight.Move.Invulnerability, patience: 4.5f);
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
            TryPlan(1.8f, PartyRole.OffTank, DragonsongFight.Move.Invulnerability, patience: 4.5f);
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
            DragonsongFight.Plan(world, 5.8f, PartyRole.MainTank, DragonsongFight.Move.TankParty, king, patience: 2f);
        }
        DragonsongFight.Plan(world, first ? 2f : 4f, first ? PartyRole.PhysRangedDps : PartyRole.CasterDps,
            first ? DragonsongFight.Move.RangedParty : DragonsongFight.Move.Addle, king, patience: 2f);
        DragonsongFight.Plan(world, 4f, first ? PartyRole.MainTank : PartyRole.OffTank, DragonsongFight.Move.Reprisal, king, patience: 3f);
    }

    private SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;
    private IEnumerable<SimCharacter> Alive() => world.Party.ActiveMembers().Where(m => m.IsAlive());
    private static Vector3 Flat(SimCharacter m) => DragonsongHelpers.Flat(m.Position);

    private void Kill(SimCharacter m, uint actionId, string why)
    {
        if (!m.IsAlive() || !struck.Add(m)) return;
        helpers.At(Flat(m))?.Cast(Actions.Fatal(actionId, why), m);
    }

    private void InOut(bool ice) => helpers.At(Vector3.Zero)?.Cast(ice ? Actions.IceOfAscalon : Actions.FlamesOfAscalon);

    private void Trinity(float hitAt)
    {
        var impact = world.Events.Elapsed + hitAt + Actions.TrinityLight.Timing.DamageDelay;
        world.Events.Add(hitAt - 5f, () =>
        {
            if (DragonsongFight.Of(world) is { HasFinalRaidPlan90: true, SourceOwnsActions: true } fight)
                fight.TrinityTankImpactAt = impact;
        });
        world.Events.Add(hitAt - 1.07f, () => thordan?.Cast(Actions.Shown(ActionId.Trinity)));
        world.Events.Add(hitAt, () =>
        {
            trinity++;
            if (Member(PartyRole.MainTank) is { } mt) helpers.At(Flat(mt))?.Cast(Actions.TrinityDark, mt);
            if (Member(PartyRole.OffTank) is { } ot) helpers.At(Flat(ot))?.Cast(Actions.TrinityLight, ot);
            if (Alive().Where(m => m is ISimPartyMember { Role: not (PartyRole.MainTank or PartyRole.OffTank) })
                    .MinBy(m => Flat(m).Length()) is { } nearest)
                helpers.At(Flat(nearest))?.Cast(Actions.TrinityBoth, nearest);
        });
    }

    // Each tower hit is shared by whoever stands in it: the tanks' by tanks only, the others by two
    // or more; an empty tower wipes.
    private void Towers(DragonsongP7Cycle cycle, int hit)
    {
        var alive = Alive().ToList();
        foreach (var spot in cycle.Spots)
        {
            var tanks = spot == cycle.TankTower;
            // The first impact already comes from the cast started with the tower omen.
            if (hit > 0)
                helpers.At(spot)?.Cast(new EnemyAction(tanks ? ActionId.AkhMornsEdgeTankTowerRest : ActionId.AkhMornsEdgeTowerRest)
                { Timing = new() { DamageDelay = .33f }, Effects = [EnemyActionEffects.Damage()] });
            var soakers = alive.Where(m => Vector3.Distance(Flat(m), spot) <= TowerRadius).ToList();
            if (soakers.Count == 0)
            {
                foreach (var m in alive) Kill(m, ActionId.AkhMornsEdgeFail, "an Akh Morn's Edge tower was left empty");
                return;
            }
            foreach (var m in soakers)
            {
                var isTank = m is ISimPartyMember { Role: PartyRole.MainTank or PartyRole.OffTank };
                if (tanks && !isTank)
                    Kill(m, ActionId.AkhMornsEdgeTankTowerRest, "stood in the tanks' Akh Morn's Edge tower");
                else if (!tanks && soakers.Count < 2)
                    Kill(m, ActionId.AkhMornsEdgeTowerRest, "took an Akh Morn's Edge tower alone");
            }
        }
    }

    public void OnRunEnd(SimWorld worldParam)
    {
        helpers.Clear();
        stage.Clear();
        struck.Clear();
    }
}
