using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // The ordered owner stream can still carry the last pre-pull release after
    // the host has started. A later readiness loss must never reopen that window.
    private long preparationRevision;
    private readonly Dictionary<Guid, long> lastPreparation = [];
    private readonly HashSet<Guid> finishedPreparation = [];

    private bool CanReportPreparation => IsLan && !peerRunStarted && PeerInRun && !waitingForLanScene &&
        Session.PullId != Guid.Empty && PeerOwnsLocalCombat && replay != null &&
        peerNatives?.Combat is { Ready: true } && Plugin.Game.Opening is { PlayerModelReady: true } opening &&
        ReferenceEquals(opening.Parameters, peerRunParams) && Plugin.Game.Player is { Proxy.Exists: true } player &&
        player.Role == MyClaimedRole && player.IsAlive();

    internal bool CanReportSeatChanges => peerRunStarted || CanReportPreparation;

    private bool CurrentOpeningOwner(Guid peer, PartyRole role)
        => IsLan && running && OwnerCombat(peer) && Session.RoleOf(peer) == role &&
            pendingEntered?.Contains(peer) != true &&
            (hostScenarioStarted ? waitingForCombat.ContainsKey(peer) && !finishedPreparation.Contains(peer) :
                Plugin.Game.Opening is { } stage && ReferenceEquals(stage.Parameters, hostRunParams)) &&
            Plugin.Game.World.Party.Get(role) is { Proxy.Exists: true } source && source.IsAlive() &&
            recorder?.ActorOf(source.EntityId) == PacketActor.Seat(role);

    private bool AdmitPreparation(Guid peer, long revision)
    {
        if (revision <= lastPreparation.GetValueOrDefault(peer)) return false;
        lastPreparation[peer] = revision;
        return true;
    }

    private static bool PreparationAction(uint id, bool self, bool ground)
    {
        if (!IsJobButton(id) || IsRoomRaise(id) || IsRoomVital(id) ||
            Natives.Data.Action(id) is not { IsPvP: false } row) return false;
        return ground ? row.TargetArea && self :
            self ? row.CanTargetSelf : row.CanTargetParty;
    }

    private static bool OpeningActionTarget(SimCharacter source, SimCharacter recipient, uint id,
        PlayerActionStep step, bool ground)
    {
        if (source.ResurrectionActionLocked || recipient.Proxy is not { Exists: true }) return false;
        if (!IsRoomRaise(id))
            return recipient.IsAlive() && PreparationAction(id, ReferenceEquals(source, recipient), ground);
        // The visual cast can start or stop on a corpse. Only the typed
        // application below can complete it and open the raise prompt.
        return !ground && step is PlayerActionStep.CastStarted or PlayerActionStep.Interrupted &&
            recipient.Dead && source.Proxy is { Exists: true } proxy &&
            CombatJobCatalog.Find(proxy.ClassJob) is { } job &&
            CombatResurrectionRules.Embedded.Find(job.Key, id, proxy.Level) != null;
    }

    private static bool OpeningAttack(uint action) => IsJobButton(action) &&
        Natives.Data.Action(action) is { IsPvP: false, CanTargetHostile: true };

    // An accepted hostile input can start the encounter before a damage owner exists.
    // This cue asks for a pull only. It never replays the button or applies a hit.
    internal void ReportOpeningAttack(uint action, ulong targetId, ushort input)
    {
        if (IsHost || !CanReportPreparation || input == 0 || !OpeningAttack(action) ||
            Plugin.Game.Player is not { } source || replay is not { } mirror) return;
        var target = mirror.HostActorOfObject(targetId);
        if (!PacketActor.IsSpawned(target) || mirror.MirrorOfHost(target) is not SimEnemy enemy ||
            !enemy.IsAlive() || !enemy.Targetable) return;
        _ = Send(new ActedMessage(MyPeerId, PlayerActionStep.Resolved, ActionType.Action, action,
            target, 0, Session.PullId, input)
        {
            OwnerSettled = true, UtilitySpawn = mirror.GenerationOf(target),
            Preparation = new(++preparationRevision, source.LifeRevision, enemy.LifeRevision)
        });
    }

    private void ReportOpeningAction(PlayerAction action)
    {
        if (!CanReportPreparation || action.SourceSequence == 0 || action.ActionType != ActionType.Action ||
            Plugin.Game.Player is not { } source || replay is not { } mirror) return;
        var target = mirror.HostActorOfObject(action.TargetId);
        // A self button can be pressed while an enemy is selected. Never
        // transmit the enemy as the recipient of a preparation action.
        if (action.GroundPosition != null || !PacketActor.IsSeat(target, out var role) ||
            Natives.Data.Action(action.ActionId) is { CanTargetSelf: true, CanTargetParty: false })
            role = source.Role;
        if (Plugin.Game.World.Party.Get(role) is not { } recipient ||
            !OpeningActionTarget(source, recipient, action.ActionId, action.Step, action.GroundPosition != null)) return;
        _ = Send(new ActedMessage(MyPeerId, action.Step, action.ActionType, action.ActionId, PacketActor.Seat(role),
            action.CastSeconds, Session.PullId, action.SourceSequence, action.GroundPosition?.X,
            action.GroundPosition?.Y, action.GroundPosition?.Z)
        {
            OwnerSettled = true,
            Preparation = new(++preparationRevision, source.LifeRevision, recipient.LifeRevision)
        });
    }

    private void ShowOpeningAction(PartyRole seat, ActedMessage message, RoomPreparationCue cue)
    {
        if (PacketActor.IsSpawned(message.Target))
        {
            if (!CanBeginCountdown || !CurrentOpeningOwner(message.PeerId, seat) ||
                !CurrentLanReporter(seat, message.Pull, cue.SourceLife) || !message.OwnerSettled ||
                message.Input == 0 || message.Step != PlayerActionStep.Resolved || message.CastSeconds != 0 ||
                message.Ground != null || message.Vital != null || message.Resurrection != null ||
                !OpeningAttack(message.ActionId) || !CurrentEnemySpawn(message.Target, message.UtilitySpawn) ||
                Plugin.Game.World.Party.Get(seat) is not { ActionsLocked: false } ||
                Plugin.Game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == message.Target)
                    is not { IsOpeningTarget: true } enemy || enemy.LifeRevision != cue.TargetLife ||
                !AdmitPreparation(message.PeerId, cue.Revision)) return;
            Plugin.Game.PullOnAttack((ulong)enemy.GameObjectId);
            return;
        }
        // A vital or raise is released by its typed application, never by the
        // ordinary animation message. A raise binds a corpse, not a living seat.
        if (message.Vital != null || message.Resurrection != null)
        {
            if (!CurrentOpeningOwner(message.PeerId, seat) || !message.OwnerSettled ||
                message.Step != PlayerActionStep.Resolved || message.Ground != null || message.CastSeconds != 0 ||
                !CurrentLanReporter(seat, message.Pull, cue.SourceLife) ||
                !PacketActor.IsSeat(message.Target, out var recipient) ||
                Plugin.Game.World.Party.Get(recipient) is not { Proxy.Exists: true } patient ||
                patient.LifeRevision != cue.TargetLife) return;
            var caster = Plugin.Game.World.Party.Get(seat);
            if (message.Vital is { } vital && message.Resurrection == null && IsRoomVital(message.ActionId) &&
                vital.CasterLife == cue.SourceLife && vital.TargetLife == cue.TargetLife && patient.IsAlive() &&
                AdmitPreparation(message.PeerId, cue.Revision))
                ApplyRoomVital(message, seat, caster, patient);
            else if (message.Resurrection is { } raise && message.Vital == null && IsRoomRaise(message.ActionId) &&
                raise.CasterLife == cue.SourceLife && raise.Death == cue.TargetLife && patient.Dead &&
                AdmitPreparation(message.PeerId, cue.Revision))
                ApplyRoomResurrection(message, seat, caster, patient);
            return;
        }
        if (!CurrentOpeningOwner(message.PeerId, seat) || !message.OwnerSettled || message.Input == 0 ||
            !PacketActor.IsSeat(message.Target, out var target) ||
            !CurrentLanReporter(seat, message.Pull, cue.SourceLife) ||
            Plugin.Game.World.Party.Get(seat) is not { } source ||
            Plugin.Game.World.Party.Get(target) is not { } receiver || receiver.LifeRevision != cue.TargetLife ||
            !OpeningActionTarget(source, receiver, message.ActionId, message.Step, message.Ground != null) ||
            !float.IsFinite(message.CastSeconds) || message.CastSeconds is < 0 or > NetGuard.MaxPlayerCastSeconds ||
            message.Step == PlayerActionStep.CastStarted && message.CastSeconds == 0 ||
            !AdmitPreparation(message.PeerId, cue.Revision)) return;
        if (message.Step == PlayerActionStep.Resolved && message.ActionId is 3561 or 7568 or 7385)
            ApplyPeerUtility(message with { OwnerLife = cue.SourceLife, UtilityTargetLife = cue.TargetLife }, source, receiver);
        ShowAction(seat, message.Step, message.ActionId, HostObjectOf(message.Target), message.CastSeconds, message.Ground);
        DiagnosticLog.Debug($"[LAN] Preparation seat={seat} {message.Step} action={message.ActionId} target={target}");
    }

    private bool AdmitOpeningChanges(PeerStatusResultMessage message)
    {
        if (message.Views != null || Session.RoleOf(message.PeerId) is not { } seat ||
            !CurrentOpeningOwner(message.PeerId, seat)) return false;
        // A status, an exact shield grant and a companion have distinct
        // validation paths. A mixed envelope is never partially applied.
        if (message.ShieldChanges != null)
        {
            if (message.Changes.Count != 0 || message.ShieldRevision <= 0 || message.ShieldChanges.Count == 0 ||
                message.ShieldChanges.Any(layer => layer == null || layer.Source != seat || !Enum.IsDefined(layer.Target) ||
                    !CurrentLanReporter(seat, message.Pull, layer.SourceLife) ||
                    !CurrentLanReporter(layer.Target, message.Pull, layer.TargetLife))) return false;
        }
        else if (message.ShieldRevision != 0 || message.Changes.Count == 0 ||
            message.Changes.Any(change => change == null || change.Source != PacketActor.Seat(seat) ||
                !PacketActor.IsSeat(change.Target, out var target) || change.TargetSpawn != 0 ||
                !CurrentLanReporter(seat, message.Pull, change.SourceLife) ||
                !CurrentLanReporter(target, message.Pull, change.TargetLife) ||
                !OpeningProtectionAllowed(change) ||
                IsVitalStatus(change.StatusId) || IsResurrectionStatus(change.StatusId))) return false;
        return AdmitPreparation(message.PeerId, message.PreparationRevision);
    }

    private static bool OpeningProtectionAllowed(PeerStatusResultEntry change)
    {
        if (!CombatDeathProtectionRule.ByStatus.TryGetValue(change.StatusId, out var rule))
            return change.ProtectionLease == null && !change.ProtectionFailed;
        // Only a host-confirmed lethal hit can start the Walking Dead transition.
        return change.Target == change.Source && change.StatusId == rule.LivingStatus &&
            change.ProtectionLease is { } lease && lease != Guid.Empty && !change.ProtectionFailed;
    }
}
