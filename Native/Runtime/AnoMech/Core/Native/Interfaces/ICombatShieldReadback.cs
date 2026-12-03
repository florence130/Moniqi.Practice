namespace AnoMech.Core.Native.Interfaces;

/// <summary>Optional native HUD shield observation. Null means unavailable; the byte is not an exact HP amount.</summary>
public interface ICombatShieldReadback
{
    byte? ReadCombatShieldPercent();
}
