#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private object? practiceJobInputRun;
    private readonly PracticeSupportProbeReservations practiceJobSupportProbes=new();
    private bool PracticeJobProbeContextReady => completed == null && WorldReady() && game.Mode == Core.Game.SessionMode.Local &&
        game.ActiveScenario is DsrScenario && game.LastRun is { Ended: false, Paused: false } &&
        practiceJob.ConfirmedProfile != null &&
        combat?.OwnsJobState == true && Natives.UserActions.Enabled;
    private bool NumericalTrainingProbeContextReady => completed == null && WorldReady() && game.Mode == Core.Game.SessionMode.Local &&
        game.ActiveScenario is AnoMech.Scenarios.Training.TrainingScenario && game.LastRun is { Ended: false, Paused: false } &&
        game.Player is { Dead: false, ActionsLocked: false } && combat is { OwnsJobState: true, TrainingPlayerReady: true, PlayerAiEnabled: false } &&
        (practiceJob.ConfirmedProfile is { Level: 90 } selected && selected.JobId == practiceJob.EffectiveJob && practiceJob.EffectiveLevel == 90 ||
         practiceJob.ConfirmedProfile == null && practiceJob.EffectiveLevel == 100 && game.PartyCombat?.OwnsPlayerJobState == true) && Natives.UserActions.Enabled;
    private bool DragonsongInputProbeContextReady => completed == null && WorldReady() && game.Mode == Core.Game.SessionMode.Local &&
        game.Zone == AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance && game.LastRun is { Ended: false, Paused: false } &&
        practiceJob.ConfirmedProfile is { Level: 90 } && combat?.DragonsongPlayerReady == true && Natives.UserActions.Enabled;
    private bool CanValidatePracticeJobInput => (PracticeJobProbeContextReady || NumericalTrainingProbeContextReady || DragonsongInputProbeContextReady) && !ReferenceEquals(practiceJobInputRun,game.LastRun);
    private bool CanValidatePracticeJobSupport => PracticeJobProbeContextReady ||
        NumericalTrainingProbeContextReady && practiceJob.ConfirmedProfile is { Level: 90 };

    private unsafe object ValidatePracticeJobInput()
    {
        if (!CanValidatePracticeJobInput || !PracticeJobInputIdle() ||
            game.Player?.Proxy is not {} player || combat == null)
            throw new InvalidOperationException("A settled running local source-owned practice profile is required for one bounded native input.");
        var jobId = practiceJob.EffectiveJob;
        var level = practiceJob.EffectiveLevel;
        if (!NumericalTrainingProbeContextReady && (practiceJob.ConfirmedProfile is not { } selected || selected.JobId != jobId || selected.Level != level))
            throw new InvalidOperationException("The active player does not match the selected practice job.");
        var manager=ActionManager.Instance();
        if (manager==null || ActionManager.Addresses.GetActionStatus.Value==0 || ActionManager.Addresses.GetActionInRangeOrLoS.Value==0 ||
            ActionManager.Addresses.CanUseActionOnTarget.Value==0 ||
            player.EntityId!=Plugin.ObjectTable.LocalPlayer?.EntityId)
            throw new InvalidOperationException("The native action gate and exact owned local player must be available.");
        var rejected=new List<object>();
        var autoFaceAttempted=false;
        foreach (var (action,target) in combat.PlayerInputProbeCandidates())
        {
            var nativeTarget=target.Proxy==null?null:BattleCharaProxy.PtrAt(target.Proxy.Slot);
            if(nativeTarget==null || nativeTarget->EntityId!=target.EntityId || nativeTarget->GetGameObjectId().Id!=target.GameObjectId.Id || nativeTarget->DrawObject==null)
            {rejected.Add(new{action.Key,action.ActionId,Target=target.EntityId,Reason="Owned target is still streaming its native model."});continue;}
            var range=ActionManager.GetActionInRangeOrLoS(action.ActionId,(GameObject*)Plugin.ObjectTable.LocalPlayer!.Address,(GameObject*)nativeTarget);
            var targetCheckBefore=range;
            var autoFaceRequested=false;
            if(!ActionManager.CanUseActionOnTarget(action.ActionId,(GameObject*)nativeTarget))
            {rejected.Add(new{action.Key,action.ActionId,Target=target.EntityId,Reason="The native target permission gate refused this action."});continue;}
            var gate=manager->GetActionStatus(ActionType.Action,action.ActionId,target.GameObjectId.Id);
            if (gate!=0) { rejected.Add(new { action.Key,action.ActionId,Target=target.EntityId,NativeGate=gate });continue; }
            if(range!=0&&!autoFaceAttempted&&ActionManager.Addresses.AutoFaceTargetPosition.Value!=0)
            {
                autoFaceAttempted=true;autoFaceRequested=true;
                var position=new System.Numerics.Vector3(nativeTarget->Position.X,nativeTarget->Position.Y,nativeTarget->Position.Z);
                manager->AutoFaceTargetPosition(&position);
                range=ActionManager.GetActionInRangeOrLoS(action.ActionId,(GameObject*)Plugin.ObjectTable.LocalPlayer!.Address,(GameObject*)nativeTarget);
            }
            if(range!=0) {rejected.Add(new{action.Key,action.ActionId,Target=target.EntityId,TargetCheckBefore=targetCheckBefore,RangeOrLineOfSight=range,AutoFaceRequested=autoFaceRequested});continue;}
            var before=manager->LastUsedActionSequence;
            practiceJobInputRun=game.LastRun;
            var accepted=manager->UseAction(ActionType.Action,action.ActionId,target.GameObjectId.Id);
            return new { JobId=jobId,Level=level,action.Key,action.ActionId,TargetEntityId=target.EntityId,
                NativeGateStatus=gate,NativeTargetCheckBefore=targetCheckBefore,NativeTargetCheck=range,AutoFaceRequested=autoFaceRequested,
                NativeRequestAccepted=accepted,InputSubmitted=true,SequenceBefore=before,SequenceAfter=manager->LastUsedActionSequence,
                SourceEntityId=player.EntityId,RejectedCandidates=rejected,
                Scope="One source-ready direct damage input through native status, target permission and zero range-result gates; no forced position, rotation, unlock, resource or cooldown. Resolution requires independent telemetry; no automatic retry in this run." };
        }
        return new { JobId=jobId,Level=level,NativeRequestAccepted=false,InputSubmitted=false,RejectedCandidates=rejected,
            Scope="No source-ready owned damage candidate passed the native gate. No input was submitted; native range and unlock restrictions remain effective." };
    }
}
