using System.Collections.Generic;
using System.Linq;
namespace AnoMech.Core.Combat;
public sealed record CombatShieldDefinition(uint ActionId,uint JobId,uint StatusId,int UnlockLevel,
    int DurationSeconds,int CooldownSeconds,int Radius,int MaxHealthNumerator,int MaxHealthDenominator,
    string Source,bool NativeValidated=false);
public static class CombatShieldDefinitions
{
    public const string DsrShakeProfile="cn-2026.10.06-dsr-war-shake90-v1";
    internal const string DivineVeil90="cn-2026.10.06-divine-veil90-v1";
    internal static readonly CombatPercentBarrierRule DivineVeilRule=new(19,3540,"DIVINE_VEIL",1362,90,10,30,true,PartyRadius:30);
    internal static readonly CombatPercentBarrierRule DsrShakeRule=new(21,7388,"SHAKE_IT_OFF",1457,90,15,30,true,PartyRadius:30);
    public const string Evidence="Sources/Combat/REVIEWED-SHAKE-SHIELD.md";
    public static bool TryGet(uint actionId,uint jobId,int level,out CombatShieldDefinition? definition)
    {
        definition=actionId==7388 && jobId==21 && level==90
            ? new(7388,21,1457,68,30,90,30,15,100,Evidence) : null;
        return definition!=null;
    }
    public static bool TryComputeBaseline(CombatShieldDefinition definition,uint targetMaxHealth,
        IReadOnlyCollection<ushort>? sourceStatuses,bool completeContext,int consumedBuffCount,
        out uint shieldHp,out string reason)
    {
        shieldHp=0;
        if(!TryGet(definition.ActionId,definition.JobId,90,out var reviewed)||definition!=reviewed ||
            !completeContext || sourceStatuses==null || sourceStatuses.Any() || consumedBuffCount!=0 || targetMaxHealth==0)
        {reason="Only a complete zero-source-status, zero-consumed-buff level90 Shake shield component is reviewed.";return false;}
        shieldHp=(uint)((ulong)targetMaxHealth*15/100);
        reason="Target maxHP shield component only; direct heal and regen are separate unsupported components here. Native floor/application uncalibrated.";
        return true;
    }
}
