namespace AnoMech.Core.Native.Interfaces;
public sealed record CombatNativeLifeReadback(byte Mode,uint Health,uint Mana,uint MaximumHealth,uint MaximumMana);
public interface ICombatLifeReadback
{
 bool TryReadCombatLife(out CombatNativeLifeReadback state);
}
