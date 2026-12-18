using System;
using System.Linq;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- A player's own actions ---------------------------------------------

    // Retail's lock for most actions. The seat's character moves by its player's poses, which
    // that player's own lock already holds back.
    private RoomPlayerCombat? roomCombat;
    internal ClientCombatRuntime? PeerCombatRuntime { get; set; }
    private Guid ownerCombatPull;
    private readonly HashSet<Guid> ownerCombatPeers = [];
    private PeerNatives? ownershipNatives;
    private Guid ownershipPull, ownershipRevision;
    private bool ownershipSent, ownershipSentAi;
    internal bool PeerOwnsLocalCombat => !IsHost && peerNatives?.LocalOwnsCombat == true;
    internal bool OwnerCombat(Guid owner) => IsHost &&
        owner != MyPeerId && Session.PullId != Guid.Empty && ownerCombatPull == Session.PullId && ownerCombatPeers.Contains(owner);
    internal void SetPeerLocalCombat(bool owned)
    {
        if (IsHost) return;
        if (peerNatives is not { } natives) return;
        var ownsAi = owned && DelegatedSeat(MyPeerId);
        var pull = peerRunStarted ? Session.PullId : Guid.Empty;
        if (ReferenceEquals(ownershipNatives, natives) && ownershipPull == pull && ownershipRevision == ownSeatRevision &&
            ownershipSent == owned && ownershipSentAi == ownsAi) return;
        ownershipPull = pull;
        ownershipRevision = ownSeatRevision;
        natives.LocalOwnsCombat = owned;
        natives.DeliveringReleasedInput = DeliveringReleasedInput;
        if (currentRoomRun is ICombatEncounter100) DebugBotControl.Enabled = ownsAi;
        ownershipNatives = natives;
        ownershipSent = owned;
        ownershipSentAi = ownsAi;
        if (peerRunStarted && Session.PullId != Guid.Empty)
            _ = Send(new PeerCombatOwnershipMessage(MyPeerId, Session.PullId, owned, ownsAi) { SeatRevision = ownSeatRevision });
    }
    internal void ReportPeerOwnedAction(PlayerAction action)
    {
        if (IsHost || !peerRunStarted || replay is not { } r || !IsJobButton(action.ActionId) || action.SourceSequence == 0) return;
        if (action.Step == PlayerActionStep.Resolved && currentRoomRun is RoomDragonsongCombatRun &&
            Plugin.Game.Player is { } player && PeerOwnsLocalCombat)
            RememberRelease(MyPeerId, action.SourceSequence, player);
        _ = Send(new ActedMessage(MyPeerId, action.Step, action.ActionType, action.ActionId, r.HostActorOfObject(action.TargetId), action.CastSeconds, Session.PullId, action.SourceSequence,
            action.GroundPosition?.X, action.GroundPosition?.Y, action.GroundPosition?.Z) { OwnerSettled = true });
    }
    internal Func<SimPartyNpc, ActedMessage, SimCharacter?, bool>? AssistedDragonsongInput { get; set; }
    internal Core.Combat.CombatJobModelBridge? RemoteJobModel(SimNetworkPuppet seat) =>
        !IsHost ? null :
        Plugin.Game.ActiveScenario is RoomDragonsongCombatRun ? (roomCombat ??= new(Plugin.Game)).Model(seat) :
        Plugin.Game.PartyCombat?.Model(seat);
    private const float ActionAnimationLock = 0.6f;
    private const uint NoTargetId = 0xE0000000;

    internal bool PeerJobActive => !IsHost && running && peerRunStarted && Session.Started && Session.PullId != Guid.Empty &&
        MyClaimedRole != null && replay != null && currentRoomRun is IRoomCombatScenario &&
        Plugin.Game is { Mode: SessionMode.Peer, ActiveScenario: IRoomCombatScenario, Player.Proxy.Level: 90 or 100 };

    internal static bool IsJobButton(uint action) => action != 3 && !AutoAttackHandler.IsAutoAttack(action) &&
        !LimitBreakHandler.IsLimitBreak(action);

    private void OnActed(PlayerAction action)
    {
        if (!running || action.ActionType != ActionType.Action || MyClaimedRole is not { } seat) return;
        if (IsHost)
        {
            // The host's manual model emits its own accepted release. Do not predict success before admission.
            if (action.Step == PlayerActionStep.Resolved && action.SourceSequence != 0 && IsJobButton(action.ActionId) &&
                Plugin.Game.ActiveScenario is IRoomCombatScenario) return;
            if (hostScenarioStarted) ShowAction(seat, action.Step, action.ActionId, ObjectIdOf(action.TargetId), action.CastSeconds, ground: action.GroundPosition);
        }
        else if (peerRunStarted && replay is { } r && (!DelegatedSeat(MyPeerId) ||
            action.SourceSequence != 0 && !AutoAttackHandler.IsAutoAttack(action.ActionId)))
        {
            var ownerSettled = action.SourceSequence != 0 && IsJobButton(action.ActionId) &&
                PeerCombatRuntime is { } seatOwner && seatOwner.TryRoutePeerManualAction(action);
            // A queued response is only a reservation. The model's successful
            // release is the sole publisher, including an eventual queue retry.
            if (ownerSettled && action.Step == PlayerActionStep.Resolved) return;
            if (PeerJobActive && action.Step == PlayerActionStep.Resolved && action.SourceSequence != 0 && IsJobButton(action.ActionId))
                r.ExpectResponse(action.SourceSequence, action.ActionId);
            _ = Send(new ActedMessage(MyPeerId, action.Step, action.ActionType, action.ActionId, r.HostActorOfObject(action.TargetId), action.CastSeconds, Session.PullId, action.SourceSequence,
                action.GroundPosition?.X, action.GroundPosition?.Y, action.GroundPosition?.Z) { OwnerSettled = ownerSettled });
        }
    }

    // Sequences are local to a peer. Keep deferred input out of the wire format and
    // replay only through normal seat admission, so nothing is shown or spent twice.
    private sealed class PeerButtons(Guid owner, Guid pull)
    {
        internal readonly Guid Owner = owner;
        internal readonly Guid Pull = pull;
        internal readonly ManualActionQueue Queue = new();
        internal (ActedMessage Message, ManualActionQueue.Retry Retry, PlayerAction? Release)? Dispatch;
    }
    private readonly Dictionary<SimCharacter, PeerButtons> peerButtons = [];

    internal static PlayerAction PeerButton(ActedMessage message) => new(message.Step, message.ActionType, message.ActionId,
        message.Target, message.CastSeconds, message.Input, message.Ground);

    internal static CombatJobModelAction? SelectPeerButton(CombatJobModelBridge model, SimCharacter source, ActedMessage message)
    {
        var dispatch = Plugin.Multiplayer?.peerButtons.GetValueOrDefault(source)?.Dispatch;
        return model.SelectManualAction(message.ActionId, dispatch is { } d && ReferenceEquals(d.Message, message) ? d.Retry : null);
    }

    internal bool PeerButtonReady(SimCharacter source, SimCharacter target, ActedMessage message, CombatJobModelAction skill)
    {
        var buttons = peerButtons.GetValueOrDefault(source);
        var dispatch = buttons?.Dispatch is { } d && ReferenceEquals(d.Message, message) ? d : ((ActedMessage Message, ManualActionQueue.Retry Retry, PlayerAction? Release)?)null;
        if (dispatch is { } retry && !ReferenceEquals(retry.Retry.Target, target)) return false;
        if (skill.Ready) return true;
        if (!IsHost || !running || message.Pull != Session.PullId || !ManualActionQueue.TryDelay(skill, out var wait)) return false;
        if (buttons == null || buttons.Owner != message.PeerId || buttons.Pull != message.Pull)
            peerButtons[source] = buttons = new(message.PeerId, message.Pull);
        var world = Plugin.Game.World;
        var input = PeerButton(message);
        if (!buttons.Queue.Hold(world, input, source, target, skill, dispatch?.Retry, (next, release) =>
        {
            if (!IsHost || message.Pull != Session.PullId || !ReferenceEquals(peerButtons.GetValueOrDefault(source), buttons) ||
                Session.RoleOf(message.PeerId) is not { } seat || !ReferenceEquals(Plugin.Game.World.Party.Get(seat), source)) return;
            buttons.Dispatch = (message, next, release);
            try { OnPeerActed(message); }
            finally { buttons.Dispatch = null; }
        })) return false;
        // An instant sent by the peer is already resolved. A cast still needs its own receipt.
        if (message.Step == PlayerActionStep.Resolved) buttons.Queue.TryCommit(input);
        else if (dispatch?.Release is { } early) buttons.Queue.TryCommit(early);
        if (source is SimPartyNpc bot) bot.ManualActionUntil = Math.Max(bot.ManualActionUntil, world.Events.Elapsed + wait + .001f);
        return false;
    }

    // Its own seat only, a player's action only.
    internal void ObservePeerRelease(CombatJobModelBridge model, string sequence, ActedMessage request, uint resolved)
    {
        if (recorder is not { } recording || request.Input == 0 || Session.RoleOf(request.PeerId) is not { } seat) return;
        model.ObserveManualRelease(sequence, global => request.Pull == Session.PullId &&
            Session.RoleOf(request.PeerId) == seat && recording.AcknowledgeRelease(global, seat, request.ActionId, resolved, request.Input));
    }

    private void OnPeerActed(ActedMessage acted)
    {
        if (Session.RoleOf(acted.PeerId) is not { } seat || !running || !hostScenarioStarted) return;
        if (!Enum.IsDefined(acted.Step) || acted.ActionType != ActionType.Action || !SimAssets.AllowAction(acted.ActionId, "a player's action")) return;
        var target = PacketActor.IsSeat(acted.Target, out var role) ? Plugin.Game.World.Party.Get(role) :
            Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.EntityId == acted.Target);
        var member = Plugin.Game.World.Party.Get(seat);
        if (acted.OwnerSettled && !(
            (member is SimNetworkPuppet && (!DelegatedSeat(acted.PeerId) || OwnerCombat(acted.PeerId))) ||
            (member is SimPartyNpc && OwnerCombat(acted.PeerId)))) return;
        // Sprint, limit breaks and auto swings bypass the job model. Reject them before dispatch too.
        if (member?.ResurrectionActionLocked == true)
        {
            if (peerButtons.Remove(member, out var blocked)) blocked.Queue.Clear();
            return;
        }
        if (member != null && peerButtons.TryGetValue(member, out var buttons) && buttons.Owner == acted.PeerId &&
            buttons.Pull == acted.Pull && buttons.Queue.Contains(acted.Input))
        {
            if (acted.Step == PlayerActionStep.Interrupted) buttons.Queue.Cancel(PeerButton(acted));
            else if (acted.Step == PlayerActionStep.Resolved) buttons.Queue.TryCommit(PeerButton(acted));
            return;
        }
        if ((DelegatedSeat(acted.PeerId) || UsesLiveSeat(acted.PeerId)) && member is SimPartyNpc)
        {
            // A manual button belongs to the same actor as the rotation. Never open a second
            // job model, accept a remote auto swing or apply an old pull's request.
            if (member is not SimPartyNpc bot || !bot.IsAlive() || bot.ActionsLocked || Plugin.Game.Paused ||
                acted.Pull == Guid.Empty || acted.Pull != Session.PullId ||
                (!acted.OwnerSettled && (acted.Input == 0 || AutoAttackHandler.IsAutoAttack(acted.ActionId)))) return;
            if (!acted.OwnerSettled && acted.ActionId != 3 && !LimitBreakHandler.IsLimitBreak(acted.ActionId) && Plugin.Game.ActiveScenario is IRoomCombatScenario)
            {
                try
                {
                    var accepted = Plugin.Game.ActiveScenario is RoomDragonsongCombatRun
                        ? AssistedDragonsongInput?.Invoke(bot, acted, target) == true
                        : Plugin.Game.PartyCombat?.ActPeer(bot, acted, target) == true;
                    DiagnosticLog.Debug($"[RoomCombat] assisted {seat} {acted.Step} action={acted.ActionId} input={acted.Input} accepted={accepted}");
                    if (!accepted) return;
                    if (acted.Step == PlayerActionStep.Resolved) bot.ManualActionUntil = Plugin.Game.World.Events.Elapsed + ActionAnimationLock;
                }
                catch (Exception error) { DiagnosticLog.Warn($"[RoomCombat] {seat} assisted action {acted.ActionId}: {error.Message}"); return; }
            }
            var input = new PlayerAction(acted.Step, acted.ActionType, acted.ActionId, target?.GameObjectId.Id ?? 0, acted.CastSeconds, acted.Input);
            if (Plugin.Game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario eden) eden.OnMemberAction(bot, input);
            else Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game.World)?.OnMemberAction(bot, input, Plugin.Game.World);
        }
        else if (member is SimNetworkPuppet puppet)
        {
            if (Plugin.Game.ActiveScenario is IRoomCombatScenario)
            {
                if (acted.Pull != Session.PullId || acted.Pull == Guid.Empty || !puppet.IsAlive() || Plugin.Game.Paused) return;
                // Auto swings, Sprint and the party limit break have their own handlers.
                if (!acted.OwnerSettled && !AutoAttackHandler.IsAutoAttack(acted.ActionId) && acted.ActionId != 3 && !LimitBreakHandler.IsLimitBreak(acted.ActionId))
                {
                    try
                    {
                        var accepted = Plugin.Game.ActiveScenario switch
                        {
                            RoomDragonsongCombatRun => (roomCombat ??= new(Plugin.Game)).Act(puppet, acted, target),
                            ICombatEncounter100 => Plugin.Game.PartyCombat?.ActPeer(puppet, acted, target) == true,
                            _ => false
                        };
                        if (!accepted) return;
                    }
                    catch (Exception error) { DiagnosticLog.Warn($"[RoomCombat] {seat} action {acted.ActionId}: {error.Message}"); return; }
                }
            }
            var synthetic = new PlayerAction(acted.Step, acted.ActionType, acted.ActionId, target?.GameObjectId.Id ?? 0, acted.CastSeconds, acted.Input);
            if (Plugin.Game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario fruScenario)
                fruScenario.OnMemberAction(puppet, synthetic);
            else
            {
                Plugin.Game.ActiveScenario?.OnPlayerAction(synthetic);
                Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game.World)?.OnMemberAction(puppet, synthetic, Plugin.Game.World);
            }
        }
        else return;
        if (currentRoomRun is RoomDragonsongCombatRun && acted.OwnerSettled && acted.Step == PlayerActionStep.Resolved &&
            acted.Input != 0 && IsJobButton(acted.ActionId) && acted.Pull == Session.PullId && member != null)
        {
            RememberRelease(acted.PeerId, acted.Input, member);
        }
        // Job models own their release, even if the first effect lands several frames later.
        if (acted.Step != PlayerActionStep.Resolved || acted.OwnerSettled || Plugin.Game.ActiveScenario is not IRoomCombatScenario || !IsJobButton(acted.ActionId))
            ShowAction(seat, acted.Step, acted.ActionId, HostObjectOf(acted.Target),
                NetGuard.Clamp(acted.CastSeconds, 0f, NetGuard.MaxPlayerCastSeconds), ground: acted.Ground);
        if (acted.Step == PlayerActionStep.CastStarted && member != null &&
            peerButtons.GetValueOrDefault(member)?.Dispatch is { Release: not null } dispatch && ReferenceEquals(dispatch.Message, acted))
            OnPeerActed(acted with { Step = PlayerActionStep.Resolved });
        // The party has one gauge, the host's, which every client shows: a peer's own client only
        // emptied its copy. Execute the Limit Break effect authoritatively on the host as well.
        if (acted.Step == PlayerActionStep.Resolved && LimitBreakHandler.IsLimitBreak(acted.ActionId))
        {
            var world = Plugin.Game.World;
            var party = world.Party;
            if (member is { } lbCaster && (lbCaster is SimNetworkPuppet || DelegatedSeat(acted.PeerId) || UsesLiveSeat(acted.PeerId)) && party.LimitBreak.FilledBars > 0)
            {
                LimitBreakHandler.Resolve(party, lbCaster, acted.ActionId);
                if (acted.ActionId is 197 or 198 or 199 or 4240 or 4241 or 17105)
                {
                    (ushort statusId, float duration) = acted.ActionId switch
                    {
                        197 => ((ushort)194, 10f),
                        198 => ((ushort)195, 15f),
                        199 => ((ushort)196, 8f),
                        4240 => ((ushort)863, 8f),
                        4241 => ((ushort)864, 8f),
                        _ => ((ushort)1931, 8f)
                    };
                    foreach (var allyMember in party.ActiveMembers())
                        if (System.Numerics.Vector3.Distance(lbCaster.Position, allyMember.Position) <= 30f + allyMember.HitboxRadius)
                            allyMember.AddStatus(statusId, duration, sourceObject: lbCaster.GameObjectId);
                    if (Scenarios.Dragonsong.DragonsongFight.Of(world)?.RescueRecipient is { IsCurrent: true, Actor: { IsActive: true } ally } &&
                        ally.IsAlive() && System.Numerics.Vector3.Distance(lbCaster.Position, ally.Position) <= 30f + ally.HitboxRadius)
                        ally.AddStatus(statusId, duration, sourceObject: lbCaster.GameObjectId);
                }
                else if (LimitBreakHandler.IsMeleeThree(acted.ActionId) && target is SimEnemy bossTarget &&
                         world.Numbers?.MeleeLimitBreakDamage(lbCaster, bossTarget, acted.ActionId) is { } calibrated)
                {
                    bossTarget.ApplyDamage(calibrated, acted.ActionId, "Limit Break", lbCaster);
                }
                else
                {
                    LimitBreakHandler.ApplyFallbackLimitBreakEffect(world, party, lbCaster, acted.ActionId, target?.GameObjectId.Id ?? 0);
                }
            }
            else
            {
                party.LimitBreak.Spend();
            }
        }
    }

    // A manual job button is acknowledged only after the host has accepted its release.
    private void ShowAction(PartyRole seat, PlayerActionStep step, uint actionId, GameObjectId? target, float castSeconds, System.Numerics.Vector3? ground = null)
    {
        if (recorder is not { } r || Plugin.Game.World.Party.Get(seat) is not { } member) return;
        System.Numerics.Vector3? position = ground is { } point && Natives.Data.Action(actionId) is { TargetArea: true }
            ? Plugin.Game.World.Coordinates.ToLocal(point) : null;
        r.ShownBy(seat, () =>
        {
            switch (step)
            {
                case PlayerActionStep.CastStarted:
                    member.Casting.NativeCast(actionId, ActionType.Action, 0f, castSeconds, interruptible: true, position: position, targetId: target);
                    break;
                case PlayerActionStep.Resolved:
                    var at = target ?? member.GameObjectId;
                    var animationLock = AutoAttackHandler.IsAutoAttack(actionId) ? AutoAttackHandler.SwingLock : ActionAnimationLock;
                    member.Casting.NativeActionEffect(actionId, animationLock, (ushort)actionId, 0, ActionType.Action, 0,
                        position: position ?? member.Position, animationTargetId: at, targets: [new ActionEffectTarget(at)]);
                    break;
                case PlayerActionStep.Interrupted:
                    member.Casting.Cancel(CastCancelReason.Silent);
                    break;
            }
        });
    }

    // A peer's target, named as the host's packets name actors.
    private static GameObjectId? HostObjectOf(uint actor)
    {
        if (PacketActor.IsSeat(actor, out var role)) return Plugin.Game.World.Party.Get(role)?.GameObjectId;
        if (!PacketActor.IsSpawned(actor)) return null;
        return Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == actor)?.GameObjectId;
    }

    private static GameObjectId? ObjectIdOf(ulong id)
        => (uint)id is 0 or NoTargetId ? null : new GameObjectId { ObjectId = (uint)id, Type = (byte)(id >> 32) };

    // ---- Owner-settled peer results -----------------------------------------

    // A handover may overtake an already released projectile. Only the old
    // release address, actor life and damage window survive the handover.
    private sealed record PriorRelease(Guid Pull, ushort Input, SimCharacter Actor, long Life, DamageEventContext Context);
    private readonly Dictionary<Guid, Queue<PriorRelease>> priorOwnerReleases = [];

    private void RememberRelease(Guid peer, ushort input, SimCharacter actor)
    {
        if (!priorOwnerReleases.TryGetValue(peer, out var recent))
            priorOwnerReleases.Add(peer, recent = new());
        if (recent.Count >= 256) recent.Dequeue();
        recent.Enqueue(new(Session.PullId, input, actor, actor.LifeRevision, Plugin.Game.World.DamageContext));
    }

    private bool ReleasedHere(Guid peer, ushort input, SimCharacter actor) =>
        input != 0 && actor.IsAlive() && priorOwnerReleases.TryGetValue(peer, out var prior) &&
        prior.Any(p => p.Input == input && p.Pull == Session.PullId && ReferenceEquals(p.Actor, actor) &&
            p.Life == actor.LifeRevision && p.Context == Plugin.Game.World.DamageContext);

    private bool DeliveringReleasedInput() => !IsHost && peerRunStarted && Session.PullId != Guid.Empty &&
        PeerCombatRuntime?.DeliveringSeatInput is > 0 and var input && Plugin.Game.Player is { } player &&
        ReleasedHere(MyPeerId, input, player);

    private Guid peerResultPull;
    private readonly HashSet<Guid> peerResultApplied = [];

    // Peer: this client's local job model applied the result to its own actors. The host only
    // applies the reported delta to its shared actor; it never runs the seat's model.
    internal void ReportPeerLocalCombatResult(ushort input, CombatResolutionResult result)
    {
        if (IsHost || !peerRunStarted || Session.PullId == Guid.Empty || replay is not { } r ||
            MyClaimedRole is not { } role || Session.RoleOf(MyPeerId) != role) return;
        if (result.State != "applied" || result.ActionId == 0 || result.AppliedDelta == 0) return;
        var player = Plugin.Game.World.Party.Player;
        if (player == null || result.SourceEntityId != player.EntityId) return;
        var isAuto = AutoAttackHandler.IsAutoAttack(result.ActionId) ||
            result.CalculationSteps?.TryGetValue("autoAttack", out var autoAttack) == true && autoAttack == 1;
        if (input == 0 && !isAuto) return;
        var target = Plugin.Game.World.Party.AllMembers().Concat(Plugin.Game.World.Children.OfType<SimCharacter>())
            .FirstOrDefault(actor => actor.EntityId == result.TargetEntityId);
        if (target == null)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: result action={result.ActionId} target=0x{result.TargetEntityId:X} is not in this client's world -- not reported.");
            return;
        }
        var targetActor = r.HostActorOfObject(target.GameObjectId.Id);
        if (targetActor == PacketActor.None)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: result action={result.ActionId} target=0x{result.TargetEntityId:X} has no host actor identity -- not reported.");
            return;
        }
        var critical = result.CalculationSteps?.TryGetValue("critical", out var c) == true && c == 1;
        var direct = result.CalculationSteps?.TryGetValue("direct", out var d) == true && d == 1;
        var entry = new PeerCombatResultEntry(result.ExecutionId, targetActor, result.NominalAmount, result.AppliedDelta,
            result.HealthBefore, result.HealthAfter, result.ShieldAbsorbed, result.ShieldRemaining,
            result.HealthAfter > result.HealthBefore, critical, direct, isAuto);
        _ = Send(new PeerCombatResultMessage(MyPeerId, Session.PullId, input, result.ActionId, [entry]));
        if (isAuto)
            _ = Send(new ActedMessage(MyPeerId, PlayerActionStep.Resolved, ActionType.Action, result.ActionId, targetActor,
                0f, Session.PullId, 0) { OwnerSettled = true });
    }

    // Host: apply the owner-settled HP delta once. No model press, admission or numeric check.
    private void ApplyPeerCombatResult(PeerCombatResultMessage message)
    {
        if (!running || !hostScenarioStarted || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            message.Results is not { Count: > 0 } || Session.RoleOf(message.PeerId) is not { } seat) return;
        if (!IsJobButton(message.ActionId) && !AutoAttackHandler.IsAutoAttack(message.ActionId)) return;
        if (Plugin.Game.World.Party.Get(seat) is not SimCharacter actor || !actor.IsAlive() ||
            actor is not (SimNetworkPuppet or SimPartyNpc)) return;
        if (DelegatedSeat(message.PeerId) && !OwnerCombat(message.PeerId) &&
            !ReleasedHere(message.PeerId, message.Input, actor)) return;
        if (actor is SimPartyNpc bot && OwnerCombat(message.PeerId) && bot.AiEnabled) bot.AiEnabled = false;
        foreach (var entry in NetGuard.Cap(message.Results, 64))
        {
            if (entry.ExecutionId == Guid.Empty || !PeerResultApplied(message.Pull, entry.ExecutionId)) continue;
            SimCharacter? target;
            if (PacketActor.IsSeat(entry.Target, out var targetRole)) target = Plugin.Game.World.Party.Get(targetRole);
            else target = Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.EntityId == entry.Target);
            if (target == null || !target.IsActive)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {Session.NameOf(message.PeerId)} result action={message.ActionId} target=0x{entry.Target:X} has no shared actor -- dropped.");
                continue;
            }
            if (entry.AppliedDelta == 0) continue;
            if (entry.Healing) target.ApplyHealing(entry.AppliedDelta);
            else target.ApplyDamage(entry.AppliedDelta, message.ActionId, "Owner-settled peer result", source: actor, executionId: entry.ExecutionId);
        }
    }

    // Host: the seat owner's local model is alive and owns this seat. Retire the host bot AI/auto
    // control for that seat; manual and owner-settled paths otherwise remain unchanged.
    private void ApplyPeerCombatOwnership(PeerCombatOwnershipMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            Session.RoleOf(message.PeerId) is not { } role) return;
        if (message.SeatRevision != seatRevisions.GetValueOrDefault(message.PeerId)) return;
        if (ownerCombatPull != message.Pull)
        {
            ownerCombatPull = message.Pull;
            ownerCombatPeers.Clear();
        }
        // A delayed manual ownership announcement cannot disable a newly
        // delegated Dragonsong bot. The host controls that seat's full rotation.
        if (!message.OwnsJob || currentRoomRun is RoomDragonsongCombatRun && DelegatedSeat(message.PeerId))
        {
            ownerCombatPeers.Remove(message.PeerId);
            if (Plugin.Game.World.Party.Get(role) is SimPartyNpc restored && DelegatedSeat(message.PeerId))
                restored.AiEnabled = true;
            return;
        }
        ownerCombatPeers.Add(message.PeerId);
        if (Plugin.Game.World.Party.Get(role) is not { } member) return;
        if (member is SimPartyNpc owned)
        {
            owned.AiEnabled = false;
            owned.SimulatedWalk?.KeepFacing(null);
            if (!owned.IsForcedMoving) owned.StopMoving();
        }
        else if (member is SimNetworkPuppet puppet)
        {
            roomCombat?.SetAutoTarget(puppet, 0);
            Plugin.Game.PartyCombat?.SetPeerAutoTarget(puppet, 0);
        }
    }

    private bool PeerResultApplied(Guid pull, Guid execution)
    {
        if (peerResultPull != pull)
        {
            peerResultPull = pull;
            peerResultApplied.Clear();
        }
        return peerResultApplied.Add(execution);
    }

    // Peer: report a status the owner model applied/removed on a shared actor. The host adds or
    // removes the same status once; it does not run a job model or check the owner's duration.
    internal void ReportPeerLocalCombatStatus(SimCharacter actor, SimStatus status, ushort stacks, bool hidden, bool active)
    {
        if (IsHost || !peerRunStarted || Session.PullId == Guid.Empty || replay is not { } r ||
            MyClaimedRole is not { } role || Session.RoleOf(MyPeerId) != role) return;
        var targetActor = r.HostActorOfObject(actor.GameObjectId.Id);
        if (targetActor == PacketActor.None) return;
        var sourceActor = r.HostActorOfObject(status.SourceObject.Id);
        if (sourceActor == PacketActor.None) sourceActor = targetActor;
        _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId,
        [
            new PeerStatusResultEntry(targetActor, sourceActor, status.StatusId, stacks,
                active ? Math.Max(0f, status.RemainingTime) : 0f, hidden, active)
        ]));
    }

    // Host: apply an owner-settled status result to the same shared actor identity.
    private void ApplyPeerStatusResult(PeerStatusResultMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            message.Changes is not { Count: > 0 } || Session.RoleOf(message.PeerId) is not { } seat ||
            Plugin.Game.World.Party.Get(seat) is not SimCharacter actor || !actor.IsAlive() ||
            DelegatedSeat(message.PeerId) && !OwnerCombat(message.PeerId)) return;
        foreach (var change in NetGuard.Cap(message.Changes, 128))
        {
            var target = HostActor(change.Target);
            if (target == null || !target.IsActive)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {Session.NameOf(message.PeerId)} status {change.StatusId} target=0x{change.Target:X} has no shared actor -- dropped.");
                continue;
            }
            var source = HostActor(change.Source) ?? target;
            if (change.Active)
                target.AddStatus(change.StatusId, Math.Max(0f, change.RemainingTime), change.Stacks, overrideStacks: true,
                    sourceObject: source.GameObjectId, broadcastAddEvent: true, hidden: change.Hidden);
            else
                target.RemoveStatus(change.StatusId, source.GameObjectId);
        }
    }

    private static SimCharacter? HostActor(uint actor)
    {
        if (PacketActor.IsSeat(actor, out var role)) return Plugin.Game.World.Party.Get(role);
        return Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.EntityId == actor);
    }
}
