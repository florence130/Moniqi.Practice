namespace AnoMech.Core.Native.Interfaces;

// The Action-sheet columns the sim reads. Omen paths are the Omen sheet's raw Path (usually a bare
// name under vfx/omen/eff/); null when the action has none.
public sealed record ActionRow(
    uint Id,
    string Name,
    float CastSeconds,
    CastType CastType,
    byte EffectRange,
    byte XAxisModifier,
    string? OmenPath,
    string? OmenAltPath,
    uint ActionCategory,
    bool CanTargetSelf,
    bool CanTargetParty,
    sbyte AttackType,
    // Aimed at a ground point: the server's ActionEffect then carries no animation target.
    bool TargetArea,
    bool IsPlayerAction,
    byte ClassJobLevel = 0)
{
    public uint Icon { get; init; }
    internal static bool UsesChannelTimeline(uint actionId) => actionId is 3613 or 7385;
    internal (ushort Id, string Key)? ReleaseTimeline { get; init; }
    public bool IsPvP { get; init; }
    public bool CanTargetHostile { get; init; }
    public int Range { get; init; }
    public float RecastSeconds { get; init; }
    public byte CooldownGroup { get; init; }
    public byte AdditionalCooldownGroup { get; init; }
    public byte MaxCharges { get; init; }
}
