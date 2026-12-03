#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private object? practiceAdloquiumRun;
    private int practiceAdloquiumAttempts;
    private bool CanValidatePracticeAdloquium=>completed==null&&WorldReady()&&game.Mode==SessionMode.Local&&
        game.ActiveScenario is DsrScenario&&game.LastRun is{Ended:false,Paused:false}&&
        practiceJob.ConfirmedProfile is{JobId:28,Level:90}&&Natives.UserActions.Enabled&&
        (!ReferenceEquals(practiceAdloquiumRun,game.LastRun)||practiceAdloquiumAttempts<2);

    private unsafe object ValidatePracticeAdloquium()
    {
        if(!CanValidatePracticeAdloquium||!PracticeJobInputIdle()||game.Player?.Proxy is not{ClassJob:28} player)
            throw new InvalidOperationException("The bounded Adloquium probe requires idle owned SCH90; at most two native inputs per run.");
        var target=game.World.Party.AllMembers().OfType<SimPartyNpc>().SingleOrDefault(a=>a.ClassJob==21&&!a.Dead);
        var manager=ActionManager.Instance();var native=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        if(target?.Proxy is not{Exists:true} recipient||manager==null||native==null||native->EntityId!=player.EntityId||
            ActionManager.Addresses.GetActionStatus.Value==0||ActionManager.Addresses.GetActionCost.Value==0)
            throw new InvalidOperationException("Owned player/WAR target or native input/cost query unavailable.");
        var gate=manager->GetActionStatus(ActionType.Action,185,recipient.GameObjectId.Id);
        var baseline=ActionManager.GetActionCost(ActionType.Action,185,1,0,0,0);
        var contextual=ActionManager.GetActionCost(ActionType.Action,185,1,0,1,0);
        if(gate!=0||baseline!=900||contextual!=900||native->Mana<900)
            throw new InvalidOperationException("The native Adloquium input/cost gate refused; status="+gate+"; cost="+contextual);
        if(!ReferenceEquals(practiceAdloquiumRun,game.LastRun)){practiceAdloquiumRun=game.LastRun;practiceAdloquiumAttempts=0;}
        var before=manager->LastUsedActionSequence;var mp=native->Mana;++practiceAdloquiumAttempts;
        var used=manager->UseAction(ActionType.Action,185,recipient.GameObjectId.Id);
        return new{Source="Bounded actual native Adloquium input; fixed owned WAR target, no forced status or arbitrary action/HP parameters",
            Attempt=practiceAdloquiumAttempts,ActionId=185,NativeRequestAccepted=used,NativeGateStatus=gate,SequenceBefore=before,SequenceAfter=manager->LastUsedActionSequence,
            SourceEntityId=player.EntityId,TargetId=recipient.GameObjectId.Id,TargetEntityId=recipient.EntityId,MpBefore=mp,MpImmediateAfter=native->Mana,
            NativeBaselineCost=baseline,NativeContextualCost=contextual,CastStarted=native->CastInfo.IsCasting,
            CastActionId=native->CastInfo.ActionId,CastSeconds=native->CastInfo.TotalCastTime,
            Scope="Actual native input. Observe resolution, MP debit, paired barrier and existing-barrier refusal separately; ordinary noncritical reference profile only."};
    }
}
