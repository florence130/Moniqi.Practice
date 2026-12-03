#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.EnemyActions;

public enum EnemyControlDisposition { Unreviewed, Immune, Susceptible }
public sealed record EnemyStunResistance(int[] DurationPercent, float ResetSeconds, string Evidence);
public sealed record EnemyCrowdControlProfile(EnemyControlDisposition Stun, EnemyControlDisposition Slow, string Evidence,
    EnemyStunResistance? StunResistance = null);
public enum EnemyActionSpeedKind { Weaponskill, Spell, AutoAttack }
public sealed record EnemyActionCadence(EnemyActionSpeedKind Kind, string RecastGroup, float RecastSeconds, string Evidence);

internal sealed class EnemyCrowdControl(SimEnemy target)
{
    private sealed record SlowGrant(SimStatus Status, long Revision, int Percent);
    private readonly Dictionary<GameObjectId,SlowGrant> slowGrants=[];
    private int stunApplications;
    private double stunResistanceUntil;

    public float ActionTimeFactor
    {
        get
        {
            if (target.Proxy is not ICombatStatusReadback reader || reader.ReadCombatStatuses() is not{} native) return 1;
            var active=slowGrants.Where(p=>p.Value.Status.IsActive&&p.Value.Status.Revision==p.Value.Revision&&
                ReferenceEquals(target.FindStatus(9,p.Key),p.Value.Status)&&p.Value.Status.Stacks==p.Value.Percent&&
                native.Count(s=>s.StatusId==9&&s.SourceEntityId==p.Key.ObjectId&&s.Param==p.Value.Percent&&
                    float.IsFinite(s.RemainingTime)&&s.RemainingTime>0&&Math.Abs(s.RemainingTime-p.Value.Status.RemainingTime)<.2)==1).ToArray();
            return active.Length==1&&native.Count(s=>s.StatusId==9)==1 ? 1+active[0].Value.Percent/100f : 1;
        }
    }

    public bool ApplySlow(GameObjectId provider, int percent, float duration, out string reason)
    {
        reason=Admission(target.SpawnConfig.CrowdControl?.Slow);
        if (target.SpawnConfig.CrowdControl is not{Slow:EnemyControlDisposition.Susceptible} policy ||
            string.IsNullOrWhiteSpace(policy.Evidence)) return false;
        if (percent!=20||duration!=15||provider.ObjectId is 0 or 0xE0000000||!target.IsAlive())
        { reason="Slow requires a living exact target and the reviewed20%/15s retaliation.";return false; }
        var existing=target.ActiveStatuses.Where(s=>s.StatusId==9&&s.IsActive).ToArray();
        if (existing.Any(s=>s.SourceObject!=provider||!slowGrants.TryGetValue(provider,out var prior)||
            !ReferenceEquals(prior.Status,s)||s.Revision!=prior.Revision))
        { reason="An unowned or conflicting Slow cannot be replaced by retaliation.";return false; }
        var status=target.AddStatus(9,duration,percent,true,provider);
        if(status==null){reason="The target did not admit Slow.";return false;}
        slowGrants[provider]=new(status,status.Revision,percent);
        target.Tick(0);
        reason="Confirmed physical retaliation applied20% Slow for15s under the target's explicit susceptibility.";
        return true;
    }

    public bool ApplyStun(GameObjectId provider, float duration, double now, out string reason)
    {
        reason=Admission(target.SpawnConfig.CrowdControl?.Stun);
        if(target.SpawnConfig.CrowdControl is not{Stun:EnemyControlDisposition.Susceptible} policy||
            string.IsNullOrWhiteSpace(policy.Evidence))return false;
        var resistance=policy.StunResistance;
        if(resistance==null||string.IsNullOrWhiteSpace(resistance.Evidence)||!float.IsFinite(resistance.ResetSeconds)||resistance.ResetSeconds<=0||
            resistance.DurationPercent.Length==0||resistance.DurationPercent[0]!=100||
            resistance.DurationPercent.Any(p=>p is <0 or >100)||duration!=3||!double.IsFinite(now)||provider.ObjectId is 0 or 0xE0000000||!target.IsAlive())
        {reason="Stun requires explicit target resistance/reset evidence and its reviewed3s action.";return false;}
        if(now>=stunResistanceUntil)stunApplications=0;
        var factor=resistance.DurationPercent[Math.Min(stunApplications,resistance.DurationPercent.Length-1)];
        if(factor==0){reason="The target's explicit diminishing resistance currently prevents Stun.";return false;}
        var status=target.AddStatus(2,duration*factor/100f,1,true,provider);
        if(status==null){reason="The target did not admit Stun.";return false;}
        stunApplications++;
        stunResistanceUntil=now+resistance.ResetSeconds;
        target.CancelCast(CastCancelReason.Interrupted);
        target.StopMoving();
        target.Tick(0);
        reason="Stun applied with the target's explicit diminishing-duration rule; the current cast and release were cancelled.";
        return true;
    }

    private static string Admission(EnemyControlDisposition? disposition)=>disposition==EnemyControlDisposition.Immune?
        "The target is explicitly immune to this control effect.":"Target control susceptibility is unreviewed; no status or encounter clock was changed.";
}
