using System;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.EnemyActions;

internal sealed record EnemyDamageConfirmation(Guid ExecutionId, uint ActionId, uint GlobalSequence, byte TargetIndex,
    DamageEventContext Context, double WorldTime, DamageActorIdentity Source, IBattleCharaProxy SourceProxy, long SourceLifeRevision,
    DamageActorIdentity Target, IBattleCharaProxy TargetProxy, long TargetLifeRevision,
    uint HealthBefore, uint HealthAfter, uint MaxHealth, uint NominalHealthDamage, bool Protected, DamageKind? Kind,
    EnemyDamageSourcePermit? SourcePermit = null, uint BeforePartyDefense = 0, Guid? PeriodicApplication = null,
    uint? ShieldAbsorbed = null, uint? BeforeMitigation = null, double? ResolvedAt = null)
{
    internal bool IsCurrent(SimWorld world) => Context == world.DamageContext &&
        ReferenceEquals(Source.Actor.Proxy, SourceProxy) && SourceProxy.Exists &&
        Source.Actor.LifeRevision == SourceLifeRevision &&
        SourceProxy.EntityId == Source.EntityId && SourceProxy.GameObjectId.Id == Source.GameObjectId &&
        ReferenceEquals(Target.Actor.Proxy, TargetProxy) && TargetProxy.Exists &&
        TargetProxy.EntityId == Target.EntityId && TargetProxy.GameObjectId.Id == Target.GameObjectId &&
        Target.Actor.LifeRevision == TargetLifeRevision && TargetProxy.Health == HealthAfter &&
        TargetProxy.MaxHealth == MaxHealth && Target.Actor.PracticeProtected == Protected;
}
