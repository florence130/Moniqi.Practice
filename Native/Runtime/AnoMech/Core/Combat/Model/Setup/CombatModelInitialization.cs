#nullable enable

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    internal CombatJobModelBridge(CombatModelHost host, CombatModelSource actor, CombatModelProfiles rules)
    {
        dispatch = host.Dispatch;
        transport = host.Transport;
        metadata = host.Metadata;
        sourceRevision = host.Revision;
        var notify = host.Completed;
        completed = receipt => notify(deliveringSequence == 0
            ? receipt
            : receipt with { IssuedSequence = deliveringSequence });

        id = actor.Id;
        source = actor.Actor;
        job = actor.Job;
        originalProfile = actor.Numeric;
        damageFormula = actor.Formula;
        hitSettlement = actor.Settlement;
        autoAttack = actor.Weapon;
        localPlayer = actor.Binding == CombatSeatBinding.LocalPlayer;
        awaitingNpcBinding = actor.Binding == CombatSeatBinding.PreparedNpc;
        ownedMnk100 = actor.Monk != null;
        var stats = actor.EffectiveStats();
        CombatModelValidation.Validate(actor, rules, transport);
        ConfigureDsrLeyLines(rules.LeyLines, job, profile.Level, hitSettlement, transport, actor.Native);
        CombatSettlementValidation.Validate(actor, rules, transport, stats);
        if (actor.Native?.DsrDragoonStatusProfile is { } dragoon)
            CombatDsrDragoonNativeRules.Validate(dragoon, job, profile.Level);
        CombatModelValidation.ValidateRotation(actor, rules, transport);
        if (profile.GameVersion != "2026.10.06.0000.0000")
            throw new InvalidOperationException("The source model and native numeric profile need an explicit matching version adapter.");

        AutoApplicationProfile = rules.AutoApplication;
        enemyAreaMitigationProfile = rules.EnemyMitigation;
        roleResistanceProfile = rules.Resistance;
        EncounterTargetProfile = rules.TargetEffects;
        encounterWorldOrigin = rules.WorldOrigin ?? 0;
        EncounterPartyDefenseProfile = rules.PartyDefense;
        TankStatusProfile = rules.TankStatus;
        DsrHealerSupportProfile = rules.HealerSupport;
        DsrShakeProfile = rules.Shake;
        DsrPetBarrierProfile = rules.PetBarrier;
        SheltronProfile100 = rules.Sheltron;
        BardProfile = rules.Bard;
        JobRotationProfile = rules.Rotation;
        if (job == "PLD" && profile.Level == 90 && TankStatusProfile == CombatDsrTankStatusRules.Profile90 &&
            actor.Native != null && hitSettlement?.ProfileId == CombatHitSettlement.Level90 &&
            transport is OwnedWorldCombatTransport party && party.JobSync.IsLevel90())
            DivineVeil90Profile = CombatShieldDefinitions.DivineVeil90;

        var remote = actor.Binding == CombatSeatBinding.RemotePlayer;
        selectedJob90 = rules.SelectedJob90 && profile.Level == 90;
        selectedManual90 = (localPlayer || remote) && selectedJob90;
        manualSeat = localPlayer || selectedManual90 || remote && profile.Level == 100;
        selectedMonkEarth100 = JobRotationProfile == CombatJobActionPolicy.Monk100 && job == "MNK" && profile.Level == 100;
        selectedSummoner = job == "SMN" && (UsesLevel80JobRules || selectedJob90 ||
            profile.Level == 100 && hitSettlement?.PetProfileId == CombatSmnPetSettlement.Level100 &&
            transport is OwnedWorldCombatTransport { UsesLevel100Rules: true });
        tracksSummons = selectedSummoner || CombatTimedSummonRules.Embedded.SupportsJob(job);
        roleDebuff = SelectRoleDebuff();
        nativeData = actor.Native;
        nativeData = ProjectNativeData(nativeData);
        friendlyParty = [source];
        singleHealingTarget = source;
        if (job == "DNC")
            partnerBinding = new(source, token => transport.TryRead(token, out var member, out _) &&
                member is { PartyMember: true, Hostile: false });
        snapshot = CreateNumericSession(SessionRequest(stats));
        if (!awaitingNpcBinding)
            BindSource();
    }
}
