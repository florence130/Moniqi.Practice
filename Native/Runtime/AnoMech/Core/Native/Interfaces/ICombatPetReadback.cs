#nullable enable
using System.Collections.Generic;
namespace AnoMech.Core.Native.Interfaces;
public sealed record CombatPetIdentity(uint EntityId,uint OwnerEntityId,uint ModelCharaId,byte SubKind);
public interface ICombatPetReadback
{
    CombatPetIdentity? ReadPetIdentity();
}
public interface ICombatPetRegistry
{
    IReadOnlyList<CombatPetIdentity>? ReadOwnedPets(uint ownerEntityId);
}
public sealed record CombatPetSpawnOwnership(uint OwnerEntityId,uint PetRowId);

public sealed record CombatPetRetirementRequest(int Slot,uint EntityId,uint OwnerEntityId,uint ModelCharaId);
public interface ICombatPetRetirement
{
    int PendingPetRetirements {get;}
    string? PetRetirementFailure {get;}
    bool HasPendingPetOwner(uint ownerEntityId);
    void RetirePendingPet(CombatPetRetirementRequest request);
    void TickPetRetirements();
}
