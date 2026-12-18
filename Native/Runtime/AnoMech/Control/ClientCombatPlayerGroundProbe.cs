#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    public CombatJobModelAction? PlayerGroundProbeAction(uint actionId)
    {
        if(!OwnsJobState||playerModel is not{Faulted:false}||playerModelFailure!=null||
            ConfirmedPracticeProfile?.JobId!=playerModelJob||playerModelActor?.Proxy is not{Exists:true})return null;
        var job=CombatJobCatalog.Find(playerModelJob)?.Key;
        if (actionId == CombatDsrLeyLinesRules.Action && playerModel.DsrLeyLinesProfile == null) return null;
        return job==null?null:SelectGroundProbeAction(playerModel.Actions(),ModelActionMetadata,job,actionId,ConfirmedPracticeProfile.Level);
    }

    internal static CombatJobModelAction? SelectGroundProbeAction(IReadOnlyList<CombatJobModelAction> actions,
        Func<uint,CombatJobActionMetadata?> metadata,string job,uint actionId,int level)
    {
        var action=actions.SingleOrDefault(a=>a.ActionId==actionId);
        if (job == "BLM" && level is 90 or 100 && actionId == CombatDsrLeyLinesRules.Action &&
            action is { Key: "LEY_LINES", Ready: true, ComboReady: true, Kind: "ability", HotbarEntry: true,
                DamagePotency: 0, HealingPotency: 0, CastSeconds: 0 } && CombatDsrLeyLinesRules.Metadata(metadata(actionId)))
            return action;
        var rule=CombatGroundEffectRules.Embedded.Placement(job,actionId,level);
        if(rule==null||action is not{Ready:true,ComboReady:true,DamagePotency:0}||action.Kind is not("ability" or "spell")||
            action.Key!=rule.PlacementKey||!action.HotbarEntry&&
            !actions.Any(slot=>slot.HotbarEntry&&(slot.ResolvedKey==action.Key||slot.LevelResolvedKey==action.Key))||
            metadata(actionId) is not{CastType:7} native||native.Range!=rule.PlacementRange)return null;
        return action;
    }
}
