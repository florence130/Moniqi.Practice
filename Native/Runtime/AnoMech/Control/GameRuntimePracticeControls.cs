using System;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru.Encounter;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private (string Action, string Duty, string Phase)? selectedStart;
    private (string Duty, string Phase)? entryPreview;
    internal bool Busy => completed != null;
    internal bool LocalAi => combat?.PlayerAiEnabled == true;
    internal bool CanEnableLocalAi => combat?.CanEnablePlayerAi == true;
    internal uint MedicineItem => combat?.QuickMedicineItem ?? 0;
    internal double MedicineCooldown => combat?.QuickMedicineCooldown ?? 0;
    internal DutyInfo? SelectedDuty() => duties.Active?.Describe();
    internal string SelectedPhase => duties.Active?.CurrentPhaseId ?? "";
    internal string EntryPreview(string duty) => entryPreview is { } entry && entry.Duty == duty ? entry.Phase : "";
    internal bool NeedsDragonsongPracticeJob => game.Zone == DragonsongZone.Instance && !practiceJob.Active &&
        combat is { HasActualDsrCapture: false };

    // Called on a framework tick. The panel shares the desktop adapter's admission
    // checks for job/phase changes, player control, briefings and limit break.
    internal void BeginFromPanel(ControlCommand command, Action<ControlOutcome> done)
    {
        if (Busy) throw new InvalidOperationException("上一个操作正在处理，请稍候。");
        var room = Plugin.Multiplayer;
        switch (command.action)
        {
            case "pull":
                if (room.InSession)
                {
                    if (!room.BeginCountdown()) throw new InvalidOperationException("请等待房主和全体队员就位。");
                    done(new(true, ""));
                    return;
                }
                if (NativePetRetirementState.Capture().BlockReason is { } blocked) throw new InvalidOperationException(blocked);
                if (game.Mode != SessionMode.Local || !game.CanPull || game.Opening is not { } opening)
                    throw new InvalidOperationException("请先选择练习起点，等待场地就绪。");
                if (opening.Parameters.Scenario is DragonsongRun)
                {
                    if (combat == null) throw new InvalidOperationException("战斗配置尚未就绪。");
                    combat.PrepareDragonsongRun();
                }
                if (opening.Parameters.Scenario is FruEncounterScenario &&
                    (practiceJob.EffectiveLevel != 100 || practiceJob.EffectiveJob != EdenEquippedJob()))
                    throw new InvalidOperationException("请先选择与当前装备一致的 100 级职业配置。");
                if (!game.BeginCountdown(error =>
                {
                    if (error != null) { done(new(false, error)); return; }
                    if (selectedStart is { } start)
                        victoryReturn.Start(game.LastRun, game.Mode, start.Action, start.Duty, start.Phase);
                    Revision++;
                    done(new(true, ""));
                })) throw new InvalidOperationException("当前不能发起倒计时。");
                return;
            case "returnToOpening":
                var prepared = room.InSession ? room.ReturnToRoomOpening() : game.ReturnToLocalOpening();
                if (!prepared) throw new InvalidOperationException("当前没有可以重开的练习。");
                Revision++;
                done(new(true, "已返回所选起点。"));
                return;
            default:
                Begin(command, done);
                return;
        }
    }
}
