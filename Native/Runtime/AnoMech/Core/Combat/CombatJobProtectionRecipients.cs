#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string, (uint Action, float Radius, bool Party)> protectionInputs = [];
    private readonly Dictionary<string, (uint Action, HashSet<CombatActorToken> Members)> releaseRecipients = [];

    private void PrepareProtectionRecipients(string sequence, CombatJobModelAction skill, CombatJobActionMetadata row, bool healing)
    {
        var action = skill.ActionId;
        if (job == "SCH" && action == 185 && friendlySequences[sequence] is [var donor])
        {
            // A native weave may arrive while the previous cast still awaits
            // its completion callback. Bind it to this press, never the next one.
            releasedAdloquium = (sequence, donor);
            pendingDeployment = null;
        }
        var defense = PartyMitigationRules.Any(rule => rule.Job == job && rule.ActionId == action) ||
            EncounterPartyDefenseProfile != null && CombatEncounterPartyDefense.Rules.Any(rule => rule.ActionId == action);
        if (defense && OwnedWorldCombatTransport.PartyEffectRadius(action, row) is { } radius)
            protectionInputs[sequence] = (action, radius, true);
        else if (healing && (skill.LayeredBarrier || action == 3540 && DivineVeil90Profile != null ||
            action == 7388 && DsrShakeProfile != null || job is ("SCH" or "SGE") &&
            CombatHealerBarrierRules.LoadEmbedded().ContainsAction(job == "SCH" ? 28u : 40u, action)))
            protectionInputs[sequence] = (action, row.EffectiveRange, false);
    }

    private void CaptureProtectionRecipients(string sequence)
    {
        if (!protectionInputs.Remove(sequence, out var input)) return;
        var members = new HashSet<CombatActorToken>();
        releaseRecipients[sequence] = (input.Action, members);
        if (!transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return;
        var candidates = input.Party ? inputParties[sequence] : friendlySequences[sequence];
        foreach (var target in candidates)
            if (SameRecipientLife(sequence, target) && transport.TryRead(target, out var member, out _) &&
                member is { Alive: true, PartyMember: true, Hostile: false } &&
                Vector3.Distance(caster.Position, member.Position) <= input.Radius + caster.HitboxRadius + member.HitboxRadius)
                members.Add(target);
    }

    private bool? ProtectionRecipient(string? sequence, uint action, CombatActorToken target) =>
        sequence != null && releaseRecipients.TryGetValue(sequence, out var snapshot) && snapshot.Action == action
            ? snapshot.Members.Contains(target) : null;
}
