using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

public enum TankDefense : byte { None, Shared, Heavy, Invulnerability }
public readonly record struct TankHitWindow(float At, TankDefense Defense)
{
    internal bool Valid => float.IsFinite(At) && At >= 0 && Defense <= TankDefense.Invulnerability &&
        (At == 0) == (Defense == TankDefense.None);
}
public readonly record struct PartyDefenseWindow(TankHitWindow Main, TankHitWindow Off, float GroupAt)
{
    internal bool Valid => Main.Valid && Off.Valid && float.IsFinite(GroupAt) && GroupAt >= 0;
}

// A live encounter supplies target windows and incoming casts, never a second set of job rules.
internal interface ILiveCombatEncounter100 : ICombatEncounter100
{
    PartyDefenseWindow DefenseWindow => default;
    float? CountdownRemaining => null;
    bool HoldInput(SimCharacter actor) => false;
    (PartyRole Role, float At)? TankLimitBreak => null;
    uint Raidwide(uint cast) => 0;
    bool NeedsFullHealth => false;
    int ReceivedHealingPercent(SimCharacter target) => 100;
    (bool Ordered, SimCharacter? Target) RecoveryOrder => default;
    bool RouteReserved(SimCharacter actor) => true;
    CombatParty100 ICombatEncounter100.CreateCombat(SimWorld world, Func<bool> current) =>
        new LiveCombatParty100(world, this, current);
}

internal sealed partial class LiveCombatParty100 : CombatParty100
{
    private sealed record Cast(string Key, uint Action, SimCharacter Target, DamageEventContext Context, float End,
        PartyHealerRaise? Raise);

    private readonly ILiveCombatEncounter100 encounter;
    private readonly Dictionary<SimPartyNpc, Cast> casts = [];
    private readonly Dictionary<SimCharacter, CombatRotationInput> clocks = [];
    private readonly PartyHealerRaise.PlayerRescue rescue = new();
    private PartyHealerRaise.SwiftWindow? primer;
    private PartyHealerRaise? raising;
    private DamageEventContext context;
    private float nextPreparation;
    private float? submittedTankAt;
    private float forecastAt = float.NegativeInfinity;
    private PartyRecovery.Risk[] risks = [];

    internal LiveCombatParty100(SimWorld world, ILiveCombatEncounter100 encounter, Func<bool> current)
        : base(world, encounter, current)
    {
        this.encounter = encounter;
        context = world.DamageContext;
        transport.EncounterHealingPercent = encounter.ReceivedHealingPercent;
        PlayerDelegated = static () => false;
        SyncPlayer();
    }

    private void SyncPlayer()
    {
        if (playerHealth == null && world.Party.Player?.Proxy is { Exists: true, Level: 100 } actor)
            TrySyncPlayerEncounterHealth(actor);
    }

    protected override bool AutomaticPartyInput(SimCharacter actor) => world.Party.IsBotDriven(actor) &&
        !encounter.HoldInput(actor) && actor switch
        {
            SimPlayer => RequestPlayerInput != null && DebugBotControl.Enabled && !HasQueuedPlayerInput && pendingPlayer.Count == 0,
            SimPartyNpc { AiEnabled: true } npc => !encounter.LocalSeatOnly && npc.ManualActionUntil <= world.Events.Elapsed &&
                !peerCasts.ContainsKey(npc) && Plugin.Multiplayer?.RemoteCombatSeat(npc) != true,
            _ => false
        };

    protected override bool CombatEnded => world.Victory != null || !encounter.PartyPreparation && !encounter.PartyEngaged;
    protected override bool IsCastingNpc(SimPartyNpc actor) => casts.ContainsKey(actor);
    protected override bool HoldSwing(SimCharacter actor, CombatJobModelBridge model) =>
        encounter.HoldInput(actor) || AutomaticPartyInput(actor) && world.Party.AutoStop.Holding(world);
    protected override void OnSettlement(SimCharacter actor, bool healer, CombatResolutionResult result) =>
        CreditEmergencyHealing(actor, healer, result);
    protected override void OnLethalDamagePrevented()
    {
        if (!encounter.LocalSeatOnly) world.Party.LimitBreak.CreditEdenActiveGain();
    }

    protected override bool PrepareFrame(float now)
    {
        SyncPlayer();
        if (world.DamageContext != context)
        {
            context = world.DamageContext;
            CancelNpcCasts();
            CancelPeerCasts(false);
            foreach (var cast in pendingPlayer.Values.ToArray())
                if (cast.Context != context) InterruptPlayer(cast.Action);
            foreach (var model in models.Values) model.SetAutoTarget(null);
            submittedTankAt = null;
            ClearSupport();
        }
        if (primer != null && !primer.Current(world)) primer = null;
        if (raising != null && !raising.AwaitingApplication) raising = null;
        return true;
    }

    protected override void AfterFrame(float now)
    {
        base.AfterFrame(now);
        if (!encounter.PartyEngaged)
        {
            if (encounter.PartyPreparation && encounter.CountdownRemaining is { } remaining && remaining > 0)
            {
                if (!HasQueuedPlayerInput) PrepareNextNpc();
                if (now >= nextPreparation)
                {
                    nextPreparation = now + CombatAutomaticInput.PendingInputRetry;
                    PrepareParty(now, remaining);
                }
            }
            return;
        }
        if (now - forecastAt >= .18f || now < forecastAt) Forecast(now);
        var tank = encounter.TankLimitBreak;
        foreach (var (role, actor) in world.Party.FilledSlots())
        {
            if (!AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.ResurrectionActionLocked ||
                actor.Casting.IsBusy || world.Party.IsUsingLimitBreak(actor) || actor is SimPartyNpc seat && casts.ContainsKey(seat)) continue;
            if (tank is { } plan && role == plan.Role && ReserveTankBreak(actor, role, plan.At, now)) continue;
            if (!clocks.TryGetValue(actor, out var clock)) clocks.Add(actor, clock = new());
            if (!clock.DecisionDue(now) || actor.Proxy is not { Exists: true } proxy ||
                CombatJobCatalog.Find(proxy.ClassJob) is not { } job || Model(actor) is not { Faulted: false } model) continue;
            if (model.AwaitingInputResponse || !model.SourceCanAct) continue;
            Decide(actor, model, job, clock, now);
        }
    }

    private void PrepareParty(float now, float remaining)
    {
        foreach (var (_, actor) in world.Party.FilledSlots())
        {
            if (!AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.ResurrectionActionLocked ||
                actor.Casting.IsBusy || actor.IsForcedMoving || actor is SimPartyNpc busy && casts.ContainsKey(busy) ||
                actor.Proxy is not { Exists: true, Level: 100 } data || !models.TryGetValue(actor, out var model) ||
                model.Faulted || model.AwaitingInputResponse || !model.SourceCanAct) continue;
            bool Moving(CombatJobModelAction a) => a.CastSeconds > 0 && actor.NeedsCastTravel && !CanCastWhileSteering(actor);
            if (data.ClassJob is 27 or 28 && model.MissingPersistentPetSpell() is { Ready: true } pet && !Moving(pet) &&
                Submit(actor, actor, model, pet, now)) continue;
            if (data.ClassJob == 42 && CombatJobActionPolicy.PreparePictomancerCanvas(model, Moving) is { } canvas &&
                Submit(actor, actor, model, canvas, now)) continue;
            if (data.ClassJob == 38 && TryPartner(actor, model, now)) continue;
            if (remaining > 6 || encounter.CountdownTarget is not { } boss) continue;
            var id = CombatCountdown.Level100(data.ClassJob, data.Level);
            if (id == 0 || model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready) is not { } spell ||
                Moving(spell) || !encounter.CanPrecast(actor, boss, id, spell.CastSeconds)) continue;
            Submit(actor, boss, model, spell, now);
        }
    }

    private bool TryPartner(SimCharacter dancer, CombatJobModelBridge model, float now)
    {
        if (!model.CanSelectDancePartner) return false;
        var partner = world.Party.DancePartnerSeat == -1
            ? world.Party.Get(PartyRole.MeleeDpsA) : world.Party.ChosenDancePartner();
        if (partner == dancer && world.Party.DancePartnerSeat == -1) partner = world.Party.Get(PartyRole.MeleeDpsB);
        return partner != null && partner != dancer && partner.IsAlive() &&
            model.Actions(16006).FirstOrDefault(a => a.Key == "CLOSED_POSITION" && a.Ready) is { } selection &&
            Submit(dancer, partner, model, selection, now);
    }

    private bool ReserveTankBreak(SimCharacter actor, PartyRole role, float at, float now)
    {
        if (!role.IsTank() || world.Party.LimitBreak.BotUsageDisabled || now < at - 1.2f || now > at + .65f) return false;
        if (now < at || submittedTankAt == at || world.Party.LimitBreak.FilledBars != 3) return true;
        // Reserve the ordinary input lane early and retry a busy seat only inside this window.
        // The usual LB handler owns bar consumption, validation, range and delayed application.
        var sent = false;
        if (actor is SimPartyNpc) sent = world.Party.UsePartyTankLimitBreakThree(role);
        else if (actor is SimPlayer player)
        {
            var id = LimitBreakHandler.ActionId(player.Proxy?.ClassJob ?? 0, 3);
            if (id is 199 or 4240 or 4241 or 17105 && Natives.Data.Action(id) is { } row &&
                RequestPlayerInput?.Invoke(id, player, player, row.CastSeconds) == true)
            {
                player.TryPauseNavigationForCast(now, row.CastSeconds);
                sent = true;
            }
        }
        if (sent) submittedTankAt = at;
        return true;
    }

    private void Decide(SimCharacter actor, CombatJobModelBridge model, CombatJobIdentity job, CombatRotationInput clock, float now)
    {
        bool melee = job.Role is "melee" or "tank";
        bool preferClose = melee || CombatJobActionPolicy.RequiresMeleeTarget(model);
        SimEnemy? nearest = null, ranged = null, approach = null;
        foreach (var enemy in encounter.DamageTargets)
        {
            if (!CombatAttackTarget.Available(enemy) || !encounter.CanApplyPartyDamage(world, actor, enemy, 7, context)) continue;
            if (approach == null || enemy.Health > approach.Health) approach = enemy;
            if (preferClose && (nearest == null || enemy.Health > nearest.Health) && CombatAttackTarget.InRange(actor, enemy, 3)) nearest = enemy;
            if ((ranged == null || enemy.Health > ranged.Health) && CombatAttackTarget.InRange(actor, enemy, 25)) ranged = enemy;
        }
        var holding = world.Party.AutoStop.Holding(world);
        var target = holding ? null : nearest ?? ranged;
        var token = target != null && transport.TryBind(target, out var bound) ? bound : null;
        model.SetAutoTarget(token);
        if (!holding && melee && !encounter.LocalSeatOnly && approach != null && !encounter.RouteReserved(actor))
            MeleeApproach.Recover(world, actor, target ?? approach);

        if (job.JobId == 38 && TryPartner(actor, model, now)) return;
        var moving = actor.IsForcedMoving || actor.NeedsCastTravel && !CanCastWhileSteering(actor);
        bool Busy(CombatJobModelAction choice) => choice.CastSeconds > 0 &&
            (moving || !actor.CastFitsBeforeDeparture(now, choice.CastSeconds));
        SimCharacter? recipient = null;
        if (PartyHealerRaise.RaiseId(job.JobId) != 0)
        {
            // Keep a committed instant raise. Before starting another one, use the
            // same admission, range and deadline checks as normal healing.
            if (job.Role == "healer" && primer?.Spell.Caster != actor &&
                !(actor is SimPlayer local && rescue.Reserved(world, local)) &&
                world.Party.AllMembers().Any(member => member.Dead) &&
                clock.TrySubmit(now, held => Support(actor, model, job, now, a => held(a) || Busy(a),
                    out recipient, emergencyOnly: true), Send, modelRecovery: CombatJobActionPolicy.GcdRemaining(model))) return;
            if (TryRescue(actor, model, now)) return;
        }
        CombatJobModelAction? Choose(Func<CombatJobModelAction, bool> held)
        {
            recipient = null;
            bool Blocked(CombatJobModelAction a) => held(a) || Busy(a);
            if (job.JobId is 27 or 28 && model.MissingPersistentPetSpell() is { Ready: true } pet && !Blocked(pet))
            {
                recipient = actor;
                return pet;
            }
            if (Support(actor, model, job, now, Blocked, out recipient) is { } support) return support;
            if (!holding && job.Key == "BRD")
                return CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, token, id => Metadata(actor, id), Blocked);
            if (target == null || token == null)
                return job.Key == "PCT" ? CombatJobActionPolicy.PreparePictomancerCanvas(model, Blocked) : null;
            bool Unavailable(CombatJobModelAction a) => Blocked(a) || CombatNavigationActions.IsDirectionalDash(a.ActionId) ||
                CombatNavigationActions.DragoonJumpCrossesDeparture(a.Key, actor.PlannedDepartureAt, now) ||
                CombatNavigationActions.BlocksTargetedGapCloser(a.ActionId, melee, actor.Position, actor.HitboxRadius,
                    target.Position, target.HitboxRadius, actor.MoveDestination, moving || encounter.RouteReserved(actor),
                    actor.PlannedDepartureAt, now, holdRangedPosition: true) ||
                Metadata(actor, a.ActionId) is { CanTargetHostile: true } row && !CombatAttackTarget.InRange(actor, target, row.EffectiveRange);
            return CombatJobActionPolicy.Select(job.Key, model, token, id => Metadata(actor, id), held: Unavailable,
                actionQueryProfile: model.JobRotationProfile == CombatJobActionPolicy.Machinist100
                    ? CombatJobModelBridge.RangedPriority100 : model.EnrageQueryProfile100,
                gcdAware: true, moving: moving, targetLifetime: encounter.TargetableFor(target));
        }
        bool Send(CombatJobModelAction action)
        {
            var row = Metadata(actor, action.ActionId);
            if (row == null) return false;
            bool field = action.ActionId == 34675 || model.IsSelectedLeyLines(action, row);
            var card = action.Key switch
            {
                "THE_BALANCE" => world.Party.Get(PartyRole.MeleeDpsA),
                "THE_SPEAR" => world.Party.Get(PartyRole.CasterDps),
                _ => null
            };
            var to = recipient ?? (card != null && card.IsAlive() ? card : null) ??
                (field ? actor : row.CanTargetHostile ? target : row.CanTargetSelf ? actor : null);
            if (to == null || !Submit(actor, to, model, action, now, field)) return false;
            if (recipient != null) RememberSupport(actor, action, to, now);
            return true;
        }
        clock.TrySubmit(now, Choose, Send, modelRecovery: CombatJobActionPolicy.GcdRemaining(model));
    }

    private bool TryRescue(SimCharacter actor, CombatJobModelBridge model, float now)
    {
        if (actor is SimPlayer player)
        {
            if (rescue.Select(world, player, model, id => Metadata(player, id)) is { } selected &&
                Submit(actor, selected.Target, model, selected.Action, now))
            {
                rescue.Submitted(world, player, selected.Action, selected.Target);
                return true;
            }
            return rescue.Reserved(world, player);
        }
        if (actor is not SimPartyNpc bot || raising != null || primer != null && primer.Spell.Caster != bot) return false;
        var victim = primer?.Spell.Target ?? PartyHealerRaise.FirstReachable(world, bot);
        if (victim == null || primer != null && !PartyHealerRaise.CanReachRaise(world, bot, victim)) return false;
        var id = PartyHealerRaise.RaiseId(bot);
        if (Metadata(actor, id) is not { } row ||
            model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.Resurrection) is not { } raise ||
            PartyHealerRaise.Next(bot, victim, model, raise, row.EffectiveRange, now, primer != null, allowHardcast: true) is not { } next)
            return primer != null;
        var spell = PartyHealerRaise.Prepare(world, transport, bot, victim, model, raise);
        if (spell == null || !Submit(bot, next.Resurrection ? victim : bot, model, next, now, raise: next.Resurrection ? spell : null)) return false;
        primer = next.Resurrection ? null : spell.Reserve(world, next.ActionId, next.CastSeconds);
        return true;
    }

    private bool Submit(SimCharacter actor, SimCharacter to, CombatJobModelBridge model, CombatJobModelAction action,
        float now, bool field = false, PartyHealerRaise? raise = null)
    {
        if (Metadata(actor, action.ActionId) is not { } row || !AutomaticPartyInput(actor) ||
            to is SimEnemy enemy && (!CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange) ||
                !encounter.CanApplyPartyDamage(world, actor, enemy, action.ActionId, context) &&
                !encounter.CanPrecast(actor, enemy, action.ActionId, action.CastSeconds)) ||
            to != actor && to is not SimEnemy && !PartyRecovery.Reaches(actor, to, row)) return false;
        if (actor is SimPlayer player)
            return field ? RequestPlayerField?.Invoke(action.ActionId, player, player.Proxy!.Position, action.CastSeconds) == true :
                RequestPlayerInput?.Invoke(action.ActionId, player, to, action.CastSeconds) == true;
        if (actor is not SimPartyNpc bot || casts.ContainsKey(bot) || action.Resurrection && raise == null ||
            !CanCastWhileSteering(bot) && !bot.ReadyForStationaryCast(now, action.CastSeconds)) return false;
        Vector3? ground = field ? bot.ClientPosition : null;
        if (field && !ground.HasValue) return false;
        var key = $"live100:{++sequence}";
        try
        {
            if (!Press(bot, to, model, row, action, key, ground: ground.HasValue ? world.Coordinates.ToGlobal(ground.Value) : null)) return false;
            casts[bot] = new(key, action.ActionId, to, context, now + action.CastSeconds, raise);
            if (raise != null) raising = raise;
            void CancelThis() => Cancel(bot, key);
            IssueNpcCast(bot, to, action, ground, CancelThis,
                () => casts.TryGetValue(bot, out var active) && active.Key == key && !encounter.HoldInput(bot) &&
                    (raise == null || raise.Current(world, to)), _ =>
                {
                    casts.Remove(bot);
                    if (Release(bot, to, model, key, action.ActionId)) return EnemyActionResponseDisposition.Owned;
                    if (raise != null) raising = null;
                    return EnemyActionResponseDisposition.Uncertain;
                }, CancelThis);
            return true;
        }
        catch (InvalidOperationException error)
        {
            Cancel(bot, key);
            Report(bot, action.ActionId, error.Message);
            return false;
        }
    }

    protected override void UpdateNpcCast(SimPartyNpc bot, CombatJobModelBridge model, float now)
    {
        if (!casts.TryGetValue(bot, out var pending)) return;
        if (!AutomaticPartyInput(bot) || !bot.IsAlive() || bot.ActionsLocked || pending.Context != world.DamageContext ||
            pending.Target.IsAlive() == (pending.Raise != null) || now > pending.End + 1.5f ||
            pending.Raise != null && !pending.Raise.Current(world, pending.Target) ||
            !CanCastWhileSteering(bot) && bot.NeedsCastTravel && bot.CastMovePauseRemaining <= 0 &&
            now < pending.End - Plugin.Config.CastInterruptThreshold && !bot.TryPauseNavigationForCast(now, pending.End - now))
        {
            Cancel(bot, pending.Key);
            if (bot.Casting.IsBusy) world.Party.CancelAction(bot, CastCancelReason.Interrupted);
        }
    }

    private void Cancel(SimPartyNpc bot, string key)
    {
        if (!casts.TryGetValue(bot, out var cast) || cast.Key != key) return;
        casts.Remove(bot);
        ForgetSupport(bot, cast.Action);
        if (cast.Raise != null) raising = null;
        if (primer?.Spell.Caster == bot) primer = null;
        if (models.TryGetValue(bot, out var model)) Withdraw(model, key);
    }

    protected override void CancelNpcCasts()
    {
        foreach (var (bot, cast) in casts.ToArray()) Cancel(bot, cast.Key);
        primer = null;
        raising = null;
        rescue.Clear();
    }
}
