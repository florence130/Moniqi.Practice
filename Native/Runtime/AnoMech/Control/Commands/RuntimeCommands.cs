#nullable enable
using System;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    public void Begin(ControlCommand command, Action<ControlOutcome> callback)
    {
        if (CardRoomActive?.Invoke() == true)
            throw new InvalidOperationException("请先在游戏大厅离开斗地主牌室，再进行练习。");

        var duty = duties.Find(command.dutyId ?? "");
        RuntimeCommandPolicy.ValidateTargets(command, duty?.TargetFamily ?? DutyTargetFamily.None);
        var room = Plugin.Multiplayer;
        var inRoom = room?.InSession == true;
        var scope = RuntimeCommandPolicy.Scope(command.action, inRoom, game.Mode == SessionMode.Host,
            inRoom && room!.CanSetRoomAiBonuses);
        if (scope == CommandScope.Local)
        {
            BeginLocal(command, duty, callback);
            return;
        }
        callback(scope switch
        {
            CommandScope.RoomConnection => ChangeConnection(command),
            CommandScope.RoomSetup => ReopenRoomSetup(),
            CommandScope.RoomLobby => ChangeLobby(command),
            CommandScope.RoomProtection => SetRoomProtection(room!, command.enabled),
            CommandScope.Shared => ApplySetting(command),
            _ => throw new InvalidOperationException("此操作需要房主权限或当前房间不支持。"),
        });
    }

    private void BeginLocal(ControlCommand command, IControlDuty? duty, Action<ControlOutcome> callback)
    {
        if (command.action is "enter" or "start" or "jump" or "restart" &&
            NativePetRetirementState.Capture().BlockReason is { } retirementBlock)
            throw new InvalidOperationException(retirementBlock);
        var changesRoster = RuntimeCommandPolicy.ChangesRoster(command);
        if (game.Zone == Scenarios.ActionLab.ActionLabZone.Instance && (changesRoster || command.action == "setNpc"))
            throw new InvalidOperationException("动作练习场使用当前职业单人入场，请在旅馆换好职业。");
        if (changesRoster && game.Opening is { } opening)
        {
            if (opening.Requested) throw new InvalidOperationException("请先取消倒计时再修改队伍或职业。");
            var original = callback;
            callback = outcome => original(RefreshPreparedParty(outcome));
        }

        switch (command.action)
        {
            case "enter":
                EnterDuty(command, RequireAvailable(duty, command.phaseId, false), callback);
                return;
            case "start" or "jump" or "restart":
                StartDuty(command, RequireAvailable(duty, command.phaseId, command.action != "restart"), callback);
                return;
            case "leave":
                operations.Begin(callback, () => game.Zone == null && ZoneControl.Current?.IsContained != true &&
                    NativePetRetirementState.Capture().Clear, operation =>
                {
                    game.Leave();
                    operation.Respond(new(true, "The original world and transport were restored."));
                }, timeoutSeconds: 75);
                return;
            case "reset":
                ResetPractice(callback);
                return;
            case "setNpc":
                SetNpc(command.npc, callback);
                return;
            case "equipPracticeGearset":
                EquipPracticeGearset(command, callback);
                return;
            case "setPracticeJob":
                SetPracticeJob(command, callback);
                return;
            default:
                callback(ApplyLocalCommand(command, duty));
                return;
        }
    }

    private ControlOutcome RefreshPreparedParty(ControlOutcome outcome)
    {
        if (!outcome.Succeeded) return outcome;
        try
        {
            game.RefreshPreparedParty();
            return outcome;
        }
        catch (InvalidOperationException error)
        {
            game.Reset();
            return new(false, "队伍配置未能就位，请重新选择练习起点。" + error.Message);
        }
    }

    private void ResetPractice(Action<ControlOutcome> callback)
    {
        if (!WorldReady() || game.Mode != SessionMode.Local || game.ActiveScenario == null && game.Opening == null)
            throw new InvalidOperationException("当前没有正在进行的本地练习。");
        operations.Begin(callback, () => WorldReady() && game.ActiveScenario == null && game.Opening == null, operation =>
        {
            game.Reset();
            operation.Respond(new(true, "已结束当前轮次并返回场地准备状态。"));
        }, timeoutSeconds: 10);
    }

    private ControlOutcome Changed(string message, bool succeeded = true)
    {
        Revision++;
        return new(succeeded, message);
    }
}
