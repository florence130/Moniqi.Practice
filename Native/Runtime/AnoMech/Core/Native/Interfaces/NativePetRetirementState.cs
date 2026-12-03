#nullable enable
namespace AnoMech.Core.Native.Interfaces;

public sealed record NativePetRetirementState(int Pending, string? Failure)
{
    public bool Clear => Pending == 0 && Failure == null;
    public string? BlockReason => Failure != null ? "Owned summon retirement failed: " + Failure :
        Pending > 0 ? $"Waiting for {Pending} owned summon retirements." : null;
    public static NativePetRetirementState Capture() => Natives.BattleCharas is ICombatPetRetirement pets
        ? new(pets.PendingPetRetirements, pets.PetRetirementFailure) : new(0, null);
}
