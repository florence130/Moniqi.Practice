namespace AnoMech.Core.SimObjects;
public sealed record NpcAppearance(ulong MainHand = 0, ulong OffHand = 0, uint[]? Equipment = null, byte[]? Customize = null);
