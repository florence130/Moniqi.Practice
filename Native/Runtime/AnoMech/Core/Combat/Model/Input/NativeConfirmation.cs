#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private static string? Origin(JsonElement emitted) =>
        emitted.GetProperty("args")[0].TryGetProperty("originSequence", out var origin) &&
        origin.ValueKind == JsonValueKind.String ? origin.GetString() : null;

    private ushort NativeSequence(JsonElement emitted, bool periodic)
    {
        var origin = Origin(emitted);
        return !periodic && origin != null && nativeSequences.TryGetValue(origin, out var native) && releasedSequences.Add(origin) ? native : (ushort)0;
    }
    private bool ComboContinuation(JsonElement emitted) => Origin(emitted) is { } origin && comboContinuations.Contains(origin);

    private void ConfirmNativeInput(string sequence, double? applicationTime = null)
    {
        completedSourceInputs.Remove(sequence);
        if (!confirmedInputs.Add(sequence))
            return;
        if (job == "SGE" && pepsisInputs.ContainsKey(sequence))
            ConfirmPepsis(sequence);
        if (job == "MCH" && inputActions.GetValueOrDefault(sequence) == "QUEEN_OVERDRIVE")
            CancelPendingQueenAttacks();
        ConfirmGroundPlacement(sequence);
        if (job == "AST" && UsesSelectedJobRules)
            ConfirmCosmos(sequence);
        ConfirmDsrLeyLinesInput(sequence);
        nativeInputConfirmedAt.Add(sequence, applicationTime ?? snapshot.GetProperty("time").GetDouble());
        SynchronizeSummons();
        LogPetConfirmation(sequence);
        ConfirmPartnerSelection(sequence);
    }

    private void LogPetConfirmation(string sequence)
    {
        if (localPlayer && selectedSummoner && inputActions.GetValueOrDefault(sequence) == "SUMMON_CARBUNCLE")
            DiagnosticLog.Info($"[PracticePet] confirmed=SUMMON_CARBUNCLE state={Summons.SingleOrDefault()?.State ?? "awaiting application"}");
        if (localPlayer && ManualTargeting && job == "SCH" &&
            inputActions.GetValueOrDefault(sequence) is "SUMMON_EOS" or "SUMMON_SERAPH" or "ENERGY_DRAIN")
        {
            var pet = Summons.SingleOrDefault(s => s.ModelLifetime == summonLifetime);
            DiagnosticLog.Info($"[ScholarCommand] confirmed={inputActions[sequence]} pet={pet?.PetRow ?? 0} " +
                $"state={pet?.State ?? "absent"} gauge={Resource("FAERIE_GAUGE")} dissipation={Resource("DISSIPATION")}");
        }
    }

    private void ConfirmPartnerSelection(string sequence)
    {
        if (partnerBinding == null || !inputActions.TryGetValue(sequence, out var action))
            return;
        if (action == "CLOSED_POSITION")
            partnerBinding.ConfirmSelection(sequence, friendlySequences[sequence].Single());
        else if (action == "ENDING")
            partnerBinding.ConfirmSelection(sequence, null);
        else
            return;
        if (transport is ICombatDancePartnerTransport dance)
            dance.SynchronizeDancePartner(source, partnerBinding.Partner);
    }

    private void ValidatePartner()
    {
        if (partnerBinding?.ValidatePresence() != true)
            return;
        if (transport is ICombatDancePartnerTransport dance)
            dance.ClearDancePartner(source);
        ReadState(dispatch(new
        {
            op = "partnerLost",
            id
        }));
    }
}
