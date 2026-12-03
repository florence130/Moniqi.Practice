#nullable enable
using System;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

internal sealed class PracticeBarrageProbe
{
    internal const string Profile = "cn-2026.10.06-training-barrage-probe90-v1";
    private object? run;
    private CombatActorToken? source,target;
    private double started;
    private ushort buffSequence;
    public string Stage { get; private set; } = "idle";
    public object Snapshot => new { Profile,Stage,Source=source,Target=target,Started=started,BuffSequence=buffSequence };

    internal bool CanStart(object? current) => current != null && !ReferenceEquals(run,current);
    internal bool AwaitingShot(object? current,double now) => ReferenceEquals(run,current) && Stage=="buff-confirmed" &&
        double.IsFinite(now) && now>=started && now-started<=8;

    internal void ReserveBuff(object current,CombatActorToken actor,CombatActorToken enemy,double now)
    {
        if (!CanStart(current) || !double.IsFinite(now) || now<0 || actor==enemy ||
            actor.WorldId!=enemy.WorldId || actor.Generation!=enemy.Generation)
            throw new InvalidOperationException("Barrage validation requires a fresh run and its owned player and dummy.");
        run=current;source=actor;target=enemy;started=now;Stage="buff-attempted";
    }

    internal void ConfirmBuff(bool accepted,ushort before,ushort after)
    {
        if (Stage!="buff-attempted") throw new InvalidOperationException("Barrage input outcome cannot be replayed.");
        buffSequence=after;
        Stage=accepted && after!=0 && before!=after ? "buff-confirmed" : "stopped";
    }

    internal void ReserveShot(object current,CombatActorToken actor,CombatActorToken enemy,double now,ushort lastSequence)
    {
        if (!AwaitingShot(current,now) || actor!=source || enemy!=target || lastSequence!=buffSequence)
        {
            Stage="stopped";
            throw new InvalidOperationException("Barrage validation stopped after expiry, changed ownership or intervening native input; no replay.");
        }
        Stage="arrow-attempted";
    }

    internal void ConfirmShot(bool accepted,ushort before,ushort after)
    {
        if (Stage!="arrow-attempted") throw new InvalidOperationException("Refulgent input outcome cannot be replayed.");
        Stage=accepted && after!=0 && before!=after ? "arrow-input-confirmed" : "stopped";
    }
}
