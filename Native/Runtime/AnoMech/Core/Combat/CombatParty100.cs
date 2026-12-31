using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal partial class CombatParty100 : IDisposable
{
    private readonly ICombatEncounter100 arena;
    private readonly CombatLevel100Effects effects;
    protected float lastUpdate;
    protected readonly SimWorld world;
    protected IDutyNumbers? CombatNumbers => arena.ObservedNumbers ?? world.Numbers;
    protected readonly Func<bool> current;
    private readonly EmbeddedJobEngine engine = Plugin.PracticeEngines?.Take() ?? new();
    private readonly CombatJobNativeData data;
    protected readonly OwnedWorldCombatTransport transport;
    protected readonly Dictionary<SimCharacter, CombatJobModelBridge> models = [];
    private readonly Func<SimCharacter, uint, EnemyDamageAbsorption?>? previousAbsorption;
    private readonly CombatPartyResourceRouter partyResources = new();
    internal CombatPartyResourceRouter RoomResources => partyResources;
    private readonly List<CombatJobModelBridge> livingModels = new(8);
    private readonly Dictionary<ulong, CombatActorToken> partyEffectOwners = new(8);
    private readonly List<CombatPartyBuffObservation> partyEffectObservations = [];
    protected readonly Dictionary<CombatJobModelBridge, float> lastModelUpdate = [];
    private readonly Dictionary<string, DamageEventContext> inputWindows = [];
    private readonly HashSet<string> reported = [];
    protected readonly HashSet<string> countdownCasts = [];
    protected readonly HashSet<uint> releasedOpeners = [];
    internal Action<CombatResolutionResult>? ObserveSettlement { get; set; }
    protected long sequence;
    protected bool disposed;
    private SimPlayer? steeredPlayer;

    internal Func<uint, SimPlayer, SimCharacter, float, bool>? RequestPlayerInput { get; set; }
    internal Func<uint, SimPlayer, Vector3, float, bool>? RequestPlayerField { get; set; }
    internal Func<bool> PlayerDelegated { set => transport.PlayerDelegated = value; }
    protected (IBattleCharaProxy Actor, uint Entity, uint Original, uint Encounter)? playerHealth;
    internal Func<uint, double?>? ReadPlayerGcdRemaining { get; set; }

    protected void TrySyncPlayerEncounterHealth(IBattleCharaProxy actor)
    {
        if (playerHealth != null || actor.Health == 0 || PlayerGear?.Hp is not { } hp || hp == actor.MaxHealth) return;
        var original = actor.MaxHealth;
        if (actor.TrySetEdenPlayerMaxHealth(actor.EntityId, original, hp))
            playerHealth = (actor, actor.EntityId, original, hp);
    }

    internal CombatGear100.Stats? PlayerGear { get; }
    internal CombatNumericProfile? PlayerNumeric { get; }

    internal CombatParty100(SimWorld world, ICombatEncounter100 arena, Func<bool> current,
        string? receiptVersion = null)
    {
        this.arena = arena;
        this.world = world;
        this.current = current;
        var gear = arena.GearContract;
        if (!gear.IsLevel100()) throw new InvalidOperationException("Missing level 100 party equipment.");
        data = gear.Rules(CombatJobNativeData.LoadEmbedded());
        receiptVersion ??= gear == CombatJobSync.Level100Raid790V1 ? CombatGear100.RaidVersion : CombatGear100.Version;
        transport = new(world, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread, () => !disposed && current()) { JobSync = gear, ObserveRegisteredSummonerPet = true };
        effects = new(world, transport, _ => arena.DamageTargets, Report, result => ObserveSettlement?.Invoke(result));
        transport.DamageAdmissionPolicy = (source, target, action, _) =>
            new(target is SimEnemy enemy && arena.CanApplyPartyDamage(world, source, enemy, action, world.DamageContext)
                ? CombatDamageAdmissionState.Allowed : CombatDamageAdmissionState.Denied,
                "Source, target and damage context", receiptVersion, world.DamageContext)
            {
                DamageDivisor = target is SimEnemy hostile ? CombatNumbers?.PartyDamageDivisor(source, hostile, action) ?? 1u : 1u
            };
        world.EnemyDamageConfirmed += ReceiveEnemyDamage;
        transport.ShieldBroken += ReceiveShieldBreak;
        transport.ResurrectionConfirmed += ReceiveResurrection;
        previousAbsorption = world.PrepareEnemyDamageAbsorption;
        world.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        lastUpdate = world.Events.Elapsed;
        if (world.Party.Player is { Proxy: { Exists: true, Level: 100 } actor } player)
        {
            PlayerGear = CombatGear100.Find(actor.ClassJob, actor.Level, gear);
            if (PlayerGear != null)
            {
                steeredPlayer = player;
                player.PlanSteeredArrival = true;
            }
            PlayerNumeric = PlayerGear == null ? null : CombatGear100.Numeric(PlayerGear);
        }
    }

    // The encounter can supply AI and observe results. It never supplies a player's job definition.
    protected virtual bool AllowsNpc(SimCharacter actor) => actor.Proxy?.Level == 100;
    protected virtual bool AutomaticPartyInput(SimCharacter actor) => false;
    protected virtual bool IsCastingNpc(SimPartyNpc actor) => false;
    protected virtual bool HoldSwing(SimCharacter actor, CombatJobModelBridge model) => false;
    protected virtual void OnModelCreated(SimCharacter actor, CombatJobModelBridge model) { }
    protected virtual void OnSettlement(SimCharacter actor, bool healer, CombatResolutionResult result) { }
    protected virtual void OnLethalDamagePrevented() { }

    protected void CreditEmergencyHealing(SimCharacter actor, bool healer, CombatResolutionResult result)
    {
        if (arena.LocalSeatOnly || !healer || result.State != "applied" ||
            result.FormulaRevision != CombatHealingSettlement.Revision ||
            result.NativeEmitterEntityId != actor.EntityId || result.SourceEntityId != actor.EntityId ||
            result.HealthBefore == 0 || result.HealthAfter <= result.HealthBefore) return;
        if (world.Party.ActiveMembers().FirstOrDefault(target => target.EntityId == result.TargetEntityId) is { PracticeProtected: false } healed &&
            result.HealthBefore * 10UL <= healed.MaxHealth && Natives.Data.Action(result.ActionId) is { } healAction)
            world.Party.LimitBreak.CreditEdenActiveGain(singleTargetHeal: healAction.CastType == CastType.SingleTarget);
    }
    protected virtual string ContextName => transport.JobSync == CombatJobSync.Level100Raid790V1 ? "Lv100/i790+795" : "Lv100/i735";

    internal CombatJobActionMetadata? Metadata(SimCharacter npc, uint action)
    {
        if (data.Action(action) is not { } row) return null;
        return PlayerTargeting.WithWeaponRange(row, npc.Proxy?.ClassJob ?? 0, transport.JobSync);
    }

    // Called every framework tick. Inspect the existing local seat without creating
    // a job or constructing its diagnostic JSON snapshot.
    internal bool RoomSeatReady(SimPlayer player) => !disposed && current() && arena.LocalSeatOnly &&
        transport.Ready && ReferenceEquals(world.Party.Player, player) &&
        models.TryGetValue(player, out var model) && !model.Faulted;

    internal void RestorePeerAbsorption()
    {
        if (!disposed && current() && arena.LocalSeatOnly && transport.Ready && world.PrepareEnemyDamageAbsorption == null)
            world.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
    }

    internal void PrepareNextNpc()
    {
        if (!arena.LocalSeatOnly && !disposed && current()) transport.PrepareNextNpc(PrepareNpcModel);
    }

    private CombatJobModelBridge? PrepareNpcModel(SimPartyNpc bot) => Model(bot, prepareNpc: true);
    internal CombatJobModelBridge? Model(SimCharacter npc) => Model(npc, prepareNpc: false);

    private CombatJobModelBridge? Model(SimCharacter npc, bool prepareNpc)
    {
        if (arena.LocalSeatOnly && !ReferenceEquals(npc, world.Party.Player) ||
            Plugin.Multiplayer?.RemoteCombatSeat(npc) == true) return null;
        if (models.TryGetValue(npc, out var previous)) return prepareNpc ? null : previous;
        if (npc is not ISimPartyMember member || npc.Proxy is not { Exists: true } proxy || !transport.TryBind(npc, out var source)) return null;
        var playerSeat = npc is SimPlayer or SimNetworkPuppet ||
            npc is SimPartyNpc roomSeat && Plugin.Multiplayer?.IsPlayerRoomSeat(roomSeat) == true;
        if (playerSeat ? proxy.Level != 100 : !AllowsNpc(npc)) return null;
        if (CombatJobCatalog.Find(proxy.ClassJob) is not { } definition) return null;
        if (prepareNpc && playerSeat) return null;
        var sessionId = $"combat100-{source!.InstanceId:N}";
        var dispatch = Plugin.Multiplayer?.SeatDispatch(engine, npc, sessionId) ?? engine.Dispatch;
        var model = !prepareNpc && npc is SimPartyNpc seat
            ? transport.TakePreparedNpc(seat, source, null) : null;
        model ??= CombatSyncedJob.Preset100(definition, playerSeat, transport.JobSync).Create(dispatch, transport, id => Metadata(npc, id), result =>
        {
            OnSettlement(npc, definition.Role == "healer", result);
            ObserveSettlement?.Invoke(result);
            if (result.State is "partial" or "rejected") Report(npc, result.ActionId, result.Reason);
        }, sessionId, source, data, npc is SimPlayer, channel => world.Stream($"{CombatLevel100Effects.LegacyLevel100Seed}.{member.Role}.{channel}"),
            () => engine.SessionRevision(sessionId), prepareNpc: prepareNpc);
        if (prepareNpc) return model;
        Plugin.Multiplayer?.BindSeatChoices(npc, model);
        models.Add(npc, model);
        if (npc is SimNetworkPuppet) lastModelUpdate[model] = world.Events.Elapsed;
        try
        {
            if (definition.Key == "DRK") model.FieldEnemies = () => arena.DamageTargets
                .Select(enemy => transport.TryBind(enemy, out var token) ? token : null).OfType<CombatActorToken>();
            model.InputContextCurrent = key => inputWindows.TryGetValue(key, out var context) && context == world.DamageContext;
            model.SetFriendlyParty(world.Party.AllMembers().Select(member => transport.TryBind(member, out var token) ? token : null)
                .OfType<CombatActorToken>().ToArray());
            model.ActionConfirmed += EnqueuePartyAction;
            OnModelCreated(npc, model);
            return model;
        }
        catch
        {
            model.ActionConfirmed -= EnqueuePartyAction;
            models.Remove(npc);
            model.Dispose();
            throw;
        }
    }

    private void ReceiveResurrection(CombatConfirmedResurrection receipt)
        => models.Values.SingleOrDefault(model => model.SourceActor == receipt.Target)?.ObserveResurrection(receipt);

    private void ReceiveShieldBreak(CombatConfirmedShieldBreak receipt)
    {
        if (!disposed && current()) CombatJobModelBridge.RouteShieldBreak(models, receipt, (actor, reason) => Report(actor, 0, reason),
            model => model.Snapshot.GetProperty("time").GetDouble() + receipt.WorldTime - lastModelUpdate.GetValueOrDefault(model, lastUpdate));
    }

    private void ReceiveEnemyDamage(IReadOnlyList<EnemyDamageConfirmation> batch)
    {
        if (disposed || !current() || batch.Count == 0) return;
        List<CombatConfirmedIncomingDamage> receipts = [];
        transport.IncomingDamageConfirmed += receipts.Add;
        try
        {
            foreach (var hit in batch)
            {
                int previous = receipts.Count;
                transport.ConfirmEncounterDamage(hit);
                if (receipts.Count > previous && hit.Target.Actor is ISimPartyMember && !hit.Protected &&
                    hit.HealthAfter > 0 && hit.BeforePartyDefense >= hit.HealthBefore && hit.NominalHealthDamage < hit.HealthBefore)
                    OnLethalDamagePrevented();
            }
        }
        finally { transport.IncomingDamageConfirmed -= receipts.Add; }
        // Freeze all eight health readbacks before a triggered heal can change the next one.
        foreach (var hit in receipts) ObserveIncomingHit(hit);
    }

    internal void ObserveIncomingHit(CombatConfirmedIncomingDamage hit)
    {
        if (disposed || !current()) return;
        foreach (var (actor, model) in models)
        {
            if (model.Faulted || !model.HasIncomingReaction(hit.Target)) continue;
            AdvanceModel(actor, model, (float)hit.WorldTime);
            if (!model.Faulted) model.ObserveConfirmedDamage(hit, model.Snapshot.GetProperty("time").GetDouble());
        }
    }

    internal CombatActorToken? ManualSwingTarget(SimPlayer player)
    {
        var id = Natives.PlayerInput.AutoAttackTargetId;
        if (!Natives.PlayerInput.IsAutoAttacking || id == 0) return null;
        var enemy = arena.DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == id && CombatAttackTarget.Available(e) &&
            arena.CanApplyPartyDamage(world, player, e, 7, world.DamageContext));
        return enemy != null && transport.TryBind(enemy, out var token) ? token : null;
    }

    protected void AdvanceModel(SimCharacter actor, CombatJobModelBridge model, float now)
    {
        float elapsed = now - lastModelUpdate.GetValueOrDefault(model, lastUpdate);
        if (elapsed <= 0) return;
        lastModelUpdate[model] = now;
        if (actor is SimPlayer manual && !AutomaticPartyInput(manual) && OwnsAutomaticSwings(manual))
            model.SetAutoTarget(ManualSwingTarget(manual));
        bool peerSwing = false;
        if (actor is SimNetworkPuppet puppet)
        {
            peerSwing = peerAutoTargets.TryGetValue(puppet, out var peerAuto) && now - peerAuto.Updated <= 3f &&
                !puppet.Dead && !puppet.ActionsLocked && !peerCasts.ContainsKey(puppet);
            model.SetAutoTarget(peerSwing ? peerAuto.Target : null);
        }
        var room = Plugin.Multiplayer;
        bool manualSeat = actor is SimPartyNpc seat && room?.IsManualRoomSeat(seat) == true;
        if (manualSeat)
        {
            uint id = room!.ManualRoomAutoTarget((SimPartyNpc)actor);
            var enemy = id == 0 || peerCasts.ContainsKey(actor) ? null : arena.DamageTargets.FirstOrDefault(e =>
                e.EntityId == id && CombatAttackTarget.Available(e) && arena.CanApplyPartyDamage(world, actor, e, 7, world.DamageContext));
            var token = enemy != null && transport.TryBind(enemy, out var bound) ? bound : null;
            peerSwing = token != null;
            model.SetAutoTarget(token);
        }
        var swing = !manualSeat && actor is SimPartyNpc { AiEnabled: true } || peerSwing ||
            actor is SimPlayer player && OwnsAutomaticSwings(player) &&
            (AutomaticPartyInput(player) || Natives.PlayerInput.IsAutoAttacking) &&
            !player.Casting.IsBusy && player.Proxy?.IsCasting == false;
        bool holdSwing = swing && HoldSwing(actor, model);
        model.Advance(Math.Min(30, elapsed), swing && !actor.ActionsLocked,
            remotePlayerAutoInput: manualSeat || actor is SimNetworkPuppet, holdSwing: holdSwing,
            partyEngaged: arena.PartyEngaged && actor.IsAlive());
        SynchronizeMana(actor, model, manualSeat);
    }

    private void SynchronizeMana(SimCharacter actor, CombatJobModelBridge model, bool manualSeat = false)
    {
        if (!model.Faulted && actor is { Dead: false, Proxy: { Exists: true } manaProxy } &&
            ((actor is SimPlayer manaPlayer && ReferenceEquals(world.Party.Player, manaPlayer)) ||
             (manualSeat || actor is SimNetworkPuppet { BotDriven: false })))
        {
            var mana = checked((uint)model.Resource("MANA"));
            if (manaProxy.Mana < mana) actor.RestoreMana(mana - manaProxy.Mana);
            else if (manaProxy.Mana > mana) actor.TrySpendMana(manaProxy.Mana - mana);
        }
    }

    internal bool OwnsAutomaticSwings(SimPlayer player) => !disposed && current() &&
        player.Proxy is { Level: 100 } && Model(player) is { Faulted: false };

    private void EnqueuePartyAction(CombatJobConfirmedAction action)
    {
        partyResources.Enqueue(action, world.Events.Elapsed);
        Plugin.Multiplayer?.ReportPartyAction(action);
    }

    protected void Report(SimCharacter npc, uint action, string reason)
    {
        var member = (ISimPartyMember)npc;
        if (reported.Add($"{ContextName}/{member.Role}/{action}/{reason}")) DiagnosticLog.Warn($"[PartyCombat] {ContextName} {member.Role} action {action}: {reason}");
    }

    // First observed 1302 heal per seat in 6MaK1w4hXbt3cZvQ/6 modulo its three-second interval.
    // These offsets model this party's independent clocks across the continuous encounter.
    private static readonly float[] NaturalRecoveryOffsets = [.089f, 2.917f, 2.719f, 2.411f, 2.541f, 2.822f, 2.276f, .403f];
    private readonly int[] nextRecovery = new int[8];

    private void RecoverPartyHealth(float now)
    {
        if (arena.PartyPreparation) return;
        effects.RecoveryOrigin ??= now;
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            var index = (int)seat;
            var elapsed = now - effects.RecoveryOrigin.Value - NaturalRecoveryOffsets[index];
            if (elapsed < 0) continue;
            int due = (int)(elapsed / 3) + 1;
            int ticks = due - nextRecovery[index];
            if (ticks <= 0) continue;
            nextRecovery[index] = due;
            if (member.Proxy is not { Exists: true } proxy || !CombatGear100.TryStats(proxy.ClassJob, out _, transport.JobSync) ||
                !member.IsAlive() || member.Health >= member.MaxHealth) continue;
            var amount = (uint)Math.Min((ulong)ticks * (member.MaxHealth / 100), member.MaxHealth - member.Health);
            if (amount > 0) member.ApplyHealing(amount);
        }
    }

    protected void IssueNpcCast(SimPartyNpc actor, SimCharacter target, CombatJobModelAction action, Vector3? ground,
        Action moved, Func<bool> admitted, Func<EnemyActionContext, EnemyActionResponseDisposition> release, Action expire)
    {
        var context = world.DamageContext;
        var sheet = Natives.Data.Action(action.ActionId);
        world.Party.Act(actor, new EnemyAction(action.ActionId)
        {
            Cast = new() { CastSecondsOverride = action.CastSeconds == 0 && sheet?.CastSeconds == 0 ? null : action.CastSeconds, FaceTarget = false },
            AllowCasterWalk = true,
            CompleteSourceCastAtBarEnd = action.CastSeconds > 0 && sheet is { IsPlayerAction: true, ActionCategory: 2 or 3, CastSeconds: > 0 },
            OnCastMoved = moved,
            CanRelease = () => admitted() && current() && actor.IsAlive() && actor.AiEnabled && !actor.ActionsLocked &&
                target.IsAlive() != action.Resurrection && world.DamageContext == context &&
                (target is not SimEnemy enemy || arena.CanApplyPartyDamage(world, actor, enemy, action.ActionId, context)),
            PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() => release(ctx))
        }, ground.HasValue ? (CastTarget)ground.Value : target);
        if (action.CastSeconds <= 0 || actor.Casting.ActionExecutionId is not { } castId) return;
        // Only retire the original cast bar. A later input may already own the seat.
        world.Events.AddUnowned(action.CastSeconds + 1.6f, () =>
        {
            if (disposed || !current() || actor.Casting.ActionExecutionId != castId ||
                actor.Proxy is not { Exists: true, IsCasting: true } native || native.CastActionId != action.ActionId) return;
            expire();
            actor.Casting.Cancel(CastCancelReason.Silent);
        });
    }

    protected virtual bool PrepareFrame(float now) => true;
    protected virtual void UpdateNpcCast(SimPartyNpc bot, CombatJobModelBridge model, float now) { }
    protected virtual void AfterFrame(float now) => TickScholarFairy(now);

    internal void AdvancePreparation(SimPlayer player, CombatJobModelBridge model, double delta)
    {
        if (!model.AdvancePreparedPlayer(delta)) return;
        SynchronizeMana(player, model);
        if (player.Proxy?.ClassJob == 28)
            effects.TickScholarFairy(world.Events.Elapsed, player, model);
    }

    internal virtual void StartPreparedEncounter()
    {
        if (world.Party.Player is { } player)
            ExistingPlayerModel(player)?.EnterPreparedEncounter(world, manualQueue);
        // A scenario installs its first damage window during Run. Only a friendly
        // cast on the same seated actor can cross from the waiting area.
        foreach (var (sequence, cast) in pendingPlayer.ToArray())
            if (cast.Target is ISimPartyMember seat && ReferenceEquals(world.Party.Get(seat.Role), cast.Target))
                pendingPlayer[sequence] = cast with { Context = world.DamageContext };
            else InterruptPlayer(cast.Action);
    }

    internal void Tick()
    {
        if (disposed || !current()) return;
        float now = world.Events.Elapsed;
        if (peerCasts.Count != 0)
            foreach (var (seat, cast) in peerCasts.ToArray())
                if (!seat.IsAlive() || seat.ActionsLocked || !cast.Origin.IsCurrent(world))
                {
                    peerCasts.Remove(seat);
                    if (models.TryGetValue(seat, out var held)) Withdraw(held, cast.Key);
                    if (peerFinishedInputs.TryGetValue(seat, out var recent))
                    {
                        if (recent.Count >= 64) recent.Dequeue();
                        recent.Enqueue(cast.Origin.Input);
                    }
                }
        if (!PrepareFrame(now)) return;
        if (!arena.LocalSeatOnly) RecoverPartyHealth(now);
        // Advance the party on the same elapsed-time cadence as Dragonsong. Pending inputs
        // can wake their own source between batches without serializing seven idle jobs.
        if (now - lastUpdate < CombatAutomaticInput.ModelBatchSeconds - 1e-6)
        {
            foreach (var (actor, model) in models)
            {
                if (actor is not (SimPlayer or SimNetworkPuppet { BotDriven: false }) &&
                    !(actor is SimPartyNpc seat && Plugin.Multiplayer?.IsManualRoomSeat(seat) == true)) continue;
                if (!model.EventDue(now - lastModelUpdate.GetValueOrDefault(model, lastUpdate))) continue;
                AdvanceModel(actor, model, now);
                if (model.Faulted) Report(actor, 0, model.Failure ?? "Job model stopped.");
            }
        }
        else
        {
            // Manual guests do not enter the AI action loop. Start their clock even if
            // their first input is a weapon swing. Never modify models during enumeration.
            if (Plugin.Multiplayer is { IsHost: true } host)
                foreach (var (_, member) in world.Party.FilledSlots())
                    if (member is SimPartyNpc seat && !models.ContainsKey(seat) && host.IsManualRoomSeat(seat) &&
                        !host.RemoteCombatSeat(seat) && seat.IsAlive())
                        Model(seat);
            foreach (var (npc, model) in models)
            {
                if (model.Faulted) continue;
                if (npc is SimPartyNpc bot) UpdateNpcCast(bot, model, now);
                if (npc is SimNetworkPuppet { BotDriven: false, Dead: false, ActionsLocked: false } remote &&
                    !peerCasts.ContainsKey(remote) && lastModelUpdate.TryGetValue(model, out var previous) &&
                    model.CanCoalesceRemoteFrame(now - previous, peerAutoTargets.TryGetValue(remote, out var auto) &&
                        now - auto.Updated <= 3f ? auto.Target : null)) continue;
                AdvanceModel(npc, model, now);
                if (model.Faulted) Report(npc, 0, model.Failure ?? "Job model stopped.");
            }
            SynchronizePartyEffects(now);
            livingModels.Clear();
            foreach (var (actor, model) in models)
                if (actor.IsAlive() && !model.Faulted) livingModels.Add(model);
            partyResources.Deliver(now, livingModels, transport, (_, action) => data.Action(action));
            lastUpdate = now;
        }
        AfterFrame(now);
    }

    protected virtual void CancelNpcCasts() { }
    protected virtual void RestoreEncounterHealth()
    {
        // Ground fields and shield readbacks still use the encounter maximum during teardown.
        if (playerHealth is { } saved && saved.Actor.Exists && saved.Actor.EntityId == saved.Entity &&
            saved.Actor.MaxHealth == saved.Encounter)
            saved.Actor.TrySetEdenPlayerMaxHealth(saved.Entity, saved.Encounter, saved.Original);
    }

    internal CombatJobModelBridge? RoomVitalCalculator => models.Values.FirstOrDefault();

    public void Dispose()
    {
        if (disposed) return;
        var cleanup = new CleanupSteps();
        if (Plugin.Multiplayer?.IsHost == true) cleanup.Run(transport.RetireRoomVitals);
        cleanup.Run(CancelNpcCasts);
        cleanup.Run(CancelPlayerCast);
        cleanup.Run(() => CancelPeerCasts(false));
        cleanup.Release(effects);
        cleanup.Run(() => Natives.UserActions.RestoreSummonerBuddy());
        if (steeredPlayer != null) steeredPlayer.PlanSteeredArrival = false;
        transport.ShieldBroken -= ReceiveShieldBreak;
        transport.ResurrectionConfirmed -= ReceiveResurrection;
        cleanup.Run(transport.ClearPreparedNpcs);
        foreach (var model in models.Values)
        {
            model.ActionConfirmed -= EnqueuePartyAction;
            cleanup.Release(model);
        }
        if (world.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            world.PrepareEnemyDamageAbsorption = previousAbsorption;
        cleanup.Run(transport.ClearExactShields);
        cleanup.Run(RestoreEncounterHealth);
        world.EnemyDamageConfirmed -= ReceiveEnemyDamage;
        cleanup.Release(engine);
        disposed = true;
        cleanup.ThrowIfFailed();
    }
}
