using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.EnemyActions;

// Runs EnemyActions for one caster, an enemy or a party member: the visuals go out as its
// SimCast's packets, everything mechanical goes on the scenario's EventScheduler.
internal sealed class EnemyActionHandler(SimCharacter caster, SimCast cast, SimWorld world)
{
    private string CasterName => caster switch
    {
        SimEnemy enemy => enemy.DisplayName,
        ISimPartyMember member => member.Role.ToString(),
        _ => caster.GetType().Name,
    };

    private EnemyActionCast? casting;
    private EnemyActionCast? releasing;
    private float ownedCastEndsAt;
    private Vector3? castOrigin;
    private EnemyAction? movementCheckedCast;

    internal void CheckCastMovement()
    {
        if (casting == null || movementCheckedCast is not { } action ||
            action.AllowCasterWalk && Combat.CombatCastMovement.CanWalkDuringCast(caster) ||
            !Combat.CombatCastMovement.Interrupts(castOrigin, caster.ClientPosition, ownedCastEndsAt - world.Events.Elapsed,
                Plugin.Config.CastInterruptThreshold)) return;
        DiagnosticLog.Info($"[CastMovement] {CasterName} action={action.ActionId} remaining={ownedCastEndsAt - world.Events.Elapsed:F3} origin={castOrigin} client={caster.ClientPosition} simulated={caster.Position}");
        CancelCast(CastCancelReason.Interrupted);
        action.OnCastMoved?.Invoke();
    }

    internal float OwnedCastRemaining => casting != null ? MathF.Max(0f, ownedCastEndsAt - world.Events.Elapsed) : 0f;
    private bool resolvingNow;
    private readonly Dictionary<string,double> cadenceReadyAt=[];

    private bool AdmitCadence(EnemyAction action,out float timeFactor)
    {
        timeFactor=1;
        if(action.Cadence is not{} cadence)return true;
        if(!Enum.IsDefined(cadence.Kind)||string.IsNullOrWhiteSpace(cadence.RecastGroup)||string.IsNullOrWhiteSpace(cadence.Evidence)||
            !float.IsFinite(cadence.RecastSeconds)||cadence.RecastSeconds<=0||cadence.RecastSeconds>3600)
            throw new InvalidOperationException("An enemy cadence requires its explicit speed category, recast group, interval and evidence.");
        var now=world.Events.Elapsed;
        if(cadenceReadyAt.TryGetValue(cadence.RecastGroup,out var ready)&&now+1e-6<ready)return false;
        timeFactor=caster is SimEnemy enemy?enemy.ControlledActionTimeFactor:1;
        cadenceReadyAt[cadence.RecastGroup]=now+cadence.RecastSeconds*timeFactor;
        return true;
    }

    // From a cast's start until its ActionEffect: the bar ends ActionEffectOffset before it, and
    // the caster stays put through that gap.
    public bool AwaitingRelease => releasing is not null;

    public void Start(EnemyAction action, CastTarget at, byte animationVariation)
    {
        if (caster.Dead||caster.ActionsLocked||!AdmitCadence(action,out var timeFactor)) return;
        var handle = new EnemyActionCast { Presented = !action.Cast.SilentWindup, Interruptible = action.Cast.Interruptible };
        var id = action.ActionId;
        var target = at.Character;
        var location = at.Location;
        var sheetRow = Natives.Data.Action(id);
        if (action.CompleteSourceCastAtBarEnd &&
            (caster is not SimPartyNpc || sheetRow is not { ActionCategory: 2 or 3, CastSeconds: > 0 } ||
                !(sheetRow.IsPlayerAction || id is 7487 or 7489) ||
                action.Cast.CastSecondsOverride is not { } sourceBar || !float.IsFinite(sourceBar) || sourceBar <= 0 ||
                action.PrepareExternalResponse == null || action.Effects.Count != 0 || action.Timing.ResolveSnapshotOffset != 0))
            throw new InvalidOperationException("Source cast completion requires an original player spell or cast weaponskill, its positive native bar, and exclusive external response ownership.");
        var sheetCastTime = sheetRow?.CastSeconds ?? 0f;
        var castTime = (action.Cast.CastSecondsOverride ?? MathF.Max(0f, sheetCastTime - CastSpec.ActionEffectOffset))*timeFactor;
        // Only a ground-target action goes out without a target; any other action aimed at a point
        // still targets its caster, or the client never applies the effect (no flytext until despawn).
        GameObjectId? castTarget = location is not null && sheetRow?.TargetArea == true ? null : (target ?? caster).GameObjectId;
        DiagnosticLog.Info(
            $"[EnemyAction] Cast: {Natives.Data.ActionName(id)} ({id}) by {CasterName} from ({caster.Position.X:F1},{caster.Position.Z:F1}) castSeconds={castTime:F2}.");

        if (castTime > 0f)
        {
            if (handle.Presented && caster is SimEnemy && sheetRow?.Name is { Length: > 0 } castName)
                world.Teaching.CastStarted(castName, castTime, target != null && target == world.Party.Player);
            if (handle.Presented && caster is SimEnemy enemy && world.Raidboss.Enabled)
                world.Raidboss.Cast(enemy, id, sheetRow?.Name ?? "", target, location, castTime, CastRotation(action, target, location));
            casting = handle;
            ownedCastEndsAt = action.CompleteSourceCastAtBarEnd ? world.Events.Elapsed + castTime : world.Events.Elapsed;
            movementCheckedCast = action.CompleteSourceCastAtBarEnd ? action : null;
            castOrigin = movementCheckedCast == null ? null : caster.ClientPosition;
            releasing = handle;
            if (handle.Presented)
                cast.NativeCast(id, ActionType.Action, action.Cast.OmenDelay, castTime, interruptible: action.Cast.Interruptible,
                    rotation: CastRotation(action, target, location), position: location, targetId: castTarget,
                    circleGrowth: action.Area.CircleGrowth);
        }

        // Resolve goes first: an instant action runs both inline, and the ActionEffect carries the hits.
        var delivery = new Delivery();
        var life = caster.LifeRevision;
        cast.BeginActionExecution(delivery.ExecutionId);
        var resolveAt = castTime + action.Timing.ResolveSnapshotOffset;
        if (caster is SimEnemy) world.Numbers?.ActionStarted(action, caster, resolveAt, world);
        var releaseAt = action.CompleteSourceCastAtBarEnd ? castTime :
            (action.Cast.CastSecondsOverride is { } bar ? bar + CastSpec.ActionEffectOffset : sheetCastTime)*timeFactor;
        if (action.Effects.Count > 0 || action.PrepareExternalResponse != null)
            Schedule(resolveAt, () =>
            {
                if (handle.IsCancelled || caster.LifeRevision != life) return;
                if (casting == handle) casting = null;
                Resolve(action, target, location, delivery, MathF.Max(0f, releaseAt - resolveAt));
            });
        Schedule(releaseAt, () =>
        {
            if (releasing == handle) releasing = null;
            if (handle.IsCancelled || caster.LifeRevision != life) return;
            if (casting == handle) casting = null;
            Release(action, target, location, castTarget, animationVariation, delivery);
        });
    }

    internal bool TryConfusedSwing(SimCharacter target) =>
        caster.CanSwingWhileConfused && !cast.IsBusy && TryReleaseInstant(CommonActions.ConfusedAttack, target, 0);

    // A separately presented bar owns its clock. Release now without touching a pending handler.
    public bool TryResolveAndReleaseNow(EnemyAction action, CastTarget at, byte animationVariation) =>
        !caster.ActionsLocked && TryReleaseInstant(action, at, animationVariation);

    private bool TryReleaseInstant(EnemyAction action, CastTarget at, byte animationVariation)
    {
        if (action.CompleteSourceCastAtBarEnd || !caster.IsActive || caster.Dead || caster.Proxy is not { Exists: true } ||
            casting != null || releasing != null || resolvingNow || !AdmitCadence(action, out _)) return false;
        resolvingNow = true;
        try
        {
            var target = at.Character;
            var location = at.Location;
            GameObjectId? castTarget = location != null && Natives.Data.Action(action.ActionId)?.TargetArea == true
                ? null : (target ?? caster).GameObjectId;
            var delivery = new Delivery();
            cast.BeginActionExecution(delivery.ExecutionId);
            Resolve(action, target, location, delivery, 0);
            Release(action, target, location, castTarget, animationVariation, delivery);
            return true;
        }
        finally
        {
            resolvingNow = false;
        }
    }

    internal void InterruptCurrentCast()
    {
        if (casting is { Presented: true, Interruptible: true, IsCancelled: false })
            CancelCast(CastCancelReason.Interrupted);
    }

    public void CancelCast(CastCancelReason reason)
    {
        var handle = casting ?? releasing;
        if (handle == null) return;
        casting = null;
        if (releasing == handle) releasing = null;
        handle.Cancelled();
        cast.Cancel(reason, handle.Presented);
    }

    // The server aims a cast on another character at it, whichever way the caster faces.
    private float CastRotation(EnemyAction action, SimCharacter? target, Vector3? location)
    {
        if (!action.Cast.KeepCastHeading && location is null && target is not null && target != caster) return caster.Placement().Face(target.Position).Rotation;
        return caster.Rotation + action.Cast.Rotation;
    }

    // Faces a target first: the packet carries the caster's rotation. A ground location doesn't turn
    // the caster, since the game aims some lines from behind it, and an action with Cast.FaceTarget
    // off keeps its facing for any target. Some actions animate only when delivered to a target, but one outside
    // CharacterManager null-derefs ApplyAll.
    private void Release(EnemyAction action, SimCharacter? target, Vector3? location, GameObjectId? castTarget, byte animationVariation, Delivery delivery)
    {
        if (action.CanRelease?.Invoke() == false) return;
        foreach (var outcome in delivery.Outcomes.Where(o => o.ConfirmedDamage != null))
        {
            var incoming = outcome.ConfirmedDamage!;
            if (!incoming.TryPrepare(action.ActionId))
            {
                // Preserve the rest of the cast, including independent recipients,
                // pushes and statuses. Never announce a guessed amount.
                outcome.Damage = null;
                continue;
            }
            outcome.Damage = (incoming.HealthDamage, incoming.Kind);
        }
        var id = action.ActionId;
        var listSelf = target == caster && action.Cast.ListSelf;
        if (target == caster) target = null;
        var aim = location ?? target?.Position;
        // The client plays the release along the caster's model facing, not the packet's rotation, and
        // a turn reaches the model only on the next flush, so an unseen helper snaps to its target.
        if (action.Cast.FaceTarget && target is not null)
        {
            if (caster is SimEnemy { SpawnConfig.Visibility: SpawnVisibility.InvisibleHelper } helper)
                helper.SetRotation(caster.Placement().Face(target.Position).Rotation);
            else
                caster.Face(target.Position);
        }
        if (delivery.ExternalResponse != null)
        {
            var disposition = EnemyActionResponseDisposition.Uncertain;
            try { disposition = delivery.ExternalResponse(); }
            catch (Exception error) { DiagnosticLog.Warn("[EnemyAction] External response stopped; a second release is suppressed: " + error); }
            delivery.ExternalResponse = null;
            if (action.CompleteSourceCastAtBarEnd || disposition != EnemyActionResponseDisposition.Fallback) return;
        }
        if (action.CompleteSourceCastAtBarEnd) return;
        var outcomes = delivery.Outcomes.Where(o => o.VisualHit || o.Damage is not null || o.Push is not null || o.Attraction is not null || o.Dodged || o.StatusGains.Count > 0).ToList();
        var listed = new List<SimCharacter>();
        if (target is not null) listed.Add(target);
        else if (listSelf) listed.Add(caster);
        listed.AddRange(outcomes.Select(o => o.Target));
        var targets = new List<ActionEffectTarget>();
        var confirmations = new List<(SimCharacter Target, byte Index)>();
        delivery.ReleasedStatuses.Clear();
        foreach (var who in listed.Distinct())
        {
            if (action.AlliedStatusRecipient is { } ally && ReferenceEquals(ally.Actor, who)
                && !ally.IsCurrent) continue;
            if (!Natives.BattleCharas.IsInCharacterManager(who.GameObjectId.ObjectId)) continue;
            var outcome = outcomes.FirstOrDefault(o => o.Target == who);
            if (outcome is { CanShowImpact: false }) continue;
            var canPush = !who.Dead && !who.ResurrectionActionLocked;
            var effects = new List<ActionEffectEntry>();
            if (outcome?.Damage is { } damage)
            {
                effects.Add(outcome.ConfirmedDamage?.Immune == true ? ActionEffectEntry.Invulnerable()
                    : ActionEffectEntry.Damage(who.PracticeProtected || who.ResurrectionActionLocked ? 0u : damage.Amount, damage.Kind.AttackType()));
                confirmations.Add((who, (byte)targets.Count));
            }
            // A push that deals nothing still gets a typeless zero hit, and no EffectResult; an
            // NPC's gets only its Knockback entry.
            else if (outcome?.Push is not null && who is ISimPartyMember && canPush)
                effects.Add(ActionEffectEntry.Damage(0, 0));
            else if (outcome?.Dodged == true)
                effects.Add(ActionEffectEntry.Dodge());
            foreach (var (statusId, entryParam) in outcome?.StatusGains.Take(who.Dead ? 0 : MaxEffectsPerTarget - 3) ?? [])
            {
                effects.Add(ActionEffectEntry.StatusGain(statusId, entryParam));
                delivery.ReleasedStatuses.Add((who, statusId));
            }
            if (canPush && outcome?.Push?.KnockbackRow is { } row)
                effects.Add(ActionEffectEntry.Knockback(row));
            // Attraction applies under practice protection too: it places, it doesn't push (see SimCharacter.Force).
            if (!who.Dead && outcome?.Attraction is { } attraction)
                effects.Add(ActionEffectEntry.Attract(attraction.MaxDistance, attraction.Speed, attraction.MinRemainingDistance));
            effects.Add(ActionEffectEntry.ActionMarker(id));
            targets.Add(new ActionEffectTarget(who.GameObjectId, effects));
        }
        delivery.Sequence = cast.NativeActionEffect(
            id, action.Cast.AnimationLock, (ushort)id, animationVariation, ActionType.Action, 0,
            rotation: caster.Rotation + (action.Cast.EffectRotation ?? action.Cast.Rotation), position: aim ?? caster.Position, animationTargetId: castTarget, targets: targets, sourceSequence: action.PlayerSourceSequence);
        delivery.Confirmations = confirmations;
        if (delivery.Sequence != 0)
        {
            if (caster is SimEnemy enemy && world.Raidboss.Enabled)
                world.Raidboss.Ability(enemy, id, target, listed, delivery.Sequence);
            foreach (var outcome in delivery.Outcomes.Where(o => o.ConfirmedDamage != null))
            {
                var damage = outcome.ConfirmedDamage!;
                if (!delivery.Confirmations.Any(c => ReferenceEquals(c.Target, damage.Target))) continue;
                if (!damage.TryCommit(delivery.ExecutionId, id)) continue;
                if (damage.ImpactDue) ApplyConfirmedHealth(delivery, damage);
            }
            delivery.SourcePermit = action.SourceAuthority?.Authorize(world, action, delivery.ExecutionId, delivery.Sequence,
                delivery.SourceIdentity, delivery.SourceLifeRevision, delivery.TargetSnapshots, confirmations);
            var release = new ActionReleased(action, caster, delivery.ExecutionId, delivery.Sequence, world.Events.Elapsed);
            world.SimEvents.Raise(release);
            action.OnNativeRelease?.Invoke(release);
        }
        if (delivery.StatusImpactDue) ApplyImpactStatuses(delivery);
        if (delivery.ImpactDue) ConfirmDamage(delivery);
    }

    private void Resolve(EnemyAction action, SimCharacter? target, Vector3? location, Delivery delivery, float releaseDelay)
    {
        delivery.ResolvedAt = world.Events.Elapsed;
        var party = world.Party;
        var origin = target is not null && target != caster && IsDirectional(action)
            ? caster.Placement().Face(target.Position)
            : target?.Placement()
              ?? (location is { } at ? new Placement(at, caster.Rotation) : caster.Placement());
        // A charge at a spot sweeps from the caster to it, not out from the spot (DSR Shining Blade).
        if (target is null && location is { } dest && IsCharge(action) && action.Area.Size is null)
        {
            origin = caster.Placement().Face(dest);
            action = action with { Area = action.Area with { Size = DistanceXZ(caster.Position, dest) } };
        }
        if (action.Area.RightOffset != 0f) origin = origin.MoveRight(action.Area.RightOffset);
        var ctx = new EnemyActionContext(action, caster, target, origin, party, releaseDelay, world.Numbers, world.Stream("incoming-damage"), world);

        // A party member's own action never hits them.
        IReadOnlyList<SimCharacter> hits = IsSingleTarget(action)
            ? party.ActiveMembers().Where(m => ReferenceEquals(m, target)).ToList()
            : AreaHits(action, origin, origin.Position == caster.Position ? caster.HitboxRadius : 0f, party)
                .Where(h => h != caster).ToList();
        if (action.Area.ExcludeCaster
            && hits.MinBy(h => DistanceXZ(h.Position, caster.Position)) is { } baiter
            && DistanceXZ(baiter.Position, caster.Position) <= ExcludeCasterThreshold)
            hits = hits.Where(h => h != baiter).ToList();
        if (action.Area.AdjustTargets is { } adjust) hits = adjust(ctx, hits);
        ctx.Hits = hits;
        if (!IsSingleTarget(action))
            ctx.NpcHits = NpcAreaHits(action, origin, origin.Position == caster.Position ? caster.HitboxRadius : 0f);
        DiagnosticLog.Info(
            $"[EnemyAction] Resolve: {Natives.Data.ActionName(action.ActionId)} at ({origin.Position.X:F1},{origin.Position.Z:F1}) rot={origin.Rotation:F3} -- {hits.Count} target(s): "
            + string.Join(", ", hits.Select(t => (t as ISimPartyMember)?.Role.ToString() ?? "?")));

        var targetSnapshots = action.CaptureActorState
            ? Array.AsReadOnly(hits.Select(ActionActorSnapshot.Capture).OfType<ActionActorSnapshot>().ToArray()) : null;
        var casterSnapshot = action.CaptureActorState ? ActionActorSnapshot.Capture(caster) : null;
        var casterRevision = cast.Revision;
        foreach (var effect in action.Effects)
            effect.Apply(ctx, hits);
        action.PrepareExternalResponse?.Invoke(ctx);
        if (ctx.ExternalResponse != null && ctx.Outcomes.Any(o=>!o.VisualHit||o.Killed||o.Damage!=null||o.Push!=null||o.Dodged||o.StatusGains.Count>0))
            throw new InvalidOperationException("An external response cannot be combined with default per-target delivery effects.");
        world.SimEvents.Raise(new ActionResolved(action, caster, origin, hits, ctx.NpcHits, hits.Where(ctx.IsKilled).ToList(), releaseDelay, delivery.ExecutionId, targetSnapshots, casterSnapshot, casterRevision));

        delivery.Outcomes = ctx.Outcomes;
        delivery.StatusApplications = ctx.ImpactStatuses;
        delivery.StatusSource = ctx.ImpactStatuses.Count == 0 ? null : ActionActorSnapshot.Capture(caster);
        delivery.StatusAction = action;
        delivery.TargetSnapshots = targetSnapshots;
        delivery.ExternalResponse = ctx.ExternalResponse;
        delivery.ActionId = action.ActionId;
        delivery.Context = world.DamageContext;
        delivery.SourceProxy = caster.Proxy;
        delivery.SourceLifeRevision = caster.LifeRevision;
        if (delivery.SourceProxy is { } sourceProxy)
            delivery.SourceIdentity = new(caster, sourceProxy.EntityId, sourceProxy.GameObjectId.Id);
        // The HP goes before the EffectResult that reports it, and both ahead of the deaths they share
        // a time with, so the killing hit lands on a living target.
        foreach (var outcome in ctx.Outcomes.Where(o => o.HealthDamage > 0 && !o.Killed))
        {
            var (who, amount) = (outcome.Target, outcome.HealthDamage);
            var life = who.LifeRevision;
            var window = action.CanReceiveDelayedHit != null ? (who as SimEnemy)?.TargetabilityRevision : null;
            Schedule(action.Timing.DamageDelay, () =>
            {
                if (who.LifeRevision != life || who.ResurrectionActionLocked) return;
                if (outcome.RequireOriginalRelease &&
                    (delivery.Sequence == 0 || world.DamageContext != delivery.Context || casterSnapshot?.IsCurrent != true ||
                     targetSnapshots?.Any(s => ReferenceEquals(s.Actor, who) && s.IsCurrent) != true ||
                     !delivery.Confirmations.Any(c => ReferenceEquals(c.Target, who)))) return;
                if (action.CanReceiveDelayedHit is { } eligible &&
                    (who is not SimEnemy enemy || enemy.TargetabilityRevision != window || !eligible(enemy))) return;
                if (who.IsAlive() && who.Proxy is { Exists: true } native)
                {
                    var before = native.Health;
                    var maximum = native.MaxHealth;
                    var protectedTarget = who.PracticeProtected;
                    if (outcome.LeaveOneAtImpact) amount = before > 0 ? before - 1 : 0;
                    var applied = who.ApplyDamage(amount, action.ActionId, Explain(action.DeathExplanation, $"受到 {amount} 点伤害"), caster,
                        delivery.ExecutionId);
                    if (who.Dead && applied > 0) outcome.KillingImpactLife = who.LifeRevision;
                    if (outcome.RequireOriginalRelease && !outcome.LeaveOneAtImpact)
                        DiagnosticLog.Info($"[RangedLimitBreak] exec={delivery.ExecutionId} seq={delivery.Sequence} source={caster.EntityId:X} target={who.EntityId:X} hp={before}->{native.Health} applied={applied}.");
                    if (ReferenceEquals(who.Proxy, native) && native.Exists && before >= native.Health &&
                        before - native.Health == applied && native.MaxHealth == maximum &&
                        (applied > 0 || protectedTarget && native.Health == before))
                        delivery.Health[who] = new(new(who, native.EntityId, native.GameObjectId.Id), native, who.LifeRevision,
                            before, native.Health, maximum, amount, protectedTarget, outcome.HealthDamageKind, world.Events.Elapsed);
                }
                if (who.IsAlive()) world.Numbers?.Damaged(who);
            });
        }
        if (ctx.ImpactStatuses.Count > 0)
            Schedule(action.Timing.ConfirmStatusesOnRelease ? 0 : action.Timing.DamageDelay, () =>
            {
                delivery.StatusImpactDue = true;
                ApplyImpactStatuses(delivery);
            });
        foreach (var outcome in ctx.Outcomes.Where(o => o.ConfirmedDamage != null))
            Schedule(action.Timing.DamageDelay, () =>
            {
                outcome.ConfirmedDamage!.ImpactDue = true;
                ApplyConfirmedHealth(delivery, outcome.ConfirmedDamage);
            });
        if (ctx.Outcomes.Any(o => o.Damage is not null))
            Schedule(action.Timing.DamageDelay, () => ConfirmDamage(delivery));
        foreach (var (status, revealAt) in ctx.HiddenStatuses)
            Schedule(revealAt, status.Reveal);
        foreach (var (who, statusId) in ctx.ImpactRemovals)
        {
            var life = who.LifeRevision;
            Schedule(action.Timing.DamageDelay, () =>
            {
                if (who.LifeRevision == life && who.IsAlive()) who.RemoveStatus(statusId);
            });
        }
        foreach (var outcome in ctx.Outcomes)
        {
            var who = outcome.Target;
            if (outcome.Attraction is { } attraction)
            {
                var offset = who.Position - attraction.Center;
                offset.Y = 0;
                var distance = offset.Length();
                var travel = MathF.Min(attraction.MaxDistance, MathF.Max(0, distance - attraction.MinRemainingDistance));
                if (travel > 0) who.ApplyAttract(who.Position - offset / distance * travel, attraction.Speed);
            }
            if (outcome.Push is { } push)
            {
                var life = who.LifeRevision;
                // A player's client slides itself by the row; an NPC goes as far as the server lets it.
                Schedule(push.Delay ?? action.Timing.DamageDelay, () =>
                {
                    if (who.LifeRevision != life || !who.IsAlive() || who.ResurrectionActionLocked) return;
                    if (push.KnockbackRow is { } row && who is ISimPartyMember) who.Knockback(push.From, row, action.KeepPracticeKnockback);
                    else if (push.Speed > 0f)
                    {
                        var distance = who is ISimPartyMember ? push.Distance : world.NpcPushDistance(who.Position, push.From, push.Distance);
                        who.Push(push.From, distance, distance / push.Speed, action.KeepPracticeKnockback);
                    }
                });
            }
            if (outcome.Killed)
            {
                var life = who.LifeRevision;
                Schedule(action.Timing.DamageDelay, () =>
                {
                    if (who.LifeRevision != life) return;
                    var reason = Explain(action.DeathExplanation, outcome.Explanation);
                    if (who.Die(action.ActionId, reason, outcome.PiercesTankProtection))
                        outcome.KillingImpactLife = who.LifeRevision;
                });
            }
        }
    }

    private void ApplyImpactStatuses(Delivery delivery)
    {
        if (!delivery.StatusImpactDue || delivery.Sequence == 0 || delivery.StatusesCommitted) return;
        delivery.StatusesCommitted = true;
        if (world.DamageContext != delivery.Context || !world.Map.IsInInstance
            || delivery.StatusSource is not { IsCurrent: true } source || delivery.StatusAction is not { } action
            || !(world.Children.Contains(source.Actor) || world.Party.AllMembers().Contains(source.Actor))) return;
        foreach (var application in delivery.StatusApplications)
        {
            var recipient = application.Recipient;
            var alliedRecipient = action.AlliedStatusRecipient is { IsCurrent: true } ally
                && ReferenceEquals(ally.Actor, recipient.Actor) && ReferenceEquals(ally.Proxy, recipient.Proxy)
                && recipient.Actor is SimEnemy { SpawnConfig.IsHostile: false }
                && world.Children.Contains(recipient.Actor) && world.Party.AllMembers().Contains(source.Actor);
            if (!recipient.IsCurrent || !(world.Party.AllMembers().Contains(recipient.Actor) || alliedRecipient)
                || !delivery.ReleasedStatuses.Contains((recipient.Actor, application.StatusId))) continue;
            var status = recipient.Actor.AddStatus(application.StatusId, application.Duration, application.Param, true,
                source.Actor.GameObjectId, false, false, (action, source.Actor));
            recipient.Actor.FlushPendingStatuses();
            var valid = recipient.IsCurrent && source.IsCurrent && status is { IsActive: true, Slot: >= 0 }
                && recipient.Proxy is ICombatStatusReadback readback && readback.ReadCombatStatuses() is { } native
                && native.Any(entry => entry.StatusId == application.StatusId && entry.Param == application.Param
                    && entry.SourceEntityId == source.EntityId && entry.RemainingTime > 0
                    && entry.RemainingTime <= application.Duration + .01f);
            if (valid && delivery.Context is { } context && source.Actor is SimEnemy { SpawnConfig.IsHostile: true })
            {
                foreach (var (target, index) in delivery.Confirmations)
                    if (ReferenceEquals(target, recipient.Actor))
                    {
                        status!.DamageOrigin = new(context, action.ActionId, delivery.ExecutionId, delivery.Sequence, index,
                            source, recipient, status.Revision);
                        break;
                    }
            }
            if (valid)
                action.OnImpactStatusConfirmed?.Invoke(world, source.Actor, recipient.Actor, status!);
            else
            {
                status?.Despawn();
                recipient.Actor.FlushPendingStatuses();
            }
        }
    }

    private const float ExcludeCasterThreshold = 0.01f;

    // The ActionEffect's limit; damage, knockback and the marker take three.
    private const int MaxEffectsPerTarget = 8;

    private static IReadOnlyList<SimCharacter> AreaHits(EnemyAction action, Placement origin, float casterHitboxRadius, SimParty party)
    {
        var query = new AoeQuery(action.ActionId, origin, action.Cast.Rotation + action.Area.Rotation, action.Area.Size, action.Area.CastTypeOverride, casterHitboxRadius, action.Area.Range);
#if DEBUG
        AnoMech.Windows.DamageDebugWindow.Instance?.Record(query);
#endif
        return query.Run(party.Find);
    }

    // Unlike a player, whose center has to be inside, an NPC is hit anywhere on its hitbox.
    private IReadOnlyList<SimEnemy> NpcAreaHits(EnemyAction action, Placement origin, float casterHitboxRadius)
    {
        var query = new AoeQuery(action.ActionId, origin, action.Cast.Rotation + action.Area.Rotation, action.Area.Size, action.Area.CastTypeOverride, casterHitboxRadius, action.Area.Range);
        return world.Children.OfType<SimEnemy>()
            .Where(e => e != caster && e.IsAlive() && query.SignedDistance(e.Position) <= e.HitboxRadius)
            .ToList();
    }

    private static float DistanceXZ(Vector3 a, Vector3 b)
        => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    // No area, only the cast target is hit.
    private static bool IsSingleTarget(EnemyAction action)
        => (action.Area.CastTypeOverride ?? Natives.Data.Action(action.ActionId)?.CastType) is CastType.SingleTarget;

    private static bool IsCharge(EnemyAction action)
        => (action.Area.CastTypeOverride ?? Natives.Data.Action(action.ActionId)?.CastType) is CastType.Charge;

    // Cones and lines.
    private static bool IsDirectional(EnemyAction action)
        => (action.Area.CastTypeOverride ?? Natives.Data.Action(action.ActionId)?.CastType)
            is CastType.Cone2 or CastType.Cone or CastType.Rectangle2 or CastType.Rectangle or CastType.Charge;

    private static string? Explain(string? action, string? hit)
        => action is null ? hit : hit is null ? action : $"{action}; {hit}";

    // The EffectResult that makes the client apply a target's damage entry, flytext included. An
    // impact due before the ActionEffect went out waits for it.
    private void ApplyConfirmedHealth(Delivery delivery, ConfirmedEnemyDamage damage)
    {
        if (!damage.Released || damage.Applied || !damage.ImpactDue || delivery.Sequence == 0) return;
        damage.Applied = true;
        if (!damage.TargetCurrent || damage.Target.Proxy is not { Exists: true } native) return;
        var target = damage.Target;
        var before = native.Health;
        var maximum = native.MaxHealth;
        var protectedTarget = target.PracticeProtected;
        uint effective, applied;
        try { applied = damage.ApplyHealth(before, delivery.ActionId, delivery.ExecutionId, delivery.SourceIdentity?.Actor, out effective); }
        catch (InvalidOperationException error)
        {
            damage.Uncertain(delivery.ExecutionId);
            world.ReportUnconfirmedHit(delivery.ActionId, target, error.Message);
            return;
        }
        if (!ReferenceEquals(target.Proxy, native) || !native.Exists || before < native.Health ||
            before - native.Health != applied || applied != (protectedTarget ? 0 : Math.Min(before, effective)) || native.MaxHealth != maximum)
        {
            damage.Uncertain(delivery.ExecutionId);
            world.ReportUnconfirmedHit(delivery.ActionId, target, "HP readback changed during impact");
            return;
        }
        // Capture HP before a shield break can trigger an independent heal.
        var health = new AppliedHealth(new(target, native.EntityId, native.GameObjectId.Id), native, target.LifeRevision,
            before, native.Health, maximum, damage.HealthDamage, protectedTarget, damage.Kind, world.Events.Elapsed);
        // A released hit can outlive its caster. Publish only receipts whose
        // death protection and shield callbacks completed for this recipient.
        try
        {
            damage.ConfirmDeathProtection(delivery.Sequence, delivery.ExecutionId);
            damage.Confirm(delivery.ExecutionId);
        }
        catch (InvalidOperationException error)
        {
            damage.Uncertain(delivery.ExecutionId);
            world.ReportUnconfirmedHit(delivery.ActionId, target, error.Message);
            return;
        }
        delivery.Health[target] = health;
        if (!damage.Immune && target.IsAlive()) world.Numbers?.Damaged(target);
    }

    private void ConfirmDamage(Delivery delivery)
    {
        if (delivery.ConfirmationComplete) return;
        delivery.ImpactDue = delivery.Sequence == 0;
        if (delivery.ImpactDue) return;
        delivery.ConfirmationComplete = true;
        var confirmed = new List<EnemyDamageConfirmation>();
        foreach (var (who, index) in delivery.Confirmations)
            if (who.Proxy is { Exists: true } chara)
            {
                var outcome = delivery.Outcomes.FirstOrDefault(o => ReferenceEquals(o.Target, who));
                if (outcome is { CanShowImpact: false } && !(who.Dead && delivery.Health.TryGetValue(who, out var lethal) &&
                    lethal.LifeRevision == who.LifeRevision && lethal.After == 0)) continue;
                if (outcome?.ConfirmedDamage != null && !delivery.Health.ContainsKey(who)) continue;
                chara.ReceiveEffectResult(delivery.Sequence, index, chara.Health);
                if (delivery.SourceIdentity is not { } source || delivery.SourceProxy is not { } sourceProxy ||
                    delivery.Context is not { } context || !delivery.Health.TryGetValue(who, out var health)) continue;
                var damage = outcome?.ConfirmedDamage;
                var receipt = new EnemyDamageConfirmation(delivery.ExecutionId, delivery.ActionId,
                    delivery.Sequence, index, context, health.WorldTime, source, sourceProxy, delivery.SourceLifeRevision,
                    health.Target, health.Proxy, health.LifeRevision, health.Before, health.After, health.Maximum,
                    health.Nominal, health.Protected, health.Kind, delivery.SourcePermit, damage?.BeforePartyDefense ?? 0,
                    ShieldAbsorbed: damage?.ConfirmedShieldAbsorbed, BeforeMitigation: damage?.BeforeMitigation,
                    ResolvedAt: delivery.ResolvedAt);
                if (!receipt.IsCurrent(world)) continue;
                if (damage?.Immune != true) confirmed.Add(receipt);
            }
        if (confirmed.Count > 0) world.ConfirmEnemyDamage(confirmed);
    }

    // Resolve's outcomes, for the ActionEffect; the ActionEffect's ids, for the EffectResults.
    private sealed class Delivery
    {
        public readonly Guid ExecutionId = Guid.NewGuid();
        public double ResolvedAt;
        public uint ActionId;
        public DamageEventContext? Context;
        public DamageActorIdentity? SourceIdentity;
        public IBattleCharaProxy? SourceProxy;
        public long SourceLifeRevision;
        public readonly Dictionary<SimCharacter, AppliedHealth> Health = [];
        public bool ConfirmationComplete;
        public IReadOnlyCollection<EnemyActionContext.TargetOutcome> Outcomes = [];
        public uint Sequence;
        public EnemyDamageSourcePermit? SourcePermit;
        public IReadOnlyList<ActionActorSnapshot>? TargetSnapshots;
        public IReadOnlyList<(SimCharacter Target, byte Index)> Confirmations = [];
        public bool ImpactDue;
        public bool StatusImpactDue;
        public bool StatusesCommitted;
        public EnemyAction? StatusAction;
        public ActionActorSnapshot? StatusSource;
        public IReadOnlyList<EnemyActionContext.ImpactStatusApplication> StatusApplications = [];
        public readonly HashSet<(SimCharacter Target, ushort Status)> ReleasedStatuses = [];
        public Func<EnemyActionResponseDisposition>? ExternalResponse;
    }

    private sealed record AppliedHealth(DamageActorIdentity Target, IBattleCharaProxy Proxy, long LifeRevision,
        uint Before, uint After, uint Maximum, uint Nominal, bool Protected, DamageKind? Kind, double WorldTime);

    // Anything due now runs inline: an instant action resolves inside the Cast() call, so casts
    // issued in one timeline event see each other's statuses in call order.
    private void Schedule(float delay, Action run)
    {
        if (delay <= 0f) run();
        else world.Events.Add(delay, run);
    }
}
