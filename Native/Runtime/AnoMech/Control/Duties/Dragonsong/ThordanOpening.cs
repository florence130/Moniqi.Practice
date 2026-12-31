#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

internal static class ThordanOpening
{
    private const int PartySize = 8;

    internal static void ApplyToParty(IReadOnlyList<CombatJobModelBridge> party, int remoteSeats = 0)
    {
        if (remoteSeats is < 0 or >= PartySize || party.Count + remoteSeats != PartySize ||
            party.Select(model => model.SourceActor).Distinct().Count() != party.Count)
            throw new InvalidOperationException("The P2 opening requires eight distinct party members.");

        // Reject the entire roster before advancing any seat when a session is missing or stale.
        foreach (var model in party)
            model.ValidateEncounterChargeRestore();
        foreach (var model in party)
            model.RestoreEncounterCharges();
    }

    internal static void ApplyToPeer(CombatJobModelBridge model) => ApplyToParty([model], PartySize - 1);
}

public sealed partial class ClientCombatRuntime
{
    private bool TryApplyHostOpening()
    {
        if (!DragonsongFight || ConfirmedPracticeProfile is not { Level: 90 } ||
            Fight.Of(game.World) is not { SourceOwnsActions: true, ThordanOpeningPending: true } checkpoint)
            return true;

        checkpoint.ConsumeThordanOpening();
        try
        {
            var party = new List<CombatJobModelBridge>();
            var remoteSeats = 0;
            foreach (var member in game.World.Party.AllMembers())
            {
                if (RoomCombatHost && Plugin.Multiplayer?.RemoteCombatSeat(member) == true)
                    remoteSeats++;
                else
                    party.Add(OpeningModel(member));
            }
            ThordanOpening.ApplyToParty(party, remoteSeats);
            return true;
        }
        catch (Exception error)
        {
            game.World.Fail("P2 opening cooldown reset failed: " + error.Message, freeze: true);
            return false;
        }
    }

    private CombatJobModelBridge OpeningModel(SimCharacter member)
    {
        if (RoomCombatHost && member is SimNetworkPuppet puppet)
            return Plugin.Multiplayer?.RemoteJobModel(puppet)
                ?? throw new InvalidOperationException($"No room job session for {puppet.DisplayName}.");
        var model = member is SimPartyNpc bot ? liveJobModels.GetValueOrDefault(bot) :
            ReferenceEquals(member, playerModelActor) ? playerModel : null;
        if (model == null || transport == null || !transport.TryBind(member, out var token) || token != model.SourceActor)
            throw new InvalidOperationException($"No current job session for {member.EntityId:X8}.");
        return model;
    }

    private bool TryApplyPeerOpening(CombatJobModelBridge model)
    {
        if (Fight.Of(game.World) is not { RoomProjection: true, ThordanOpeningPending: true } checkpoint)
            return true;
        try
        {
            ThordanOpening.ApplyToPeer(model);
            checkpoint.ConsumeThordanOpening();
            SynchronizePlayerModel();
            return true;
        }
        catch (Exception error)
        {
            playerModelFailure = error.Message;
            return false;
        }
    }
}
