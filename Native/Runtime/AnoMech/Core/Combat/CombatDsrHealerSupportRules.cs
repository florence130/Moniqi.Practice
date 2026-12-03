#nullable enable
using System;
namespace AnoMech.Core.Combat;

public static class CombatDsrHealerSupportRules
{
    public const string Profile90="cn-2026.10.06-dsr-whm-support90-v1";
    public const uint BenisonAction=7432, AquaveilAction=25861;
    public const ushort BenisonStatus=1218, AquaveilStatus=2708;
    public const int BenisonPotency=500;
    public static bool Supports(string job,int level)=>job=="WHM"&&level==90;
    public static bool ProtectsCancellation(string action)=>action is "DIVINE_BENISON" or "AQUAVEIL" or "TEMPERANCE";
    public static void Validate(string profile,string job,int level)
    {
        if(profile!=Profile90||!Supports(job,level))throw new InvalidOperationException("DSR WHM support requires its independent WHM90 contract.");
    }
}
