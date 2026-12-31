#nullable enable
using System;
using System.Text.Json;
using AnoMech.Core.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private ControlOutcome ApplyLocalCommand(ControlCommand command, IControlDuty? duty)
    {
        switch (command.action)
        {
            case "setRetrySeed":
                if (duty?.OwnsCurrentSession != true || !game.SetRetrySeed(command.seed))
                    throw new InvalidOperationException("当前没有可更改种子的本地练习。");
                return Changed(command.seed == 0 ? "下次重试将随机点名。" : $"下次重试已固定种子 {command.seed}。");
            case "setPresentation":
                if (!WorldReady() || game.Mode != SessionMode.Local || Plugin.Presentation is not { } presentation)
                    throw new InvalidOperationException("请先进入本地练习场地。");
                presentation.Configure(command.playerAlias, command.enabled);
                return Changed(presentation.Status);
            case "setInvincible":
                game.GodMode = command.enabled;
                return Changed(command.enabled ? "无敌练习已开启" : "无敌练习已关闭", game.GodMode == command.enabled);
            case "setSpeed":
                if (!float.IsFinite(command.speed) || command.speed < .1f || command.speed > 3f)
                    throw new ArgumentOutOfRangeException(nameof(command.speed), "Mechanic speed must be between 0.1 and 3.");
                game.EventTimeScale = command.speed;
                return new(true, "Mechanic clock speed updated; native animation speed is unchanged.");
            case "setPlayerAi":
                if (combat == null || command.enabled && (Busy || !WorldReady()))
                    throw new InvalidOperationException("Wait for the ready local practice arena before enabling player AI.");
                combat.ConfigurePlayerAi(command.enabled);
                playerAiRequested = command.enabled;
                return Changed("Player AI updated for this local practice instance.");
            case "setPartySetup":
                if (Busy || !WorldReady() || game.ActiveScenario != null || game.Mode != SessionMode.Local || duty?.OwnsCurrentSession != true)
                    throw new InvalidOperationException("请在对应副本准备就绪时应用配队。");
                NpcControlService.For(game).SetPartySetup(command);
                return Changed("已保存，下次开场使用所选队友和舞伴。");
            case "setPlayerRole":
                if (Busy || !WorldReady()) throw new InvalidOperationException("Wait for ready state before selecting the player seat.");
                NpcControlService.For(game).ConfigurePlayerRole(command.role);
                return Changed("Player seat saved for next Start/Restart; the local player's job is unchanged.");
            case "setActualDsrAttributes" or "setActualDsrPartyAttributes":
                return ApplyActualAttributes(command.action == "setActualDsrPartyAttributes");
            case "armCalibration" or "stopCalibration":
                return calibration?.Execute(command.action) ?? new(false, "Calibration is unavailable.");
            case "refreshCombatProfile":
                return combat?.RefreshProfile() ?? new(false, "Combat profile capture is unavailable.");
            default: return new(true, JsonSerializer.Serialize(RunProbe(command), ControlJson.Options));
        }
    }

    private object RunProbe(ControlCommand command) => command.action switch
    {
        "validatePracticeCure" => ValidatePracticeCure(),
        "validatePracticeAction" => ValidatePracticeAction(),
        "validatePracticeJobInput" => ValidatePracticeJobInput(),
        "validatePracticeBarrageBuff" or "validatePracticeBarrageShot" => ValidatePracticeBarrage(command.action == "validatePracticeBarrageShot"),
        "validatePracticeJobSupport" => ValidatePracticeJobSupport(command.playerActionId, command.playerActionTarget),
        "validatePracticeJobGround" => ValidatePracticeJobGround(command.playerActionId),
        "validatePracticeAdlo" => ValidatePracticeAdloquium(),
        _ => RunCombatProbe(command),
    };

    private object RunCombatProbe(ControlCommand command)
    {
        ClientCombatRuntime Require(bool available, string reason) => !Busy && available && combat != null
            ? combat : throw new InvalidOperationException(reason);
        return command.action switch
        {
            "validateAllJobs" => Require(game.Zone == null, "All-job validation requires idle local runtime.").ValidateAllJobEngines(),
            "armEncounterIncomingReference" => Require(combat?.CanArmEncounterIncomingReference == true,
                "A fresh early unprotected owned P1 run is required for the explicit incoming reference.").ArmEncounterIncomingReference(),
            "configureNextRunNpcAi" => Require(combat?.CanConfigureNextRunNpcAi == true,
                "Configure party AI in the ready local world before starting a run.").ConfigureNextRunNpcAi(command.enabled),
            "configureNextRunDirectHits" => Require(combat?.CanConfigureNextRunDirectHits == true,
                "Configure direct-hit numerical settlement before starting a run.").ConfigureNextRunDirectHits(command.enabled),
            "validateNpcHealing" => Require(combat?.CanValidateNpcHealing == true,
                "The controlled NPC healing validation is unavailable in the current runtime state.").ValidateNpcHealingReference(),
            "validateHealerBarrier" => Require(combat?.CanValidateNpcHealing == true,
                "The controlled healer barrier fixture is unavailable in the current runtime state.").ValidateHealerBarrierReference(),
            "validateNpcDefense" => Require(combat?.CanValidateNpcDefense == true,
                "The controlled NPC defense validation is unavailable in the current runtime state.").ValidateNpcDefenseReference(),
            _ => throw new InvalidOperationException("Unsupported control command."),
        };
    }
}
