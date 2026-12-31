#nullable enable
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private bool PrepareDragonsongStart(ControlCommand command, Action<ControlOutcome> callback)
    {
        if (combat == null) throw new InvalidOperationException("Dragonsong player combat is unavailable.");
        if (practiceJob.Active)
        {
            combat.PrepareDragonsongRun();
            return false;
        }
        if (game.ActiveScenario != null || !PracticeJobInputIdle())
            throw new InvalidOperationException("Re-enter Dragonsong in ready state before initializing player damage.");
        if (!combat.HasActualDsrCapture && combat.EntryPreset is { } preset)
        {
            var actor = Natives.BattleCharas.LocalPlayer;
            if (!preset.Matches(actor.EntityId, actor.ClassJob, CombatEquipmentReader.ReadIdentity()))
                throw new InvalidOperationException("进场后职业或装备已变化，请重新进入场地。");
            Begin(new() { action = "setPracticeJob", dutyId = command.dutyId, playerJob = (int)preset.Job, playerLevel = 90 },
                prepared => ResumeDragonsong(command, preset.Job, prepared, callback));
            return true;
        }
        CancelPracticeInput();
        practiceJob.ApplyActualDsr(combat.ActualDsrCapture, combat.ConfiguredAttributeParty);
        Revision++;
        combat.PrepareDragonsongRun();
        return false;
    }

    private void ResumeDragonsong(ControlCommand command, uint job, ControlOutcome prepared, Action<ControlOutcome> callback)
    {
        if (!prepared.Succeeded) { callback(prepared); return; }
        if (practiceJob.ConfirmedProfile?.JobId != job)
        {
            callback(new(false, "无法确认当前职业的 90 级练习配装。"));
            return;
        }
        try { Begin(command, callback); }
        catch (InvalidOperationException error) { callback(new(false, error.Message)); }
    }
}
