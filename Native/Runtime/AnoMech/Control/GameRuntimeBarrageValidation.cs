#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private readonly PracticeBarrageProbe barrageProbe = new();
    private SimEnemy? barrageProbeTarget;
    private bool BarrageProbeContextReady => NumericalTrainingProbeContextReady && practiceJob.ConfirmedProfile is { JobId:23,Level:90 };
    private bool CanValidateBarrageBuff => BarrageProbeContextReady && !ReferenceEquals(practiceJobInputRun,game.LastRun) && barrageProbe.CanStart(game.LastRun);
    private bool CanValidateBarrageShot => BarrageProbeContextReady && barrageProbe.AwaitingShot(game.LastRun,game.World.Events.Elapsed);

    private unsafe object ValidatePracticeBarrage(bool arrow)
    {
        var actionId=arrow?7409u:107u;
        if (!(arrow?CanValidateBarrageShot:CanValidateBarrageBuff) || !PracticeJobInputIdle() ||
            combat?.PlayerBarrageProbeAction(actionId)==null || game.Player?.Proxy is not {} player)
            throw new InvalidOperationException("The requested Barrage step needs its ready actual90 Bard source and idle native input.");
        var target=arrow?barrageProbeTarget:combat.PlayerInputProbeCandidates().Select(candidate=>candidate.Target).FirstOrDefault();
        if (target==null || !combat.TryBindBarrageProbe(target,out var sourceToken,out var targetToken))
            throw new InvalidOperationException("The original live dummy and player are required.");
        var manager=ActionManager.Instance();
        var local=Plugin.ObjectTable.LocalPlayer;
        var nativeTarget=arrow?BattleCharaProxy.PtrAt(target.Proxy!.Slot):BattleCharaProxy.PtrAt(player.Slot);
        var recipient=arrow?target.GameObjectId.Id:game.Player.GameObjectId.Id;
        if (manager==null || local?.EntityId!=player.EntityId || nativeTarget==null || nativeTarget->DrawObject==null ||
            nativeTarget->EntityId!=(arrow?target.EntityId:player.EntityId) || nativeTarget->GetGameObjectId().Id!=recipient ||
            ActionManager.Addresses.GetActionStatus.Value==0 || ActionManager.Addresses.GetActionInRangeOrLoS.Value==0 ||
            ActionManager.Addresses.CanUseActionOnTarget.Value==0)
            throw new InvalidOperationException("Native Barrage input and target gates are unavailable.");
        var gate=manager->GetActionStatus(ActionType.Action,actionId,recipient);
        var allowed=ActionManager.CanUseActionOnTarget(actionId,(GameObject*)nativeTarget);
        var range=ActionManager.GetActionInRangeOrLoS(actionId,(GameObject*)local.Address,(GameObject*)nativeTarget);
        if (arrow && gate==0 && allowed && range!=0 && ActionManager.Addresses.AutoFaceTargetPosition.Value!=0)
        {
            var position=new System.Numerics.Vector3(nativeTarget->Position.X,nativeTarget->Position.Y,nativeTarget->Position.Z);
            manager->AutoFaceTargetPosition(&position);
            range=ActionManager.GetActionInRangeOrLoS(actionId,(GameObject*)local.Address,(GameObject*)nativeTarget);
        }
        if (gate!=0 || !allowed || range!=0)
            return new { InputSubmitted=false,ActionId=actionId,NativeGate=gate,CanTarget=allowed,RangeOrLineOfSight=range,Probe=barrageProbe.Snapshot };
        var before=manager->LastUsedActionSequence;
        if (arrow) barrageProbe.ReserveShot(game.LastRun!,sourceToken!,targetToken!,game.World.Events.Elapsed,before);
        else
        {
            barrageProbe.ReserveBuff(game.LastRun!,sourceToken!,targetToken!,game.World.Events.Elapsed);
            barrageProbeTarget=target;practiceJobInputRun=game.LastRun;
        }
        var accepted=manager->UseAction(ActionType.Action,actionId,recipient);
        var after=manager->LastUsedActionSequence;
        var confirmed=accepted && combat.PlayerProbeInputConfirmed(actionId,after);
        if (arrow) barrageProbe.ConfirmShot(confirmed,before,after); else barrageProbe.ConfirmBuff(confirmed,before,after);
        return new { InputSubmitted=true,ActionId=actionId,NativeRequestAccepted=accepted,SourceInputConfirmed=confirmed,
            SequenceBefore=before,SequenceAfter=after,Probe=barrageProbe.Snapshot,
            Scope="One requested step of the bounded training90 Barrage/Refulgent probe. No forced unlock, resource, cooldown or target gate. Arrow damage and rendering require independent recording; this response is input evidence only." };
    }
}
