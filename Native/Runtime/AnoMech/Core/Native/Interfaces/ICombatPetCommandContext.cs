#nullable enable
namespace AnoMech.Core.Native.Interfaces;
public sealed record CombatPetCommandContext(uint OwnerEntityId,CombatPetIdentity? LookupPet,bool LocalPlayer,uint? BuddyEntityId,byte? BuddyPetRow,byte? Order,byte? Stance,string Reason)
{
    // A matching Buddy entry identifies the pet. Each action still has its own native conditions.
    public bool? LocalCarbuncleListed => LocalPlayer && LookupPet is { ModelCharaId: 411, SubKind: 2 } pet &&
        pet.OwnerEntityId == OwnerEntityId && pet.EntityId is not (0 or 0xE0000000) && BuddyPetRow.HasValue && BuddyEntityId.HasValue
        ? BuddyPetRow == 23 && BuddyEntityId == pet.EntityId
        : null;
}
public interface ICombatPetCommandContext
{
    CombatPetCommandContext ReadPetCommandContext(uint ownerEntityId);
}
