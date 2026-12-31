#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal void BindPreparedNpc(double now)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!awaitingNpcBinding)
            throw new InvalidOperationException("NPC source was already bound.");
        awaitingNpcBinding = false;
        if (EncounterTargetProfile != null)
            encounterWorldOrigin = now;
        BindSource();
    }

    private void BindSource()
    {
        if (localPlayer && (selectedSummoner || job == "SCH") && transport is OwnedWorldCombatTransport petWorld)
            petWorld.ObserveEntryPet(source, job == "SCH" ? 28u : 27u);
        if (transport is ICombatMnkEarthTransport earth)
            earth.ConfigureMnkEarthSource(source, MnkEarthEnabled);
        InitializeDeathWorldAnchor();
        InitializeResurrectionMana();
        InitializeSourceLifeContext();
        InitializeFriendlyLinkBindings();
        InitializeHealingPayloadBindings();
        InitializeMultiCenterHealing();
        InitializeLinkedHealing();
        InitializeAuraHealing();
        InitializeSeraphism();
        InitializeWeaponRecovery();
        if (transport is ICombatPartyEffectTransport partyEffects)
            partyEffects.ConfigurePartyEffectStatuses(PartyStatusIds());
        if (EncounterPartyDefenseProfile != null)
            ((ICombatEncounterPartyDefenseTransport)transport).ConfigureEncounterPartyDefenseSource(source, EncounterPartyDefenseProfile, profile.Level);
        if (transport is ICombatSourceLifeObserver life)
            life.RegisterSourceLifeObserver(source, this, RetireUnreleasedSourceInputs);
    }

    private HashSet<uint> PartyStatusIds()
    {
        var statuses = PartyBuffCatalog().GetProperty("buffs").EnumerateArray()
            .Select(buff => buff.GetProperty("statusId").GetUInt32()).ToHashSet();
        foreach (var mitigation in PartyMitigationRules)
            statuses.Add(mitigation.StatusId);
        if (EncounterPartyDefenseProfile != null)
        {
            var jobId = CombatJobCatalog.Jobs.Single(entry => entry.Key == job).JobId;
            foreach (var rule in CombatEncounterPartyDefense.Rules)
                if (rule.JobId == jobId)
                    statuses.Add(rule.StatusId);
        }
        statuses.Add(CombatMantraRules.Embedded.Rule.StatusId);
        if (MnkEarthEnabled)
            statuses.Add(1182);
        return statuses;
    }
}
