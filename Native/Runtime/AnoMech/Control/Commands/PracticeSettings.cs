using AnoMech.Core.Native.Interfaces;
#nullable enable
using System;
using AnoMech.Core.Game;
using AnoMech.Scenarios;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private ControlOutcome ApplySetting(ControlCommand command)
    {
        switch (command.action)
        {
            case "setBriefing":
                game.World.Teaching.BriefEnabled = command.enabled;
                return Changed(command.enabled ? "个人机制简述已开启" : "个人机制简述已关闭");
            case "setTeaching":
                if (!WorldReady() || game.Mode is not (SessionMode.Local or SessionMode.Host))
                    throw new InvalidOperationException("请先进入练习场地。");
                game.World.Teaching.Enabled = command.enabled;
                return Changed(command.enabled ? "机制教学已开启" : "机制教学已关闭");
            case "setLimitBreak": return SetLimitBreak(command);
            case "setAiPresentation": return SetAiPresentation(command);
            case "setAiBonuses": return SetAiBonuses(command);
            case "setAutomaticMarks": return SetAutomaticMarks(command.enabled);
            case "setCasterMobileCast": return SetMobileCast(command.enabled);
            case "setPracticeOptions": return SetPracticeOptions(command);
            default: throw new InvalidOperationException("Unsupported control command.");
        }
    }

    private ControlOutcome SetLimitBreak(ControlCommand command)
    {
        if (!CanAdjustLimitBreak) throw new InvalidOperationException("进入练习场地并完成站位同步后可调整极限技。");
        var opts = command.limitBreakControl ?? throw new InvalidOperationException("缺少极限技设置。");
        if (opts.units is < 0 or > 30000 || opts.bars is { } value && (!float.IsFinite(value) || value < 0 || value > 3))
            throw new InvalidOperationException("极限技槽必须在 0 至 3 格之间。");
        int? units = opts.units ?? (opts.bars is { } bars ? (int)Math.Round(bars * 10000) : null);
        if (Plugin.Multiplayer is { InSession: true, IsHost: false } peer)
        {
            peer.RequestLimitBreak(new(units, opts.locked, opts.reserveForPlayer));
            return new(true, "已向房主发送队伍极限技设置，等待同步。");
        }
        var lb = game.World.Party.LimitBreak;
        lb.ApplyControl(units, opts.locked, opts.reserveForPlayer);
        return Changed($"极限技已更新：{lb.FilledBars}/{Math.Clamp((int)lb.AvailableBars, 1, 3)} 格" +
            (lb.Locked ? "（已锁定）" : "") + (lb.BotUsageDisabled ? "（禁 AI 释放）" : ""));
    }

    private ControlOutcome SetAiPresentation(ControlCommand command)
    {
        if (command.aiBonuses?.IsValid() != true) throw new InvalidOperationException("请检查 AI 外观设置。");
        var personal = Plugin.Config.ReadAiBonuses();
        personal.model = command.aiBonuses.model;
        personal.npc = command.aiBonuses.npc;
        personal.muteVoices = command.aiBonuses.muteVoices;
        Plugin.Config.SaveAiBonuses(personal);
        return Changed("已保存本机 AI 模型和语音设置。");
    }

    private ControlOutcome SetAiBonuses(ControlCommand command)
    {
        if (Plugin.Multiplayer is { InSession: true } room)
        {
            if (!CanManageRooms) throw new InvalidOperationException("请等待房间连接就绪。");
            room.SetRoomAiBonuses(command.aiBonuses);
        }
        else
        {
            if (!CanSetLocalAiBonuses || game.Zone != null && duties.Find(command.dutyId ?? "")?.OwnsCurrentSession != true)
                throw new InvalidOperationException("场地状态已变化，请在旅馆或小队副本中调整 AI 设置。");
            Plugin.Config.SaveAiBonuses(command.aiBonuses);
        }
        return Changed($"已保存 AI 设置，DPS +{Plugin.Config.AiDamageBonusPercent}%，治疗量 +{Plugin.Config.AiHealingBonusPercent}%，全局减伤 {Plugin.Config.AiTankReductionPercent}%，治疗优先级 {Plugin.Config.AiHealingPriority} 档。");
    }

    private ControlOutcome SetAutomaticMarks(bool enabled)
    {
        var config = Plugin.Config;
        var previous = config.AutomaticMarks;
        config.AutomaticMarks = enabled;
        try { config.Save(); }
        catch
        {
            config.AutomaticMarks = previous;
            throw;
        }
        if (!enabled) game.World.Party.ClearAutomaticMarks();
        if (Plugin.Multiplayer is { InSession: true, IsHost: true } host)
        {
            host.Session.AutomaticMarks = enabled;
            host.BroadcastLobbyState();
        }
        return Changed(enabled ? "副本自动目标标记已开启" : "副本自动目标标记已关闭");
    }

    private ControlOutcome SetMobileCast(bool enabled)
    {
        Plugin.Config.CasterAiMobileCast = enabled;
        Plugin.Config.Save();
        if (Plugin.Multiplayer is { InSession: true, IsHost: true } casterHost)
        {
            casterHost.Session.MobileCast = enabled;
            casterHost.BroadcastLobbyState();
        }
        return Changed(enabled ? "法系和治疗 AI 移动施法已开启" : "法系和治疗 AI 移动施法已关闭",
            Plugin.Config.CasterAiMobileCast == enabled);
    }

    private ControlOutcome SetPracticeOptions(ControlCommand command)
    {
        if (command.practiceOptions is not { } opts)
            throw new InvalidOperationException("缺少练习参数配置。");
        var wasSuppressBgm = Plugin.Config.SuppressBgm;
        var wasLogging = Plugin.Config.EnableEventLogging;
        Plugin.Config.SuppressBgm = opts.suppressBgm;
        Plugin.Config.ReturnAfterVictory = opts.returnAfterVictory;
        Plugin.Config.EnableMechanicResultMarks = opts.mechanicMarks;
        Plugin.Config.EnableTankMitigation = opts.tankMitigation;
        Plugin.Config.CastInterruptThreshold = float.IsFinite(opts.slidecastWindow) ? Math.Clamp(opts.slidecastWindow, 0f, 0.5f) : 0.5f;
        Plugin.Config.SpectatorCamera = opts.spectatorCamera;
        Plugin.Config.SpectatorDistance = float.IsFinite(opts.spectatorDistance) ? Math.Clamp(opts.spectatorDistance, 0f, 80f) : 0f;
        Plugin.Config.SpectatorPitch = float.IsFinite(opts.spectatorPitch) ? Math.Clamp(opts.spectatorPitch, -1.45f, -0.05f) : -0.6f;
        Plugin.Config.SafeMode = opts.safeMode;
        Plugin.Config.OpenSimMenuOnInn = opts.openOnInn;
        Plugin.Config.EnableEventLogging = opts.eventLogging;
        Plugin.Config.EnableEdenDevelopmentPractice = opts.edenFullPractice;
        Plugin.Config.Save();
        if (wasLogging != opts.eventLogging && Plugin.LogManager != null)
        {
            if (opts.eventLogging) Plugin.LogManager.Open();
            else Plugin.LogManager.Close();
        }
        if (game.World.Map.IsInInstance && wasSuppressBgm != opts.suppressBgm) UpdatePracticeMusic(opts.suppressBgm);
        return Changed("练习参数已实时更新。");
    }

    private void UpdatePracticeMusic(bool suppress)
    {
        if (suppress)
        {
            Natives.Bgm.CancelPreparation();
            game.World.FadeOutBgm(0.3f);
        }
        else if (game.Opening is { } opening) opening.Parameters.Scenario.PrepareMusic(Natives.Bgm);
        else if (game.World.Victory != null) game.World.PlayBgm(DutyVictory.Music);
        else if (game.ActiveScenario is Scenarios.Umad.UmadRun umad) umad.ResumeMusic(game.World);
        else if (game.ActiveScenario is { Phase.Bgm: > 0 } runningScenario) game.World.PlayBgm(runningScenario.Phase.Bgm, 0f);
    }
}
