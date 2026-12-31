#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private enum PartyInputMode { Inactive, Native, PeerModel }
    private CombatParty100? inputParty;
    private PartyInputMode inputMode;

    // The queue and job remain live inputs. Only delegate ownership is stable across frames.
    private bool TickPartyInput()
    {
        var peer = Level100RoomPeer;
        if (peer) EnsurePeerLevel100Party();
        var party = game.PartyCombat;
        if (party is FruPartyCombat or LiveCombatParty100)
        {
            var mode = ResolvePartyInputMode(peer);
            if (!ReferenceEquals(inputParty, party) || inputMode != mode) BindPartyInput(party, mode);
            if (party is FruPartyCombat eden)
            {
                eden.DragoonAiActive = mode == PartyInputMode.Native && game.Player?.Proxy?.ClassJob == 22 &&
                    Plugin.ObjectTable.LocalPlayer is { Level: 100 } local && local.ClassJob.RowId == 22;
                if (eden.DragoonAiActive && !party.HasQueuedPlayerInput) TickEdenDragoon(eden);
            }
        }
        else if (inputParty != null) ReleasePartyInput();
        if (peer && party != null)
        {
            PublishPeerLocalOwnership();
            ReportPeerStatusChanges();
        }
        return peer || party != null;
    }

    private PartyInputMode ResolvePartyInputMode(bool peer)
    {
        if (game.ActiveScenario is Scenarios.Training.TrainingScenario || !PlayerAiEnabled || game.Paused ||
            !(game.Mode is SessionMode.Local or SessionMode.Host || peer)) return PartyInputMode.Inactive;
        var contained = ZoneControl.Current?.IsContained == true;
        if (peer && Natives.UserActions is not Core.UserActions.UserActions)
            return contained || Natives.Zone?.IsActive == true ? PartyInputMode.PeerModel : PartyInputMode.Inactive;
        return contained && Natives.UserActions.Enabled ? PartyInputMode.Native : PartyInputMode.Inactive;
    }

    private void BindPartyInput(CombatParty100 party, PartyInputMode mode)
    {
        ReleasePartyInput();
        inputParty = party;
        inputMode = mode;
        if (mode == PartyInputMode.PeerModel)
        {
            party.RequestPlayerInput = (action, player, target, cast) =>
                !party.HasQueuedPlayerInput && SubmitPeerLevel100AiAction(action, player, target, cast);
            party.RequestPlayerField = (action, player, point, cast) =>
                !party.HasQueuedPlayerInput && SubmitPeerLevel100AiField(action, player, point, cast);
        }
        else if (mode == PartyInputMode.Native)
        {
            party.RequestPlayerInput = (action, player, target, _) =>
                !party.HasQueuedPlayerInput && SubmitPlayerPartyAbility(action, player, target)?.Accepted == true;
            party.RequestPlayerField = (action, player, point, cast) =>
                !party.HasQueuedPlayerInput && SubmitLevel100PlayerField(action, player, point, cast);
            party.OwnsSteeredRequest = OwnsSteeredRequest;
            party.ReadPlayerGcdRemaining = ReadPlayerGcdRemaining;
        }
    }

    private void ReleasePartyInput()
    {
        if (inputParty == null) return;
        inputParty.RequestPlayerInput = null;
        inputParty.RequestPlayerField = null;
        inputParty.OwnsSteeredRequest = null;
        inputParty.ReadPlayerGcdRemaining = null;
        if (inputParty is FruPartyCombat eden) eden.DragoonAiActive = false;
        inputParty = null;
        inputMode = PartyInputMode.Inactive;
    }
}
