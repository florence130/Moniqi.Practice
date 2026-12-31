#nullable enable
using System;
using System.Linq;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private void StartDuty(ControlCommand command, IControlDuty duty, Action<ControlOutcome> callback)
    {
        ValidateStart(command, duty);
        var launch = DutyLaunch.From(command, duty.TargetFamily);
        var entryId = launch.Opening ?? duty.CurrentPhaseId;
        if (PrepareStart(command, duty, entryId, callback)) return;
        if (command.dutyId is "dragonsong" or "fru" or "umad" && EnableRequestedAi()) Revision++;
        operations.Begin(result => CompleteStart(command, duty, result, callback), () => StartObserved(command, duty),
            operation => duty.Launch(launch, operation.Respond));
    }

    private void ValidateStart(ControlCommand command, IControlDuty duty)
    {
        if (command.strategy != null && (command.action == "restart" ||
            duty.Describe().phases.FirstOrDefault(p => p.id == command.phaseId)?.strategy != command.strategy))
            throw new InvalidOperationException("所选打法不适用于这个阶段，请重新选择。");
        if (practiceJob.OwnsActualMnk100 && practiceJob.ConfirmedMnk100 == null)
            throw new InvalidOperationException("Restore the changed MNK100 context before starting or changing a practice run.");
        if (practiceJob.OwnsActualDsr && practiceJob.ConfirmedActualDsr == null)
            throw new InvalidOperationException("Restore the changed actual DSR attributes before starting or changing a practice run.");
        if (!duty.OwnsCurrentSession || !WorldReady())
            throw new InvalidOperationException("Enter this duty and wait for native readiness first.");
        if (duty is Scenarios.ActionLab.ActionLabDuty && (combat == null || practiceJob.Active))
            throw new InvalidOperationException("动作练习场需要当前 100 级战斗职业和已就绪的战斗模型。");
    }

    private static bool UsesPartyEquipment(IControlDuty duty) =>
        duty is Scenarios.Top.TopControlDuty { Numerical: true } or Scenarios.Tea.TeaControlDuty;

    private bool PrepareDutyEquipment(IControlDuty duty, Action<ControlOutcome> callback, Action resume)
    {
        var tea = duty is Scenarios.Tea.TeaControlDuty;
        return tea ? PrepareTeaEquipment(callback, resume) : PrepareTopEquipment(callback, resume);
    }

    private bool PrepareStart(ControlCommand command, IControlDuty duty, string entryId, Action<ControlOutcome> callback)
    {
        if (UsesPartyEquipment(duty))
        {
            if (combat == null) throw new InvalidOperationException(duty is Scenarios.Tea.TeaControlDuty ? "绝亚战斗配置尚未就绪。" : "绝欧战斗配置尚未就绪。");
            if (game.ActiveScenario == null && PrepareDutyEquipment(duty, callback, () => Begin(command, callback))) return true;
        }
        if (DutyRegistry.RequiresEquipped100(command.dutyId, entryId) &&
            (practiceJob.EffectiveLevel != 100 || practiceJob.EffectiveJob != EquippedLevel100Job()))
            throw new InvalidOperationException("此阶段练习需要有战斗配置的 100 级主控。请在旅馆装备对应套装，进场后选择该职业的 100 级配置。");
        if (command.dutyId == "dragonsong") return PrepareDragonsongStart(command, callback);
        if (command.dutyId != "training") return false;
        if (combat == null || practiceJob.Active && practiceJob.ConfirmedProfile == null && practiceJob.ConfirmedMnk100 == null)
            throw new InvalidOperationException("木人战斗配置尚未就绪，请重新选择练习职业。");
        if (PrepareTrainingEquipment(command, duty.CurrentPhaseId, entryId, callback)) return true;
        if (!practiceJob.Active && !Scenarios.Training.Training100Scenario.Supports((uint)practiceJob.EffectiveJob, practiceJob.EffectiveLevel))
            throw new InvalidOperationException("请使用已支持的 100 级战斗职业，或在准备阶段选择 80 级或 90 级练习配装。");
        return false;
    }

    private bool StartObserved(ControlCommand command, IControlDuty duty)
    {
        if (!duty.OwnsCurrentSession) return false;
        if (game.Opening != null && (!UsesPartyEquipment(duty) || EquippedOpeningReady())) return true;
        if (game.ActiveScenario == null) return false;
        if (command.dutyId == "dragonsong" && combat?.DragonsongPlayerReady != true) return false;
        if (command.dutyId == "training" && combat?.TrainingPlayerReady != true) return false;
        return duty is not Scenarios.ActionLab.ActionLabDuty ||
            game.ActiveScenario is Scenarios.ActionLab.ActionLabScenario { StartResolved: true };
    }

    private bool EnableRequestedAi()
    {
        if (!playerAiRequested || combat is not { PlayerAiEnabled: false, CanEnablePlayerAi: true }) return false;
        combat.ConfigurePlayerAi(true);
        return true;
    }

    private void CompleteStart(ControlCommand command, IControlDuty duty, ControlOutcome result, Action<ControlOutcome> callback)
    {
        if (!result.Succeeded) { callback(result); return; }
        if (duty is Scenarios.ActionLab.ActionLabDuty && game.ActiveScenario is Scenarios.ActionLab.ActionLabScenario { StartReady: false } failed)
        {
            callback(new(false, failed.Note.Length == 0 ? "动作练习场未能就绪，请重试。" : failed.Note));
            return;
        }
        entryPreview = null;
        if (game.Opening == null) victoryReturn.Start(game.LastRun, game.Mode, command.action, command.dutyId, command.phaseId);
        else selectedStart = (command.action, command.dutyId ?? "", command.phaseId);
        if (!UsesPartyEquipment(duty)) { callback(result); return; }
        void Ready()
        {
            EnableRequestedAi();
            callback(result);
        }
        if (!PrepareDutyEquipment(duty, callback, Ready)) Ready();
    }
}
