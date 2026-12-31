using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private void OnPeerActed(ActedMessage acted)
    {
        // A cast release may already have arrived while the button was queued.
        // Revalidate that receipt once after the start, including its pull and life.
        if (DispatchPeerStep(acted) is { } earlyRelease)
            DispatchPeerStep(earlyRelease);
    }

    private ActedMessage? DispatchPeerStep(ActedMessage acted)
    {
        if (!running || Session.RoleOf(acted.PeerId) is not { } seat || !hostScenarioStarted && acted.Preparation == null)
            return null;
        if (!Enum.IsDefined(acted.Step) || !acted.HasValidGround || acted.ActionType != ActionType.Action ||
            !SimAssets.AllowAction(acted.ActionId, "a player's action"))
            return null;
        if (acted.Preparation is { } cue)
        {
            ShowOpeningAction(seat, acted, cue);
            return null;
        }

        var world = Plugin.Game.World;
        var member = world.Party.Get(seat);
        if (acted.OwnerLife is { } life && (acted.Pull != Session.PullId || member?.LifeRevision != life))
            return null;
        var target = PacketActor.IsSeat(acted.Target, out var role) ? world.Party.Get(role) :
            world.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.EntityId == acted.Target);
        if (ApplyPeerRecovery(acted, seat, member, target)) return null;
        if (member == null || !AcceptsPeerSource(acted, member) || RouteHeldButton(acted, member)) return null;
        if (!AdmitPeerAction(acted, member, target, seat)) return null;

        NotifyMemberAction(acted, member, target);
        ApplyPeerRelease(acted, member, target);
        if (HandlePeerDamageLimitBreak(acted, member, seat, target as SimEnemy)) return null;

        // The job model publishes its own successful release, including delayed effects.
        if (acted.Step != PlayerActionStep.Resolved || acted.OwnerSettled ||
            Plugin.Game.ActiveScenario is not IRoomCombatScenario || !IsJobButton(acted.ActionId))
            ShowAction(seat, acted.Step, acted.ActionId, HostObjectOf(acted.Target),
                NetGuard.Clamp(acted.CastSeconds, 0f, NetGuard.MaxPlayerCastSeconds), ground: acted.Ground);

        if (acted.Step == PlayerActionStep.Resolved && LimitBreakHandler.IsLimitBreak(acted.ActionId))
            ResolvePeerLimitBreak(acted, member, target);
        if (acted.Step == PlayerActionStep.CastStarted && peerButtons.GetValueOrDefault(member)?.Dispatch is
            { Release: not null } dispatch && ReferenceEquals(dispatch.Message, acted))
            return acted with { Step = PlayerActionStep.Resolved };
        return null;
    }

    private bool ApplyPeerRecovery(ActedMessage acted, PartyRole seat, SimCharacter? member, SimCharacter? target)
    {
        var released = acted.OwnerSettled && acted.Step == PlayerActionStep.Resolved;
        if (acted.Vital != null || released && IsRoomVital(acted.ActionId))
            ApplyRoomVital(acted, seat, member, target);
        else if (acted.Resurrection != null || released && IsRoomRaise(acted.ActionId))
            ApplyRoomResurrection(acted, seat, member, target);
        else
            return false;
        return true;
    }

    private bool AcceptsPeerSource(ActedMessage acted, SimCharacter member)
    {
        var ownsCombat = OwnerCombat(acted.PeerId);
        if (!acted.OwnerSettled)
            return !ownsCombat || !IsJobButton(acted.ActionId) && !AutoAttackHandler.IsAutoAttack(acted.ActionId);
        return member switch
        {
            SimNetworkPuppet => !DelegatedSeat(acted.PeerId) || ownsCombat,
            SimPartyNpc => ownsCombat,
            _ => false
        };
    }

    private bool RouteHeldButton(ActedMessage acted, SimCharacter member)
    {
        // Sprint, limit breaks and auto swings bypass job admission but still respect death.
        if (member.Dead || member.ResurrectionActionLocked)
        {
            if (peerButtons.Remove(member, out var blocked)) blocked.Queue.Clear();
            return true;
        }
        if (!peerButtons.TryGetValue(member, out var buttons) || buttons.Owner != acted.PeerId ||
            buttons.Pull != acted.Pull || !buttons.Queue.Contains(acted.Input)) return false;
        if (acted.Step == PlayerActionStep.Interrupted) buttons.Queue.Cancel(PeerButton(acted));
        else if (acted.Step == PlayerActionStep.Resolved) buttons.Queue.TryCommit(PeerButton(acted));
        return true;
    }

    private bool AdmitPeerAction(ActedMessage acted, SimCharacter member, SimCharacter? target, PartyRole seat)
    {
        var combat = Plugin.Game.ActiveScenario as IRoomCombatScenario;
        if (member is SimPartyNpc bot)
        {
            if (!DelegatedSeat(acted.PeerId) && !UsesLiveSeat(acted.PeerId) || bot.ActionsLocked) return false;
            if (!acted.OwnerSettled && (acted.Input == 0 || AutoAttackHandler.IsAutoAttack(acted.ActionId))) return false;
        }
        else if (member is not SimNetworkPuppet) return false;
        else if (combat == null) return true;

        if (!member.IsAlive() || Plugin.Game.Paused || acted.Pull == Guid.Empty || acted.Pull != Session.PullId) return false;
        if (combat == null || acted.OwnerSettled || !IsJobButton(acted.ActionId)) return true;
        try
        {
            // A delegated button competes with the existing rotation on the very same model.
            var accepted = (member, combat) switch
            {
                (SimPartyNpc npc, RoomDragonsongCombatRun) => AssistedDragonsongInput?.Invoke(npc, acted, target) == true,
                (SimPartyNpc npc, _) => Plugin.Game.PartyCombat?.ActPeer(npc, acted, target) == true,
                (SimNetworkPuppet puppet, RoomDragonsongCombatRun) => (roomCombat ??= new(Plugin.Game)).Act(puppet, acted, target),
                (SimNetworkPuppet puppet, ICombatEncounter100) => Plugin.Game.PartyCombat?.ActPeer(puppet, acted, target) == true,
                _ => false
            };
            if (member is SimPartyNpc assisted)
            {
                DiagnosticLog.Debug($"[RoomCombat] assisted {seat} {acted.Step} action={acted.ActionId} input={acted.Input} accepted={accepted}");
                if (accepted && acted.Step == PlayerActionStep.Resolved)
                    assisted.ManualActionUntil = Plugin.Game.World.Events.Elapsed + ActionAnimationLock;
            }
            return accepted;
        }
        catch (Exception error)
        {
            var kind = member is SimPartyNpc ? "assisted " : "";
            DiagnosticLog.Warn($"[RoomCombat] {seat} {kind}action {acted.ActionId}: {error.Message}");
            return false;
        }
    }

    private static void NotifyMemberAction(ActedMessage acted, SimCharacter member, SimCharacter? target)
    {
        var scenario = Plugin.Game.ActiveScenario;
        var input = new PlayerAction(acted.Step, acted.ActionType, acted.ActionId, target?.GameObjectId.Id ?? 0,
            acted.CastSeconds, acted.Input);
        if (scenario is IPartyActionListener listener)
        {
            listener.OnMemberAction(member, input);
            return;
        }
        // Standalone scenarios consume puppet input through their original player path.
        if (member is SimNetworkPuppet) scenario?.OnPlayerAction(input);
        var world = Plugin.Game.World;
        world.Numbers?.OnMemberAction(member, input, world);
    }

    private void ApplyPeerRelease(ActedMessage acted, SimCharacter member, SimCharacter? target)
    {
        // Locally settled Shirk already transferred threat in ReleaseManual.
        if (!acted.OwnerSettled || acted.Step != PlayerActionStep.Resolved) return;
        if (acted.ActionId == 7537 && target != null)
            Plugin.Game.World.SimEvents.Threat.Shirk(Plugin.Game.World, member, target, acted.Input);
        if (acted is { ActionId: 7538 or 7551 or 3561 or 7568 or 7385, Input: > 0 })
            ApplyPeerUtility(acted, member, target);
    }
}
