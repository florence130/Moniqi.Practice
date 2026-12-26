using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Scenarios.Dragonsong;

// One phase of the fight with real numbers (SimWorld.Numbers while Configuration.DragonsongRealDamage
// is on): the FFLogs hit table, the bosses' HP, who each boss is attacking, and the party's
// cooldown plan.
//
// Enmity. Each boss attacks one tank, its holder. A block names the tank its strategy expects
// (Tank(world, boss, role)). The initial assignment can change through Provoke or the shared
// damage and Shirk table. A bot tank Provokes on the plan.
//
// The plan. What the retail party pressed, from the three kills:
// - Blocks schedule the tanks' moments (Plan, HeelSwap), each read from
//   Sources/DSR/FFLogs/cooldowns.tsv and incoming.tsv and cited where it is scheduled; the healers'
//   cooldowns on the tank under a buster go with them.
// - Every raidwide in Raidwides (DragonsongFight.Plan.cs, from party-plan.tsv) has the mitigation
//   kinds the retail parties had up on it. When the enemy action that cues it starts, one bot able to
//   give each kind presses it, timed to land 2.5s before the hit.
// A bot presses its job's level 90 action when it is free and the action is off cooldown; the human
// player is never pressed for.
//
// Damage. A raidwide's logged HP lost already has the retail party's mitigation in it, so a member
// takes it scaled by the mitigation up now against that (IncomingHit.RetailThrough): the plan
// executed is the logged hit, a kind missing makes it bigger.
//
// Without the switch nothing here runs: Tank returns the strategy's tank and Plan does nothing.
public sealed partial class DragonsongFight(string phase, Dictionary<uint, (uint Tank, uint Other, uint TankLost, uint OtherLost)> hits,
    HashSet<uint> tankDirect) : IDutyNumbers
{
    public enum Move
    {
        // A tank's own.
        Provoke, Invulnerability, Major, Rampart, Short,
        // The party's mitigation kinds (party-plan.tsv).
        Reprisal, Addle, Feint, TankParty, RangedParty, MagickBarrier, HealerField, HealerBig, Illumination,
        // A healer's mitigation and shield on a tank.
        TankCooldown, TankShield,
        // A tank's single-target cooldown on the other tank.
        TankCover, KnockbackResistance, Plenary, ThrillOfBattle, Equilibrium, LiturgyOfTheBell, Asylum, Bulwark, SecondaryDefense,
    }

    // `Cue`: the enemy action that cues the raidwide, `Lead` seconds before it hits (0: the raidwide's
    // own action, whose cast time the handler knows).
    private sealed record Raidwide(uint Cue, float Lead, float Through, Move[] Kinds);

    private sealed record Due(Func<IEnumerable<SimPartyNpc>> Candidates, Move Move, Func<SimEnemy?> Boss, Func<SimCharacter?> Target, float Until, Func<bool>? Valid = null, PartyRole? AssignedRole = null, DragonsongAssignment? RoomAssignment = null);

    // How long an entry waits for its bot to be free (out of a cast or another action) before it is
    // dropped.
    private const float Patience = 2f;

    // A party-wide action reaches the party within 30y (Action sheet EffectRange 30 for every one
    // here but Sacred Soil's 15y field, which the stacked party stands in).
    private const float PartyReach = 30f;

    // A raidwide's cooldowns are pressed to be up this long before it hits.
    private const float RaidwideLead = 2.5f;

    // Cues for raidwides the logs give none (no cast bar ends on the hit): Final Chorus lands 2.3s
    // after Nidhogg's Final Chorus cast opens P3 (DragonsongP3DiveFromGraceState.FinalChorusAt).
    private static readonly Dictionary<uint, (uint Cue, float Lead)> HandCues = new()
    {
        [26377] = (26376, 2.26f),
    };

    private readonly Dictionary<SimEnemy, SimCharacter> holders = [];
    private readonly List<Due> due = [];
    // Completion times of spent charges, in their sequential recharge order.
    private readonly Dictionary<(SimCharacter, uint), List<float>> recharging = [];
    private readonly Dictionary<Raidwide, float> cued = [];
    // Enemies a party member put a debuff on (Reprisal, Addle, Feint): their debuffs count against
    // every hostile hit, as retail's do against the boss's helpers' hits.
    private readonly HashSet<SimCharacter> debuffed = [];

    // Action 3 has one charge and a 60s recast. Each AI seat carries its timer across mechanic blocks.
    private readonly Dictionary<SimCharacter, float> sprintReadyAt = [];
    internal float NavigationSpeed(SimWorld world, SimCharacter member, float distance, bool requestSprint)
    {
        member.LimitSprintSpeed = true;
        if (member.HasStatus(50)) return Core.Game.Ai.AiManager.SprintSpeed;
        var now = world.Events.Elapsed;
        if (member.SimulatedWalk is { AssignToOwner: true } walk)
        {
            if (!requestSprint || distance <= .4f) return Core.Game.Ai.AiManager.RunSpeed;
            walk.RequestSprint(now);
            return Core.Game.Ai.AiManager.SprintSpeed;
        }
        if (requestSprint && distance > .4f && member is ISimPartyMember seat && world.Party.IsBotDriven(member) &&
            member is not SimPartyNpc { AiEnabled: false } && member.IsAlive() && !member.MovementLocked &&
            !member.ActionsLocked && !member.Casting.IsBusy && !world.Party.IsUsingLimitBreak(member) && now >= sprintReadyAt.GetValueOrDefault(member))
        {
            seat.UseSprint(10f);
            if (member.HasStatus(50))
            {
                sprintReadyAt[member] = now + 60f;
                return Core.Game.Ai.AiManager.SprintSpeed;
            }
        }
        return Core.Game.Ai.AiManager.RunSpeed;
    }

    public string Phase => phase;
    internal int PhaseGeneration { get; private set; }

    // Until when (world clock, this phase generation) the shield healer keeps its last Aetherflow stack for a
    // planned Sacred Soil. Set by a scenario (ReserveSoil); read by the source healer's Aetherflow policy.
    private (float Until, int Generation)? soilHeld;
    internal static void ReserveSoil(SimWorld world, float seconds)
    { if (Of(world) is { } fight) fight.soilHeld = (world.Events.Elapsed + seconds, fight.PhaseGeneration); }
    internal bool SoilReserved(SimWorld world)
        => ReferenceEquals(Of(world), this) && soilHeld is { } held && held.Generation == PhaseGeneration && world.Events.Elapsed < held.Until;
    internal const float EyeDiveSoilAt = 48.2f;
    internal const float EyeTankHealDelay = 2f;
    private bool eyeOpeningPlanned;

    internal void PlanEyeOpening(SimWorld world, Func<SimEnemy?> eye)
    {
        if (phase != "P4" || !SourceOwnsActions || !SourceOwnsP1Support || eyeOpeningPlanned) return;
        eyeOpeningPlanned = true;
        ReserveSoil(world, EyeDiveSoilAt + Patience + .5f);
        // Resentment is instant. The reference Scholar pressed Soil at 7.2 / 8.7s before the 10.23s hit.
        var generation = PhaseGeneration;
        var until = world.Events.Elapsed + P4Eyes.DragonsongP4EyesState.ResentmentAt - .7f;
        world.Events.Add(6f, () =>
        {
            if (generation != PhaseGeneration || !ReferenceEquals(Of(world), this)) return;
            foreach (var kind in new[] { Move.TankParty, Move.HealerField })
                due.Add(new(() => Givers(world, kind), kind, eye, () => null, until));
        });
    }

    internal int EyeReservedAetherflow(SimWorld world, Core.Combat.CombatJobModelBridge model)
    {
        if (!eyeOpeningPlanned || !SoilReserved(world) || LogTime(world) is not { } now) return 0;
        bool ReadyBy(string key, float deadline) => now + SecondsToSourceCooldown(model, key) <= deadline;
        var opening = ReadyBy("cd_SACRED_SOIL", P4Eyes.DragonsongP4EyesState.ResentmentAt - .7f);
        var excog = ReadyBy("cd_EXCOGITATION", P4Eyes.DragonsongP4EyesState.ColorsAt + EyeTankHealDelay + Patience);
        var dives = ReadyBy("cd_SACRED_SOIL", EyeDiveSoilAt + Patience);
        return (opening ? 1 : 0) + (excog ? 1 : 0) + (dives ? 1 : 0);
    }

    internal static double SecondsToSourceCooldown(Core.Combat.CombatJobModelBridge model, string key)
        => model.SecondsToNextCharge(key);

    // The HP display still includes hits between their visible snapshot and their damage tick.
    private sealed record PendingImpact(Guid Execution, Core.Game.ActionActorSnapshot Target, uint Action, float At);
    private readonly List<PendingImpact> pendingImpacts = [];
    private readonly Dictionary<SimCharacter, (SimCharacter Caster, long Life, uint Health, float Until)> eyeDirectHeals = [];

    internal void ObservePendingHit(Core.Game.ActionResolved hit, float now)
    {
        if (hit.ExecutionId is not { } execution) return;
        var action = hit.Action.ActionId;
        var eye = Phase == "P4" && action is DragonsongAutoAttack.Id.Eye or DragonsongConstants.ActionId.MirageDiveAoe;
        var secondFlare = HasFinalRaidPlan90 && SourceOwnsActions && action == DragonsongConstants.ActionId.GigaflaresEdgeAoe[1];
        var sharedMorn = Phase == "P6" && SourceOwnsActions && SourceOwnsP6Healing &&
            action == DragonsongConstants.ActionId.AkhMornRest && hit.Hits.Count == 8;
        if (!eye && !secondFlare && !sharedMorn) return;
        pendingImpacts.RemoveAll(hit => hit.At <= now || !hit.Target.IsCurrent);
        foreach (var target in hit.Hits)
            if (Core.Game.ActionActorSnapshot.Capture(target) is { } snapshot &&
                !pendingImpacts.Any(previous => previous.Execution == execution && previous.Target.Actor == target))
                pendingImpacts.Add(new(execution, snapshot, hit.Action.ActionId, now + hit.Action.Timing.DamageDelay));
    }

    internal void RetirePendingHit(Core.Game.DamageApplied hit) =>
        pendingImpacts.RemoveAll(pending => pending.Execution == hit.ExecutionId && pending.Target.Actor == hit.Target.Actor);

    internal IEnumerable<(uint Action, float Remaining)> PendingHits(SimCharacter seat, float now) =>
        pendingImpacts.Where(hit => hit.Target.Actor == seat && hit.At > now && hit.Target.IsCurrent)
            .Select(hit => (hit.Action, hit.At - now));

    internal void ReleasedEyeHeal(SimCharacter caster, SimCharacter seat, float now) =>
        eyeDirectHeals[seat] = (caster, seat.LifeRevision, seat.Health, now + 1f);

    internal bool AnotherEyeHealIncoming(SimCharacter caster, SimCharacter seat, float now) =>
        eyeDirectHeals.TryGetValue(seat, out var heal) && heal.Caster != caster && heal.Until > now &&
        heal.Life == seat.LifeRevision && seat.Health <= heal.Health;

    internal bool SourceOwnsActions { get; set; }
    internal P45Rescue.DragonsongP45RescueScenario? ActiveRescue { get; set; }
    internal AnoMech.Core.Game.ActionActorSnapshot? RescueRecipient { get; set; }
    internal AnoMech.Core.Combat.CombatEncounterRecoveryGrant? RescueRecovery { get; set; }

    internal float? TrinityTankImpactAt { get; set; }
    internal (float Start, float End)? AkhMornTankWindow { get; set; }
    internal float? AkhMornRecoveryRemaining(SimWorld world) =>
        HasFinalRaidPlan90 && AkhMornTankWindow is { } window &&
        world.Events.Elapsed >= window.Start && world.Events.Elapsed < window.End
            ? window.End - world.Events.Elapsed : null;
    internal (float Impact, SimCharacter[] Tanks, bool Second, PartyRole? Solo, (float At, uint Action)? Claw)? TankBreathRecovery { get; set; }
    internal bool UltimateEndSupportPlanned { get; private set; }

    internal void PlanUltimateEndSupport(SimWorld world, Func<SimEnemy?> boss)
    {
        if (phase != "P2" || !SourceOwnsActions || !SourceOwnsP1Support || UltimateEndSupportPlanned) return;
        UltimateEndSupportPlanned = true;
        // TH9 fight 10. Block origin 148.640, physical ranged is the reference Dancer's seat.
        ReserveSoil(world, 10f);
        Plan(world, 155.152f - 148.640f, PartyRole.PhysRangedDps, Move.RangedParty, boss);
        Plan(world, 156.174f - 148.640f, PartyRole.ShieldHealer, Move.HealerField, boss);
        Plan(world, 159.954f - 148.640f, PartyRole.RegenHealer, Move.Plenary, boss);
        Plan(world, 160.267f - 148.640f, PartyRole.OffTank, Move.Reprisal, boss);
        Plan(world, 160.755f - 148.640f, PartyRole.CasterDps, Move.Addle, boss);
    }

    internal bool ThordanOpeningPending { get; private set; }
    internal void ConsumeThordanOpening() => ThordanOpeningPending = false;

    internal (float At, IncomingHit Hit)? AlternativeEndRecovery { get; private set; }

    internal DragonsongFight EnterPhase(string next, Dictionary<uint, (uint Tank, uint Other, uint TankLost, uint OtherLost)> nextHits,
        HashSet<uint> nextTankDirect)
    {
        eyeOpeningPlanned = false;
        eyeDirectHeals.Clear();
        pendingImpacts.Clear();
        TrinityTankImpactAt = null;
        AkhMornTankWindow = null;
        finalPaladin = null;
        TankBreathRecovery = null;
        AlternativeEndRecovery = null;
        UltimateEndSupportPlanned = false;
        RetireP6SupportPlan();
        RetireP1SupportPlan();
        ThordanOpeningPending = phase == "P1.5" && next == "P2";
        thordanPartyRecovered = false;
        if (!RoomProjection) crossedThordan |= ThordanOpeningPending;
        if (ThordanOpeningPending) recharging.Clear();
        logZero = scheduledLogZero = logClockRequestedAt = logClockAppliedAt = null;
        phase = next;
        hits = nextHits;
        tankDirect = nextTankDirect;
        P2Preparing = false;
        OpeningPrecast = false;
        pullAt = null;
        PhaseGeneration++;
        ActiveRescue = null;
        RescueRecipient = null;
        RescueRecovery = null;
        ClearKnockbackObservation();
        HeelMightHolder = null;
        MeteorStrategy = null;
        ThordanEnrageReleaseAt = null;
        NidhoggEnrageReleaseAt = null;
        holders.Clear();
        manualProvokes.Clear();
        due.Clear();
        cued.Clear();
        debuffed.Clear();
        p1Steel.Clear();
        return this;
    }

    public static DragonsongFight? Of(SimWorld world) => world.Numbers as DragonsongFight;

    // Every selected phase spends the actual registered shield amount on confirmed impact.
    bool IDutyNumbers.ConfirmsIncomingDamage => SourceOwnsActions;
    bool IDutyNumbers.OwnsHealingStatusExpiry => SourceOwnsActions && SourceOwnsP1Support;

    internal static uint ForecastRaidwide(uint id) => id switch
    {
        DragonsongConstants.ActionId.HoliestOfHoly or DragonsongConstants.ActionId.PureOfHeart or
        DragonsongConstants.ActionId.AncientQuaga or DragonsongConstants.ActionId.SteepInRage or
        DragonsongConstants.ActionId.Resentment or DragonsongConstants.ActionId.AlternativeEnd => id,
        _ => 0
    };

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
        => phase == "P1" ? DragonsongNumbers.P1Hit(action.ActionId, P1SteelBoosted(caster)) : hits.TryGetValue(action.ActionId, out var a)
            ? new IncomingHit(a.Tank, a.Other, a.TankLost, a.OtherLost, tankDirect.Contains(action.ActionId), RetailThrough(action.ActionId))
                {
                    ReferenceRecipients = action.ActionId switch
                    {
                        DragonsongConstants.ActionId.EyeOfTheTyrant => 5,
                        27974 or 27975 => 8, // P6 Akh Morn
                        27970 or 27972 => 4, // P6 Akh Afah
                        29740 => 2, // P6 Entangled Flames
                        29452 or 29453 or 28054 => 3,
                        29454 or 28055 or 25575 => 2,
                        _ => 0,
                    },
                }
            : null;

    private float RetailThrough(uint actionId)
        => Raidwides.GetValueOrDefault(phase)?.GetValueOrDefault(actionId) is { } r ? r.Through : 1f;

    uint? IDutyNumbers.MaxHealth(uint bnpcBaseId) => DragonsongNumbers.MaxHealth(bnpcBaseId);

    // Selected continuous phase contracts own lethal HP gates; legacy drills retain their floor.
    uint IDutyNumbers.HealthFloor(uint bnpcBaseId) => Progression?.PermitsDeath(bnpcBaseId) == true ? 0u
        : DragonsongNumbers.MaxHealth(bnpcBaseId) is not null ? 1u : 0u;

    IEnumerable<ushort> IDutyNumbers.EnemyDebuffs(SimCharacter caster)
        => caster.ActiveStatusSnapshot.Select(s => s.StatusId)
            // Only the marked enemy and its identified damage helpers inherit Dismantle.
            .Concat(debuffed.Where(e => e.IsActive && !ReferenceEquals(e, caster))
                .SelectMany(e => e.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id != 860)));

    // The tank `boss` attacks: its holder while that tank is alive and seated, else the strategy's
    // `role`, who picks it up.
    public static SimCharacter? Tank(SimWorld world, SimEnemy? boss, PartyRole role)
    {
        if (Of(world) is not { } fight || boss == null) return world.Party.Get(role);
        var expected = fight.ResolveHolder(world, boss, world.Party.Get(role));
        if (expected != null) fight.holders[boss] = expected;
        return expected;
    }

    internal SimCharacter? ResolveHolder(SimWorld world, SimEnemy boss, SimCharacter? assigned)
    {
        if (Holder(boss) is { } held && held.IsAlive() && world.Party.AllMembers().Contains(held)) return held;
        if (!IsThordan(boss) || assigned.IsAlive()) return assigned;
        var other = world.Party.Get(assigned == world.Party.Get(PartyRole.MainTank) ? PartyRole.OffTank : PartyRole.MainTank);
        return other.IsAlive() ? other : null;
    }

    public SimCharacter? Holder(SimEnemy boss) => holders.GetValueOrDefault(boss);

    private bool IsThordan(SimEnemy boss) => Phase == "P2" && boss.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordan;

    internal void SetHolder(SimEnemy boss, SimCharacter tank)
    {
        // A burst after the scripted swap can exceed the proxy table's one-point
        // Provoke lead. Thordan's tank assignment survives ordinary party damage.
        if (IsThordan(boss) && tank is not ISimPartyMember { Role: PartyRole.MainTank or PartyRole.OffTank }) return;
        holders[boss] = tank;
    }

    public void Provoke(SimEnemy boss, SimCharacter tank)
    {
        if (boss.SimEvents?.Listener is IPartyEnmityControl) boss.SimEvents.Threat.Provoke(boss, tank);
        SetHolder(boss, tank);
    }

    private readonly Dictionary<SimEnemy, long> manualProvokes = [];
    private long manualSwap;

    // At scenario time `at`, the bot in `role` presses `move` (against `boss` where it needs one, on
    // the member in `on` for a healer's cooldown on a tank).
    public static void Plan(SimWorld world, float at, PartyRole role, Move move, Func<SimEnemy?> boss, PartyRole? on = null, float patience = Patience)
    {
        // A later manual swap supersedes this instruction, including one already
        // waiting for an animation lock. A new mechanic can issue a fresh plan.
        var requested = Of(world)?.manualSwap ?? 0;
        world.Events.Add(at, () =>
        {
            var seat = world.Party.SwapJobSeat(role);
            if (Of(world) is not { } fight) return;
            bool CurrentSwap() => boss() is { } enemy && fight.manualProvokes.GetValueOrDefault(enemy) <= requested;
            fight.due.Add(new(() => world.Party.Get(seat) is SimPartyNpc bot ? [bot] : [], move, boss,
                () => on is { } r ? world.Party.Get(r) : null, world.Events.Elapsed + patience,
                Valid: move == Move.Provoke ? CurrentSwap : null, AssignedRole: seat));
        });
    }

    // Each healer bot presses `move` on the member in `on` at `at`.
    internal static void Healers(SimWorld world, float at, Move move, PartyRole on, Func<SimEnemy?> boss)
    {
        foreach (var healer in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer })
            Plan(world, at, healer, move, boss, on);
    }

    // Heavenly Heel's tank swap, from the logs (P2 and both P5 Heels, three kills each). Heel is cast
    // on the boss's holder and takes a physical vulnerability; the Ascalon's Mights after it go to
    // whoever holds the boss then.
    // - The other tank Provokes 0.7-1.5s into the cast (P2: 0.7, 0.8; P5: 0.6, 1.0, 1.3, 1.5, 2.9).
    // - The Heel tank presses a short cooldown 1s in (The Blackest Night 0.9-1.0, Heart of Corundum 1.5,
    //   Bloodwhetting) and Reprisal (Heel +1.2-2.8), and an invulnerability where it has one ready
    //   (Superbolide +3.0 in tVrc P2, Holmgang +2.8 in JTYX P5).
    // - The healers put their tank cooldowns and shields on the Heel tank: on every logged Heel hit it
    //   carried two or more of Aquaveil, Divine Benison, Protraction, Exaltation, Intersection,
    //   Excogitation, Haima, Taurochole (`hitbuffs "Heavenly Heel"`).
    // - The other tank, now on the Mights: Rampart +1.2-3.0, its 30% where it is up, a short
    //   cooldown +4.0-5.5; the healers' shields on it before the first Might.
    // - With `provokeBack`, the Heel tank takes the boss back once the Mights are done (P2 Heel
    //   +10.8, +11.9; P5 +11.5).
    internal P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensAi? MeteorStrategy { get; set; }
    internal PartyRole? HeelMightHolder { get; private set; }

    internal static bool CanSoloHeel(SimCharacter tank, DragonsongFight fight, float now) =>
        tank.IsAlive() && (tank is SimPartyNpc { NavigationEnabled: true } || tank is SimPlayer && DebugBotControl.Enabled) &&
        !tank.ActionsLocked && P1Job(tank) is 19 or 21 &&
        !fight.RechargingAt(tank, Move.Invulnerability, now);

    internal static bool NeedsEarlyHeelInvulnerability(SimCharacter tank, SimEnemy boss, IDutyNumbers numbers, float untilSnapshot)
    {
        if (numbers.Hit(DragonsongActions.HeavenlyHeel, boss) is not { } hit) return true;
        var statuses = tank.ActiveStatusSnapshot.Where(s => s.RemainingTime > untilSnapshot).Select(s => s.StatusId)
            .Concat(boss.ActiveStatusSnapshot.Where(s => s.RemainingTime > untilSnapshot).Select(s => s.StatusId));
        var amount = hit.For(tank) * numbers.HpScale(tank) * (1f + IncomingDamage.Variance);
        foreach (var id in statuses.Distinct())
            if (Core.UserActions.Mitigation.ByStatusId.TryGetValue(id, out var m))
                amount *= (1 - m.Damage) * (1 - m.Physical);
        var expiringShield = tank.ActiveStatusSnapshot.Any(s => s.RemainingTime <= untilSnapshot &&
            Core.UserActions.Mitigation.ByStatusId.TryGetValue(s.StatusId, out var m) && m.IsShield);
        return MathF.Ceiling(amount) >= tank.Health + (expiringShield ? 0L : tank.ConfirmedShieldHp);
    }

    // Both tanks lead a Cauterize lane about three minutes after the final P5 Heel.
    // Lock Heel on PLD, then let WAR take the three Mights without physical vulnerability.
    internal static void PlanFinalHeel(SimWorld world, float castAt, Func<SimEnemy?> boss)
    {
        const float preparation = 6f;
        const PartyRole paladin = PartyRole.OffTank, warrior = PartyRole.MainTank;
        world.Events.Add(castAt - preparation, () =>
        {
            if (Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight ||
                boss() is not { } enemy || world.Party.Get(paladin) is not SimPartyNpc { ClassJob: 19 } pld ||
                world.Party.Get(warrior) is not SimPartyNpc { ClassJob: 21 } war ||
                !world.Party.IsBotDriven(pld) || !world.Party.IsBotDriven(war) || !pld.IsAlive() || !war.IsAlive())
            {
                PlanHeel(world, preparation, boss, provokeBack: false, allowPrecastProvoke: true);
                return;
            }
            if (Tank(world, enemy, warrior) != pld) Plan(world, 0, paladin, Move.Provoke, boss, patience: 4f);
            Plan(world, 2f, paladin, Move.Major, boss);
            Plan(world, 4f, warrior, Move.Major, boss, patience: 3f);
            world.Events.Add(preparation, () =>
            {
                if (Tank(world, enemy, warrior) != pld)
                {
                    PlanHeel(world, 0, boss, provokeBack: false);
                    return;
                }
                fight.HeelMightHolder = warrior;
                Plan(world, .8f, warrior, Move.Provoke, boss, patience: 4f);
                Plan(world, 0, paladin, Move.Reprisal, boss);
                Plan(world, 0, PartyRole.MeleeDpsA, Move.Feint, boss);
                Healers(world, 0, Move.TankCooldown, paladin, boss);
                Plan(world, .8f, PartyRole.RegenHealer, Move.TankShield, boss, paladin);
                Plan(world, 1.6f, paladin, Move.Short, boss);

                Plan(world, 2f, warrior, Move.Rampart, boss);
                Plan(world, 3.1f, warrior, Move.ThrillOfBattle, boss);
                Healers(world, 4.2f, Move.TankShield, warrior, boss);
                Plan(world, 5.6f, warrior, Move.Short, boss);
                Plan(world, 6.4f, paladin, Move.TankCover, boss, warrior);
                Plan(world, 8.4f, warrior, Move.Equilibrium, boss);
            });
        });
    }

    // The two Heels are about 84 s apart. Cauterize follows the first by only 269 s,
    // so neither Hallowed Ground nor Living Dead can recharge in this pairing.
    private static bool ReserveDivePair(SimWorld world, SimEnemy? boss) =>
        Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true, Progression.HasSurrenderGate: true } &&
        boss != null && world.Party.Get(PartyRole.MainTank) is SimPartyNpc { ClassJob: 19 } pld &&
        world.Party.Get(PartyRole.OffTank) is SimPartyNpc { ClassJob: 32 } drk &&
        world.Party.IsBotDriven(pld) && world.Party.IsBotDriven(drk) && pld.IsAlive() && drk.IsAlive() &&
        Tank(world, boss, PartyRole.MainTank) == pld;

    internal static void PlanHeel(SimWorld world, float castAt, Func<SimEnemy?> boss, bool provokeBack, bool allowPrecastProvoke = false)
    {
        if (provokeBack && castAt >= 8f && Of(world)?.Phase == "P5")
            world.Events.Add(castAt - 8f, () =>
            {
                if (!ReserveDivePair(world, boss())) return;
                Plan(world, 0, PartyRole.MainTank, Move.Rampart, boss);
                Plan(world, 0, PartyRole.OffTank, Move.Rampart, boss);
                Plan(world, 4f, PartyRole.MainTank, Move.Bulwark, boss);
            });
        if (allowPrecastProvoke && castAt >= 3.8f)
            world.Events.Add(castAt - 3.8f, () =>
            {
                if (Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight ||
                    boss() is not { } enemy || Tank(world, enemy, PartyRole.MainTank) is not { } holder || holder is not ISimPartyMember holderSeat ||
                    !world.Party.IsBotDriven(holder)) return;
                if (ReserveDivePair(world, enemy))
                {
                    if (!provokeBack) Plan(world, 0, holderSeat.Role, Move.Major, boss, patience: 3f);
                    Plan(world, 2f, PartyRole.OffTank, Move.TankCover, boss, PartyRole.MainTank);
                    return;
                }
                if (CanSoloHeel(holder, fight, world.Events.Elapsed)) return;
                var other = holderSeat.Role == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
                if (world.Party.Get(other) is { } replacement && world.Party.IsBotDriven(replacement) &&
                    CanSoloHeel(replacement, fight, world.Events.Elapsed))
                    Plan(world, 0, other, Move.Provoke, boss, patience: 2.5f);
                else if (fight.Phase == "P5" && !provokeBack)
                {
                    // The first Heel can consume Hallowed Ground. The holder needs a major
                    // before the second snapshot even when the other tank covers all three Mights.
                    Plan(world, 0, holderSeat.Role, Move.Major, boss, patience: 3f);
                    if (P1Job(holder) == 19) Plan(world, 1.2f, holderSeat.Role, Move.Bulwark, boss);
                }
            });
        world.Events.Add(castAt, () =>
        {
            var fight = Of(world);
            if (fight != null) fight.HeelMightHolder = null;
            if (fight is not { SourceOwnsActions: true, SourceOwnsP1Support: true } || boss() is not { } enemy ||
                Tank(world, enemy, PartyRole.MainTank) is not { } tank || tank is not ISimPartyMember tankSeat || !world.Party.IsBotDriven(tank) ||
                ReserveDivePair(world, enemy) || !CanSoloHeel(tank, fight, world.Events.Elapsed))
            {
                if (fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } && boss() is { } current &&
                    fight.Holder(current) is ISimPartyMember { Role: PartyRole.OffTank })
                {
                    fight.HeelMightHolder = PartyRole.MainTank;
                    GuardSwapMights(world, 0, boss, PartyRole.MainTank, provokeBack);
                    // A human taking Heel keeps it through +3.7. Leave time to
                    // acquire the following Mights at +7.2 using normal admission.
                    Plan(world, world.Party.IsBotDriven(fight.Holder(current)!) ? .8f : 4f, PartyRole.MainTank, Move.Provoke, boss);
                    Plan(world, 1f, PartyRole.OffTank, Move.Short, boss);
                    Plan(world, 1.2f, PartyRole.MainTank, Move.Rampart, boss);
                    Plan(world, 3f, PartyRole.MainTank, Move.Major, boss);
                    Plan(world, 4.5f, PartyRole.MainTank, Move.Short, boss);
                    Healers(world, 1f, Move.TankCooldown, PartyRole.OffTank, boss);
                    Healers(world, 4f, Move.TankShield, PartyRole.MainTank, boss);
                }
                else HeelSwap(world, 0, boss, provokeBack);
                return;
            }
            var other = tankSeat.Role == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
            fight.HeelMightHolder = tankSeat.Role;
            var start = world.Events.Elapsed;
            Plan(world, 0, other, Move.TankCover, boss, tankSeat.Role);
            Healers(world, 0, Move.TankCooldown, tankSeat.Role, boss);
            Plan(world, .1f, PartyRole.ShieldHealer, Move.TankShield, boss, tankSeat.Role);
            Plan(world, .2f, PartyRole.RegenHealer, Move.TankShield, boss, tankSeat.Role);
            Plan(world, .3f, other, Move.Reprisal, boss);
            world.Events.Add(1.05f, () =>
            {
                var early = NeedsEarlyHeelInvulnerability(tank, enemy, fight, 2.7f);
                Core.DiagnosticLog.Info($"[DragonsongHeel] {tankSeat.Role} {P1Job(tank)} hp={tank.Health} barrier={tank.ConfirmedShieldHp} early={early}.");
                // Cover both the Heel snapshot at +3.7 and the last P5 Might at +10.46.
                var earlyDelay = fight.Phase == "P5" && P1Job(tank) == 21 && provokeBack ? .85f : 0f;
                Plan(world, early ? earlyDelay : 3.8f, tankSeat.Role, Move.Invulnerability, boss, patience: early ? 1.35f : .95f);
            });
            world.Events.Add(6.0f, () =>
            {
                var remaining = tank.FindStatus(P1Job(tank) == 19 ? (ushort)82 : (ushort)409, tank.GameObjectId)?.RemainingTime ?? 0;
                Core.DiagnosticLog.Info($"[DragonsongHeel] {tankSeat.Role} invulnerability remaining={remaining:F2}, holder={fight.Holder(enemy)?.EntityId:X} at {world.Events.Elapsed:F3}.");
                if (remaining > start + 10.65f - world.Events.Elapsed && tank.IsAlive() && fight.Holder(enemy) == tank) return;
                fight.HeelMightHolder = other;
                Plan(world, 0, other, Move.Provoke, boss);
                Plan(world, 0, other, Move.Short, boss);
                Healers(world, 0, Move.TankShield, other, boss);
                if (provokeBack && tankSeat.Role == PartyRole.MainTank) Plan(world, 5.5f, tankSeat.Role, Move.Provoke, boss);
            });
            if (provokeBack && tankSeat.Role == PartyRole.OffTank) Plan(world, 11.5f, PartyRole.MainTank, Move.Provoke, boss);
        });
    }

    private static void GuardSwapMights(SimWorld world, float castAt, Func<SimEnemy?> boss, PartyRole holder, bool provokeBack, bool reserveDive = false)
    {
        if (Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight ||
            !(fight.Phase == "P5" && (!provokeBack || reserveDive) || fight.Phase == "P2" && provokeBack) ||
            world.Party.Get(holder) is not { } tank || !world.Party.IsBotDriven(tank)) return;
        var other = holder == PartyRole.MainTank ? PartyRole.OffTank : PartyRole.MainTank;
        // Both majors can still be down after Strength. Keep the reference WAR/PLD swap intact.
        if (fight.Phase == "P2" && world.Party.Get(PartyRole.MainTank) is { } mt && P1Job(mt) == 21 &&
            world.Party.Get(PartyRole.OffTank) is { } ot && P1Job(ot) == 19) return;
        if (P1Job(tank) == 21) Plan(world, castAt + 3.9f, holder, Move.ThrillOfBattle, boss);
        if (!reserveDive) Plan(world, castAt + 2.5f, holder, Move.Reprisal, boss, patience: 3f);
        Plan(world, castAt + 3.5f, PartyRole.MeleeDpsA, Move.Feint, boss, patience: 3f);
        if (P1Job(tank) == 32) Plan(world, castAt + 4.1f, holder, Move.TankCover, boss, holder, patience: 2f);
        if (P1Job(tank) == 21) Plan(world, castAt + 8.5f, holder, Move.Equilibrium, boss);
        if (world.Party.Get(other) is { } partner && P1Job(partner) is 19 or 32)
            Plan(world, castAt + 5.1f, other, Move.TankCover, boss, holder, patience: 3f);
    }

    public static void HeelSwap(SimWorld world, float castAt, Func<SimEnemy?> boss, bool provokeBack)
    {
        var reserveDive = Of(world)?.Progression?.HasSurrenderGate == true && ReserveDivePair(world, boss());
        GuardSwapMights(world, castAt, boss, PartyRole.OffTank, provokeBack, reserveDive);
        if (reserveDive)
        {
            Plan(world, castAt, PartyRole.MainTank, Move.Reprisal, boss);
            if (!provokeBack) Plan(world, castAt + 1.9f, PartyRole.MainTank, Move.Rampart, boss);
        }
        var manualHeel = boss() is { } enemy && Of(world) is { } current && current.manualProvokes.ContainsKey(enemy) &&
            current.Holder(enemy) is { } holder && !world.Party.IsBotDriven(holder);
        Plan(world, castAt + (manualHeel ? 4f : .8f), PartyRole.OffTank, Move.Provoke, boss);
        // The Heel tank's short cooldown at +1.0, or, where that cooldown (25s, spent on the Dragon's Rage /
        // Wrath hits 20-21s before) cannot be back by the hit (+3.7), its invulnerability at once, as tVrc
        // P2's GNB (Superbolide +3.0). A status lands ~0.8s after the press in game, so the choice is made
        // here: Holmgang chosen at +2.6 went out at +3.06 and landed after the hit (game run 2026-11-13 22:28).
        world.Events.Add(castAt + 1.0f, () =>
        {
            if (Of(world) is not { } fight || world.Party.Get(PartyRole.MainTank) is not { } tank || !world.Party.IsBotDriven(tank) || !tank.IsAlive()) return;
            var now = world.Events.Elapsed;
            var invulnerable = !reserveDive && fight.RechargingAt(tank, Move.Short, now + 2.7f);
            Plan(world, 0, PartyRole.MainTank, invulnerable ? Move.Invulnerability : Move.Short, boss, patience: invulnerable ? 1.9f : Patience);
        });
        // Fallback at +1.9: neither the short nor the invulnerability went out (refused, or its earlier press
        // not planned, so not tracked) and no short status is up.
        if (!reserveDive) world.Events.Add(castAt + 1.9f, () =>
        {
            if (Of(world) is not { } fight || world.Party.Get(PartyRole.MainTank) is not { } tank || !world.Party.IsBotDriven(tank) || !tank.IsAlive()) return;
            var now = world.Events.Elapsed;
            if (fight.PressedWithin(tank, Move.Short, now, 2f) || fight.PressedWithin(tank, Move.Invulnerability, now, 2f) ||
                fight.due.Any(d => d.Move == Move.Invulnerability && d.AssignedRole == PartyRole.MainTank) ||
                Kit.For(P1Job(tank), Move.Short) is { } shortCd && shortCd.Statuses.Any(s => tank.HasStatus(s.Status))) return;
            Plan(world, 0, PartyRole.MainTank, Move.Invulnerability, boss, patience: 1.0f);
        });
        if (!reserveDive || !provokeBack) Plan(world, castAt + 1.2f, PartyRole.OffTank, Move.Rampart, boss);
        // A Glare begun at Heel +1.1 can delay both effects past the +3.7 snapshot.
        var earlyWhiteMage = Of(world) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            world.Party.Get(PartyRole.RegenHealer) is SimPartyNpc { ClassJob: 24 } whm && world.Party.IsBotDriven(whm);
        Plan(world, castAt + (earlyWhiteMage ? 0 : 1.5f), PartyRole.RegenHealer, Move.TankCooldown, boss, PartyRole.MainTank,
            patience: earlyWhiteMage ? 2.6f : Patience);
        Plan(world, castAt + 1.5f, PartyRole.ShieldHealer, Move.TankCooldown, boss, PartyRole.MainTank);
        if (!reserveDive || !provokeBack) Plan(world, castAt + 2.0f, PartyRole.OffTank, Move.Major, boss);
        Plan(world, castAt + (earlyWhiteMage ? .7f : 2.2f), PartyRole.RegenHealer, Move.TankShield, boss, PartyRole.MainTank);
        if (!reserveDive) Plan(world, castAt + 2.8f, PartyRole.MainTank, Move.Reprisal, boss);
        // The shield healer's (Excogitation, 45s) goes to the Mights tank (TH9 P2: +4.5 on the GNB), and
        // that tank's short cooldown at +5.5 (TH9 Heart of Corundum) so its 4s part covers the first two
        // Mights (+7.2, +8.85). Earlier, Excogitation went on the Heel tank and the Mights tank died to
        // the third Might (game run 2026-11-13 22:00).
        Plan(world, castAt + 4.5f, PartyRole.ShieldHealer, Move.TankShield, boss, PartyRole.OffTank);
        Plan(world, castAt + 5.5f, PartyRole.OffTank, Move.Short, boss);
        // Cure II on the Heel tank can keep the healer busy past +7.5. A charge
        // after the first Might can still protect the Warrior from the next two.
        var warriorSwap = earlyWhiteMage && world.Party.Get(PartyRole.OffTank) is SimPartyNpc { ClassJob: 21 } war &&
            world.Party.IsBotDriven(war);
        Plan(world, castAt + 5.5f, PartyRole.RegenHealer, Move.TankShield, boss, PartyRole.OffTank,
            patience: warriorSwap ? 3.5f : Patience);
        if (provokeBack) Plan(world, castAt + 11.3f, PartyRole.MainTank, Move.Provoke, boss);
    }

    // The heals that wait on their holder's HP: below half after a hit, Excogitation (status 1220)
    // and Catharsis of Corundum (2685) heal and go. Their amounts are the logged ones as a share of
    // the tank's max HP, on the opening P2 Mights: Excogitation 32,474 and 31,153 on 98,450 and
    // 97,862 (0.32), Catharsis 15,400 and 17,225 (0.165). Their run-out heals are left out.
    private static readonly (ushort Status, float Share)[] BelowHalf = [(1220, 0.32f), (2685, 0.165f)];

    // The logged party's max HP by role, the median of each job in the three kills: tanks 97,320-
    // 99,211, melee 68,072-69,643, physical ranged 68,128-68,687, casters 60,546-62,393, healers
    // 56,196-62,393. The bots' (Codex's combat presets) are 13-14% lower: WAR 84,760, healers and
    // BLM 53,183, DRG 59,437, BRD 56,675. Their own heals are on that scale, so a bot's hits are
    // scaled by its max HP over the logged one: each takes the share of HP it took in retail. The
    // same benchmark in the local seat uses that role calibration too. Actual equipment uses logged amounts.
    private static float LoggedMaxHp(PartyRole role) => role switch
    {
        PartyRole.MainTank or PartyRole.OffTank => 98_432f,
        PartyRole.RegenHealer or PartyRole.ShieldHealer => 61_980f,
        PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => 68_550f,
        PartyRole.PhysRangedDps => 68_687f,
        _ => 61_688f,
    };

    internal SimPlayer? BenchmarkPlayer { get; set; }

    float IDutyNumbers.HpScale(SimCharacter target)
        => target is ISimPartyMember seat && target.BaseMaxHealth > 0 &&
           (target is SimPartyNpc or SimNetworkPuppet || ReferenceEquals(target, BenchmarkPlayer))
            ? target.BaseMaxHealth / LoggedMaxHp(seat.Role) : 1f;

    void IDutyNumbers.Damaged(SimCharacter target)
    {
        if (SourceOwnsActions)
        {
            // Which statuses a tank carried into each hit (mitigation checks against the logged hits).
            if (DamageCheck.IsTank(target))
                Core.DiagnosticLog.Info($"[DragonsongFight] {(target as SimPartyNpc)?.Role.ToString() ?? "the player"} hit to {target.Health}/{target.MaxHealth}; " +
                    $"statuses {string.Join(",", target.ActiveStatusSnapshot.Select(s => s.StatusId))}.");
            return;
        }
        if (DamageCheck.IsTank(target))
            Core.DiagnosticLog.Info($"[DragonsongFight] {(target as SimPartyNpc)?.Role.ToString() ?? "the player"} at {target.Health}/{target.MaxHealth}" +
                $"{string.Concat(BelowHalf.Where(b => target.FindStatus(b.Status) != null).Select(b => ", holding " + b.Status))}.");
        if (target.Health * 2 >= target.MaxHealth) return;
        foreach (var (status, share) in BelowHalf)
        {
            if (target.FindStatus(status) == null) continue;
            target.RemoveStatus(status);
            var healed = target.ApplyHealing((uint)MathF.Round(share * target.MaxHealth));
            Core.DiagnosticLog.Info($"[DragonsongFight] {(target as SimPartyNpc)?.Role.ToString() ?? "the player"} below half: status {status} healed {healed}.");
        }
    }

    // An enemy action starting (from EnemyActionHandler): the raidwide it cues gets its mitigation,
    // each kind from one bot able to give it, pressed to be up RaidwideLead before the hit.
    void IDutyNumbers.ActionStarted(EnemyAction action, SimCharacter caster, float resolvesIn, SimWorld world)
    {
        Progression?.ObserveStart(action, caster);
        // The twin kill moves this interlude. Anchor recovery to the Shockwave the party actually sees.
        if (phase == "P6" && SourceOwnsActions && SourceOwnsP6Healing && action.ActionId == DragonsongConstants.ActionId.ShockwaveP7 &&
            Hit(DragonsongActions.AlternativeEnd, caster) is { } incoming)
            AlternativeEndRecovery = (world.Events.Elapsed + P6Dragons.DragonsongP6State.AlternativeEndAt -
                P6Dragons.DragonsongP6State.ShockwaveAt + DragonsongActions.AlternativeEnd.Timing.DamageDelay, incoming);
        if (Raidwides.GetValueOrDefault(phase) is not { } plans) return;
        var now = world.Events.Elapsed;
        foreach (var (id, plan) in plans)
        {
            if (plan.Kinds.Length == 0 || id == 25534 && UltimateEndSupportPlanned) continue;
            if (eyeOpeningPlanned && id == DragonsongConstants.ActionId.Resentment) continue;
            var p6AkhMorn = phase == "P6" && id is 27974 or 27975;
            if (p6AkhMorn && SourceOwnsP6Healing) continue;
            var (cue, cueLead) = HandCues.GetValueOrDefault(id, (plan.Cue, plan.Lead));
            var p6BlizzardCue = phase == "P6" && cue == 29751 && action.ActionId == cue;
            if (p6BlizzardCue && SourceOwnsP6Healing) continue;
            var lead = cue == action.ActionId && cueLead > 0 ? cueLead : id == action.ActionId ? resolvesIn : -1f;
            if (lead < 0 || cued.GetValueOrDefault(plan, float.MinValue) > now - 8f) continue;
            cued[plan] = now;
            var boss = caster as SimEnemy;
            var plannedLead = SourceOwnsActions ? 3.5f : RaidwideLead;
            var at = MathF.Max(0f, lead - plannedLead);
            // Alternative End has only a short warning. Dispatch immediately while its own cast is active.
            var deadline = phase == "P6" && SourceOwnsP6Healing && id == DragonsongConstants.ActionId.AlternativeEnd && action.ActionId == id
                ? now + lead : now + lead - .7f;
            Func<bool>? valid = p6AkhMorn || p6BlizzardCue ? () => !SourceOwnsP6Healing : null;
            foreach (var kind in plan.Kinds)
                world.Events.Add(at, () =>
                {
                    if (valid?.Invoke() == false) return;
                    if (phase == "P5" && SourceOwnsActions && SourceOwnsP1Support && id == DragonsongConstants.ActionId.AncientQuaga &&
                        kind == Move.RangedParty && world.Party.GetByJobSeat(PartyRole.PhysRangedDps) is SimPartyNpc { ClassJob: 23 } bard &&
                        PressedWithin(bard, kind, world.Events.Elapsed, 10f)) return;
                    due.Add(new(() => Givers(world, kind), kind, () => boss is { IsActive: true, Dead: false } ? boss : Boss(world), () => null,
                        SourceOwnsActions ? deadline : world.Events.Elapsed + Patience, valid));
                });
        }
    }

    // A bot whose job gives `kind` and has it off cooldown.
    private static IEnumerable<SimPartyNpc> Givers(SimWorld world, Move kind)
        => world.Party.AllMembers().OfType<SimPartyNpc>().Where(b => b.IsAlive() && world.Party.IsBotDriven(b))
            .Where(b => Kit.For(b.ClassJob, kind) != null);

    internal bool ObservesRaidwide(SimWorld world, float within, Move? required = null, uint? actionId = null)
    {
        if (!ReferenceEquals(Of(world), this) || within <= 0 || Raidwides.GetValueOrDefault(phase) is not { } plans) return false;
        foreach (var caster in world.Children.OfType<SimEnemy>())
        {
            var cast = caster.Casting;
            if (SourceOwnsP6Healing && phase == "P6" && cast.ActionId == 29751) continue;
            var proxy = caster.Proxy;
            if (actionId is { } expected && cast.ActionId != expected) continue;
            if (!caster.IsAlive() || proxy is not { Exists: true, IsCasting: true, TotalCastTime: > 0 } ||
                proxy.EntityId != caster.EntityId || proxy.CastActionId != cast.ActionId) continue;
            var remaining = proxy.TotalCastTime - proxy.CurrentCastTime;
            if (!float.IsFinite(remaining) || remaining <= 0 || remaining > within) continue;
            foreach (var (id, plan) in plans)
                if (!(SourceOwnsP6Healing && phase == "P6" && id is 27974 or 27975 &&
                      (cast.ActionId != 27974 || !TryObserveP6AkhMorn(world, within, out var observed, out _) || !ReferenceEquals(observed, caster))) &&
                    (id == cast.ActionId || plan.Cue == cast.ActionId || HandCues.GetValueOrDefault(id).Cue == cast.ActionId) &&
                    (required == null || plan.Kinds.Contains(required.Value))) return true;
        }
        return false;
    }

    private static bool AutomaticTeammate(SimWorld world, SimCharacter member) =>
        member is SimPartyNpc { NavigationEnabled: true } && world.Party.IsBotDriven(member) ||
        member is SimNetworkPuppet { BotDriven: true } && Of(world) is { RoomProjection: true };

    internal static SimCharacter? AutomaticPartyMember(SimWorld world, PartyRole role)
    {
        var member = world.Party.GetByJobSeat(role);
        return member != null && member.IsAlive() && world.Party.IsBotDriven(member) &&
            (AutomaticTeammate(world, member) || member is SimPlayer && Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true })
            ? member : null;
    }

    // Whether `move` of `bot` is still recharging at `at` (no charge back by then), and whether it went out within
    // `seconds` before `now`. Neither changes the bookkeeping.
    internal bool RechargingAt(SimCharacter bot, Move move, float at)
        => Kit.For(P1Job(bot), move) is { } a && recharging.TryGetValue((bot, a.ActionId), out var back) && back.Count(t => t > at) >= a.Charges;
    private bool PressedWithin(SimCharacter bot, Move move, float now, float seconds)
        => Kit.For(P1Job(bot), move) is { } a && recharging.TryGetValue((bot, a.ActionId), out var back) && back.Any(t => t - a.Recast > now - seconds);

    private bool Ready(SimCharacter bot, Kit.Action action, float now)
    {
        if (!recharging.TryGetValue((bot, action.ActionId), out var back)) return true;
        back.RemoveAll(t => t <= now);
        return back.Count < action.Charges;
    }

    // The boss the party fights now, for a debuff whose cue came from a helper.
    private static SimEnemy? Boss(SimWorld world) => DragonsongPartyCombat.Target(world);

    // The human player's Provoke moves enmity like a bot's; their Reprisal, Addle or Feint counts
    // against every hostile hit like a bot's.
    public void OnPlayerAction(PlayerAction action, SimWorld world)
    {
        if (world.Party.Player is { } player) OnMemberAction(player, action, world);
    }

    public void OnMemberAction(SimCharacter caster, PlayerAction action, SimWorld world)
    {
        if (action.Step == PlayerActionStep.CastStarted && caster is SimPartyNpc { SimulatedWalk.AssignToOwner: true })
            OpeningCastStarted(world, caster, action.ActionId, action.CastSeconds);
        if (action.Step != PlayerActionStep.Resolved) return;
        if (caster is SimPartyNpc { SimulatedWalk.AssignToOwner: true } remote)
        {
            var assigned = due.FirstOrDefault(e => (e.AssignedRole == remote.Role ||
                e.AssignedRole == null && e.Candidates().FirstOrDefault() == remote) &&
                Kit.For(remote.ClassJob, e.Move)?.ActionId == action.ActionId);
            if (assigned != null)
            {
                due.Remove(assigned);
                ConfirmPlannedAction(remote, assigned.Move, assigned.Boss(), world.Events.Elapsed);
            }
        }
        if (action.ActionId == 3 && SourceOwnsActions && SourceOwnsP1Support && caster is SimPlayer sp) sprintReadyAt[sp] = world.Events.Elapsed + 60f;
        if (world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && e.GameObjectId.Id == action.TargetId) is not { } boss) return;
        if (action.ActionId == Kit.Provoke && caster.IsAlive())
        {
            if (!world.Party.IsBotDriven(caster)) manualProvokes[boss] = ++manualSwap;
            Provoke(boss, caster);
        }
        else if (action.ActionId is 7535 or 7560 or 7549) debuffed.Add(boss);
    }

    // Each frame, from DragonsongPartyCombat (which keeps a bot from starting two actions at once):
    // the entries now due whose bot is free. `free` says whether the party driver has nothing pending
    // for that bot. Returns the bots that pressed, so the driver starts nothing else for them this
    // frame.
    internal HashSet<SimPartyNpc> PressDue(SimWorld world, Func<SimPartyNpc, bool> free,
        Func<SimPartyNpc, Move, SimEnemy?, SimCharacter?, bool>? execute = null, Func<SimPartyNpc, string?>? refusal = null)
    {
        var pressed = new HashSet<SimPartyNpc>();
        ObserveKnockback(world);
        P6PlanClock(world, out _);
        var now = world.Events.Elapsed;
        // Preserve the scheduled order when Aquaveil and Divine Benison are both due after a cast.
        foreach (var entry in due.ToArray())
        {
            if (!due.Exists(e => ReferenceEquals(e, entry))) continue;
            if (now > entry.Until || entry.Valid?.Invoke() == false)
            {
                if (SourceOwnsActions && entry.Valid == null && now > entry.Until)
                    Core.DiagnosticLog.Warn($"[DragonsongFight] Missed {entry.Move}: {string.Join("; ", entry.Candidates().Select(bot => $"{bot.Role} job={bot.ClassJob} alive={bot.IsAlive()} locked={bot.ActionsLocked} cast={bot.Casting.ActionId} busy={bot.Casting.IsBusy} free={free(bot)}{(refusal?.Invoke(bot) is { } why ? " refused: " + why : "")}"))}.");
                due.RemoveAll(e => ReferenceEquals(e, entry));
                continue;
            }
            foreach (var bot in entry.Candidates())
            {
                if (bot.SimulatedWalk?.AssignToOwner == true) break;
                if (!world.Party.IsBotDriven(bot) || !bot.IsAlive() || !bot.AiEnabled || bot.ActionsLocked || bot.Casting.IsBusy ||
                    world.Party.IsUsingLimitBreak(bot) || pressed.Contains(bot) || !free(bot)) continue;
                var started = execute != null
                    ? execute(bot, entry.Move, entry.Boss(), entry.Target())
                    : Press(world, bot, entry.Move, entry.Boss(), entry.Target());
                if (!started) continue;
                due.RemoveAll(e => ReferenceEquals(e, entry));
                pressed.Add(bot);
                break;
            }
        }
        return pressed;
    }

    internal bool SubmitAssignedMove(SimWorld world, SimPlayer player, Func<DsrNpcActionIntent, bool> submit)
    {
        if (!SourceOwnsActions || !ReferenceEquals(Of(world), this) || !ReferenceEquals(world.Party.Player, player) ||
            player.Proxy is not { Exists: true } proxy || player.Dead || player.ActionsLocked) return false;
        foreach (var entry in due.ToArray())
        {
            if (entry.AssignedRole != player.Role || world.Events.Elapsed > entry.Until || entry.Valid?.Invoke() == false ||
                Intent(player, proxy.ClassJob, entry.Move, entry.Boss(), entry.Target()) is not { } intent) continue;
            if (!submit(intent)) continue;
            if (entry.RoomAssignment != null) submittedAssignments.Add(entry.RoomAssignment);
            due.Remove(entry);
            return true;
        }
        return false;
    }

    internal static DsrNpcActionIntent? Intent(SimPartyNpc bot, Move move, SimEnemy? boss, SimCharacter? on)
        => Intent(bot, bot.ClassJob, move, boss, on);

    private static DsrNpcActionIntent? Intent(SimCharacter bot, uint job, Move move, SimEnemy? boss, SimCharacter? on)
    {
        if (Kit.For(job, move) is not { } action) return null;
        SimCharacter? target = move == Move.Reprisal ? bot : action.Reach switch { Kit.Target.Boss => boss, Kit.Target.Member => on, _ => bot };
        return target is { IsActive: true, Dead: false } ? new(action.ActionId, target, move.ToString()) : null;
    }

    private static readonly Move[] PlayerTankRecasts = [Move.Provoke, Move.Short, Move.Invulnerability, Move.Major, Move.Rampart, Move.TankCover,
        Move.TankParty, Move.Bulwark, Move.SecondaryDefense, Move.ThrillOfBattle, Move.Equilibrium, Move.Reprisal];

    internal void RecordPlayerTankRecast(SimPlayer player, uint actionId, float now)
    {
        if (!SourceOwnsActions || !SourceOwnsP1Support || player.Proxy is not { } proxy) return;
        foreach (var move in PlayerTankRecasts)
            if (Kit.For(proxy.ClassJob, move) is { } action && action.ActionId == actionId)
            {
                RecordRecast(player, action, now);
                break;
            }
    }

    private void RecordRecast(SimCharacter actor, Kit.Action action, float now)
    {
        if (!recharging.TryGetValue((actor, action.ActionId), out var charges)) recharging[(actor, action.ActionId)] = charges = [];
        charges.Add(now + action.Recast);
    }

    internal void ConfirmPlannedAction(SimPartyNpc bot, Move move, SimEnemy? boss, float? at = null)
    {
        // The source owns the cooldown; this keeps when it went out, for plans that branch on it (HeelSwap).
        if (at is { } now && Kit.For(bot.ClassJob, move) is { } pressed)
            RecordRecast(bot, pressed, now);
        if (boss is not { IsActive: true, Dead: false }) return;
        if (move == Move.Provoke) Provoke(boss, bot);
        else if (move is Move.Reprisal or Move.Addle or Move.Feint) debuffed.Add(boss);
    }

    // `bot` presses `move` now: its job's action, if it has one off cooldown, with its statuses on
    // itself, the party within reach, `on` (a healer's cooldown on a tank) or the boss.
    internal bool Press(SimWorld world, SimPartyNpc bot, Move move, SimEnemy? boss, SimCharacter? on = null)
    {
        if (SourceOwnsActions) return false;
        if (Kit.For(bot.ClassJob, move) is not { } action) return false;
        var now = world.Events.Elapsed;
        if (!Ready(bot, action, now)) return false;
        if (action.Reach == Kit.Target.Boss && (boss is not { IsActive: true } || boss.Dead)) return false;
        if (action.Reach == Kit.Target.Member && (on is null || !on.IsAlive() || Vector3.Distance(on.Position, bot.Position) > PartyReach)) return false;
        if (!recharging.TryGetValue((bot, action.ActionId), out var back)) recharging[(bot, action.ActionId)] = back = [];
        back.Add(MathF.Max(now, back.Count == 0 ? now : back[^1]) + action.Recast);
        if (move == Move.Provoke) Provoke(boss!, bot);
        SimCharacter[] targets = action.Reach switch
        {
            Kit.Target.Boss => [boss!],
            Kit.Target.Party => world.Party.AllMembers().Where(m => m.IsAlive() && Vector3.Distance(m.Position, bot.Position) <= PartyReach).ToArray(),
            Kit.Target.Member => [on!],
            _ => [bot],
        };
        if (action.Reach == Kit.Target.Boss && action.Statuses.Length > 0) debuffed.Add(boss!);
        foreach (var target in targets)
            foreach (var (status, seconds) in action.Statuses)
                target.AddStatus(status, seconds, sourceObject: bot.GameObjectId);
        if (action.ActionId == Kit.Superbolide) bot.ApplySuperbolideCost();
        world.Party.Act(bot, new EnemyAction(action.ActionId) { Cast = new() { CastSecondsOverride = 0f, FaceTarget = false } },
            action.Reach switch { Kit.Target.Boss => boss!, Kit.Target.Member => on!, _ => bot });
        Core.DiagnosticLog.Info($"[DragonsongFight] {bot.Role} pressed {move} ({action.ActionId}).");
        return true;
    }

    // The level 90 actions the plan presses. Recasts are the CN Action sheet's Recast100ms (a
    // two-charge action keeps one charge's); durations the logged applybuff durations in the three
    // kills (PLD's, absent from them, are the sheet's). Divine Benison and Celestial Intersection
    // have two charges at 90 (Enhanced Divine Benison, Enhanced Celestial Intersection, both level
    // 88). Approximations: Holy Sheltron's 50 Oath gauge
    // is a 25s wait; Living Dead is 10s of not dropping below 1 HP (retail's Walking Dead then needs
    // healing back); Sacred Soil and Temperance, a field and an aura refreshed every 5s in the logs,
    // are their whole 15s and 20s on the party in reach; Collective Unconscious's channel is its 10s.
    internal static class Kit
    {
        public const uint Provoke = 7533;
        public const uint Superbolide = 16152;

        public enum Target { Self, Party, Member, Boss }

        public sealed record Action(uint ActionId, float Recast, (ushort Status, float Seconds)[] Statuses, Target Reach = Target.Self, int Charges = 1);

        private static readonly uint[] TankJobs = [19, 21, 32, 37];
        private static readonly uint[] MeleeJobs = [20, 22, 30, 34, 39, 41];
        private static readonly uint[] CasterJobs = [25, 27, 35, 42];

        private static readonly Action ProvokeAction = new(Provoke, 30, [], Target.Boss);
        private static readonly Action Rampart = new(7531, 90, [(1191, 20)]);
        private static readonly Action Reprisal = new(7535, 60, [(1193, 10)], Target.Boss);
        private static readonly Action Addle = new(7560, 90, [(1203, 10)], Target.Boss);
        private static readonly Action Feint = new(7549, 90, [(1195, 10)], Target.Boss);

        // PLD 19, WAR 21, DRK 32, GNB 37; WHM 24, SCH 28, AST 33, SGE 40; BRD 23, MCH 31, DNC 38;
        // RDM 35.
        private static readonly Dictionary<(uint Job, Move Move), Action> Jobs = new()
        {
            [(19, Move.Invulnerability)] = new(30, 420, [(82, 10)]),
            [(19, Move.Major)] = new(17, 120, [(74, 15)]),
            [(19, Move.Bulwark)] = new(22, 90, [(77, 10)]),
            [(19, Move.Short)] = new(25746, 25, [(2674, 8), (2675, 4)]),
            [(19, Move.TankParty)] = new(3540, 90, [(1362, 30)], Target.Party),
            [(21, Move.ThrillOfBattle)] = new(40, 90, [(87, 10)]),
            [(21, Move.Equilibrium)] = new(3552, 60, []),
            [(21, Move.Invulnerability)] = new(43, 240, [(409, 10)]),
            [(21, Move.Major)] = new(44, 120, [(89, 15)]),
            [(21, Move.Short)] = new(25751, 25, [(2678, 8), (2679, 4), (2680, 20)]),
            [(21, Move.TankParty)] = new(7388, 90, [(1457, 30)], Target.Party),
            [(32, Move.Invulnerability)] = new(3638, 300, [(810, 10)]),
            [(32, Move.SecondaryDefense)] = new(3634, 60, [(746, 10)]),
            [(37, Move.SecondaryDefense)] = new(16140, 90, [(1832, 20)]),
            [(32, Move.Major)] = new(3636, 120, [(747, 15)]),
            [(32, Move.Short)] = new(7393, 15, [(1178, 7)]),
            [(32, Move.TankParty)] = new(16471, 90, [(1894, 15)], Target.Party),
            [(37, Move.Invulnerability)] = new(Superbolide, 360, [(1836, 10)]),
            [(37, Move.Major)] = new(16148, 120, [(1834, 15)]),
            [(37, Move.Short)] = new(25758, 25, [(2683, 8), (2684, 4), (2685, 20)]),
            [(37, Move.TankParty)] = new(16160, 90, [(1839, 15)], Target.Party),

            // Intervention (its 50 Oath gauge left out), Nascent Flash (its recast shared with
            // Bloodwhetting left out), Oblation, Heart of Corundum (the same action as GNB's Short).
            [(19, Move.TankCover)] = new(7382, 10, [(1174, 8), (2675, 4)], Target.Member),
            [(21, Move.TankCover)] = new(16464, 25, [(1858, 8), (2679, 4), (2680, 20)], Target.Member),
            [(32, Move.TankCover)] = new(25754, 60, [(2682, 10)], Target.Member, Charges: 2),
            [(37, Move.TankCover)] = new(25758, 25, [(2683, 8), (2684, 4), (2685, 20)], Target.Member),

            [(24, Move.HealerBig)] = new(16536, 120, [(1873, 20)], Target.Party),
            [(24, Move.TankCooldown)] = new(25861, 60, [(2708, 8)], Target.Member),
            [(24, Move.Asylum)] = new(3569, 90, []),
            [(24, Move.LiturgyOfTheBell)] = new(25862, 180, []),
            [(24, Move.Plenary)] = new(7433, 60, [], Target.Party),
            [(24, Move.TankShield)] = new(7432, 30, [(1218, 15)], Target.Member, Charges: 2),
            [(28, Move.HealerField)] = new(188, 30, [(299, 15)], Target.Party),
            [(28, Move.HealerBig)] = new(25868, 120, [(2711, 20)], Target.Party),
            [(28, Move.Illumination)] = new(16538, 120, [(317, 20)], Target.Party),
            [(28, Move.TankCooldown)] = new(25867, 60, [(2710, 10)], Target.Member),
            [(28, Move.TankShield)] = new(7434, 45, [(1220, 45)], Target.Member),
            [(33, Move.HealerField)] = new(3613, 60, [(849, 10)], Target.Party),
            [(33, Move.TankCooldown)] = new(25873, 60, [(2717, 8)], Target.Member),
            [(33, Move.TankShield)] = new(16556, 30, [(1889, 30)], Target.Member, Charges: 2),
            [(40, Move.HealerField)] = new(24298, 30, [(2618, 15)], Target.Party),
            [(40, Move.HealerBig)] = new(24310, 120, [(3003, 20)], Target.Party),
            [(40, Move.TankCooldown)] = new(24303, 45, [(2619, 15)], Target.Member),
            [(40, Move.TankShield)] = new(24305, 120, [(2612, 15)], Target.Member),

            [(23, Move.RangedParty)] = new(7405, 120, [(1934, 15)], Target.Party),
            [(31, Move.RangedParty)] = new(16889, 120, [(1951, 15)], Target.Party),
            [(38, Move.RangedParty)] = new(16012, 120, [(1826, 15)], Target.Party),
            [(35, Move.MagickBarrier)] = new(25857, 120, [(2707, 10)], Target.Party),
        };

        public static Action? For(uint job, Move move) => move switch
        {
            Move.KnockbackResistance => AnoMech.Core.Combat.CombatJobCatalog.Find(job) is{} known && AnoMech.Core.Combat.CombatRoleResistance.For(known.Key,90) is{} resistance
                ? new(resistance.ActionId,120,[(resistance.StatusId,6)]) : null,
            Move.Provoke => TankJobs.Contains(job) ? ProvokeAction : null,
            Move.Rampart => TankJobs.Contains(job) ? Rampart : null,
            Move.Reprisal => TankJobs.Contains(job) ? Reprisal : null,
            Move.Addle => CasterJobs.Contains(job) ? Addle : null,
            Move.Feint => MeleeJobs.Contains(job) ? Feint : null,
            _ => Jobs.GetValueOrDefault((job, move)),
        };
    }
}
