using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// The recording supplies attempted NPC inputs. The job engine owns their shared cooldowns,
// resources, cast times and potency. A different mechanic roll can deny an input or its hit.
internal sealed partial class FruPartyCombat : CombatParty100
{
    internal static FruPartyCombat? Of(Game game) => game.PartyCombat as FruPartyCombat;

    private readonly IFruPartyCombatEncounter encounter;
    private readonly Dictionary<SimPartyNpc, (string Key, SimCharacter Target, DamageEventContext Context, float BarEnd, bool Resurrection, FruPartyProfile.Input Input)> casting = [];
    private readonly List<FruPartyProfile.Input> due = [];
    private readonly HashSet<PartyRole> usedSeats = [];
    private readonly List<FruPartyProfile.Input> openGcdInputs = [];
    private readonly Dictionary<uint, float> redMagePlayerRetryAfter = [];
    private float perfectioRetryAfter;
    private bool AssistedReaper(SimCharacter actor) => actor is SimPlayer { Proxy.ClassJob: 39 } &&
        ReferenceEquals(actor, world.Party.Player) && AutomaticPartyInput(actor);
    private bool DeferPerfectio(SimCharacter actor, float now) => now < perfectioRetryAfter && AssistedReaper(actor);
    private float nextAttempt;
    private float usurperEarlyEntryMs;
    private IReadOnlyList<FruPartyProfile.Input>? carriedInputs;
    private float nextOpenGcd;
    private readonly HashSet<FruPartyProfile.Input> retriedCasts = [];
    private (FruPartyProfile.Input Input, ActionActorSnapshot Source, ActionActorSnapshot Target)? pendingFeint;
    private EdenPhase? phase;
    private int cursor;
    private bool preparing;
    private bool triedDowntimeSoulsow;
    private FruPartyProfile.Input? deferredSoulsow;
    private float nextDancePartnerCheck;
    private bool preparedPandora;
    private bool sampledPandoraEntry;
    private bool healedOpeningTank;
    private bool queuedJunctionBarrier;
    private bool queuedCyclonicBlessing;
    private bool queuedSinboundBlessing;
    internal Action<FruPartyProfile.Input, CombatJobModelBridge?, bool>? ObserveRecordedInput { get; set; }
    internal int AcceptedPlayerRequests { get; private set; }
    // Keep the recorded second two-minute burst for Pandora.
    private static readonly FruPartyProfile.Input[] JointInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Both)
        // Four/four Akh Morn puts two healers in separate stacks. Exchange the early Rapture
        // with the fourth-pulse Glare slot, retaining both actions and their original targets.
        .Select(input => input switch
        {
            { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 68232 } => input with { TimeMs = 73219 },
            { Seat: PartyRole.RegenHealer, Action: 25859, TimeMs: 73219 } => input with { TimeMs = 68232 },
            // These consecutive raidwides each consume Galvanize. Shield on regroup,
            // then keep the original post-Afah Concitation for Crystallize Time.
            { Seat: PartyRole.ShieldHealer, Action: 25866, TimeMs: 76303 } => input with { Action = 37013, CastMs = 1464 },
            // The assigned Medica must finish before the first eight-person Morn Afah.
            { Seat: PartyRole.RegenHealer, Action: 37010, TimeMs: 79724 } => input with { TimeMs = 78350 },
            // Both light parties take four pulses before regrouping for Morn Afah. Each
            // real hit on WHM can trigger the assigned bell while both groups are in range.
            { Seat: PartyRole.RegenHealer, Action: 25862, TimeMs: 94609 } => input with { TimeMs = 68100 },
            { Seat: PartyRole.RegenHealer, Action: 28509, TimeMs: 110232 } => input with { TimeMs = 82400 },
            _ => input
        })
        // The healers' Ice doses return during the joint burst. Their P5 doses are
        // over 270s later. Use each owner's recorded item through the normal recast.
        .Concat(FruPartyProfile.Instance.Inputs(EdenPhase.Pandora).Where(r => r.MedicineItem != 0 &&
            r.Seat is PartyRole.ShieldHealer or PartyRole.RegenHealer).Select(r => r with { TimeMs = 30300 }))
        .OrderBy(r => r.TimeMs).ToArray();
    // Fresh P2 has no P1 recasts. Use the available two-minute buffs in its first
    // targetable window and again after Light Rampant. Their actual costs still apply.
    private static readonly FruPartyProfile.Input[] FreshUsurperInputs = FreshUsurperSchedule();
    private static bool IsTwoMinuteBurst(uint action) => action is
        16472 or 36932 or 7436 or 37012 or 24405 or 24385 or 7520 or 36957 or 36960 or 16011 or 25792;

    private static FruPartyProfile.Input[] FreshUsurperSchedule()
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper);
        // Starfall is granted by Devilment for 20s. It follows the source buff even
        // when its recorded weaponskill falls just beyond the raid-buff window.
        var devilment = recorded.Single(r => r.Seat == PartyRole.PhysRangedDps && r.Action == 16011);
        var burst = recorded.Where(r => r.TimeMs is >= 80000 and <= 100000 && IsTwoMinuteBurst(r.Action) ||
            r.Seat == devilment.Seat && r.Action == 25792 && r.TimeMs >= devilment.TimeMs && r.TimeMs - devilment.TimeMs < 20000).ToArray();
        // A fresh Reaper cannot inherit P1's shroud. Plentiful Harvest earns one Enshroud
        // in each targetable window. The second party burst starts as Usurper returns at 160.6s.
        var harvests = burst.Where(r => r.Action == 24385);
        // A dose at pull is still on cooldown when Ice Age resolves. Keep the recorded
        // thaw doses, and use the renewable two-minute buffs and swordplay here.
        var manafication = recorded.Single(r => r.Seat == PartyRole.CasterDps && r.Action == 7521 && r.TimeMs == 85425);
        return recorded.Except(burst).Where(r => r != manafication)
            .Concat(burst.Select(r => r with { TimeMs = r.TimeMs - 79500 }))
            .Concat(burst.Where(r => r.Seat is not (PartyRole.PhysRangedDps or PartyRole.CasterDps)).Select(r => r with { TimeMs = r.TimeMs + 79000 }))
            .Append(manafication with { TimeMs = 2500 })
            .Concat(harvests.Select(r => r with { TimeMs = r.TimeMs - 78500, Action = 24394, Target = -6 }))
            .Concat(harvests.Select(r => r with { TimeMs = r.TimeMs + 80000, Action = 24394, Target = -6 }))
            .OrderBy(r => r.TimeMs).ToArray();
    }

    // Fresh P2 spends Aetherflow on the lights. Dissipation is available again at thaw,
    // and the last ray has already selected its targets before the final drain below.
    private static readonly FruPartyProfile.Input[] FreshIceInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Ice)
        .Select(r => r.Action switch
        {
            3571 => r with { TimeMs = r.TimeMs < 30000 ? 20400 : 60700 },
            3587 => r with { TimeMs = 38200 },
            _ => r
        })
        .Concat(new[] { 40200, 43100, 46300 }.Select(ms => new FruPartyProfile.Input(ms, PartyRole.ShieldHealer, 167, (int)EdenActor.Light, 0)))
        .OrderBy(r => r.TimeMs).ToArray();

    // 33218 is the effect of the four-step finish, emitted after the real 16196 input.
    private static readonly FruPartyProfile.Input[] PandoraInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Pandora)
        .Where(r => r.Action != 33218).ToArray();

    private bool FreshUsurperPractice => encounter is IFruCombatTimeline { StartingPhase: EdenPhase.Usurper or EdenPhase.Ice };

    private readonly PartyRole[] rotations = Enum.GetValues<PartyRole>();
    private readonly Dictionary<IReadOnlyList<FruPartyProfile.Input>, IReadOnlyList<FruPartyProfile.Input>> routedPlans = [];
    private bool movedRotations;
    private bool hasNinjaRotation;
    private PartyRole Rotation(PartyRole seat) => rotations[(int)seat];
    private PartyRole Owner(PartyRole rotation) => movedRotations && Array.IndexOf(rotations, rotation) is >= 0 and var i
        ? (PartyRole)i : rotation;

    private void BindRotations()
    {
        routedPlans.Clear();
        movedRotations = false;
        foreach (var seat in Enum.GetValues<PartyRole>())
        {
            var actor = world.Party.Get(seat);
            byte job = actor is SimPartyNpc bot ? bot.ClassJob : actor?.Proxy?.ClassJob ?? 0;
            rotations[(int)seat] = FruRecordedParty.RotationSeat(world.Party.SwapJobSeat(seat), job);
            movedRotations |= Rotation(seat) != seat;
        }
        // When a recorded job takes its partner's seat, the substitute inherits the
        // remaining support and medicine timings. A second copy of a job keeps its own buttons.
        if (!movedRotations) return;
        foreach (var seat in new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
        {
            var partner = (PartyRole)((int)seat ^ 1);
            if (Rotation(seat) == seat && Rotation(partner) == seat && world.Party.Get(seat) is { } actor &&
                (UsesAlternateRotation(actor) || actor.Proxy?.ClassJob == 22)) rotations[(int)seat] = partner;
        }
    }

    private IReadOnlyList<FruPartyProfile.Input> RoutePlan(IReadOnlyList<FruPartyProfile.Input> plan)
    {
        if (!movedRotations) return plan;
        if (routedPlans.TryGetValue(plan, out var cached)) return cached;
        var routed = new List<FruPartyProfile.Input>(plan.Count);
        foreach (var command in plan)
            for (int i = 0; i < rotations.Length; ++i)
            {
                if (rotations[i] != command.Seat) continue;
                if (i == (int)command.Seat) { routed.Add(command); continue; }
                // Self actions follow their caster. Keep other assignments at their mechanic
                // seats, except a partner action that would now target the caster itself.
                int target = command.Target == -(int)command.Seat - 1 ? -i - 1 :
                    command.Target == -i - 1 ? -(int)command.Seat - 1 : command.Target;
                routed.Add(command with { Seat = (PartyRole)i, Target = target });
            }
        return routedPlans[plan] = routed;
    }

    private IReadOnlyList<FruPartyProfile.Input> CombatInputs() => RoutePlan(phase switch
    {
        EdenPhase.Oracle when hasNinjaRotation => NinjaPlans.Oracle,
        EdenPhase.Both when hasNinjaRotation => NinjaPlans.Joint,
        EdenPhase.Both => JointInputs,
        EdenPhase.Pandora => PandoraInputs,
        EdenPhase.Usurper when FreshUsurperPractice => FreshUsurperInputs,
        EdenPhase.Ice when FreshUsurperPractice => FreshIceInputs,
        EdenPhase.Usurper when carriedInputs != null => carriedInputs,
        _ => FruPartyProfile.Instance.Inputs(encounter.CombatPhase)
    });

    private static readonly FruPartyProfile.Input[] Preparation = [
        new(1000, PartyRole.PhysRangedDps, 16006, -5, 0),
        // Let the scholar finish walking to the pull position before the first cast.
        new(1200, PartyRole.ShieldHealer, 17215, -4, 0),
        // On the reference pull Benison expires 2.723 seconds into combat, before the first hit on PLD.
        new(2700, PartyRole.RegenHealer, 7432, -2, 0),
        new(3000, PartyRole.PhysRangedDps, 15997, -7, 0),
        new(3200, PartyRole.ShieldHealer, 16542, -4, 0),
        new(4700, PartyRole.PhysRangedDps, 15999, -7, 0),
        new(5000, PartyRole.ShieldHealer, 185, -2, 0),
        new(6000, PartyRole.PhysRangedDps, 16000, -7, 0),
        new(8500, PartyRole.ShieldHealer, 3585, -2, 0),
        // The first recorded attack for each job is a prepared finisher at pull +0.537.
        new(10500, PartyRole.CasterDps, 25856, (int)EdenActor.Fatebreaker, 0),
        new(11100, PartyRole.MeleeDpsA, 2259, -5, 0),
        new(11700, PartyRole.MeleeDpsA, 18806, -5, 0),
        new(12300, PartyRole.MeleeDpsA, 18807, -5, 0),
        new(13500, PartyRole.ShieldHealer, 25865, (int)EdenActor.Fatebreaker, 0),
        new(13500, PartyRole.RegenHealer, 25859, (int)EdenActor.Fatebreaker, 0)];
    // WLXqHARMnBbC7zaT/1: Medicated expires at pull +29.638 on the bard (30 s dose).
    private static readonly FruPartyProfile.Input[] BardPreparation = [.. Preparation,
        new(14638, PartyRole.PhysRangedDps, 0, 0, 0, CombatGear100.For(23).MedicineItem)];
    private static readonly FruPartyProfile.Input[] MachinistPreparation = [.. Preparation,
        new(13600, PartyRole.PhysRangedDps, 0, 0, 0, CombatGear100.For(31).MedicineItem),
        new(13800, PartyRole.MeleeDpsA, 0, 0, 0, 49235),
        new(14000, PartyRole.MeleeDpsB, 0, 0, 0, 49234),
        new(14200, PartyRole.OffTank, 0, 0, 0, 49234)];
    private float entered, nextOpeningSpell;
    private float skipInputsThrough = float.NegativeInfinity;


    internal FruPartyCombat(SimWorld world, IFruPartyCombatEncounter encounter, Func<bool> current)
        : base(world, encounter, current, FruPartyProfile.Version)
    {
        this.encounter = encounter;
        // NPCs can already act before the client binds its player input on RunStarted.
        if (Plugin.Game is { } game && ReferenceEquals(game.World, world))
            transport.PlayerDelegated = static () => false;
        EnterCombatPhase(world.Events.Elapsed);
        if (phase != EdenPhase.Training && world.Party.Player?.Proxy is { Exists: true, Level: 100 } actor) TrySyncPlayerEncounterHealth(actor);
    }

    protected override bool AllowsNpc(SimCharacter actor) => actor.Proxy is { } proxy &&
        (FruRecordedParty.HasRecording(proxy.ClassJob) || UsesAlternateRotation(actor));
    protected override bool IsCastingNpc(SimPartyNpc actor) => casting.ContainsKey(actor);
    protected override bool HoldSwing(SimCharacter actor, CombatJobModelBridge model) =>
        AutomaticPartyInput(actor) && world.Party.AutoStop.Holding(world) ||
        DragoonAiActive && actor is SimPlayer dragoon && HoldDragoonSwing(dragoon, model.AutoTarget);

    private bool HoldAttack(CombatJobModelAction action, SimCharacter target) =>
        world.Party.AutoStop.Holding(world) && !action.Resurrection &&
        (target is SimEnemy && (action.DamagePotency > 0 || action.Kind is "spell" or "weaponskill") ||
         action.DamagePotency > 0 && action.HealingPotency == 0 && !action.AoeHeal &&
         !action.LayeredBarrier && !action.AbsoluteHealing);
    protected override string ContextName => phase.ToString() ?? "Fru";
    protected override void OnLethalDamagePrevented()
    {
        if (!encounter.LocalSeatOnly) world.Party.LimitBreak.CreditEdenActiveGain();
    }
    protected override void OnSettlement(SimCharacter npc, bool healer, CombatResolutionResult result)
    {
        if (encounter.LocalSeatOnly) return;
        CreditEmergencyHealing(npc, healer, result);
        if (phase == EdenPhase.Ice && result.State == "applied" && result.HealthAfter > result.HealthBefore &&
            world.Party.Player is { } playerTarget && result.TargetEntityId == playerTarget.EntityId)
            DiagnosticLog.Info($"[FruParty] Ice {playerTarget.Role} action={result.ActionId} source={result.SourceEntityId:X8} HP={result.HealthBefore}->{result.HealthAfter}");
    }

    protected override void OnModelCreated(SimCharacter npc, CombatJobModelBridge model)
    {
        if (sampledPandoraEntry && phase == EdenPhase.Pandora) RecordPandoraEntry(npc, model);
    }

    private void RecordPandoraEntry(SimCharacter actor, CombatJobModelBridge model)
    {
        var state = model.Snapshot;
        var resources = state.GetProperty("resources").EnumerateArray().ToDictionary(
            row => row.GetProperty("key").GetString()!, row => row.GetProperty("value").GetDecimal());
        var cooldowns = state.GetProperty("cooldowns").EnumerateArray().Where(row =>
                row.GetProperty("stacks").GetInt32() < row.GetProperty("maxStacks").GetInt32() || row.GetProperty("key").ValueEquals("cd_TINCTURE"))
            .ToDictionary(row => row.GetProperty("key").GetString()!, row => new { stacks = row.GetProperty("stacks"), next = row.GetProperty("nextStack") });
        var sample = new { seat = ((ISimPartyMember)actor).Role.ToString(), job = state.GetProperty("job"),
            worldTime = world.Events.Elapsed, phaseTime = world.Events.Elapsed - entered, modelTime = state.GetProperty("time"), resources, cooldowns };
        DiagnosticLog.Info($"[FruPandoraEntry] {System.Text.Json.JsonSerializer.Serialize(sample)}");
    }

    internal override void StartPreparedEncounter()
    {
        base.StartPreparedEncounter();
        EnterCombatPhase(world.Events.Elapsed);
    }

    private void EnterCombatPhase(float now)
    {
        preparing = encounter.PartyPreparation;
        phase = encounter.CombatPhase;
        usurperOriginal = null;
        entered = encounter is IFruCombatTimeline { LocalSeatOnly: true, PhaseStartedAt: { } started } ? started : now;
        BindRotations();
        hasNinjaRotation = world.Party.Get(Owner(PartyRole.MeleeDpsA)) is SimPartyNpc { ClassJob: 30 } or { Proxy.ClassJob: 30 };
        partyBurstWindows = preparing ? [] : FruPartyProfile.Instance.PartyBurstWindows(phase.Value, CombatInputs(),
            seat => world.Party.Get(seat)?.Proxy?.ClassJob ?? (world.Party.Get(seat) as SimPartyNpc)?.ClassJob);
        if (!preparing && phase == EdenPhase.Pandora && world.Party.Get(Owner(PartyRole.ShieldHealer))?.Proxy?.ClassJob == 28)
            partyBurstWindows = PandoraChainWindows();
        RefreshPlayerBurstPlan();
    }

    // Self-centered attacks apply their normal splash to every eligible crystal.
    // Their nearest hit can be a dark crystal. Do not carry that hit into the next swing.
    private void RetargetIceSwings()
    {
        var targets = encounter.DamageTargets;
        foreach (var (actor, model) in models)
        {
            if (model.AutoTarget is not { } current || actor is not ISimPartyMember member || !AutomaticPartyInput(actor) ||
                actor is SimPartyNpc npc && Plugin.Multiplayer?.IsManualRoomSeat(npc) == true) continue;
            for (int i = 0; i < targets.Count; ++i)
            {
                if (targets[i].EntityId != current.EntityId || targets[i].BNpcBaseId != (uint)EdenActor.Dark) continue;
                var next = FruIceSequence.AttackTarget(member.Role, actor, targets);
                model.SetAutoTarget(next != null && transport.TryBind(next, out var bound) ? bound : null);
                break;
            }
        }
    }

    protected override bool PrepareFrame(float now)
    {
        if (phase != encounter.CombatPhase || preparing != encounter.PartyPreparation)
        {
            bool engaging = preparing && encounter.CombatPhase == phase && !encounter.PartyPreparation;
            foreach (var (npc, cast) in casting.ToArray())
                if (!engaging || !countdownCasts.Contains(cast.Key)) Cancel(npc);
            foreach (var cast in pendingPlayer.Values.ToArray())
                if (!engaging || !ContinuesOnPull(cast.Key, cast.Target)) InterruptPlayer(cast.Action);
            CancelPeerCasts(engaging);
            foreach (var model in models.Values) model.SetAutoTarget(null);
            if (phase == EdenPhase.Fatebreaker && !preparing && encounter.CombatPhase == EdenPhase.Usurper)
                usurperEarlyEntryMs = Math.Max(0, FruPartyProfile.Instance.RecordedPhaseInterval(EdenPhase.Fatebreaker, EdenPhase.Usurper) - (now - entered) * 1000);
            carriedInputs = phase == EdenPhase.Fatebreaker && !preparing && encounter.CombatPhase == EdenPhase.Usurper
                ? PlanCarriedBurstInputs(now) : null;
            EnterCombatPhase(now);
            cursor = 0;
            due.Clear();
            pendingFeint = null;
            retriedCasts.Clear();
            triedDowntimeSoulsow = false;
            deferredSoulsow = null;
            queuedSinboundBlessing = false;
        }
        if (phase is EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete) return false;
        if (phase == EdenPhase.Ice && !preparing) RetargetIceSwings();
        if (phase != EdenPhase.Training && preparing && playerHealth == null && world.Party.Player?.Proxy is { Exists: true, Level: 100 } pendingActor)
            TrySyncPlayerEncounterHealth(pendingActor);
        if (phase == EdenPhase.Pandora && !preparing && !sampledPandoraEntry && encounter.DamageTargets.Any(CombatAttackTarget.Available))
        {
            sampledPandoraEntry = true;
            foreach (var (actor, model) in models)
                if (!model.Faulted) RecordPandoraEntry(actor, model);
        }
        return true;
    }

    protected override void UpdateNpcCast(SimPartyNpc bot, CombatJobModelBridge model, float now)
    {
        if (casting.TryGetValue(bot, out var pending))
        {
            if (!bot.AiEnabled || !bot.IsAlive() || bot.ActionsLocked || pending.Context != world.DamageContext ||
                pending.Target.IsAlive() == pending.Resurrection || now > pending.BarEnd + 1.5f ||
                pending.Resurrection && !CurrentRaise(bot, pending.Target, pending.Key)) Cancel(bot);
            else if (NpcHealingPolicy.BasicCure(pending.Input.Action) && pending.Target.Health >= pending.Target.MaxHealth &&
                now < pending.BarEnd - Plugin.Config.CastInterruptThreshold && !model.HasConfirmedPlannedInput(pending.Key))
            {
                Cancel(bot);
                bot.CastMovePauseRemaining = 0;
                world.Party.CancelAction(bot, CastCancelReason.Interrupted);
            }
            else if (!CombatCastMovement.CanWalkDuringCast(bot) && bot.MoveDestination != null && bot.CastMovePauseRemaining <= 0 && now < pending.BarEnd - Plugin.Config.CastInterruptThreshold &&
                !bot.TryPauseNavigationForCast(now, pending.BarEnd - now))
            {
                world.Party.CancelAction(bot, CastCancelReason.Interrupted);
                InterruptMovingNpc(bot, model, pending.Key);
            }
        }
    }

    protected override void AfterFrame(float now)
    {
        var manualPeer = encounter.LocalSeatOnly && RequestPlayerInput == null;
        if (!manualPeer) RefreshSwiftRaise();
        base.AfterFrame(now);
        if (manualPeer)
        {
            delegatedRescue.Clear();
            // Consume the schedule, never the player's resources, while manual.
            // A later takeover must not replay old openers or queued suggestions.
            due.Clear();
            pendingFeint = null;
            deferredSoulsow = null;
            swiftRaise = null;
            skipInputsThrough = now;
            return;
        }
        if (phase == EdenPhase.Training) return;
        QueueOpeningSpells(now);
        var inputs = CurrentRecording();
        var elapsedMs = RecordingTime(now, inputs);
        QueuePhaseSupport(now, elapsedMs, inputs);
        // Target assignments in multi-enemy windows and precasts remain encounter-owned.
        var openTargets = encounter.DamageTargets;
        var ordinaryTarget = !preparing && openTargets.Count == 1 && CombatAttackTarget.Available(openTargets[0]) ? openTargets[0] : null;
        CollectRecordedInputs(inputs, elapsedMs, ordinaryTarget);
        ReserveRecoverySeats(now);
        RunAlternateInputs(now, elapsedMs);
        if (deferredSoulsow is { } sow && encounter.DamageTargets.Count == 0)
        {
            deferredSoulsow = null;
            due.Add(sow with { TimeMs = (int)elapsedMs });
        }
        if (now < nextAttempt) return;
        var finalTarget = FinalAttackTarget(openTargets);
        bool checkOpenGcd = now >= nextOpenGcd && !preparing && finalTarget == null &&
            (phase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora && openTargets.Count == 1 || phase == EdenPhase.Both && openTargets.Count > 0 || phase == EdenPhase.Ice &&
                openTargets.Any(e => e.BNpcBaseId is (uint)EdenActor.Light or (uint)EdenActor.Veil));
        if (due.Count == 0 && finalTarget == null && !checkOpenGcd && ordinaryTarget == null && !HoldUsurperBurst) return;
        nextAttempt = now + (due.Count > 0 ? CombatAutomaticInput.PendingInputRetry : CombatAutomaticInput.DecisionInterval);

        ApplyEmergencySupport(now, elapsedMs, inputs);
        ProcessRecordingQueue(now, elapsedMs, inputs, openTargets, ordinaryTarget);
        if (HoldUsurperBurst)
        {
            FillUsurperBasics(ordinaryTarget, inputs, usedSeats, elapsedMs, now);
            return;
        }
        if (ordinaryTarget != null) FillOrdinaryAttacks(ordinaryTarget, inputs, usedSeats, elapsedMs, now);
        FillHealerWeaves(now, elapsedMs, inputs, openTargets, checkOpenGcd, finalTarget);
        if ((checkOpenGcd || finalTarget != null) &&
            TrySpendShroud(openTargets, inputs, usedSeats, elapsedMs, now)) usedSeats.Add(Owner(PartyRole.MeleeDpsB));
        if (checkOpenGcd)
        {
            nextOpenGcd = now + (phase == EdenPhase.Pandora ? .10f : .24f);
            FillOpenGcd(openTargets, inputs, usedSeats, elapsedMs, now);
        }
        if (finalTarget != null) FillFinalAttacks(now, elapsedMs, inputs, openTargets, ordinaryTarget, finalTarget);
    }

    private bool HealerAttackFunded(PartyRole seat, CombatJobModelBridge model, CombatJobModelAction attack, float now)
    {
        var mana = model.Resource("MANA");
        if (mana >= 4500) return true;
        // Budget the next natural MP tick conservatively without crediting an unconfirmed recovery.
        var horizon = (now - entered + 3) * 1000;
        var assigned = due.Concat(CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs <= horizon));
        var reserve = assigned.Where(r => r.Seat == seat && r.Target <= 0 && r.Action != 0)
            .Sum(r => (decimal)(model.Actions(r.Action).FirstOrDefault()?.ManaCost ?? 0));
        return mana >= attack.ManaCost + reserve;
    }

    private bool IsOrdinarySlot(FruPartyProfile.Input input, CombatJobModelBridge model, SimEnemy enemy) =>
        // The recording primes Dualcast during a transition. While Absolute Zero is still
        // targetable, a full-health red mage can spend this GCD on its earned finisher.
        phase == EdenPhase.Usurper && enemy.Casting.ActionId == 40224 &&
        Rotation(input.Seat) == PartyRole.CasterDps && input is { Action: 7514 } && input.Target == -((int)input.Seat + 1) &&
        model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && model.Resource("MANA_STACKS") == 3 &&
        world.Party.Get(input.Seat) is { } caster && caster.Health == caster.MaxHealth ||
        input.MedicineItem == 0 && input.Target == enemy.BNpcBaseId &&
        CombatJobActionPolicy.IsOrdinaryAttack(model.JobRotationProfile, input.Action) &&
        // This P1 Glare carries a health-dependent party heal assignment.
        !(phase == EdenPhase.Fatebreaker && input is { Action: 25859, TimeMs: 119226 });

    private void FillOrdinaryAttacks(SimEnemy enemy, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used,
        float elapsedMs, float now)
    {
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (used.Contains(seat) || !AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted) continue;
            var button = CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile);
            if (button == 0) continue;
            var remaining = CombatJobActionPolicy.GcdRemaining(model);
            var elapsed = now - lastModelUpdate.GetValueOrDefault(model, lastUpdate);
            if (remaining > elapsed)
            {
                nextAttempt = Math.Min(nextAttempt, now + (float)(remaining - elapsed));
                continue;
            }
            AdvanceModel(actor, model, now);
            if (model.Faulted || !model.SourceCanAct || CombatJobActionPolicy.GcdRemaining(model) > 0 ||
                PendingInputReservesSlot(seat, model, enemy)) continue;
            var action = model.JobRotationProfile switch
            {
                CombatRedMageActionPolicy.Level100 => RedMageAttack(actor, enemy, model, button, now),
                CombatPaladinActionPolicy.Level100 => CombatPaladinActionPolicy.SelectWeaponskill(model, button, null,
                    id => Metadata(actor, id) is { } row && CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange)),
                _ => model.Actions(CombatJobActionPolicy.CurrentComboButton(model, CombatWhiteMageActionPolicy.AttackButton(model, button))).FirstOrDefault(a => a.Ready)
            };
            if (action == null) continue;
            bool conflict = false;
            foreach (var assignment in UpcomingInputs(inputs, seat, elapsedMs, 6000))
            {
                if (IsOrdinarySlot(assignment, model, enemy) || MayUseAbsoluteZeroAttack(assignment, out _) ||
                    CombatJobActionPolicy.IsOrdinaryWeave(model.JobRotationProfile, assignment.Action)) continue;
                bool needsGcd = assignment.Action is 4241 or 4243 || Natives.Data.Action(assignment.Action)?.ActionCategory is 2 or 3;
                if (model.JobRotationProfile is CombatWhiteMageActionPolicy.Level100 or CombatScholarActionPolicy.Level100
                    ? FitsBeforeHealerAssignment(action, assignment, elapsedMs, needsGcd)
                    : CombatJobActionPolicy.FitsBeforeAssignment(action, (assignment.TimeMs - elapsedMs) / 1000d, needsGcd)) continue;
                conflict = true;
                break;
            }
            if (conflict) continue;
            var input = new FruPartyProfile.Input((int)elapsedMs, seat, action.ActionId, (int)enemy.BNpcBaseId, 0);
            if (!TryInput(input, now)) continue;
            used.Add(seat);
            ObserveRecordedInput?.Invoke(input, model, true);
        }
    }

    // A seat finishes choosing its action before the next seat reuses the lookahead list.
    private List<FruPartyProfile.Input> UpcomingInputs(IReadOnlyList<FruPartyProfile.Input> inputs, PartyRole seat, float elapsedMs, int windowMs)
    {
        openGcdInputs.Clear();
        for (int i = cursor; i < inputs.Count; ++i)
        {
            var input = inputs[i];
            if (input.TimeMs >= elapsedMs + windowMs) break;
            if (input.Seat == seat) openGcdInputs.Add(input);
        }
        return openGcdInputs;
    }

    private void FillOpenGcd(IReadOnlyList<SimEnemy> enemies, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used, float elapsedMs, float now)
    {
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (!AutomaticPartyInput(actor) || used.Contains(seat) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted || !model.SourceCanAct || PendingInputReservesSlot(seat, model)) continue;
            var upcoming = UpcomingInputs(inputs, seat, elapsedMs, 4500);
            float firstInput = upcoming.Count == 0 ? float.PositiveInfinity : upcoming[0].TimeMs;
            if ((phase == EdenPhase.Usurper && elapsedMs >= 160000 || phase == EdenPhase.Ice && FreshUsurperPractice && elapsedMs >= 33000) &&
                Rotation(seat) == PartyRole.OffTank && firstInput >= elapsedMs + 750)
            {
                var button = new uint[] { 20, 36922, 36921 }.FirstOrDefault(id => model.Actions(id).Any(s => s.Ready));
                if (button != 0)
                {
                    var burstTarget = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, actor, enemies) : enemies[0];
                    if (burstTarget == null) continue;
                    var extra = new FruPartyProfile.Input((int)elapsedMs, seat, button, button == 20 ? -((int)seat + 1) : (int)burstTarget.BNpcBaseId, 0);
                    if (TryInput(extra, now)) { ObserveRecordedInput?.Invoke(extra, model, true); continue; }
                }
            }
            if ((actor.Proxy?.ClassJob is 19 or 30 or 32 or 35 || phase is EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Oracle && Rotation(seat) == PartyRole.MeleeDpsB) &&
                firstInput >= elapsedMs + (phase == EdenPhase.Pandora && Rotation(seat) == PartyRole.MeleeDpsA ? 700 : 850) &&
                (CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) == 0 ||
                    CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7)) &&
                TrySpendOverflow(seat, actor, model, enemies, upcoming, elapsedMs, now)) continue;
            if (enemies.Count == 1 && CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) != 0 ||
                firstInput < elapsedMs + 750 || CombatJobActionPolicy.GcdRemaining(model) > 0) continue;
            float firstReserved = float.PositiveInfinity;
            float nextReservedGcd = float.PositiveInfinity;
            foreach (var input in upcoming)
            {
                if (phase == EdenPhase.Pandora && IsPandoraFiller(input)) continue;
                firstReserved = Math.Min(firstReserved, input.TimeMs);
                if (input.Action is 4241 or 4243 || Natives.Data.Action(input.Action)?.ActionCategory is 2 or 3)
                {
                    nextReservedGcd = input.TimeMs;
                    break;
                }
            }
            ReadOnlySpan<uint> choices = actor.Proxy?.ClassJob switch
            {
                32 => phase == EdenPhase.Ice ? [3632, 3623, 3617, 3624] : [3632, 3623, 3617],
                19 when model.Resource("DIVINE_MIGHT") > 0 => [36919, 36918, 16460, 7384, 3539, 15, 9],
                19 => [36919, 36918, 16460, 3539, 15, 9],
                39 when model.Resource("ENSHROUDED") == 0 => phase == EdenPhase.Pandora && (HasPartyBuff(actor, 2599, Owner(PartyRole.MeleeDpsB)) || elapsedMs >= 248000)
                    ? [36973, 24385, 24375, 24374, 24373] : [36973, 24375, 24374, 24373],
                30 when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 => phase == EdenPhase.Ice ? [25778, 2255, 2242, 2240, 2247] : [2255, 2242, 2240],
                35 => [37004],
                38 when model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0 => [15992, 15991, 15990, 15989],
                24 => [25859],
                28 => [25865],
                _ => []
            };
            var enemy = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, actor, enemies) : phase == EdenPhase.Both
                ? enemies.OrderByDescending(e => e.Health).First() : enemies[0];
            if (enemy == null) continue;
            if (phase == EdenPhase.Both && actor.Proxy?.ClassJob == 35 && model.JobRotationProfile == CombatRedMageActionPolicy.Level100)
            {
                var rdmTarget = (CombatRedMageActionPolicy.RequiresMeleeTarget(model)
                    ? CombatAttackTarget.FirstReachable(actor, enemies, 3f, enemy)
                    : CombatAttackTarget.FirstReachable(actor, enemies, 25f, enemy)) ?? enemy;
                bool reservingManafication = model.Resource("RDM_MELEE_COUNTER") == 0 &&
                    (due.Any(r => r.Seat == seat && r.Action == 7521) ||
                     UpcomingInputs(inputs, seat, elapsedMs, CombatRedMageActionPolicy.ManaficationReservationMs).Any(r => r.Action == 7521));
                if (RedMageAttack(actor, rdmTarget, model, 37004, now) is { } rdmSkill &&
                    !(reservingManafication && rdmSkill.ActionId is 7527 or 45960) &&
                    nextReservedGcd >= elapsedMs + 1000 * rdmSkill.RecastSeconds &&
                    firstReserved >= elapsedMs + 1000 * (Math.Max(.65f, rdmSkill.CastSeconds) + .10f))
                {
                    var fill = new FruPartyProfile.Input((int)elapsedMs, seat, rdmSkill.ActionId, (int)rdmTarget.BNpcBaseId, 0);
                    if (TryInput(fill, now)) ObserveRecordedInput?.Invoke(fill, model, true);
                }
                continue;
            }
            foreach (var id in choices)
            {
                if (id == 36973 && DeferPerfectio(actor, now)) continue;
                if (Metadata(actor, id) is not { CanTargetHostile: true } row) continue;
                var reachable = phase == EdenPhase.Both ? CombatAttackTarget.FirstReachable(actor, enemies, row.EffectiveRange, enemy) : enemy;
                if (reachable == null || !CombatAttackTarget.InRange(actor, reachable, row.EffectiveRange)) continue;
                var skill = model.Actions(id).FirstOrDefault(a => a.Ready && (!a.HasCombo || a.ComboReady));
                if (skill == null || nextReservedGcd < elapsedMs + 1000 * skill.RecastSeconds ||
                    firstReserved < elapsedMs + 1000 * (Math.Max(.65f, skill.CastSeconds) + .10f)) continue;
                var fill = new FruPartyProfile.Input((int)elapsedMs, seat, id, (int)reachable.BNpcBaseId, 0);
                if (TryInput(fill, now)) ObserveRecordedInput?.Invoke(fill, model, true);
                break;
            }
        }
    }

    private bool TrySpendShroud(IReadOnlyList<SimEnemy> enemies, IReadOnlyList<FruPartyProfile.Input> inputs,
        HashSet<PartyRole> used, float elapsedMs, float now)
    {
        var seat = Owner(PartyRole.MeleeDpsB);
        if (used.Contains(seat) ||
            world.Party.Get(seat) is not { Proxy.ClassJob: 39 } reaper || !AutomaticPartyInput(reaper) || !reaper.IsAlive() || reaper.ActionsLocked ||
            reaper.Casting.IsBusy || !models.TryGetValue(reaper, out var model) || model.Faulted) return false;
        var enemy = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, reaper, enemies) :
            enemies.Where(CombatAttackTarget.Available).MinBy(e => Vector3.DistanceSquared(e.Position, reaper.Position));
        if (enemy == null) return false;
        var upcoming = inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 22000).Where(r => r.Seat == seat).ToArray();
        // Inside an active Enshroud, the 1.5s weaponskills have their own rhythm.
        // Recorded filler and unavailable spenders already had first refusal this frame.
        // Preserve the actual raid buff, medicine, defensive and movement weaves.
        bool finishing = phase == EdenPhase.Pandora || phase == EdenPhase.Fatebreaker && enemy.Casting.ActionId == 40128;
        bool activeEnshroud = model.Resource("ENSHROUDED") > 0;
        bool Reserved(FruPartyProfile.Input r) => !finishing && !activeEnshroud || r.MedicineItem != 0 ||
            r.Action is 4241 or 4243 or 24401 or 24402 or 24403 or 24405 or 24404 or 7549 or 7541 or 7546 or 7548 or 3 ||
            r.Action == 24385 && !activeEnshroud && model.Resource("IMMORTAL_SACRIFICE") > 0 && model.Resource("BLOODSOWN_CIRCLE") == 0;
        if (due.Any(r => r.Seat == seat && Reserved(r)) || upcoming.Any(r => r.TimeMs < elapsedMs + 750 && Reserved(r))) return false;
        uint action;
        if (activeEnshroud)
        {
            action = CombatReaperActionPolicy.ActiveShroudAction(model);
            if (action == 0 || Metadata(reaper, action) is not { } row || !CombatAttackTarget.InRange(reaper, enemy, row.EffectiveRange)) return false;
        }
        else
        {
            if (!CombatAttackTarget.InRange(reaper, enemy, 3)) return false;
            var shroud = model.Resource("SHROUD");
            bool idealHost = model.Resource("IDEAL_HOST") > 0;
            // A ready Harvest funds the next Enshroud independently. Use the paid cycle
            // first while both can still fit, and spend Ideal Host before it is overwritten.
            bool latePandoraHarvestReady = phase == EdenPhase.Pandora && !idealHost &&
                model.Resource("IMMORTAL_SACRIFICE") > 0 && model.Resource("BLOODSOWN_CIRCLE") == 0 &&
                (elapsedMs >= 253000 || encounter is IFruCombatTimeline { TimeUntilPandoraRelease: <= 20 });
            bool consecutiveCycles = finishing && !latePandoraHarvestReady && (idealHost || shroud >= 50 && upcoming.Any(r => r.Action == 24385));
            float reserveUntil = finishing ? elapsedMs + 16000 : float.PositiveInfinity;
            bool returnedJoint = phase == EdenPhase.Both && elapsedMs >= 148600;
            if (shroud < 50 && !idealHost || model.Resource("PERFECTIO_PARATA") > 0 || latePandoraHarvestReady ||
                model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0 ||
                !consecutiveCycles && inputs.Skip(cursor).TakeWhile(r => r.TimeMs < reserveUntil).Any(r => r.Seat == seat && r.Action is 24394 or 24385) ||
                !finishing && !returnedJoint && !upcoming.Any(r => r.TimeMs >= elapsedMs + 8000 && r.TimeMs <= elapsedMs + 12000 && r.Target == enemy.BNpcBaseId)) return false;
            action = 24394;
        }
        var input = new FruPartyProfile.Input((int)elapsedMs, seat, action, action == 24394 ? -((int)seat + 1) : (int)enemy.BNpcBaseId, 0);
        if (!TryInput(input, now)) return false;
        ObserveRecordedInput?.Invoke(input, model, true);
        return true;
    }

    private static bool IsPandoraFiller(FruPartyProfile.Input input) => input.Target == (int)EdenActor.Pandora &&
        input.Action is 2240 or 2242 or 2255 or 3563 or 24373 or 24374 or 24375 or 15989 or 15990;

    private bool PendingInputReservesSlot(PartyRole seat, CombatJobModelBridge model, SimEnemy? ordinaryTarget = null) => due.Any(input =>
        input.Seat == seat && !(ordinaryTarget != null && model.JobRotationProfile is CombatWhiteMageActionPolicy.Level100 or CombatScholarActionPolicy.Level100 &&
            (MayUseAbsoluteZeroAttack(input, out _) || input.MedicineItem == 0 && input.Action is not (4241 or 4243) &&
                !model.Actions(input.Action).Any(a => a.Ready))) && !(ordinaryTarget != null && (CombatJobActionPolicy.IsOrdinaryWeave(model.JobRotationProfile, input.Action) ||
            input.Target == ordinaryTarget.BNpcBaseId && IsOrdinarySlot(input, model, ordinaryTarget))) && (input.Action switch
        {
            7521 => !CombatRedMageActionPolicy.ManaficationBreaksCombo(model) && model.Actions(7521).Any(a => a.Ready),
            16007 => model.Resource("FEATHER_GAUGE") > 0,
            16009 => model.Resource("THREEFOLD_FAN_DANCE") > 0,
            36985 => model.Resource("DANCE_OF_THE_DAWN_READY") > 0 && model.Resource("ESPRIT_GAUGE") >= 50,
            16535 => model.Resource("BLOOD_LILY") == 3,
            7402 or 36960 => model.Resource("NINKI") >= 50,
            24394 => model.Resource("ENSHROUDED") == 0 && model.Resource("PERFECTIO_PARATA") == 0 &&
                (model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0),
            _ => true
        }));

    private bool HasPartyBuff(SimCharacter recipient, ushort status, PartyRole source) =>
        world.Party.Get(source) is { } member && recipient.FindStatus(status, member.GameObjectId) != null;

    private bool TrySpendOverflow(PartyRole seat, SimCharacter actor, CombatJobModelBridge model, IReadOnlyList<SimEnemy> enemies,
        List<FruPartyProfile.Input> upcoming, float elapsedMs, float now)
    {
        uint[] options;
        if (actor.Proxy?.ClassJob == 38 && model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0)
        {
            if (model.Resource("THREEFOLD_FAN_DANCE") > 0) options = [16009];
            else if (model.Resource("FEATHER_GAUGE") >= (phase == EdenPhase.Pandora && (HasPartyBuff(actor, 1822, Owner(PartyRole.PhysRangedDps)) || elapsedMs >= 250000) ? 1 : 3)) options = [16007];
            else return false;
        }
        else if (actor.Proxy?.ClassJob == 30 && model.Resource("MUDRA") == 0 &&
            model.Resource("TEN_CHI_JIN") == 0 && model.Resource("NINKI") >= (CombatPartyBuffCoordinator.HasPhysicalRangedBurst(actor, world.Party.Get(Owner(PartyRole.PhysRangedDps))) ||
                world.Party.Get(Owner(PartyRole.PhysRangedDps))?.Proxy?.ClassJob == 31 &&
                enemies.Any(e => e.ActiveStatuses.Any(s => s.IsActive && s.StatusId is 3849 or 1221 && s.RemainingTime > 1.5f)) ? 50 : 85) &&
            (model.Resource("NINKI") == 100 || !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs <= NinjaPlans.ReserveThrough(phase, elapsedMs)).Any(r => r.Seat == seat && r.Action == 16493)))
            options = [36960, 7402];
        else if (actor.Proxy?.ClassJob == 32 &&
            (model.Resource("DARK_ARTS") > 0 || model.Resource("MANA") >= 8500) &&
            !upcoming.Any(r => r.Action is 16470 or 7393))
            options = [16470];
        else if (actor.Proxy?.ClassJob == 19 &&
            !upcoming.Any(r => r.Action is 25747 or 23))
            options = [25747, 23, 16461];
        else if (actor.Proxy?.ClassJob == 35 &&
            !upcoming.Any(r => r.Action is 7517 or 7519 or 37005 or 37007 || r.Action is 7518 or 7521 && r.TimeMs < elapsedMs + 700))
            options = model.JobRotationProfile == CombatRedMageActionPolicy.Level100 ? CombatRedMageActionPolicy.OffensiveWeaves(model) : [7517, 7519];
        else if (actor.Proxy?.ClassJob == 39 && model.Resource("SOUL") >= 50 && model.Resource("ENSHROUDED") == 0 &&
            model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 &&
            !upcoming.Any(r => r.Action is 24393 or 24394 || r.Action is 24390 or 24391 && r.TimeMs < elapsedMs + 2500))
            options = [24393, 24390, 24391, 24389];
        else return false;
        foreach (var id in options)
        {
            if (!model.Actions(id).Any(skill => skill.Ready) || Metadata(actor, id) is not { } row) continue;
            if (id == 16461 && (upcoming.Any(r => r.Action == id) ||
                !model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(cd =>
                    cd.GetProperty("key").ValueEquals("cd_INTERVENE") &&
                    cd.GetProperty("stacks").GetInt32() == cd.GetProperty("maxStacks").GetInt32()))) continue;
            var target = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, actor, enemies, row.EffectiveRange) :
                enemies.Where(e => CombatAttackTarget.Available(e) && CombatAttackTarget.InRange(actor, e, row.EffectiveRange)).MaxBy(e => e.Health);
            if (target != null && phase == EdenPhase.Ice && (!CombatAttackTarget.Available(target) || !CombatAttackTarget.InRange(actor, target, row.EffectiveRange))) continue;
            if (target == null) continue;
            if (id == 16461 && Vector3.Distance(actor.Position, target.Position) > 3 + actor.HitboxRadius + target.HitboxRadius) continue;
            var weave = new FruPartyProfile.Input((int)elapsedMs, seat, id, (int)target.BNpcBaseId, 0);
            if (!TryInput(weave, now)) continue;
            ObserveRecordedInput?.Invoke(weave, model, true);
            return true;
        }
        return false;
    }

    private static bool IsAreaFiller(FruPartyProfile.Input input) => input.Action is 3621 or 16468 or 24381 or 16524 or 16525;

    private CombatJobModelAction? PickFinalAttack(SimCharacter actor, CombatJobModelBridge model,
        CombatActorToken original, SimEnemy enemy, Func<CombatJobModelAction, bool> hold)
    {
        var job = CombatJobCatalog.Find(actor.Proxy!.ClassJob)!.Key;
        var gap = Vector3.Distance(actor.Position, enemy.Position) - actor.HitboxRadius - enemy.HitboxRadius;
        return CombatJobActionPolicy.Select(job, model, original, id => Metadata(actor, id), held: candidate =>
            candidate.DamagePotency <= 0 || candidate.Kind == "ability" && candidate.RecastSeconds > 35 &&
                !(phase == EdenPhase.Usurper && enemy.Casting.ActionId == 40224 && !HoldUsurperBurst) &&
                encounter is not IFruCombatTimeline { TimeUntilPandoraRelease: > 0 } ||
            Metadata(actor, candidate.ActionId) is not { CanTargetHostile: true } row || row.EffectiveRange < gap || hold(candidate),
            actionQueryProfile: model.EnrageQueryProfile100, gcdAware: true);
    }

    private static bool IsNinjutsuInput(uint action) => action is 2259 or 2261 or 2263 or >= 18805 and <= 18807 or
        >= 2265 and <= 2271 or 16491 or 16492 or 7403 or >= 18873 and <= 18881;

    private const int AlternateDebuffRetryMs = 6500;
    private static bool IsRoleDebuff(FruPartyProfile.Input input) => input.MedicineItem == 0 && input.Action is 7560 or 7549 or 7535;

    internal static int PendingDebuff(IReadOnlyList<FruPartyProfile.Input> queue, PartyRole seat, float elapsedMs)
    {
        for (var i = 0; i < queue.Count; ++i)
        {
            var input = queue[i];
            if (input.Seat == seat && IsRoleDebuff(input) && elapsedMs - input.TimeMs is >= 0 and <= AlternateDebuffRetryMs)
                return i;
        }
        return -1;
    }

    internal static void QueueRecordedInput(List<FruPartyProfile.Input> queue, EdenPhase? phase, FruPartyProfile.Input input)
    {
        // The previous Glare can still be waiting on Plenary Indulgence when the bell
        // comes due. Try the field first. A rejected placement still leaves Glare free.
        if (phase == EdenPhase.Pandora && input is { Action: 25862, TimeMs: 259933 })
        {
            for (var i = 0; i < queue.Count; ++i)
            {
                if (queue[i].Seat != input.Seat || queue[i].Action != 25859) continue;
                queue.Insert(i, input);
                return;
            }
        }
        queue.Add(input);
    }

    internal static int SupportRetryMs(EdenPhase? phase, FruPartyProfile.Input input) => (phase, input) switch
    {
        // The ice slide outlasts the ordinary retry. Keep one stationary cast on landing.
        (EdenPhase.Usurper, { Action: 37010, Target: 0, TimeMs: 59239 }) => 4500,
        // Carried recasts can shift the last step past the ordinary retry by a frame.
        // Keep the paid sequence together. TryInput still checks the live steps and proc.
        (EdenPhase.Usurper, { Action: >= 15999 and <= 16002 or 16192 or 16196 or 36983 }) => 5500,
        _ => 2500
    };

    internal static bool NeedsSettledCast(EdenPhase? phase, FruPartyProfile.Input input) =>
        phase == EdenPhase.Both && input is { Action: 37013, TimeMs: 76303 or 126396 } ||
        phase == EdenPhase.Usurper && input is { Action: 37010, TimeMs: 59239 } ||
        phase == EdenPhase.Pandora && input is { Action: 124, TimeMs: 183364 };

    // Budget against the routed plan, including a shield already waiting for an animation lock.
    // A free Edge can still consume Dark Arts. Never credit a future MP tick or shield break.
    internal static bool ReserveShieldMana(EdenPhase? phase, PartyRole seat, float elapsedMs, decimal mana, decimal darkArts,
        IReadOnlyList<FruPartyProfile.Input> pending, IReadOnlyList<FruPartyProfile.Input> plan, int first)
    {
        if (mana >= 6000 || darkArts > 0 || phase is not (EdenPhase.Fatebreaker or EdenPhase.Oracle)) return false;
        bool Assigned(FruPartyProfile.Input next) => next.Seat == seat && next.Action == 7393 &&
            (phase == EdenPhase.Fatebreaker ? next.TimeMs is 84871 or 144272 : next.TimeMs == 14037) &&
            next.TimeMs - elapsedMs is >= -2500 and <= 10000;
        for (int i = 0; i < pending.Count; i++)
            if (Assigned(pending[i])) return true;
        for (int i = first; i < plan.Count && plan[i].TimeMs <= elapsedMs + 10000; i++)
            if (Assigned(plan[i])) return true;
        return false;
    }

    // The return and spread routes can consume the entire recorded cast window.
    // Leave time for Swiftcast's own lock before the original request expires.
    internal static bool CanSwiftcastMovingShield(EdenPhase? phase, FruPartyProfile.Input input, float elapsedMs) =>
        input is { Action: 37013, Target: 0 } && elapsedMs - input.TimeMs is >= 0 and <= 1600 &&
        (phase == EdenPhase.Usurper && input.TimeMs is 58657 or 154618 ||
         phase == EdenPhase.Both && input.TimeMs is 48225 or 146626);

    // The far east bait misses the west healer's Rapture before the second water stack.
    internal static bool NeedsApocalypseWind(EdenPhase? phase, float elapsedMs, uint hp, uint shield, uint maximum) =>
        phase == EdenPhase.Oracle && elapsedMs is >= 123800 and < 129000 && hp > 0 && hp + (ulong)shield < maximum * .75;

    // Excogitation can already have covered the recorded off-tank target.
    // Recheck both tanks after Black Halo, before the three following swings.
    internal static SimCharacter? BlackHaloPatient(SimParty party, SimCharacter healer, float range) =>
        party.FilledSlots().Where(s => s.role.IsTank() && s.member.IsAlive() && s.member.Health < s.member.MaxHealth &&
            CombatAttackTarget.InRange(healer, s.member, range))
            .OrderBy(s => s.member.Health + (ulong)s.member.ConfirmedShieldHp)
            .ThenByDescending(s => s.role == PartyRole.OffTank).FirstOrDefault().member;

    private bool AcceptsEquippedRecording(FruPartyProfile.Input input, uint job) =>
        AcceptsAlternateRecording(movedRotations && input.Action is not (7548 or 7559)
            ? input with { Seat = Rotation(input.Seat) } : input, job);

    internal static bool AcceptsAlternateRecording(FruPartyProfile.Input input, uint job)
    {
        if (input.MedicineItem != 0)
            return input.Action == 0 && CombatGear100.TryStats(FruRecordedParty.JobFor(input.Seat), out var recorded) &&
                input.MedicineItem == recorded.MedicineItem;
        // RoutePlan already moved self targets to their actual seats. Check the equipped
        // job's own role action there, before applying the recording's job-specific filters.
        if (input.Action is 7548 or 7559)
            return input.Target == -(int)input.Seat - 1 && CombatJobCatalog.Find(job) is { } equipped &&
                CombatRoleResistance.For(equipped.Key, 100)?.ActionId == input.Action;
        return input.Seat switch
        {
            PartyRole.PhysRangedDps when job is 23 or 31 => input.Action is 16012 or 7541,
            PartyRole.CasterDps when job is 25 or 27 or 42 => input.Action == 7560,
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB when job is 20 or 22 or 34 or 41 => input.Action == 7549 ||
                input.Seat == PartyRole.MeleeDpsA && input.Action == 4243,
            PartyRole.MainTank or PartyRole.OffTank when job is 21 or 37 => input.Action is 7533 or 7535 or 7531 ||
                input.Seat == PartyRole.MainTank && input.Action == 4241,
            _ => false
        };
    }

    private static uint EquippedMedicine(SimCharacter actor) => CombatGear100.Find(actor.Proxy!.ClassJob, 100)!.MedicineItem;

    private bool NeedsCure(SimCharacter target) => NpcHealingPolicy.NeedsCure(target.Health, target.MaxHealth,
        casting.Values.Any(c => c.Target == target && NpcHealingPolicy.BasicCure(c.Input.Action)));

    private bool TryInput(FruPartyProfile.Input input, float now)
    {
        if (swiftRaise is { Spell: var held } && input.Seat == held.Caster.Role &&
            (input.Action != PartyHealerRaise.RaiseId(held.Caster) || input.Target >= 0 ||
             world.Party.Get(-input.Target - 1) != held.Target)) return false;
        if (HoldUsurperBurst && !KeepUsurperAssignment(input)) return false;
        var member = world.Party.Get(input.Seat);
        if (encounter.LocalSeatOnly && !ReferenceEquals(member, world.Party.Player)) return false;
        // Recorded openers and medicine must never consume a human peer's action lock.
        if (member is SimNetworkPuppet { BotDriven: false }) return false;
        // Once Memory's End has passed, spending Soul on the departing original can
        // occupy the last GCD that fits Soulsow. Leave Feint and support available.
        if (triedDowntimeSoulsow && input.Target == (int)EdenActor.Oracle && input.Action != 7549 &&
            due.Any(next => next.Seat == input.Seat && next.Action == 24387)) return false;
        if (input.Action == 16006 && member is SimPartyNpc && world.Party.DancePartnerSeat != -1)
        {
            if (world.Party.ChosenDancePartner() is not ISimPartyMember partner || partner.Role == input.Seat) return false;
            input = input with { Target = -(int)partner.Role - 1 };
        }
        if (member == null || !member.IsAlive() || member.ActionsLocked || member.Casting.IsBusy || world.Party.IsUsingLimitBreak(member) ||
            member is SimPartyNpc bot && (!bot.AiEnabled || bot.ManualActionUntil > now || casting.ContainsKey(bot) || peerCasts.ContainsKey(bot)) ||
            member is SimPlayer && (!DebugBotControl.Enabled || RequestPlayerInput == null)) return false;
        if (input.Action == 7549 && member is SimPlayer drg && DragoonAiActive && OwnsPlayerJobState)
            return RequestRecordedFeint(input, drg);
        if (input.Action is 4241 or 4243) return TryRecordedLimitBreak(input, member, now);
        if (RouteRecordedInput(member, input, now, out var iceTarget) is not { } routed ||
            Model(member) is not { Faulted: false } model) return false;

        // Advance once before reading readiness. Callbacks may change the actor or the active phase.
        AdvanceModel(member, model, now);
        if (model.Faulted || !member.IsAlive() || member.ActionsLocked || HoldUsurperBurst && !KeepUsurperAssignment(routed)) return false;
        if (!CanSpendRecordedResources(model, routed, now)) return false;
        var planned = ApplyPhaseAssignments(member, model, routed, now, iceTarget);
        if (planned.MedicineItem != 0) return TryRecordedMedicine(model, planned, now);
        if (ResolveRecordedSequence(member, model, planned, now, iceTarget, out var playerMudra) is not { } sequenced) return false;
        var button = ResolveEarnedButton(member, model, sequenced, now);
        if (ResolveReadySkill(member, model, button, now, iceTarget) is not { } ready) return false;
        return SubmitRecordedSkill(member, model, ready.Button, now, iceTarget, ready.Skill, playerMudra);
    }

    internal bool MayUseAbsoluteZeroAttack(FruPartyProfile.Input input, out SimEnemy? boss)
    {
        boss = null;
        if (phase != EdenPhase.Usurper || Rotation(input.Seat) != PartyRole.RegenHealer || input is not { Target: 0, Action: 16534 or 37010 }) return false;
        boss = encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Usurper &&
            e.Casting.ActionId == 40224 && CombatAttackTarget.Available(e) && !FruEncounterRules.MeetsAbsoluteZeroCheck(e.Health));
        return boss != null && world.Party.ActiveMembers().Count(m => m.Health == m.MaxHealth) == 8;
    }

    internal static bool FitsBeforeHealerAssignment(CombatJobModelAction attack, FruPartyProfile.Input next, float elapsedMs, bool needsGcd)
    {
        // Source timestamps can fall on either side of our decision frame. The assigned spell still goes first when both are due.
        var until = (next.TimeMs - elapsedMs) / 1000d;
        return CombatJobActionPolicy.FitsBeforeAssignment(attack, until + (needsGcd ? CombatAutomaticInput.DecisionInterval : 0), needsGcd);
    }

    private bool HealerAssignmentNeedsGcd(PartyRole seat, CombatJobModelBridge model, CombatJobModelAction attack, float now)
    {
        bool Support(FruPartyProfile.Input next) => next.Seat == seat && next.Target <= 0 && next.MedicineItem == 0 &&
            Natives.Data.Action(next.Action)?.ActionCategory == 2 && !MayUseAbsoluteZeroAttack(next, out _);
        if (due.Any(next => Support(next) && model.Actions(next.Action).Any(a => a.Ready))) return true;
        var elapsedMs = (now - entered) * 1000;
        var inputs = CombatInputs();
        for (var i = cursor; i < inputs.Count; i++)
        {
            var next = inputs[i];
            if (FitsBeforeHealerAssignment(attack, next, elapsedMs, true)) break;
            if (Support(next)) return true;
        }
        return false;
    }

    private float? RouteDashFacing(SimCharacter actor, uint action) => RouteDashFacing(world, actor, action);

    internal static float? RouteDashFacing(SimWorld world, SimCharacter actor, uint action) =>
        FruPositioning.MechanicOwnsMovement(actor) || world.Party.IsUsingLimitBreak(actor) ||
        actor.Proxy is not { Exists: true } proxy || actor.ClientPosition is not { } actual ? null :
            CombatNavigationActions.DashFacing(action, actor.Position, actor.MoveDestination, world.Obstacles, world.IsOutsideArena, actual, proxy.Rotation);

    private bool SubmitNpc(SimPartyNpc actor, SimCharacter target, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction action, FruPartyProfile.Input input, Vector3? ground, float now)
    {
        var context = world.DamageContext;
        if (HoldAttack(action, target)) return false;
        if (target is SimEnemy hostile && !encounter.CanApplyPartyDamage(world, actor, hostile, input.Action, context) &&
            !encounter.CanPrecast(actor, hostile, input.Action, action.CastSeconds)) return false;
        if (actor.ManualActionUntil > now || peerCasts.ContainsKey(actor)) return false;
        if (swiftRaise is { Spell: var reserved } && (actor == reserved.Caster || action.Resurrection) &&
            (actor != reserved.Caster || target != reserved.Target || !action.Resurrection || action.CastSeconds != 0)) return false;
        PartyHealerRaise? raise = null;
        if (action.Resurrection)
        {
            if (RaiseBusy() || action.CastSeconds > 0 && !PartyHealerRaise.Stationary(actor, now, action.CastSeconds)) return false;
            if (CombatHealerJobs.Find(actor.ClassJob) != null && action.CastSeconds > 0 && model.Actions(PartyHealerRaise.Swiftcast).Any(a => a.Ready)) return false;
            raise = PartyHealerRaise.Prepare(world, transport, actor, target, model, action);
            if (raise == null) return false;
        }
        // A displayed NPC can still be interpolating for a packet after its route has completed.
        if (action.CastSeconds > 0 &&
            (phase == EdenPhase.Pandora && action.ActionId is 25859 or 25865 || NeedsSettledCast(phase, input)) &&
            actor.MoveDestination == null && actor.ClientPosition is { } displayed && !actor.HasStationarySample(displayed)) return false;
        if (!CombatCastMovement.CanWalkDuringCast(actor) && !actor.ReadyForStationaryCast(now, action.CastSeconds)) return false;
        var key = $"fru:{++sequence}";
        try
        {
            float? dashFacing = null;
            if (CombatNavigationActions.IsDirectionalDash(action.ActionId))
            {
                dashFacing = RouteDashFacing(actor, action.ActionId);
                if (dashFacing == null) return false;
            }
            if (!Press(actor, target, model, row, action, key, ground: ground.HasValue ? world.Coordinates.ToGlobal(ground.Value) : null)) return false;
            if (dashFacing is { } facing) actor.TurnTo(facing);
            casting[actor] = (key, target, context, now + action.CastSeconds, action.Resurrection, input);
            if (raise != null)
            {
                playerRaise = (key, raise);
                swiftRaise = null;
            }
            var provokeSource = input.Action == 7533 ? ActionActorSnapshot.Capture(actor) : null;
            var provokeTarget = input.Action == 7533 ? ActionActorSnapshot.Capture(target) : null;
            IssueNpcCast(actor, target, action, ground,
                () => InterruptMovingNpc(actor, model, key),
                () => casting.TryGetValue(actor, out var active) && active.Key == key &&
                    (!action.Resurrection || CurrentRaise(actor, target, key)),
                ctx =>
                {
                    casting.Remove(actor);
                    if (!Release(actor, target, model, key, input.Action))
                    {
                        if (playerRaise?.Key == key) playerRaise = null;
                        return EnemyActionResponseDisposition.Uncertain;
                    }
                    if (input.Action == 7533 && actor.Casting.ActionExecutionId is { } execution &&
                        model.TryGetConfirmedStatusSequence(key, out var global))
                    {
                        if (encounter is FruEncounterScenario scenario)
                            scenario.OnNpcProvokeReleased(provokeSource, provokeTarget, context, execution, global);
                        world.SimEvents.Raise(new ActionReleased(ctx.Action, actor, execution, global, world.Events.Elapsed));
                    }
                    return EnemyActionResponseDisposition.Owned;
                }, () => { if (casting.TryGetValue(actor, out var pending) && pending.Key == key) Cancel(actor); });
            return true;
        }
        catch (InvalidOperationException error) { Cancel(actor); Report(actor, input.Action, error.Message); return false; }
    }

    // Somber Dance can take the recorded target out of range while the other
    // original stays in melee. Check both before downgrading to a ranged GCD.
    // AimJointAttack still owns the final target and the HP balance check.
    private bool InWeaponskillRange(SimCharacter actor, SimEnemy original, float range) =>
        CombatAttackTarget.InRange(actor, original, range) ||
        phase == EdenPhase.Both && CombatAttackTarget.FirstReachable(actor, encounter.DamageTargets, range) != null;

    private CombatJobModelAction? ReplacementWeaponskill(SimCharacter npc, SimEnemy enemy, CombatJobModelBridge model,
        uint planned, CombatJobModelAction? available, float now)
    {
        if (!CombatAttackTarget.Available(enemy) || planned == 24380 && phase is not (EdenPhase.Both or EdenPhase.Pandora) &&
            !(phase == EdenPhase.Ice && FreshUsurperPractice)) return null;
        return CombatJobActionPolicy.RecoverAttackGcd(model, planned, available,
            id => Metadata(npc, id) is { CanTargetHostile: true } row && InWeaponskillRange(npc, enemy, row.EffectiveRange),
            cast => cast <= 0 || npc.MoveDestination == null || CanPauseForCast(npc, now, cast));
    }

    private bool CanPauseForCast(SimCharacter member, float now, float castSeconds)
        => (member is SimPartyNpc || member is SimPlayer && DebugBotControl.Enabled && world.Party.IsBotDriven(member)) &&
            member.CastMoveBudget(now) >= MathF.Max(0, castSeconds - Plugin.Config.CastInterruptThreshold);

    // A different kill time can carry three earned stacks into the next boss, or leave the
    // caster short of both colours for the recorded sword combo. Only replace attack GCDs.
    private CombatJobModelAction? RedMageAttack(SimCharacter caster, SimEnemy boss, CombatJobModelBridge model,
        uint planned, float now)
    {
        var range = Vector3.Distance(caster.Position, boss.Position) - caster.HitboxRadius - boss.HitboxRadius;
        var leavingMelee = planned != 7527 && (caster.MoveDestination is { } dest &&
            Vector3.Distance(dest, boss.Position) - caster.HitboxRadius - boss.HitboxRadius > 2.92f ||
            caster.PlannedDepartureAt is { } dep && dep - now < 4.4f);
        var strandedBeyondMelee = range > 5.5f && (caster.MoveDestination is not { } moveDest ||
            Vector3.Distance(moveDest, boss.Position) - caster.HitboxRadius - boss.HitboxRadius > 3.5f);
        var lifetime = CombatAttackTarget.LongestObservedLifetime(encounter.DamageTargets, world.DamageContext, now);
        foreach (var id in CombatRedMageActionPolicy.AttackButtons(model, planned, encounter.TargetableFor(boss), lifetime, strandedBeyondMelee).Distinct())
        {
            if (caster is SimPlayer && redMagePlayerRetryAfter.GetValueOrDefault(id) > now) continue;
            if (Metadata(caster, id) is not { } row || row.EffectiveRange < range) continue;
            if (id == 7527 && planned != 7527 && (leavingMelee || range > row.EffectiveRange - (caster.NeedsCastTravel ? .25f : .08f))) continue;
            var action = model.Actions(id).FirstOrDefault(skill => skill.Ready);
            if (action == null || id is 25855 or 25856 && action.CastSeconds > 0) continue;
            if (!CanCastWhileSteering(caster) && action.CastSeconds > 0 && caster.NeedsCastTravel && !CanPauseForCast(caster, now, action.CastSeconds)) continue;
            return action;
        }
        return null;
    }

    private void InterruptMovingNpc(SimPartyNpc npc, CombatJobModelBridge model, string key)
    {
        if (!casting.TryGetValue(npc, out var pending) || pending.Key != key) return;
        bool retry = playerRaise?.Key != key && !UsesAlternateRotation(npc) && !model.HasConfirmedPlannedInput(key) &&
            (pending.Input.Action == 24387 && encounter.DamageTargets.Count == 0 || retriedCasts.Add(pending.Input));
        Cancel(npc);
        npc.CastMovePauseRemaining = 0;
        if (!retry) return;
        int next = due.FindIndex(input => input.TimeMs > pending.Input.TimeMs);
        due.Insert(next < 0 ? due.Count : next, pending.Input);
    }

    private void Cancel(SimPartyNpc npc)
    {
        if (!casting.Remove(npc, out var pending)) return;
        if (playerRaise?.Key == pending.Key) playerRaise = null;
        Withdraw(models[npc], pending.Key);
    }
    protected override void CancelNpcCasts()
    {
        foreach (var npc in casting.Keys.ToArray()) Cancel(npc);
    }

}
