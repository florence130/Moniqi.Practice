#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private void CancelUnavailableOwnerInputs()
    {
        ClearRekindle();
        ClearCosmos();
        RetireAutoApplications();
        RetireThreeHitApplications();
        RetireBunshinApplications();
        foreach (var sequence in pendingInputs.ToArray())
        {
            dispatch(new
            {
                op = "cancelInput",
                id,
                sequence
            });
            cancelledInputs.Add(sequence);
            conditionalInputs.Remove(sequence);
        }
        foreach (var sequence in percentInputs.Keys)
            cancelledInputs.Add(sequence);
        percentInputs.Clear();
        pendingGroundPlacements.Clear();
        statusInputs.Clear();
        resurrectionInputs.Clear();
        completedSourceInputs.Clear();
        pendingInputs.Clear();
        pendingEvents.Clear();
        directTargetSnapshots.Clear();
        pendingManual.Clear();
        pendingDirectReleases.Clear();
        manualResponses.Clear();
        utilityInputs.Clear();
        pepsisInputs.Clear();
        pepsisConverted.Clear();
        deployedGalvanize.Clear();
        protectionInputs.Clear();
        releaseRecipients.Clear();
        releasedAdloquium = null;
        pendingDeployment = null;
        healingCentres.Clear();
        presentedActions.Clear();
        friendlyOnlyAreaInputs.Clear();
        saltPlacement = null;
        saltBursts.Clear();
        lastSaltTick = null;
        flamethrower = null;
    }
}
