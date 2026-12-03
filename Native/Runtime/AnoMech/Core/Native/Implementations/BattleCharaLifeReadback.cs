using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Core.Native.Implementations;
internal sealed unsafe partial class BattleCharaProxy:ICombatLifeReadback
{
 public bool TryReadCombatLife(out CombatNativeLifeReadback state)
 {var actor=Ptr;state=actor==null?new(0,0,0,0,0):new((byte)actor->Mode,actor->Health,actor->Mana,actor->MaxHealth,actor->MaxMana);return actor!=null;}
}
