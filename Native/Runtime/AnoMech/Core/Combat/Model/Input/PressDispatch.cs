#nullable enable
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private JsonElement DispatchPress(in PressRequest request, uint actionId, in PressArea area,
        in PressSupport support, in PressModifiers modifiers)
    {
        try
        {
            if (modifiers.SourceHealingMagic)
                ObserveSourceHealingMagic(modifiers.Time);
            if (modifiers.ReceivedTargets != null)
                ObserveReceivedHealing(modifiers.Time);
            var targets = SourceTargetNumbers(request, actionId, modifiers.Salt);
            ProjectEncounterTargetEffects();
            return dispatch(new
            {
                op = "press",
                id,
                action = request.Action,
                sequence = request.Sequence,
                noHostileContact = modifiers.NoHostileContact,
                pepsis = support.Pepsis,
                targets,
                dsrColor = modifiers.Color90,
                painterCast = modifiers.PainterCast,
                healTargetCount = Math.Max(1, support.Recipients.Length),
                dsrLeyLines = area.LeyLines,
                groundInstance = area.GroundInstance,
                layeredRecipients = support.LayeredRecipients,
                dsrWhmTarget = support.WhiteMageTarget,
                friendlyLink = support.FriendlyLink,
                healingPayload = support.HealingPayload,
                petCommand = support.PetCommand,
                multiCenter = area.MultiCenter,
                aura = area.Aura,
                sourceHealingMagic = Array.Empty<string>(),
                sourceHealingMagicWindowed = modifiers.SourceHealingMagic,
                receivedTargets = modifiers.ReceivedTargets,
                fieldTargets = modifiers.FieldTargets,
                vitalTarget = support.VitalTarget,
                ownedActorToken = source.InstanceId.ToString("N")
            });
        }
        catch (Exception error)
        {
            Faulted = true;
            Failure = error.Message;
            throw;
        }
    }

    private int[] SourceTargetNumbers(in PressRequest request, uint actionId, SaltBurst? salt)
    {
        var targets = request.Healing ? new[] { 1 } : request.Targets.Select(target =>
            AssignEnemyNumber(target) ?? throw new InvalidOperationException("All source enemy slots remain active.")).ToArray();
        // Living Shadow targets its owner on input. Damage follows the owner's established enemy slot.
        if (request.Healing && LivingShadowEnabled && actionId == 16472 &&
            SummonEnemy is { } enemy && transport.TryRead(enemy, out var locked, out _) &&
            locked is { Alive: true, Targetable: true, Hostile: true } && enemyNumbers.TryGetValue(enemy, out var enemyIndex))
            targets = [enemyIndex];
        return salt is { Targets.Count: > 0 } ? salt.Targets.Keys.ToArray() : targets;
    }
}
