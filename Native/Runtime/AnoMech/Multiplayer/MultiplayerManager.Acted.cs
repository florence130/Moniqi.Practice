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
using AnoMech.Scenarios;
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
    internal bool WaitingForCombatSeat => IsLan && running && MyClaimedRole != null &&
        currentRoomRun is IRoomCombatScenario && Plugin.Game.Mode is (SessionMode.Host or SessionMode.Peer) &&
        Plugin.Game.CombatSession == null;
    private Guid ownerCombatPull;
    private readonly HashSet<Guid> localCombatClients = [];
    private readonly HashSet<Guid> ownerCombatPeers = [];
    private PeerNatives? ownershipNatives;
    private Guid ownershipPull, ownershipRevision;
    private bool ownershipSent, ownershipSentAi;
    private bool localSeatReserved;
    private readonly Dictionary<Guid, long> waitingForCombat = [];
    private bool refreshRoomShields, refreshRoomPlan;
    private void RefreshLanState()
    {
        nextSceneAt = 0;
        lastRoles = null;
        refreshRoomShields = refreshRoomPlan = true;
    }

    internal string? LanSyncDetail
    {
        get
        {
            if (!IsLan || !running) return null;
            if (!IsHost && waitingForLanScene)
            {
                if (replay == null) return "正在等待房主的入场快照。";
                if (replay.OpeningWaitReason is { } reason) return reason;
                if (!Plugin.Game.World.Party.RoomSeatsPresent) return "正在等待小队成员的模型就绪。";
            }
            if (IsHost && pendingEntered is { Count: > 0 } pending)
                return $"正在等待 {string.Join("、", pending.Select(Session.NameOf))} 完成入场。";
            foreach (var (peer, since) in waitingForCombat)
            {
                if (NowMs - since < 1500) continue;
                var name = peer == MyPeerId ? "本机" : Session.NameOf(peer);
                return $"{name}的战斗状态尚未恢复，已保留原席位。若持续无响应，请房主返回准备区重开。";
            }
            return null;
        }
    }

    private void CheckLanCombatSeat()
    {
        if (!IsLan || !peerRunStarted || !localSeatReserved || peerRunStartPending ||
            Plugin.Game.Paused || !Session.Started) return;
        SetPeerLocalCombat(PeerCombatRuntime?.RoomSeatReady == true);
    }

    internal bool PeerOwnsLocalCombat => !IsHost && peerNatives?.LocalOwnsCombat == true;
    internal bool OwnerCombat(Guid owner) => IsHost &&
        owner != MyPeerId && Session.PullId != Guid.Empty && ownerCombatPull == Session.PullId && ownerCombatPeers.Contains(owner);
    internal bool RemoteCombatSeat(SimCharacter actor) => actor is ISimPartyMember seat &&
        Session.ClaimedBy.TryGetValue(seat.Role, out var owner) && OwnerCombat(owner) &&
        ReferenceEquals(Plugin.Game.World.Party.Get(seat.Role), actor);

    // Reserve the seat before constructing the party. A client which is still
    // loading its model (or has stopped it) must not get a second rotation.
    private void ReserveLocalSeats(IScenario scenario)
    {
        if (!IsHost || scenario is not IRoomCombatScenario) return;
        ownerCombatPull = Session.PullId;
        foreach (var owner in Session.ClaimedBy.Values)
            if (owner != MyPeerId && localCombatClients.Contains(owner))
                ownerCombatPeers.Add(owner);
    }
    internal void SetPeerLocalCombat(bool owned)
    {
        if (IsHost) return;
        if (peerNatives is not { } natives) return;
        if (IsLan && peerRunStarted && localSeatReserved)
        {
            if (Plugin.Game.Paused) return;
            owned &= PeerCombatRuntime != null && ActiveRoomTransport() != null;
            if (owned) waitingForCombat.Remove(MyPeerId);
            else waitingForCombat.TryAdd(MyPeerId, NowMs);
        }
        if (owned && ActiveRoomTransport() is { } current && !ReferenceEquals(natives.Combat, current))
        {
            DetachPeerCombat(natives);
            natives.Combat = current;
            current.ForwardRoomResurrection = ReportRoomResurrection;
            current.ForwardRoomVital = ReportRoomVital;
            current.ForwardRoomDeathExpiry = ReportRoomDeathExpiry;
            current.ForwardRoomPetAction = ReportPeerPetAction;
        }
        var ownsAi = owned && DelegatedSeat(MyPeerId);
        var pull = peerRunStarted ? Session.PullId : Guid.Empty;
        if (natives.LocalOwnsCombat == owned && ReferenceEquals(ownershipNatives, natives) && ownershipPull == pull && ownershipRevision == ownSeatRevision &&
            ownershipSent == owned && ownershipSentAi == ownsAi) return;
        var announced = ReferenceEquals(ownershipNatives, natives) && ownershipPull == pull && ownershipSent;
        ownershipPull = pull;
        ownershipRevision = ownSeatRevision;
        natives.LocalOwnsCombat = owned;
        // A temporarily unavailable LAN seat still owns its original HP leases and cooldowns.
        // Detach on replacement or teardown, not during a transient loss of readiness.
        if (!owned && !(IsLan && localSeatReserved && peerRunStarted)) DetachPeerCombat(natives);
        if (currentRoomRun is IRoomCombatScenario) DebugBotControl.Enabled = ownsAi;
        ownershipNatives = natives;
        ownershipSent = owned;
        ownershipSentAi = ownsAi;
        if ((owned || announced || IsLan && localSeatReserved) && peerRunStarted && Session.PullId != Guid.Empty)
            _ = Send(new PeerCombatOwnershipMessage(MyPeerId, Session.PullId, owned, ownsAi) { SeatRevision = ownSeatRevision });
    }

    private void DetachPeerCombat(PeerNatives natives)
    {
        if (natives.Combat is { } transport)
        {
            replay?.RetireRoomVitals();
            if (transport.ForwardRoomResurrection == ReportRoomResurrection) transport.ForwardRoomResurrection = null;
            if (transport.ForwardRoomVital == ReportRoomVital) transport.ForwardRoomVital = null;
            if (transport.ForwardRoomDeathExpiry == ReportRoomDeathExpiry) transport.ForwardRoomDeathExpiry = null;
            if (transport.ForwardRoomPetAction == ReportPeerPetAction) transport.ForwardRoomPetAction = null;
        }
        natives.Combat = null;
    }

    internal void ReportPeerOwnedAction(PlayerAction action, SimCharacter? recipient = null)
    {
        if (IsHost || replay is not { } r || !IsJobButton(action.ActionId) || action.SourceSequence == 0) return;
        if (!peerRunStarted)
        {
            ReportOpeningAction(action);
            return;
        }
        // The confirmed application carries the original life and execution for these effects.
        if (action.Step == PlayerActionStep.Resolved && (IsRoomRaise(action.ActionId) || IsRoomVital(action.ActionId))) return;
        var utility = action.ActionId is 7538 or 7551 or 3561 or 7568 or 7385;
        var id = utility && recipient != null ? recipient.GameObjectId.Id : action.TargetId;
        var target = r.HostActorOfObject(id);
        var actor = utility ? r.MirrorOfHost(target) : null;
        var interrupt = action.ActionId is 7538 or 7551;
        _ = Send(new ActedMessage(MyPeerId, action.Step, action.ActionType, action.ActionId, target, action.CastSeconds, Session.PullId, action.SourceSequence,
            action.GroundPosition?.X, action.GroundPosition?.Y, action.GroundPosition?.Z)
            {
                OwnerSettled = true, OwnerLife = IsLan || utility ? Plugin.Game.Player?.LifeRevision : null,
                UtilityTargetLife = actor is ISimPartyMember ? actor.LifeRevision : null,
                UtilitySpawn = interrupt ? r.GenerationOf(target) : 0,
                UtilityCast = interrupt && actor is SimEnemy enemy ? enemy.Casting.HostCastRevision : 0
            });
    }

    private readonly Queue<(Guid Owner, Guid Pull, long Life, ushort Input)> utilityReleases = new();

    private void ApplyPeerUtility(ActedMessage acted, SimCharacter member, SimCharacter? target)
    {
        if (acted.Pull == Guid.Empty || acted.Pull != Session.PullId || acted.OwnerLife != member.LifeRevision ||
            Plugin.Game.Paused || !OwnerCombat(acted.PeerId)) return;
        var key = (acted.PeerId, acted.Pull, member.LifeRevision, acted.Input);
        if (utilityReleases.Contains(key)) return;
        utilityReleases.Enqueue(key);
        if (utilityReleases.Count > 512) utilityReleases.Dequeue();
        if (acted.ActionId is 7538 or 7551)
        {
            if (target is not SimEnemy enemy || !CurrentEnemySpawn(acted.Target, acted.UtilitySpawn) ||
                acted.UtilityCast <= 0 || enemy.Casting.Revision != acted.UtilityCast) return;
        }
        else if (acted.ActionId == 7385) target = member;
        else if (target is not ISimPartyMember || target.LifeRevision != acted.UtilityTargetLife) return;
        CombatReleasedUtility.Apply(Plugin.Game.World, member, target, acted.ActionId, remote: true);
    }
    internal Func<SimPartyNpc, ActedMessage, SimCharacter?, bool>? AssistedDragonsongInput { get; set; }
    internal Core.Combat.CombatJobModelBridge? RemoteJobModel(SimNetworkPuppet seat) =>
        !IsHost || RemoteCombatSeat(seat) ? null :
        Plugin.Game.ActiveScenario is RoomDragonsongCombatRun ? (roomCombat ??= new(Plugin.Game)).Model(seat) :
        Plugin.Game.PartyCombat?.Model(seat);
    private const float ActionAnimationLock = 0.6f;
    private const uint NoTargetId = 0xE0000000;

    internal bool PeerJobActive => !IsHost && running && peerRunStarted && Session.Started && Session.PullId != Guid.Empty &&
        MyClaimedRole != null && replay != null && currentRoomRun is IRoomCombatScenario &&
        Plugin.Game is { Mode: SessionMode.Peer, ActiveScenario: IRoomCombatScenario, Player.Proxy.Level: 80 or 90 or 100 };

    internal static bool IsJobButton(uint action) => action != 3 && !AutoAttackHandler.IsAutoAttack(action) &&
        !LimitBreakHandler.IsLimitBreak(action);

    private void OnActed(PlayerAction action)
    {
        if (!running || action.ActionType != ActionType.Action || MyClaimedRole is not { } seat) return;
        if (IsHost)
        {
            // A ground LB already has a native release with its real targets.
            if (action.Step == PlayerActionStep.Resolved && LimitBreakHandler.IsCasterDamage(action.ActionId) &&
                Plugin.Game.World.Party.LimitBreakEncounter != null) return;
            // The host's manual model emits its own accepted release. Do not predict success before admission.
            if (action.Step == PlayerActionStep.Resolved && action.SourceSequence != 0 && IsJobButton(action.ActionId) &&
                Plugin.Game.ActiveScenario is IRoomCombatScenario) return;
            if (hostScenarioStarted || IsLan && OnRoomStage && action.Step != PlayerActionStep.Resolved &&
                action.SourceSequence != 0 && IsJobButton(action.ActionId))
                ShowAction(seat, action.Step, action.ActionId, ObjectIdOf(action.TargetId), action.CastSeconds, ground: action.GroundPosition);
        }
        else if (!peerRunStarted)
        {
            // During preparation UserActions already sent this input to the
            // seated job. Its successful completion is the only release.
            if (action.Step != PlayerActionStep.Resolved) ReportOpeningAction(action);
        }
        else if (replay is { } r && (!DelegatedSeat(MyPeerId) ||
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
                action.GroundPosition?.X, action.GroundPosition?.Y, action.GroundPosition?.Z)
                { OwnerSettled = ownerSettled, OwnerLife = IsLan ? Plugin.Game.Player?.LifeRevision : null });
        }
    }

    // Sequences are local to a peer. Keep deferred input out of the wire format and
    // replay only through normal seat admission, so nothing is shown or spent twice.
    private sealed class PeerButtons(Guid owner, Guid pull)
    {
        internal readonly Guid Owner = owner;
        internal readonly Guid Pull = pull;
        internal readonly ManualActionQueue Queue = new();
        internal (PeerCast Cast, ActionActorSnapshot Source, long GaugeRevision)? GroundLimitBreak;
        internal (ActedMessage Message, ManualActionQueue.Retry Retry, PlayerAction? Release)? Dispatch;
    }
    private readonly Dictionary<SimCharacter, PeerButtons> peerButtons = [];

    internal static PlayerAction PeerButton(ActedMessage message) => new(message.Step, message.ActionType, message.ActionId,
        message.Target, message.CastSeconds, message.Input, message.Ground);

    internal ManualActionQueue.Retry? PeerRetry(SimCharacter source, ActedMessage message)
    {
        var dispatch = peerButtons.GetValueOrDefault(source)?.Dispatch;
        return dispatch is { } d && ReferenceEquals(d.Message, message) ? d.Retry : null;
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
        if (Session.RoleOf(acted.PeerId) is not { } seat || !running || !hostScenarioStarted && acted.Preparation == null) return;
        if (!Enum.IsDefined(acted.Step) || !acted.HasValidGround || acted.ActionType != ActionType.Action ||
            !SimAssets.AllowAction(acted.ActionId, "a player's action")) return;
        if (acted.Preparation is { } cue)
        {
            ShowOpeningAction(seat, acted, cue);
            return;
        }
        var target = PacketActor.IsSeat(acted.Target, out var role) ? Plugin.Game.World.Party.Get(role) :
            Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.EntityId == acted.Target);
        var member = Plugin.Game.World.Party.Get(seat);
        if (acted.OwnerLife is { } life && (acted.Pull != Session.PullId || member?.LifeRevision != life)) return;
        if (acted.Vital != null || acted.OwnerSettled && acted.Step == PlayerActionStep.Resolved && IsRoomVital(acted.ActionId))
        {
            ApplyRoomVital(acted, seat, member, target);
            return;
        }
        if (acted.Resurrection != null || acted.OwnerSettled && acted.Step == PlayerActionStep.Resolved && IsRoomRaise(acted.ActionId))
        {
            ApplyRoomResurrection(acted, seat, member, target);
            return;
        }
        if (!acted.OwnerSettled && OwnerCombat(acted.PeerId) &&
            (IsJobButton(acted.ActionId) || AutoAttackHandler.IsAutoAttack(acted.ActionId))) return;
        if (acted.OwnerSettled && !(
            (member is SimNetworkPuppet && (!DelegatedSeat(acted.PeerId) || OwnerCombat(acted.PeerId))) ||
            (member is SimPartyNpc && OwnerCombat(acted.PeerId)))) return;
        // Sprint, limit breaks and auto swings bypass the job model. Reject them before dispatch too.
        if (member is { Dead: true } or { ResurrectionActionLocked: true })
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
            else if (Plugin.Game.ActiveScenario is Scenarios.Umad.UmadRun umad) umad.OnMemberAction(bot, input);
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
            else if (Plugin.Game.ActiveScenario is Scenarios.Umad.UmadRun umad)
                umad.OnMemberAction(puppet, synthetic);
            else
            {
                Plugin.Game.ActiveScenario?.OnPlayerAction(synthetic);
                Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game.World)?.OnMemberAction(puppet, synthetic, Plugin.Game.World);
            }
        }
        else return;
        // A peer-owned release skips the host's job model. Delegated inputs already
        // transferred threat in ReleaseManual and must not be applied again here.
        if (acted is { OwnerSettled: true, Step: PlayerActionStep.Resolved, ActionId: 7537 } && target != null)
            Plugin.Game.World.SimEvents.Threat.Shirk(Plugin.Game.World, member, target, acted.Input);
        if (acted is { OwnerSettled: true, Step: PlayerActionStep.Resolved, ActionId: 7538 or 7551 or 3561 or 7568 or 7385, Input: > 0 })
            ApplyPeerUtility(acted, member, target);
        if (LimitBreakHandler.IsCasterDamage(acted.ActionId))
        {
            if (Plugin.Game.World.Party.LimitBreakEncounter != null)
            {
                PeerGroundLimitBreak(member, seat, acted);
                return;
            }
            // A cast still in flight when the meteor window closed cannot fall
            // through to the generic LB against the returning boss.
            if (peerButtons.GetValueOrDefault(member)?.GroundLimitBreak?.Cast.Matches(acted) == true) return;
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

    // The host keeps the accepted global point and confirms one release through
    // the encounter's own area, gauge and delayed damage handler.
    private void PeerGroundLimitBreak(SimCharacter member, PartyRole seat, ActedMessage acted)
    {
        var world = Plugin.Game.World;
        var party = world.Party;
        if (acted.Input == 0 || acted.Pull != Session.PullId || acted.Pull == Guid.Empty) return;
        var buttons = peerButtons.GetValueOrDefault(member);
        if (acted.Step == PlayerActionStep.CastStarted)
        {
            if (acted.Ground == null || !LimitBreakHandler.CanUse(party, member, acted.ActionId) ||
                Natives.Data.Action(acted.ActionId) is not { CastSeconds: > 0 } row ||
                ActionActorSnapshot.Capture(member) is not { } source) return;
            if (buttons == null || buttons.Owner != acted.PeerId || buttons.Pull != acted.Pull)
                peerButtons[member] = buttons = new(acted.PeerId, acted.Pull);
            buttons.GroundLimitBreak = (PeerCast.Start(world, acted, row.CastSeconds), source, party.LimitBreak.CastRevision);
            ShowAction(seat, acted.Step, acted.ActionId, null, row.CastSeconds, acted.Ground);
            return;
        }
        if (buttons?.GroundLimitBreak is not { } pending || !pending.Cast.Matches(acted)) return;
        buttons.GroundLimitBreak = null;
        if (!pending.Cast.IsCurrent(world) || !pending.Source.IsCurrent ||
            pending.GaugeRevision != party.LimitBreak.CastRevision) return;
        if (acted.Step == PlayerActionStep.Interrupted)
            ShowAction(seat, acted.Step, acted.ActionId, null, 0);
        else
            party.ReleasePeerGroundLimitBreak(member, PeerButton(pending.Cast.Request) with { Step = PlayerActionStep.Resolved });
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

    private Guid peerResultPull;
    private readonly HashSet<(Guid Owner, Guid Execution, uint Target)> peerResultApplied = [];

    // Peer: this client's local job model applied the result to its own actors. The host only
    // applies the reported delta to its shared actor; it never runs the seat's model.
    internal void ReportPeerLocalCombatResult(ushort input, CombatResolutionResult result)
    {
        if (IsHost || !CanReportSeatChanges || Session.PullId == Guid.Empty || replay is not { } r ||
            MyClaimedRole is not { } role || Session.RoleOf(MyPeerId) != role) return;
        if (result.State != "applied" || result.ActionId == 0 ||
            result.AppliedDelta == 0 && result.NominalAmount == 0 && result.FormulaRevision != CombatAbsoluteHealingRules.Profile) return;
        var player = Plugin.Game.World.Party.Player;
        if (player == null || result.SourceEntityId != player.EntityId) return;
        var isAuto = AutoAttackHandler.IsAutoAttack(result.ActionId) ||
            result.CalculationSteps?.TryGetValue("autoAttack", out var autoAttack) == true && autoAttack == 1;
        if (!peerRunStarted && (isAuto || result.HealthAfter <= result.HealthBefore || result.AppliedDelta == 0)) return;
        if (!PeerOwnsLocalCombat) return;
        var target = Plugin.Game.World.Party.AllMembers().Concat(Plugin.Game.World.Children.OfType<SimCharacter>())
            .FirstOrDefault(actor => actor.EntityId == result.TargetEntityId);
        if (target == null)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: result action={result.ActionId} target=0x{result.TargetEntityId:X} is not in this client's world -- not reported.");
            return;
        }
        var targetActor = r.HostActorOfObject(target.GameObjectId.Id);
        if (!peerRunStarted && !PacketActor.IsSeat(targetActor, out _)) return;
        if (targetActor == PacketActor.None)
        {
            DiagnosticLog.Warn($"[Multiplayer] Peer: result action={result.ActionId} target=0x{result.TargetEntityId:X} has no host actor identity -- not reported.");
            return;
        }
        var critical = result.CalculationSteps?.TryGetValue("critical", out var c) == true && c == 1;
        var direct = result.CalculationSteps?.TryGetValue("direct", out var d) == true && d == 1;
        var encounter = Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game.World);
        // A fully overhealed Walking Dead recipient still gets the confirmed
        // nominal credit. A zero-delta damage marker can never supply it.
        var recovery = target.Proxy?.ClassJob == 32 && peerNatives?.Combat is { } transport &&
            transport.TryBind(target, out var recipient) ? transport.RoomHealing(result.ExecutionId, recipient!) : null;
        if (result.AppliedDelta == 0 && recovery == null) return;
        var entry = new PeerCombatResultEntry(result.ExecutionId, targetActor, result.NominalAmount, result.AppliedDelta,
            result.HealthBefore, result.HealthAfter, result.ShieldAbsorbed, result.ShieldRemaining,
            recovery != null || result.HealthAfter > result.HealthBefore, critical, direct, isAuto)
            { SourceLife = player.LifeRevision, TargetLife = target.LifeRevision,
                TargetSpawn = target is SimEnemy ? r.GenerationOf(targetActor) : 0,
                FullRestoreMaximum = recovery?.FullRestoreMaximum ?? 0,
                EncounterGeneration = target is not SimEnemy ? null :
                    currentRoomRun is IRoomScaledEncounter or RoomTrainingScenario or Scenarios.Umad.UmadRun
                        ? roomEncounter is { } active && active.Pull == Session.PullId ? active.Generation : null
                        : EdenPlan?.Generation ?? encounter?.PhaseGeneration,
                EyeGrant = target is SimEnemy enemy ? encounter?.RoomEyeGrant(enemy) : null,
                RescueRecovery = target is SimEnemy { SpawnConfig.IsHostile: false } &&
                    ReferenceEquals(target, encounter?.RescueRecipient?.Actor) ? encounter.RoomRescue()?.Recovery : null,
                PartyAction = result.ConfirmedAction is { } confirmed ? DescribePartyAction(confirmed) : null };
        _ = Send(new PeerCombatResultMessage(MyPeerId, Session.PullId, input, result.ActionId, [entry])
            { PreparationRevision = peerRunStarted ? 0 : ++preparationRevision });
        if (isAuto)
            _ = Send(new ActedMessage(MyPeerId, PlayerActionStep.Resolved, ActionType.Action, result.ActionId, targetActor,
                0f, Session.PullId, 0) { OwnerSettled = true, OwnerLife = IsLan ? player.LifeRevision : null });
    }

    // A native enemy slot may be reused inside the same encounter phase. An
    // ordered retry from the old occupant cannot bind to that slot's next life.
    private bool CurrentEnemySpawn(uint actor, long generation) =>
        !IsLan || generation > 0 && recorder?.EnemyGeneration(actor) == generation;

    private bool CurrentEnemyResult(SimCharacter actor, SimEnemy enemy, uint action, PeerCombatResultEntry entry)
    {
        if (!CurrentEnemySpawn(entry.Target, entry.TargetSpawn)) return false;
        var world = Plugin.Game.World;
        if (currentRoomRun is IRoomScaledEncounter or RoomTrainingScenario)
        {
            if (entry.Healing || entry.EncounterGeneration != world.DamageContext.Generation ||
                !CombatAttackTarget.Available(enemy)) return false;
            return currentRoomRun is IRoomScaledEncounter encounter
                ? encounter.QuoteDamage(actor, enemy).State == CombatDamageAdmissionState.Allowed
                : currentRoomRun is Scenarios.Training.TrainingScenario training && training.OwnsDummy(enemy);
        }
        if (currentRoomRun is ICombatEncounter100 eden)
            return !entry.Healing && entry.EncounterGeneration == world.DamageContext.Generation &&
                eden.CanApplyPartyDamage(world, actor, enemy, action, world.DamageContext);
        if (currentRoomRun is not RoomDragonsongCombatRun || Scenarios.Dragonsong.DragonsongFight.Of(world) is not { } fight)
            return false;
        if (entry.Healing)
            return entry.EncounterGeneration == fight.PhaseGeneration && fight.RescueRecipient is { IsCurrent: true } ally &&
                ReferenceEquals(ally.Actor, enemy) && fight.RoomRescue() is { } rescue && entry.RescueRecovery == rescue.Recovery;
        return fight.AcceptRoomDamage(world, actor, enemy, action, entry.EncounterGeneration, entry.EyeGrant);
    }

    private static bool ValidPeerDelta(PeerCombatResultEntry entry)
    {
        if (entry.HealthBefore == 0 || entry.AppliedDelta > entry.Amount) return false;
        if (entry.AppliedDelta == 0 && (!entry.Healing || entry.Amount == 0 && entry.FullRestoreMaximum == 0))
            return false;
        var change = (long)entry.HealthAfter - entry.HealthBefore;
        return change == (entry.Healing ? entry.AppliedDelta : -(long)entry.AppliedDelta);
    }

    // Validate the shared encounter window before consuming the receipt. The
    // job, cooldowns and numerical work remain on the originating client.
    private void ApplyPeerCombatResult(PeerCombatResultMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            message.Results is not { Count: > 0 } || Session.RoleOf(message.PeerId) is not { } seat ||
            IsRoomVital(message.ActionId) || IsRoomRaise(message.ActionId)) return;
        if (message.PreparationRevision != 0)
        {
            // Preparation cannot feed damage, raise, threat or encounter recovery.
            // A heal observed before the pull may not heal a later combat hit.
            if (hostScenarioStarted || !CurrentOpeningOwner(message.PeerId, seat) || !IsJobButton(message.ActionId) ||
                message.Results is not [{ Healing: true, Automatic: false, AppliedDelta: > 0, TargetSpawn: 0,
                    EncounterGeneration: null, PartyAction: null, EyeGrant: null, RescueRecovery: null } heal] ||
                !PacketActor.IsSeat(heal.Target, out var recipient) || !ValidPeerDelta(heal) ||
                !CurrentLanReporter(seat, message.Pull, heal.SourceLife) ||
                !CurrentLanReporter(recipient, message.Pull, heal.TargetLife) ||
                !AdmitPreparation(message.PeerId, message.PreparationRevision)) return;
        }
        else if (!hostScenarioStarted) return;
        if (!IsJobButton(message.ActionId) && !AutoAttackHandler.IsAutoAttack(message.ActionId)) return;
        if (Plugin.Game.World.Party.Get(seat) is not SimCharacter actor || !actor.IsAlive() ||
            actor is not (SimNetworkPuppet or SimPartyNpc)) return;
        if (!OwnerCombat(message.PeerId)) return;
        if (actor is SimPartyNpc bot && OwnerCombat(message.PeerId) && bot.AiEnabled) bot.AiEnabled = false;
        foreach (var entry in NetGuard.Cap(message.Results, 64))
        {
            if (entry == null || entry.ExecutionId == Guid.Empty || entry.SourceLife != actor.LifeRevision ||
                !ValidPeerDelta(entry)) continue;
            SimCharacter? target;
            if (PacketActor.IsSeat(entry.Target, out var targetRole)) target = Plugin.Game.World.Party.Get(targetRole);
            else target = Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.EntityId == entry.Target);
            if (target == null || !target.IsActive)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {Session.NameOf(message.PeerId)} result action={message.ActionId} target=0x{entry.Target:X} has no shared actor -- dropped.");
                continue;
            }
            if (entry.TargetLife != target.LifeRevision || !target.IsAlive() ||
                target is ISimPartyMember && !entry.Healing ||
                entry.FullRestoreMaximum != 0 && (!entry.Healing || entry.FullRestoreMaximum != entry.HealthAfter ||
                    actor.Proxy is not { } caster || CombatJobCatalog.Find(caster.ClassJob) is not { } job ||
                    CombatAbsoluteHealingRules.Embedded.Find(job.Key, message.ActionId, caster.Level) == null) ||
                target is SimEnemy enemy && !CurrentEnemyResult(actor, enemy, message.ActionId, entry) ||
                !PeerResultApplied(message.Pull, message.PeerId, entry.ExecutionId, entry.Target)) continue;
            if (entry.Healing)
            {
                var before = target.Health;
                if (entry.AppliedDelta > 0) target.ApplyHealing(entry.AppliedDelta);
                if (!hostScenarioStarted) continue;
                // This path applies the peer's result without calling the host's local heal
                // transport. Count only the shared actor's gain after clamping and deduplication.
                if (target is ISimPartyMember patient && target.Health > before)
                    Plugin.Game.World.SimEvents.Meter.Act.Heal((int)seat, actor.Proxy?.ClassJob ?? 0,
                        (int)patient.Role, message.ActionId, target.Health - before, Plugin.Game.World.Events.Elapsed);
                RecordRoomRecovery(target, seat, entry.ExecutionId, message.ActionId, before, target.Health,
                    entry.Amount, entry.FullRestoreMaximum);
            }
            else
            {
                target.ApplyDamage(entry.AppliedDelta, message.ActionId, "Owner-settled peer result", source: actor, executionId: entry.ExecutionId);
                if (entry.PartyAction is { } action && action.Caster == seat && action.Receipt == entry.ExecutionId &&
                    action.Action == message.ActionId && !entry.Automatic && target is SimEnemy)
                    AcceptRoomPartyAction(action);
            }
        }
    }

    // Host: the seat owner's local model is alive and owns this seat. Retire the host bot AI/auto
    // control for that seat; manual and owner-settled paths otherwise remain unchanged.
    private void ApplyPeerCombatOwnership(PeerCombatOwnershipMessage message)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            Session.RoleOf(message.PeerId) is not { } role) return;
        if (message.SeatRevision != seatRevisions.GetValueOrDefault(message.PeerId)) return;
        // A late acknowledgement cannot claim an already constructed fallback
        // model. The verified hello reserved the owner before party creation.
        if (!OwnerCombat(message.PeerId)) return;
        if (!message.OwnsJob)
        {
            if (IsLan && !message.OwnsAi && waitingForCombat.TryAdd(message.PeerId, NowMs)) RefreshLanState();
            return;
        }
        if (message.OwnsAi != DelegatedSeat(message.PeerId)) return;
        if (Plugin.Game.World.Party.Get(role) is not { } member) return;
        if (IsLan && hostScenarioStarted) finishedPreparation.Add(message.PeerId);
        if (IsLan && waitingForCombat.Remove(message.PeerId)) RefreshLanState();
        if (peerButtons.Remove(member, out var pending)) pending.Queue.Clear();
        manualTargets.Remove(role);
        if (member is SimPartyNpc owned)
            ApplySeatControl(owned, message.PeerId);
        else if (member is SimNetworkPuppet puppet)
        {
            roomCombat?.SetAutoTarget(puppet, 0);
            Plugin.Game.PartyCombat?.SetPeerAutoTarget(puppet, 0);
        }
    }

    private bool PeerResultApplied(Guid pull, Guid owner, Guid execution, uint target)
    {
        if (peerResultPull != pull)
        {
            peerResultPull = pull;
            peerResultApplied.Clear();
        }
        return peerResultApplied.Add((owner, execution, target));
    }

    internal bool UsesDedicatedStatusTransport(ushort status) =>
        peerNatives?.Combat?.RoomShieldStatus(status) == true || IsVitalStatus(status) || IsResurrectionStatus(status);

    // A true result means the change entered the ordered stream. Its sender
    // retains the last published value while a seat or spawn is still loading.
    internal bool ReportPeerLocalCombatStatus(SimCharacter actor, SimStatus status, ushort stacks, bool hidden, bool active)
    {
        if (IsHost || stream == null || !CanReportSeatChanges || Session.PullId == Guid.Empty || replay is not { } r ||
            MyClaimedRole is not { } role || Session.RoleOf(MyPeerId) != role ||
            UsesDedicatedStatusTransport(status.StatusId) || !actor.IsActive || status.RoomObservation ||
            Plugin.Game.Player is not { Dead: false } player || player.Role != role) return false;
        var targetActor = r.HostActorOfObject(actor.GameObjectId.Id);
        if (targetActor == PacketActor.None || !peerRunStarted && !PacketActor.IsSeat(targetActor, out _) ||
            !ReferenceEquals(r.MirrorOfHost(targetActor), actor)) return false;
        var spawn = actor is SimEnemy ? r.GenerationOf(targetActor) : 0;
        if (IsLan && actor is SimEnemy && spawn <= 0) return false;
        var sourceActor = r.HostActorOfObject(status.SourceObject.Id);
        if (sourceActor != PacketActor.Seat(role)) return false;
        _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId,
        [
            new PeerStatusResultEntry(targetActor, sourceActor, status.StatusId, stacks,
                active ? Math.Max(0f, status.RemainingTime) : 0f, hidden, active)
                { SourceLife = player.LifeRevision, TargetLife = actor.LifeRevision, ProtectionLease = status.ProtectionLease,
                    TargetSpawn = spawn }
        ]) { PreparationRevision = peerRunStarted ? 0 : ++preparationRevision });
        return true;
    }

    // Host: apply an owner-settled status result to the same shared actor identity.
    private void ApplyPeerStatusResult(PeerStatusResultMessage message, OwnedWorldCombatTransport transport)
    {
        if (!running || message.Pull == Guid.Empty || message.Pull != Session.PullId ||
            message.Changes is not { Count: > 0 } || Session.RoleOf(message.PeerId) is not { } seat ||
            Plugin.Game.World.Party.Get(seat) is not SimCharacter actor || !actor.IsAlive() ||
            !OwnerCombat(message.PeerId)) return;
        foreach (var change in NetGuard.Cap(message.Changes, 128))
        {
            if (change == null || change.StatusId == 0 || change.SourceLife != actor.LifeRevision ||
                !float.IsFinite(change.RemainingTime) || change.RemainingTime is < 0 or > 86400 ||
                transport.RoomShieldStatus(change.StatusId) || IsVitalStatus(change.StatusId) ||
                IsResurrectionStatus(change.StatusId)) continue;
            var target = HostActor(change.Target);
            if (target == null || !target.IsActive)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {Session.NameOf(message.PeerId)} status {change.StatusId} target=0x{change.Target:X} has no shared actor -- dropped.");
                continue;
            }
            if (!ReferenceEquals(HostActor(change.Source), actor) || change.TargetLife != target.LifeRevision ||
                target is SimEnemy && !CurrentEnemySpawn(change.Target, change.TargetSpawn) ||
                change.Active && !target.IsAlive()) continue;
            if (change.StatusId is 1209 or 160)
            {
                if (ReferenceEquals(actor, target)) ApplyRoomResistance(actor, change, transport);
                continue;
            }
            if (CombatDeathProtectionRule.ByStatus.TryGetValue(change.StatusId, out var protection))
            {
                if (ReferenceEquals(actor, target)) ApplyRoomProtection(actor, change, protection);
                continue;
            }
            if (change.Active)
            {
                if (HealingStatusRules.Received.Contains(change.StatusId) && (change.Hidden || change.RemainingTime <= 0 ||
                    actor.Proxy is not { } source || !HealingStatusRules.AllowsRoomGrant(source.ClassJob, transport.JobSync,
                        change.StatusId, change.Stacks, change.RemainingTime, ReferenceEquals(actor, target)))) continue;
                if (target.GrantFrom(change.StatusId, change.RemainingTime, change.Stacks, actor.GameObjectId, change.Hidden) is { } grant)
                    grant.RoomProviderLife = actor.LifeRevision;
            }
            else
                target.RemoveStatus(change.StatusId, actor.GameObjectId);
        }
    }

    // The guest owns the job timer. Only the host resolves resistible encounter pushes.
    private void ApplyRoomResistance(SimCharacter actor, PeerStatusResultEntry change, OwnedWorldCombatTransport transport)
    {
        var level = transport.JobSync.SynchronizedLevel();
        if (actor.Proxy is not { } proxy || CombatJobCatalog.Find(proxy.ClassJob) is not { } job ||
            CombatRoleResistance.For(job.Key, level)?.StatusId != change.StatusId) return;
        var prior = actor.FindStatus(change.StatusId, actor.GameObjectId);
        if (!change.Active)
        {
            if (prior?.RoomProviderLife == actor.LifeRevision) prior.Despawn();
            return;
        }
        // A duplicate report cannot renew the original window or claim a different status.
        if (prior != null || change.Hidden || change.Stacks != 1 ||
            change.RemainingTime is <= 0 or > (float)CombatRoleResistance.Duration) return;
        var status = actor.GrantFrom(change.StatusId, change.RemainingTime, 1, actor.GameObjectId);
        if (status == null) return;
        var life = actor.LifeRevision;
        var revision = status.Revision;
        var clock = Plugin.Game.World.Events;
        var expires = clock.Elapsed + change.RemainingTime;
        status.RoomProviderLife = life;
        actor.RegisterKnockbackImmunity(status, () => clock.Elapsed < expires && actor.IsAlive() && actor.LifeRevision == life &&
            status.RoomProviderLife == life && status.Revision == revision && status.IsActive && status.RemainingTime > 0 &&
            ReferenceEquals(actor.FindStatus(status.StatusId, actor.GameObjectId), status));
        status.Ended += ended => actor.UnregisterKnockbackImmunity(ended);
    }

    private static SimCharacter? HostActor(uint actor)
    {
        if (PacketActor.IsSeat(actor, out var role)) return Plugin.Game.World.Party.Get(role);
        return Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.EntityId == actor);
    }
}
