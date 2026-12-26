using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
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
    // Registration is fixed for the runtime. Keep the lobby independent of the live phase and bookmark lists.
    private (string Id, string Name)[]? panelDuties;
    internal (string Id, string Name)[] PanelDuties => panelDuties ??= duties.Describe()
        .Where(d => d.available && d.id is "dragonsong" or "fru" or "umad" or "top" or "tea" or "training")
        .OrderBy(d => d.id == "training")
        .Select(d => (d.id, d.id == "dragonsong" ? "龙诗绝境战" : d.name)).ToArray();
    internal DutyInfo? SelectedDuty() => duties.Active?.Describe();
    internal string SelectedPhase => duties.Active?.CurrentPhaseId ?? "";
    internal bool SelectTopP5Strategy(TopP5Strategy strategy)
    {
        if (Busy || duties.Active is not TopControlDuty top || !top.SelectP5Strategy(strategy)) return false;
        Revision++;
        return true;
    }
    internal string EntryPreview(string duty) => entryPreview is { } entry && entry.Duty == duty ? entry.Phase : "";
    internal string? DragonsongEquipmentNotice => game.Zone == DragonsongZone.Instance && !practiceJob.Active &&
        combat is { HasActualDsrCapture: false } ? combat.EntryPreset != null
            ? "当前装备属性未能完整核对，开始练习时将使用同职业的 90 级装等 605 练习配装。"
            : "未取得可用的龙诗装备属性。请在桌面控制台选择 90 级练习职业并点击「切换职业」。"
        : null;

    // Called on a framework tick. The panel shares the desktop adapter's admission
    // checks for job/phase changes, player control, briefings and limit break.
    internal void BeginFromPanel(ControlCommand command, Action<ControlOutcome> done)
    {
        if (Busy) throw new InvalidOperationException("上一个操作正在处理，请稍候。");
        var room = Plugin.Multiplayer;
        switch (command.action)
        {
            case "pull":
                var seconds = PullCountdown.Clamp(Plugin.Config.PracticeCountdownSeconds);
                if (room?.InSession == true)
                {
                    if (!room.BeginCountdown(seconds)) throw new InvalidOperationException("请等待房主和全体队员就位。");
                    done(new(true, ""));
                    return;
                }
                if (NativePetRetirementState.Capture().BlockReason is { } blocked) throw new InvalidOperationException(blocked);
                if (game.Mode != SessionMode.Local || !game.CanPull || game.Opening is not { } opening)
                    throw new InvalidOperationException("请先选择练习起点，等待场地就绪。");
                if (opening.Parameters.Scenario is Scenarios.Top.TopRun &&
                    duties.Active is Scenarios.Top.TopControlDuty { Numerical: true } &&
                    PrepareTopEquipment(done, () => BeginFromPanel(command, done))) return;
                if (duties.Active is Scenarios.Tea.TeaControlDuty &&
                    PrepareTeaEquipment(done, () => BeginFromPanel(command, done))) return;
                if (opening.Parameters.Scenario is DragonsongRun)
                {
                    if (combat == null) throw new InvalidOperationException("战斗配置尚未就绪。");
                    combat.PrepareDragonsongRun();
                }
                if (opening.Parameters.Scenario is FruEncounterScenario or Scenarios.Umad.UmadRun &&
                    (practiceJob.EffectiveLevel != 100 || practiceJob.EffectiveJob != EquippedLevel100Job()))
                    throw new InvalidOperationException("请先选择与当前装备一致的 100 级职业配置。");
                if (!game.BeginCountdown(error =>
                {
                    if (error != null) { done(new(false, error)); return; }
                    if (selectedStart is { } start)
                    {
                        victoryReturn.Start(game.LastRun, game.Mode, start.Action, start.Duty, start.Phase);
                        // A wipe or a return to the opening creates a new TOP pull
                        // without a new full-duty start command.
                        if (start.Duty is "top" or "tea") selectedStart = null;
                    }
                    Revision++;
                    done(new(true, ""));
                }, seconds)) throw new InvalidOperationException("当前不能发起倒计时。");
                return;
            case "returnToOpening":
                if (room.InSession && !room.IsHost)
                {
                    if (!room.IsRunning || room.MyClaimedRole == null || !room.RequestReset())
                        throw new InvalidOperationException("当前无法向房主请求重开。");
                    done(new(true, "已请求房主返回开局。"));
                    return;
                }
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
