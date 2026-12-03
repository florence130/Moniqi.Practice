#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private unsafe object? CapturePlayerInputProbeDiagnostics()
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread || !OwnsJobState ||
            ZoneControl.Current?.IsContained!=true || ConfirmedPracticeProfile==null)return null;
        var manager=ActionManager.Instance();
        var player=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        if(manager==null || player==null || player->EntityId!=playerModelActor?.EntityId)return null;
        var targets=PlayerInputProbeCandidates().Take(16).Select(candidate=>
        {
            var (action,target)=candidate;
            var native=target.Proxy==null?null:BattleCharaProxy.PtrAt(target.Proxy.Slot);
            if(native==null || native->EntityId!=target.EntityId || native->GetGameObjectId().Id!=target.GameObjectId.Id)
                return (object)new {action.Key,action.ActionId,Target=target.EntityId,Failure="Owned native target identity changed."};
            return new {action.Key,action.ActionId,Target=target.EntityId,TargetObjectId=target.GameObjectId.Id,
                ObjectTableResolves=Plugin.ObjectTable.SearchById(target.GameObjectId.Id)?.Address==(nint)native,
                NativeKind=native->ObjectKind.ToString(),SubKind=native->SubKind,Targetable=native->TargetableStatus.ToString(),HasDrawObject=native->DrawObject!=null,
                NativeActionRange=ActionManager.Addresses.GetActionRange.Value==0?(float?)null:ActionManager.GetActionRange(action.ActionId),
                EffectiveModelRange=ModelActionMetadata(action.ActionId)?.EffectiveRange,
                AdjustedAction=ActionManager.Addresses.GetAdjustedActionId.Value==0?(uint?)null:manager->GetAdjustedActionId(action.ActionId),
                Status=ActionManager.Addresses.GetActionStatus.Value==0?(uint?)null:manager->GetActionStatus(ActionType.Action,action.ActionId,target.GameObjectId.Id),
                CanTarget=ActionManager.Addresses.CanUseActionOnTarget.Value==0?(bool?)null:ActionManager.CanUseActionOnTarget(action.ActionId,(GameObject*)native),
                RangeOrLineOfSight=ActionManager.Addresses.GetActionInRangeOrLoS.Value==0?(uint?)null:ActionManager.GetActionInRangeOrLoS(action.ActionId,(GameObject*)player,(GameObject*)native),
                Category=ActionManager.Addresses.ClassifyTarget.Value==0?null:ActionManager.ClassifyTarget((Character*)native).ToString()};
        }).ToArray();
        var summonerActions = playerModelJob == 27 && playerModel != null && game.Player != null &&
            Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, game.Player) is { } boss && boss.Proxy is { Exists: true } bossProxy &&
            BattleCharaProxy.PtrAt(bossProxy.Slot) is var hostile && hostile != null && hostile->EntityId == boss.EntityId &&
            hostile->GetGameObjectId().Id == boss.GameObjectId.Id
            ? playerModel.ActionsForPriority(Core.Combat.CombatJobModelBridge.PriorityQuery90,
                ["SUMMON_BAHAMUT", "SUMMON_PHOENIX", "RUIN_IV", "RUIN_III", "ASTRAL_IMPULSE", "FOUNTAIN_OF_FIRE",
                 "ENKINDLE_BAHAMUT", "ENKINDLE_PHOENIX", "ASTRAL_FLOW", "DEATHFLARE", "CRIMSON_CYCLONE",
                 "CRIMSON_STRIKE", "MOUNTAIN_BUSTER", "SLIPSTREAM"]).Select(action => new
                {
                    action.Key, action.ActionId, action.Ready, action.ComboReady, action.ResolvedKey,
                    DemiButtons = action.ActionId == SummonBahamut && ActionManager.Addresses.GetAdjustedActionId.Value != 0 &&
                        ActionManager.Addresses.GetActionStatus.Value != 0 ? new[] { Aethercharge, 3581u, SummonBahamut, 25831u }
                        .Select(button => new { Button = button, Adjusted = manager->GetAdjustedActionId(button),
                            Status = manager->GetActionStatus(ActionType.Action, button, boss.GameObjectId.Id) }).ToArray() : null,
                    InCombat = Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat],
                    ActorInCombat = player->InCombat,
                    RadiantAegisSelfStatus = action.ActionId == SummonBahamut && ActionManager.Addresses.GetActionStatus.Value != 0
                        ? (uint?)manager->GetActionStatus(ActionType.Action, 25799, player->GetGameObjectId().Id) : null,
                    Adjusted = ActionManager.Addresses.GetAdjustedActionId.Value == 0 ? (uint?)null : manager->GetAdjustedActionId(action.ActionId),
                    Status = ActionManager.Addresses.GetActionStatus.Value == 0 ? (uint?)null : manager->GetActionStatus(ActionType.Action, action.ActionId, boss.GameObjectId.Id),
                    CanTarget = ActionManager.Addresses.CanUseActionOnTarget.Value == 0 ? (bool?)null : ActionManager.CanUseActionOnTarget(action.ActionId, (GameObject*)hostile),
                    Range = ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0 ? (uint?)null : ActionManager.GetActionInRangeOrLoS(action.ActionId, (GameObject*)player, (GameObject*)hostile)
                }).ToArray() : null;
        return new {SummonerActions=summonerActions,ActionQueued=manager->ActionQueued,QueuedActionId=manager->QueuedActionId,QueuedTargetId=manager->QueuedTargetId,AnimationLock=manager->AnimationLock,
            CastActionId=manager->CastActionId,CastTimeElapsed=manager->CastTimeElapsed,CastTimeTotal=manager->CastTimeTotal,AreaTargetingActionId=manager->AreaTargetingActionId,
            LastUsedActionSequence=manager->LastUsedActionSequence,LastHandledActionSequence=manager->LastHandledActionSequence,IsCasting=player->CastInfo.IsCasting,
            NativePlayerTarget=player->GetTargetId(),ProbeCandidates=targets,
            Scope="Read-only Framework native input and owned target queries; no action, targeting, range or unlock override."};
    }
}
