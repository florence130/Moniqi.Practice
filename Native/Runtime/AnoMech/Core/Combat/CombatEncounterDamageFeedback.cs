#nullable enable
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal const string EncounterHealthDamageBasis = "existing-duty-post-mitigation-health-v1";
    internal const string PeriodicHealthDamageBasis = "confirmed-status-tick-health-v1";
    internal System.Func<ActionActorSnapshot?>? EncounterFriendlyDamageRecipient { get; set; }

    internal bool ConfirmEncounterDamage(EnemyDamageConfirmation confirmation)
    {
        var permittedAlly = confirmation.SourcePermit?.Permits(world, confirmation) == true;
        var permittedRecipient = confirmation.Target.Actor is ISimPartyMember ||
            EncounterFriendlyDamageRecipient?.Invoke() is { IsCurrent: true } ally &&
            ReferenceEquals(ally.Actor, confirmation.Target.Actor) && ReferenceEquals(ally.Proxy, confirmation.TargetProxy);
        if (!Ready || !confirmation.IsCurrent(world) || confirmation.WorldTime != world.Events.Elapsed ||
            confirmation.Source.Actor is not SimEnemy caster || !caster.SpawnConfig.IsHostile && !permittedAlly ||
            !permittedRecipient || confirmation.GlobalSequence == 0 ||
            confirmation.HealthAfter > confirmation.HealthBefore ||
            confirmation.HealthBefore - confirmation.HealthAfter > confirmation.NominalHealthDamage ||
            !TryBind(confirmation.Source.Actor, out var source) || !TryBind(confirmation.Target.Actor, out var target)) return false;
        var kind = confirmation.Kind switch
        {
            DamageKind.Physical => IncomingDamageType.Physical,
            DamageKind.Magic => (IncomingDamageType?)IncomingDamageType.Magical,
            _ => null
        };
        ConfirmIncomingDamageCore(confirmation.ExecutionId, source!, target!, confirmation.ActionId,
            confirmation.GlobalSequence, confirmation.TargetIndex, confirmation.HealthBefore, confirmation.HealthAfter,
            confirmation.NominalHealthDamage, 0, confirmation.Protected, kind, false, confirmation.PeriodicApplication.HasValue ? PeriodicHealthDamageBasis : EncounterHealthDamageBasis, permittedAlly);
        return true;
    }
}
