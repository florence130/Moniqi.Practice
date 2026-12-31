using DiveTiming = AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;

namespace AnoMech.Scenarios.Dragonsong;

// One seat's fixed P2-P7 cooldown plan: the seat's job, the action ids it owns, and the slots.
internal sealed record PartyPlanSeat(byte Job, uint[] Actions, PartyPlanSlot[] Slots);
// Open/Close: the slot's whole window when it is not the default [At - PartyPlanEarly, At + PartyPlanLate]. A burst-bound skill
// (Dragonfire Dive, Stardiver) may be used anywhere in its raid-buff burst, not at the one moment a reference press happened to
// fall: held to the burst's later half they were used after the burst ended (game run 2026-11-15 00:49).
internal sealed record PartyPlanSlot(string Phase, float At, uint Action, float? Open = null, float? Close = null)
{
    internal float OpensAt => Open ?? At - DragonsongFight.PartyPlanEarly;
    internal float ClosesAt => Close ?? At + DragonsongFight.PartyPlanLate;
}

// Planned slots are reservations. A ready single-charge action may also be inserted when
// its full cooldown recovers before the next reservation; unknown cross-phase demand stays held.
public sealed partial class DragonsongFight
{
    // Successful cast timestamps in TH9p6FDMGnZ3Q87h fights 12 (after the knights) and 10 (P2-P7).
    // Reference times are cast completions. The selected bot must start its actual cast before that point.
    private const float RescueMedica = 46.525f;
    private static readonly Dictionary<(string Phase, uint Action), float[]> GroupHealCasts = new()
    {
        [("P1.5", 133)] = [1.787f],
        [("P1.5", 186)] = [2.502f, 6.862f],
        [("P2", 133)] = [58.623f, 106.303f, 124.801f],
        [("P2", 186)] = [32.136f, 50.119f, 62.008f, 114.224f, 124.356f, 150.482f],
        [("P3", 133)] = [1.383f],
        [("P3", 186)] = [18.993f],
        [("P4", 133)] = [1.783f],
        [("P4", 186)] = [45.132f],
        [("P4.5", 133)] = [4.147f, RescueMedica],
        [("P4.5", 186)] = [3.390f, 55.076f, 68.759f],
        [("P5", 133)] = [53.736f, 99.425f, 158.977f],
        [("P5", 186)] = [53.603f, 93.616f, 113.301f, 171.992f],
        [("P6", 133)] = [31.181f, 64.397f, 76.834f, 102.278f, 145.162f, 175.023f, 184.238f, 203.476f, 214.884f],
        [("P6", 186)] = [35.247f, 82.658f, 100.142f, 137.179f, 142.929f, 156.428f, 168.986f, 173.726f, 181.376f, 185.222f, 194.397f, 214.973f],
        [("P7", 124)] = [32.602f, 110.801f, 119.463f, 192.199f, 199.155f],
        [("P7", 133)] = [30.189f, 51.002f, 98.889f, 107.142f, 134.154f, 150.685f, 189.747f],
        [("P7", 186)] = [27.284f, 36.090f, 38.504f, 63.675f, 100.544f, 110.400f, 113.616f, 116.340f, 118.750f, 142.109f, 186.220f, 194.832f, 197.283f, 199.691f],
    };
    // rtKv3Z9FkG87AWDH, fight 3. These two healers cleared together with the same WAR/PLD pair.
    private static readonly float[] NidhoggSuccors = [3.748f, 53.349f, 116.513f];
    private static readonly float[] NidhoggRaptures = [48.301f, 55.848f, 82.822f, 112.716f, 115.172f];
    internal bool UsesNidhoggHealerPair => SourceOwnsActions && SourceOwnsP1Support && Phase == "P3";
    private float[] GroupSlots(uint action) => UsesNidhoggHealerPair ? action switch
    {
        186 => NidhoggSuccors, 16534 => NidhoggRaptures, _ => [],
    } : GroupHealCasts.GetValueOrDefault((Phase, action)) ?? [];

    private readonly HashSet<(SimCharacter Source, string Phase, uint Action, float At)> completedGroupHeals = [];

    internal bool UsesGroupHealSlots(uint job, uint action) => SourceOwnsActions && Phase != "P1" &&
        (job == 24 && (action is 124 or 133 || action == 16534 && UsesNidhoggHealerPair) || job == 28 && action == 186);

    // The final Shockwaves target Haurchefant alone. Succor does not shield him.
    internal bool GroupBarrierPlanned(SimWorld world) =>
        Phase != "P4.5" || ObservesRaidwide(world, 30f, actionId: DragonsongConstants.ActionId.PureOfHeart);

    private bool UltimateEndMedicaWindow(uint action, float now) => action == 124 && UltimateEndSupportPlanned &&
        now is >= 153f and < 158f;

    private float? EyeRecoverySlot(float now, uint action)
    {
        if (Phase != "P3" || !SourceOwnsP1Support || action is not (186 or 124 or 16553 or 3600 or 3614)) return null;
        foreach (var at in DiveTiming.EyeAt)
            if (now >= at - (action == 186 ? 7.5f : 5f) && now < at - 1f) return at;
        return null;
    }

    internal SimCharacter? AtRiskEyeRecipient(SimWorld world, SimCharacter source, float eye, float radius)
    {
        if (radius <= 0 || DragonsongNumbers.Unmitigated("P3", DragonsongConstants.ActionId.EyeOfTheTyrant) is not { } hit) return null;
        var jumper = eye == DiveTiming.EyeAt[0] ? DragonsongConstants.StatusId.FirstInLine : DragonsongConstants.StatusId.ThirdInLine;
        return world.Party.ActiveMembers().Where(member => member.IsAlive() && member.FindStatus(jumper) is not { Hidden: false } &&
                System.Numerics.Vector3.Distance(member.Position, source.Position) <= radius)
            .Select(member => (Member: member, Margin: (double)member.Health + member.ConfirmedShieldHp -
                hit.LostFor(member) * (1 + Core.EnemyActions.IncomingDamage.Variance)))
            .Where(entry => entry.Margin <= 0).OrderBy(entry => entry.Margin).Select(entry => entry.Member).FirstOrDefault();
    }

    internal SimCharacter? EyeDignityTarget(SimWorld world, SimCharacter source, float range)
        => UsesNidhoggHealerPair && LogTime(world) is { } now && EyeRecoverySlot(now, 3614) is { } eye
            ? AtRiskEyeRecipient(world, source, eye, range) : null;

    internal bool TwinBurnHealingCanWait(SimWorld world) => SourceOwnsActions && SourceOwnsP1Support &&
        SourceOwnsP6Healing && Phase == "P6" && LogTime(world) > P6Dragons.DragonsongP6State.PassAt[3] + .5f &&
        Progression?.TwinEnrageRemaining() > 0 && world.Party.ActiveMembers().All(m => m.IsAlive() && m.Health > .3m * m.MaxHealth);

    // One recovery cast after the meteors, with room for the heal and its regen
    // before Ancient Quaga. The next recorded Medica II is after Heavenly Heel.
    private bool AfterMeteors(SimCharacter source, uint action, float now) =>
        Phase == "P5" && SourceOwnsActions && SourceOwnsP1Support && action == 133 && now is >= 128f and < 140f &&
        !completedGroupHeals.Contains((source, Phase, action, 140f));

    // The second Medica II can miss its narrow reference slot after a rescue cast.
    // Use the same reservation while the party is wounded and Pure of Heart is visible.
    private bool RescueMedicaWindow(SimWorld world, SimCharacter source, uint action) =>
        Phase == "P4.5" && SourceOwnsActions && SourceOwnsP1Support && action == 133 &&
        source is SimPartyNpc { ClassJob: 24 } && !completedGroupHeals.Contains((source, Phase, action, RescueMedica)) &&
        RescueRecipient is { IsCurrent: true, Actor: var ally } && ally.Health > .30m * ally.MaxHealth &&
        ObservesRaidwide(world, 11f, actionId: DragonsongConstants.ActionId.PureOfHeart);

    internal bool GroupHealApproaching(SimWorld world, SimCharacter source, uint action)
        => !TwinBurnHealingCanWait(world) && LogTime(world) is { } now && (RescueMedicaWindow(world, source, action) ||
            PrisonHealSlot(world, source, action, now, 0, float.PositiveInfinity) != null ||
            AfterMeteors(source, action, now) || UltimateEndMedicaWindow(action, now) ||
            EyeRecoverySlot(now, action) is { } eye && !completedGroupHeals.Contains((source, Phase, action, eye)) ||
            GroupSlots(action).Any(at => at >= now - .65f && at <= now + 3.2f && !completedGroupHeals.Contains((source, Phase, action, at))));

    internal float? NextGroupHealSlot(SimWorld world, SimCharacter source, uint action, float castSeconds, float radius = 0)
    {
        if (LogTime(world) is not { } now || TwinBurnHealingCanWait(world)) return null;
        if (PrisonHealSlot(world, source, action, now, castSeconds, radius) is { } prison) return prison;
        if (RescueMedicaWindow(world, source, action) && radius > 0 && source.MoveDestination == null &&
            !ObservesRaidwide(world, castSeconds + 1f, actionId: DragonsongConstants.ActionId.PureOfHeart) &&
            source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds) &&
            world.Party.ActiveMembers().Count(member => member.IsAlive() && member.MaxHealth > 0 &&
                member.Health + (long)member.ConfirmedShieldHp < .80m * member.MaxHealth &&
                System.Numerics.Vector3.Distance(member.Position, source.Position) <= radius) >= 2) return RescueMedica;
        if (AfterMeteors(source, action, now) && now + castSeconds <= 140f && radius > 0 && source.MoveDestination == null &&
            source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds) &&
            world.Party.ActiveMembers().Count(member => member.IsAlive() && member.MaxHealth > 0 &&
                member.Health + (long)member.ConfirmedShieldHp < .70m * member.MaxHealth &&
                System.Numerics.Vector3.Distance(member.Position, source.Position) <= radius) >= 2) return 140f;
        if (EyeRecoverySlot(now, action) is { } eye && now + castSeconds + 1f < eye &&
            (castSeconds == 0 || source.MoveDestination == null &&
                source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds)) &&
            !completedGroupHeals.Contains((source, Phase, action, eye)) && AtRiskEyeRecipient(world, source, eye, radius) != null) return eye;
        // Leave the later Plenary/Rapture weave intact. Confirm this extra GCD only on successful release.
        if (UltimateEndMedicaWindow(action, now) && source.MoveDestination == null && radius > 0 &&
            source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds) &&
            !completedGroupHeals.Contains((source, Phase, action, 153f)) &&
            DragonsongNumbers.Unmitigated("P2", DragonsongConstants.ActionId.UltimateEndAoe) is { } hit &&
            world.Party.ActiveMembers().Count(member => member.IsAlive() && member.Health < member.MaxHealth &&
                System.Numerics.Vector3.Distance(member.Position, source.Position) <= radius &&
                member.Health + (long)member.ConfirmedShieldHp <= hit.LostFor(member) * (1 + Core.EnemyActions.IncomingDamage.Variance)) >= 2)
            return 153f;
        var finish = now + castSeconds;
        foreach (var at in GroupSlots(action))
            if (finish >= at - .65f && finish <= at + .65f && !completedGroupHeals.Contains((source, Phase, action, at))) return at;
        return null;
    }

    // The healers split at Lightning Storm. Each source uses the same logged completion window
    // even while Thordan is away. An existing shield or heal can already cover its half.
    internal float? StrengthGroupHealSlot(SimWorld world, SimCharacter source, uint job, uint action, float castSeconds, float radius)
    {
        if (Phase != "P2" || !SourceOwnsActions || !SourceOwnsP1Support || radius <= 0 ||
            !(job == 28 && action == 186 || job == 24 && action == 133) ||
            LogTime(world) is not (>= 27f and < 64f) || !GroupHealApproaching(world, source, action) ||
            castSeconds > 0 && (source.MoveDestination != null || source is SimPlayer { IsMoving: true } ||
                !source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds))) return null;
        if (!world.Party.ActiveMembers().Any(member => member.IsAlive() &&
            System.Numerics.Vector3.Distance(source.Position, member.Position) <= radius &&
            (member.Health < member.MaxHealth || action == 186 && member.ConfirmedShieldHp == 0))) return null;
        return NextGroupHealSlot(world, source, action, castSeconds, radius);
    }

    internal void ConfirmGroupHealSlot(SimCharacter source, string castPhase, uint action, float at)
        => completedGroupHeals.Add((source, castPhase, action, at));

    // A slot opens this long before its planned time (the reference press) and closes this long after.
    internal const float PartyPlanEarly = 1f, PartyPlanLate = 10f;
    // The melee Limit Break 3 of P7: tVrc's Dragoon cast Dragonsong Dive at P7 116 s (JTYX's Monk at 193 s, TH9p's Ninja at 215 s).
    internal const float PartyPlanLimitBreakAt = 20f; // Earliest candidate; actual burst/movement windows decide admission.
    private static readonly HashSet<string> PartyPlanPhases = ["P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];

    public static string PartyPlanSeatOf(SimWorld world, SimCharacter actor)
        => PartyPlanSeatForJob(world, actor, actor is SimPartyNpc bot ? bot.ClassJob : actor.Proxy?.ClassJob ?? 0);

    internal static string PartyPlanSeatForJob(SimWorld world, SimCharacter actor, byte job)
    {
        if (actor is not ISimPartyMember member) return string.Empty;
        // The original D2 Dragoon was recorded as "Player". Moving a job to another mechanic seat keeps its source timeline.
        var jobSeat = world.Party.SwapJobSeat(member.Role);
        return jobSeat == Core.Game.Party.PartyRole.MeleeDpsB && job == 22 ? "Player" : jobSeat.ToString();
    }

    // Whether the plan holds `actionId` for `actor` (job `job`) now: null when the plan does not own the action for
    // this seat and job now (P1, P1.5, an unplanned action, another job in the seat), else true outside its slots.
    public bool? PartyPlanHolds(SimWorld world, SimCharacter actor, byte job, uint actionId)
        => PartyPlanHold(phase, LogTime(world), PartyPlanSeatForJob(world, actor, job), job, actionId);

    internal float? SecondGigaflareAt { get; set; }
    internal float? UntilSecondGigaflare(SimWorld world) => HasFinalRaidPlan90 && SourceOwnsActions
        ? SecondGigaflareAt - LogTime(world) : null;

    private System.Func<SimCharacter, float>? finalMovementForecast;
    internal void SetFinalMovementForecast(System.Func<SimCharacter, float> forecast) => finalMovementForecast = forecast;
    private System.Func<SimCharacter,float>? finalScheduledMovementForecast;
    internal void SetFinalScheduledMovementForecast(System.Func<SimCharacter,float> forecast)=>finalScheduledMovementForecast=forecast;
    internal float FinalMovementIn(SimCharacter actor) => SourceOwnsActions && HasFinalRaidPlan90
        ? finalScheduledMovementForecast?.Invoke(actor) ?? float.MaxValue : float.MaxValue;
    internal float FinalCasterMovementIn(SimCharacter actor) => SourceOwnsActions && HasFinalRaidPlan90 && actor is SimPartyNpc
        ? finalMovementForecast?.Invoke(actor) ?? float.MaxValue : float.MaxValue;

    // The rotation can anticipate a change of position without predicting a tower, jump
    // assignment or lance direction. The observed strategy still owns every movement.
    private static readonly float[] NidhoggMovementChanges = BuildNidhoggMovementChanges();

    private static float[] BuildNidhoggMovementChanges()
    {
        var times = new List<float> { DiveTiming.OrdersAt };
        times.AddRange(DiveTiming.JumpAt);
        times.AddRange(DiveTiming.TowersAt);
        foreach (var pair in DiveTiming.WheelAt) times.AddRange(pair);
        for (var wave = 0; wave < DiveTiming.TowersAt.Length; wave++)
        {
            var aim = DiveTiming.GeirskogulAimAt(wave);
            times.Add(aim);
            times.Add(aim + DiveTiming.GeirskogulCast);
        }
        times.Add(DiveTiming.FirstDrachenlanceAt - 3.5f);
        times.Add(DiveTiming.FirstDrachenlanceAt);
        times.Add(DiveTiming.FourTowersAt - 5f);
        times.Add(DiveTiming.FourTowersAt);
        times.Add(DiveTiming.LastGeirskogulAimAt);
        times.Add(DiveTiming.SoulTetherAt);
        return times.Distinct().Order().ToArray();
    }

    internal static float NidhoggCasterMovementIn(float? clock, bool holdingThroughThirdRay = false)
    {
        if (clock is not { } now || !float.IsFinite(now) || now < 0) return float.MaxValue;
        var index = System.Array.BinarySearch(NidhoggMovementChanges, now);
        if (index < 0) index = ~index;
        if (holdingThroughThirdRay && index < NidhoggMovementChanges.Length &&
            NidhoggMovementChanges[index] == DiveTiming.GeirskogulAimAt(2) + DiveTiming.GeirskogulCast) index++;
        return index < NidhoggMovementChanges.Length ? NidhoggMovementChanges[index] - now : float.MaxValue;
    }

    internal float? NidhoggEnrageReleaseAt { get; set; }
    internal float? NidhoggBurnRemaining(SimWorld world) => phase == "P3" && SourceOwnsActions && SourceOwnsP1Support &&
        NidhoggEnrageReleaseAt is { } end ? System.Math.Max(0f, end - world.Events.Elapsed) : null;

    internal float? ThordanEnrageReleaseAt { get; set; }
    internal float? ThordanBurnRemaining(SimWorld world) => (phase is "P2" or "P5") && SourceOwnsActions && SourceOwnsP1Support &&
        ThordanEnrageReleaseAt is { } end ? System.Math.Max(0f, end - world.Events.Elapsed) : null;

    // The dedicated Trinity, towers and Gigaflare checks run before discretionary recovery.
    // Allow another damage cast in the gaps while HoTs and the fairy are working.
    private float[]? finalImpacts;
    private float[]? finalTowerCasts;
    // The Scholar needs a stack going into the cast. A refill coming off cooldown
    // during the train may not get a weave until after the field request expires.
    internal bool ReserveLastTowerFlow(SimWorld world, double refillIn) =>
        finalTowerCasts is { Length: > 0 } && LogTime(world) is { } now && now + refillIn >= finalTowerCasts[^1];

    internal void SetFinalImpacts(P7DragonKing.DragonsongP7State state)
    {
        finalTowerCasts = state.Cycles.Select(cycle => cycle.AkhMornCastAt).ToArray();
        finalImpacts = state.Cycles.SelectMany((cycle, i) => cycle.TrinityA.Concat(cycle.TowerAt)
            .Concat(cycle.TrinityB).Concat(i < 2 ? cycle.GigaflareAt.Concat(cycle.TrinityC) : []))
            .OrderBy(at => at).ToArray();
    }

    // Do not spend the tower's Equilibrium during the healing gap after the second
    // Trinity. The ordinary recovery policy is still free to rescue a critical tank.
    internal bool HoldSelfRecovery(SimWorld world, SimCharacter source, uint actionId)
    {
        if (actionId != 3552 || !SourceOwnsActions || source.Health <= .30m * source.MaxHealth ||
            LogTime(world) is not { } now) return false;
        if (phase == "P3") return SourceOwnsP1Support && now is >= 60f and < 84.1f;
        // Equilibrium comes back between trains, before the two tank hits.
        // Save it through those hits so the planned self-heal can cover the train.
        return HasFinalRaidPlan90 && finalTowerCasts != null &&
            finalTowerCasts.Any(cast => now >= cast - 12f && now < cast + 7f);
    }
    internal float? FinalRecoveryLead(SimWorld world)
    {
        if (!HasFinalRaidPlan90 || !SourceOwnsActions || finalImpacts == null || LogTime(world) is not { } now) return null;
        // Allow the impact to settle, then use the next hit, even while the
        // previous animation is still playing. Multi-hit protection is independent.
        foreach (var hit in finalImpacts) if (hit + .25f >= now) return hit - now;
        return float.PositiveInfinity;
    }
    internal static bool FinalRecoveryCanWait(float? lead, decimal ratio, bool castingHeal, bool danger) =>
        !danger && (lead == float.PositiveInfinity || ratio > .45m && (lead > 7f || ratio >= .55m && lead > 5f || castingHeal && lead > 3.5f));
    // Count only an applied shield. Keep raw HP for emergency triage and every
    // multi-hit window, where the first hit can consume the entire barrier.
    internal static decimal FinalRecoveryRatio(uint health, uint shield, uint maximum, bool danger) =>
        (danger || health <= .45m * maximum ? health : health + (decimal)shield) / maximum;
    private float? finalOutputDeadline;
    private float[]? finalRaidWindows;
    private ICombatPlanningSource? finalPaladin;
    internal bool HasFinalRaidPlan90 => phase == "P7" && finalRaidWindows != null;

    internal bool CanFundFirstTowerIntervention(SimCharacter member)
    {
        if (!HasFinalRaidPlan90 || !member.IsAlive() || finalPaladin is not { Faulted: false } model ||
            model.SourceActor.EntityId != member.EntityId || model.SourceActor.GameObjectId != member.GameObjectId.Id)
            return false;
        // The first 50 Oath belongs to Holy Sheltron until its own buff is confirmed.
        var sheltron = member.FindStatus(2674, member.GameObjectId) is { IsActive: true };
        return model.Readiness.Oath >= (sheltron ? 50 : 100);
    }

    internal static bool FinalRaidBuff(string? key, bool managed) =>
        key is "CHAIN_STRATAGEM" or "BATTLE_LITANY" or "BATTLE_VOICE" or "RADIANT_FINALE" or "DOKUMORI" ||
        managed && key is "ARCANE_CIRCLE" or "EMBOLDEN";

    internal void InitializeFinalRaidPlan(SimWorld world, IEnumerable<ICombatPlanningSource> models, int remoteSeats = 0)
    {
        if (phase != "P7" || finalRaidWindows != null || finalOutputDeadline is not { } end || LogTime(world) is not { } now) return;
        var party = models.ToArray();
        if (remoteSeats is < 0 or > 7 || party.Length + remoteSeats is < 7 or > 8 ||
            party.Any(m => m.Faulted || m.Level != 90)) return;
        if (world.Party.GetByJobSeat(Core.Game.Party.PartyRole.OffTank) is { } off && P1Job(off) == 19)
            finalPaladin = party.FirstOrDefault(m => m.SourceActor.EntityId == off.EntityId && m.SourceActor.GameObjectId == off.GameObjectId.Id);
        var readiness = party.SelectMany(m => m.Cooldowns.All())
            .Where(c => c.Key is { } key && key.StartsWith("cd_", System.StringComparison.Ordinal) && FinalRaidBuff(key[3..], SourceOwnsActions))
            .GroupBy(c => c.Key)
            .Select(group => group.Min(c => now + c.ReadyIn))
            .ToArray();
        if (readiness.Length == 0 && remoteSeats == 0) { finalRaidWindows = []; return; }
        // In an all-player party the host may have no raid buff. Publish the
        // normal opener and let each owner check its own cooldown and charges.
        var opener = System.Math.Max(2.5, now);
        var first = readiness.Length == 0 ? opener : CombatRaidBurstPlanner.First(end, readiness, opener);
        finalRaidWindows = Enumerable.Range(0, 16).Select(i => (float)(first + i * 120)).Where(at => at + .7 < end).ToArray();
    }
    // Chain can return one animation lock before Battle Voice. Use that gap before
    // Gigaflare forces a sequence of healing casts and the next two-minute window drifts.
    internal bool FinalChainOpening(SimWorld world) => SourceOwnsActions && HasFinalRaidPlan90 &&
        LogTime(world) is { } now && finalRaidWindows!.Any(at => now >= at - 1.4f && now < at + 4f);

    internal bool InLastFinalBurst(SimWorld world) => HasFinalRaidPlan90 && finalRaidWindows is { Length: > 0 } windows &&
        LogTime(world) >= windows[^1];

    internal SimCharacter? FinalLimitBreakUser(SimWorld world)
    {
        if (!SourceOwnsActions || !HasFinalRaidPlan90 || world.Party.LimitBreak.FilledBars != 3 ||
            LogTime(world) is not { } at || at < PartyPlanLimitBreakAt) return null;
        var a = AutomaticPartyMember(world, Core.Game.Party.PartyRole.MeleeDpsA);
        var b = AutomaticPartyMember(world, Core.Game.Party.PartyRole.MeleeDpsB);
        // Keep a player-controlled melee's established assignment; a non-melee main delegates to D1.
        var user = RoomProjection ? roomMeleeLimitBreak is { } role ? world.Party.Get(role) : null
            : b is SimPlayer ? b : a ?? b;
        if (user == null || user is SimPlayer { IsMoving: true } || user.Casting.IsBusy || user.ActionsLocked ||
            user.MoveDestination is { } to && System.Numerics.Vector2.DistanceSquared(new(to.X,to.Z), new(user.Position.X,user.Position.Z)) > .25f ||
            FinalMovementIn(user) < 9 || OutputDowntimeIn(world,user) < 9) return null;
        var burst = BurstWindowState(world);
        return burst.Left > 0 || burst.UntilNext < 9 ? null : user;
    }

    internal void SetFinalOutputDeadline(float deadline) => finalOutputDeadline = deadline;
    internal void UpdateAutoStop(SimWorld world)
    {
        if (!CombatAutoStop.Enabled || !SourceOwnsActions || Progression is not { IsCurrent: true, Failed: false, Defeated: false } ||
            MeteorStrategy != null || OpeningPrecast || P2Preparing)
        {
            world.Party.AutoStop.Clear();
            return;
        }
        var (row, remaining) = phase switch
        {
            "P2" => (DragonsongConstants.BNpcBaseId.KingThordan, ThordanBurnRemaining(world)),
            "P3" => (DragonsongConstants.BNpcBaseId.Nidhogg, NidhoggBurnRemaining(world)),
            "P7" when finalOutputDeadline is { } end && LogTime(world) is { } now =>
                (DragonsongConstants.BNpcBaseId.DragonKingThordan, (float?)(end - now)),
            _ => (0u, (float?)null)
        };
        var target = row == 0 ? null : world.Children.OfType<SimEnemy>().FirstOrDefault(enemy =>
            enemy.BNpcBaseId == row && DragonsongPhaseActors.Owns(world, enemy) && CombatAttackTarget.Available(enemy));
        world.Party.AutoStop.Update(world, target, remaining);
    }

    internal bool? PartyPlanHolds(SimWorld world, SimCharacter actor, byte job, CombatJobModelAction action,
        ICombatPlanningSource model) =>
        new DragonsongReservation(this, world, actor, job, action, model, LogTime(world))
            .Decide(finalTowerCasts, finalRaidWindows, finalOutputDeadline);

    internal static bool? PartyPlanHold(string? phase, float? logTime, string seat, byte job, uint actionId,
        float? recoveryRecast = null, float? swordCastAt = null)
    {
        if (phase == null || !PartyPlanPhases.Contains(phase) || !PartyPlanSeats.TryGetValue(seat, out var plan) ||
            plan.Job != job || !plan.Actions.Contains(actionId)) return null;
        if (logTime is not { } now) return true;
        // Leave time for the hit to apply before the first sacrifice (0.632-0.743s in the 2411 field run).
        if (phase == "P7" && job == 24 && actionId == 3571 && recoveryRecast is > 0 && swordCastAt is { } start &&
            now >= start && now < start + P7DragonKing.DragonsongP7State.FirstSwordDelay - .8f) return false;
        var next = float.PositiveInfinity;
        foreach (var slot in plan.Slots)
        {
            if (slot.Action != actionId || slot.Phase != phase) continue;
            if (now >= slot.OpensAt && now <= slot.ClosesAt) return false;
            if (slot.OpensAt > now) next = System.MathF.Min(next, slot.OpensAt);
        }
        // Without another known opportunity a cross-phase carry cannot be proved.
        return !(recoveryRecast is > 0 and var recast && float.IsFinite(next) && now + recast + .7f <= next);
    }

    // Seconds until the next slot of `actor`'s seat opens in this phase (float.MaxValue when none is left or there is
    // no clock): a bot that declined mid-GCD is next asked then, not polled.
    public float PartyPlanNextOpen(SimWorld world, SimCharacter actor)
        => PartyPlanNextOpenAt(phase, LogTime(world), PartyPlanSeatOf(world, actor));

    internal static float PartyPlanNextOpenAt(string? phase, float? logTime, string seat)
    {
        if (phase == null || logTime is not { } now || !PartyPlanSeats.TryGetValue(seat, out var plan)) return float.MaxValue;
        var opens = plan.Slots.Where(s => s.Phase == phase && s.OpensAt > now).Select(s => s.OpensAt - now);
        return opens.DefaultIfEmpty(float.MaxValue).Min();
    }

    // Seconds to the reference kill's next boss downtime in this phase (PartyPlanDowntime), 0 inside one, and
    // float.MaxValue when none is left or the phase has no clock. BossMod BLM never saw a downtime coming: it cast
    // Thunder into the boss leaving, kept Polyglot, and used Umbral Soul 0 times against the kills' 10.5 in P2
    // (game run 2026-11-14 19:24).
    public float PartyPlanDowntimeIn(SimWorld world) => PartyPlanDowntimeAt(phase, LogTime(world));

    public float OutputDowntimeIn(SimWorld world, SimCharacter actor)
    {
        if (MeteorStrategy is { } meteors) return meteors.TimeToDetonation(world);
        if (RoomMeteors is { } lane) return System.Math.Max(0, lane.Detonation - world.Events.Elapsed);
        var target = DragonsongPartyCombat.Target(world, actor);
        // The reference party killed its spear at 65.7 s on the log clock.
        // A live spear remains attackable until its own Pierce resolves.
        if (SourceOwnsActions && target != null && ActiveRescue?.PierceTimeRemaining(target.EntityId) is { } pierce) return pierce;
        // Both Thordan finales have a real release deadline. A reference kill ends its burn earlier.
        var twins = phase == "P6" && SourceOwnsActions && SourceOwnsP1Support ? Progression?.TwinEnrageRemaining() : null;
        if ((ThordanBurnRemaining(world) ?? NidhoggBurnRemaining(world) ?? twins) is { } finale)
            return target != null ? finale : 0f;
        float? remaining = SourceOwnsActions && HasFinalRaidPlan90 && actor is SimPartyNpc &&
            finalOutputDeadline is { } end && LogTime(world) is { } now && now < end ? end - now : null;
        return OutputWindowRemaining(PartyPlanDowntimeIn(world), target != null, remaining);
    }

    internal static float OutputWindowRemaining(float reference, bool targetable, float? deadlineRemaining)
    {
        // Normalize an imported kill tail before applying the actual simulator deadline.
        // Otherwise reference=0 erases the finite horizon and the caster banks resources forever.
        var forecast = reference <= 0 && targetable ? float.MaxValue : reference;
        return deadlineRemaining is { } remaining ? System.Math.Min(forecast, remaining) : forecast;
    }

    internal float ThordanUntargetableDuration(SimWorld world)
    {
        if (phase != "P2" || !SourceOwnsActions || !SourceOwnsP1Support || ThordanBurnRemaining(world) != null || LogTime(world) is not { } now) return 0;
        foreach (var (from, to) in PartyPlanDowntime["P2"].Take(2))
            if (now < from) return to - from;
            else if (now < to) return 0;
        return 0;
    }

    internal static float PartyPlanDowntimeAt(string? phase, float? logTime)
    {
        if (phase == null || logTime is not { } now || !PartyPlanDowntime.TryGetValue(phase, out var windows)) return float.MaxValue;
        foreach (var (from, to) in windows)
        {
            if (now < from) return from - now;
            if (now < to) return 0;
        }
        return float.MaxValue;
    }
}
