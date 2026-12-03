using System;

namespace AnoMech.Core.Combat;

public sealed record CombatActorToken(Guid WorldId, long Generation, Guid InstanceId, uint EntityId, ulong GameObjectId);
