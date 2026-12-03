#nullable enable
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public interface ICombatMnk100IncomingTransport
{
    bool IsCurrentMnk100Incoming(CombatActorToken target,CombatMnk100Context context);
}

public sealed partial class OwnedWorldCombatTransport:ICombatMnk100IncomingTransport
{
    public bool IsCurrentMnk100Incoming(CombatActorToken target,CombatMnk100Context context) =>
        Ready&&IsFrameworkThread&&TryRead(target,out var actor,out _)&&actor is{Alive:true,LocalPlayer:true,Hostile:false}&&
        context.Stats.EntityId==target.EntityId&&Get(target).Proxy is ICombatMnk100IncomingReadback reader&&
        reader.ReadActualMnk100Incoming() is{} current&&CombatMnk100Profile.SameCurrentInputs(context,current.Stats)&&
        CombatMnk100Profile.Matches(current,current.Profile);
}
