#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

// One ruleset, one effective level per actor. The caller supplies equipment, clocks and
// target admission. No duty, phase or training identity participates in job selection.
internal sealed class CombatSyncedJob
{
    internal CombatJobIdentity Job { get; }
    internal CombatNumericProfile Numeric { get; }
    internal CombatHitAttributes Attributes { get; }
    internal CombatAutoAttackProfile? Weapon { get; }
    private readonly DirectFormula formula;
    private readonly CombatAttributeSnapshot? frame;
    private readonly CombatMedicineProfile? medicine;
    private readonly CombatPetOwnerStats? petOwner;
    private readonly int? piety;
    private readonly bool player;
    private readonly bool captured;
    internal CombatJobSync Contract { get; }
    private bool Synced90 => Contract == CombatJobSync.Level90Item605V1;
    private static bool InheritsOwner90(uint job, bool player) => job == 27 || player && job is 31 or 32;

    private CombatSyncedJob(uint job, CombatNumericProfile numeric, CombatHitAttributes attributes,
        DirectFormula formula, CombatAutoAttackProfile? weapon, bool player, CombatMedicineProfile? medicine,
        CombatAttributeSnapshot? frame = null, bool captured = false, int? piety = null, CombatPetOwnerStats? petOwner = null)
    {
        Job = CombatJobCatalog.Find(job) ?? throw new InvalidOperationException("Unknown combat job.");
        Numeric = numeric;
        Contract = CombatJobContracts.ForLevel(numeric.Level);
        Attributes = attributes;
        this.formula = formula;
        Weapon = weapon;
        this.player = player;
        this.medicine = medicine;
        this.frame = frame;
        this.captured = captured;
        this.piety = piety;
        this.petOwner = petOwner;
        CombatHitSettlement.ValidateProfile(Synced90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100, numeric);
        CombatHitSettlement.ValidateAttributes(attributes, numeric);
    }

    internal static CombatSyncedJob Preset90(NpcCombatPreset preset, IReadOnlyList<uint> jobs, bool player)
    {
        var job = preset.JobId;
        if (!NpcCombatPresets.TryGet(job, out var original) || original == null)
            throw new InvalidOperationException("Missing level 90 equipment.");
        // A plain player preset has no party bonus. An unconfigured standalone NPC retains
        // its existing scripted weapon timing. Composed presets must match the actual roster.
        var frame = preset.Profile == original.Profile
            ? player ? CombatAutoAttackProfiles.PracticeWeaponFrame(preset) : null
            : CombatAutoAttackProfiles.ConfiguredWeaponFrame(preset, jobs);
        var inherits = frame != null && InheritsOwner90(job, player);
        if (inherits) frame = CombatConfiguredPartyAttributes.PresetPetOwner(frame!, preset);
        var medicine = inherits ? CombatMedicineProfile.FromSnapshot(frame!) : CombatMedicineProfile.FromNpc(preset);
        return new(job, preset.Profile, new(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination,
            preset.SkillSpeed, preset.SpellSpeed), preset.Action.Formula, CombatAutoAttackProfiles.Find(job), player, medicine, frame);
    }

    internal static CombatSyncedJob Equipped90(CombatActualDsrProfile gear, DirectFormula formula, bool enableMedicine = true)
    {
        var frame = gear.Attributes;
        return new(frame.JobId, frame.Numeric, frame.HitAttributes, formula, gear.AutoAttack, true,
            enableMedicine ? CombatMedicineProfile.FromSnapshot(frame) : null, frame, captured: true);
    }

    internal static CombatSyncedJob Preset100(CombatJobIdentity job, bool player)
    {
        var gear = CombatGear100.For(job.JobId);
        var pet = job.Key switch
        {
            "SMN" => CombatGear100.SummonerOwner,
            "MCH" => CombatGear100.MachinistQueenOwner,
            "DRK" => CombatGear100.DarkKnightShadowOwner,
            _ => null
        };
        return Gear100(job.JobId, CombatGear100.Numeric(gear),
            new(gear.CriticalHit, gear.DirectHit, gear.Determination, gear.SkillSpeed, gear.SpellSpeed),
            CombatGear100.Weapon(gear), gear.Piety, gear.MedicineItem, pet, player);
    }

    internal static CombatSyncedJob Gear100(uint job, CombatNumericProfile numeric, CombatHitAttributes attributes,
        CombatAutoAttackProfile? weapon, int piety, uint medicineItem, CombatPetOwnerStats? petOwner, bool player)
    {
        if (numeric.Level != 100 || numeric.WeaponDamage != 146 ||
            weapon != null && (weapon.PhysicalDamage != numeric.WeaponDamage || weapon.DelayMilliseconds <= 0) ||
            (petOwner != null && petOwner.Job != job) ||
            (job is 27 or 31 or 32) != (petOwner != null))
            throw new InvalidOperationException("The level 100 gear and pet owner must match the selected job.");
        var formula = CombatJobCatalog.Find(job)?.Role is "healer" or "caster" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
        var medicine = medicineItem == 0 ? null : new CombatMedicineProfile(numeric, attributes, job, medicineItem);
        return new(job, numeric, attributes, formula, weapon, player, medicine, piety: piety, petOwner: petOwner);
    }

    // Obtain each stream once. Stream names and seeds stay with the run, including old replays.
    internal CombatHitSettlementContext Settlement(Func<string, Rng> stream, bool managed = false)
    {
        Func<CombatHitRolls> Hits(string channel)
        {
            var draw = new Func<double>(stream(channel).NextDouble);
            return () => CombatHitRolls.Draw(draw);
        }
        Func<CombatHealingRolls> Heals(string channel)
        {
            var draw = new Func<double>(stream(channel).NextDouble);
            return () => CombatHealingRolls.Draw(draw);
        }
        var sync = Synced90;
        var heal = player || !sync;
        var auto = sync ? frame != null : Weapon != null;
        var pet = sync ? frame != null && InheritsOwner90(Job.JobId, player) : petOwner != null;
        var timeline = captured || sync && pet ? new CombatAttributeTimeline(frame!, medicine) : null;
        var barrage = auto && Job.Key == "BRD";
        var dream = (player || !sync) && Job.Key == "NIN";
        // Standalone callers retain the original combined modifier. Select both shadow shapes together.
        var bunshin = managed && player && Job.Key == "NIN" &&
            (sync ? frame != null : CombatBunshinSettlement.RecordedOwner(Numeric, Weapon));
        var summoner = pet && Job.Key == "SMN";
        return new(sync ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100, Attributes, Hits("hits"),
            Medicine: timeline == null ? medicine : null, Timeline: timeline,
            HealingProfileId: !heal ? null : sync ? CombatHealingSettlement.Level90 : CombatHealingSettlement.Level100,
            HealingRoll: heal ? Heals("heals") : null,
            PeriodicProfileId: sync ? CombatPeriodicSettlement.Level90 : CombatPeriodicSettlement.Level100,
            PeriodicDamageRoll: Hits("ticks"), PeriodicHealingRoll: heal ? Heals("hot") : null,
            AutoProfileId: !auto ? null : sync ? CombatAutoSettlement.Level90 : CombatAutoSettlement.Level100,
            AutoRoll: auto ? Hits("swings") : null, PresetAutoAttributes: timeline == null ? frame : null,
            Weapon100: sync ? null : Weapon,
            PetProfileId: !pet ? null : summoner ? (sync ? CombatSmnPetSettlement.Level90 : CombatSmnPetSettlement.Level100)
                : sync ? CombatPetSettlement.Level90 : CombatPetSettlement.Level100,
            PetRoll: pet ? Hits(Job.Key switch { "DRK" => "shadow", "MCH" => "queen", _ => "summoner" }) : null,
            SmnAutoApplicationProfileId: summoner ? $"cn-2026.10.06-smn-auto-application{Numeric.Level}-v1" : null,
            RecordedSummonerOwner: summoner ? petOwner : null, RecordedShadowOwner: Job.Key == "DRK" ? petOwner : null,
            RecordedQueenOwner: Job.Key == "MCH" ? petOwner : null,
            BarrageProfileId: !barrage ? null : sync ? CombatBarrageSettlement.Level90 : CombatBarrageSettlement.Level100,
            BarrageRoll: barrage ? Hits("barrage") : null,
            DreamProfileId: !dream ? null : sync ? CombatDreamSettlement.Level90 : CombatDreamSettlement.Level100,
            DreamRoll: dream ? Hits("dream") : null,
            BunshinProfileId: !bunshin ? null : sync ? CombatBunshinSettlement.Level90 : CombatBunshinSettlement.Level100,
            BunshinRoll: bunshin ? Hits("bunshin") : null);
    }

    internal CombatJobModelBridge Create(Func<object, JsonElement> dispatch, ICombatResolutionTransport transport,
        Func<uint, CombatJobActionMetadata?> metadata, Action<CombatResolutionResult> completed, string id,
        CombatActorToken source, CombatJobNativeData data, bool localPlayer, Func<string, Rng> stream,
        Func<long> revision, string? targetProfile = null, double? targetOrigin = null)
    {
        var job = Job.Key;
        var sync = Synced90;
        if (transport is OwnedWorldCombatTransport { JobSync: not CombatJobSync.Standalone } owned &&
            owned.JobSync != Contract)
            throw new InvalidOperationException("Combatant and world use different level sync rules.");
        data = Contract.Rules(data);
        var settlement = Settlement(stream, managed: true);
        var a = Attributes;
        object stats = piety is { } value
            ? new { skillSpeed = a.SkillSpeed, spellSpeed = a.SpellSpeed, determination = a.Determination, criticalHit = a.CriticalHit, directHit = a.DirectHit, piety = value }
            : new { skillSpeed = a.SkillSpeed, spellSpeed = a.SpellSpeed, determination = a.Determination, criticalHit = a.CriticalHit, directHit = a.DirectHit };
        if (sync && CombatDsrDragoonNativeRules.Supports(job, 90))
            data = data.WithDsrDragoonStatus90(job, 90, CombatDsrDragoonNativeRules.Profile90);
        return new(dispatch, transport, metadata, completed, id, job, source, Numeric, formula, stats, data,
            localPlayer: localPlayer, autoAttack: Weapon, hitSettlement: settlement,
            autoApplicationProfile: settlement.AutoProfileId == null ? null : sync ? CombatJobModelBridge.AutoApplication90 : CombatJobModelBridge.AutoApplication100,
            encounterTargetProfile: targetProfile, encounterWorldOrigin: targetOrigin, sourceRevision: revision,
            enemyAreaMitigationProfile: sync && CombatEnemyAreaMitigation.Supports(job, 90) ? CombatEnemyAreaMitigation.Profile90 : null,
            roleResistanceProfile: CombatRoleResistance.For(job, Numeric.Level) == null ? null : CombatRoleResistance.ProfileFor(Numeric.Level),
            encounterPartyDefenseProfile: CombatEncounterPartyDefense.ProfileFor(Job.JobId, Numeric.Level),
            tankStatusProfile: sync && CombatDsrTankStatusRules.Supports(job, 90) ? CombatDsrTankStatusRules.Profile90 : null,
            dsrHealerSupportProfile: sync && CombatDsrHealerSupportRules.Supports(job, 90) ? CombatDsrHealerSupportRules.Profile90 : null,
            dsrLeyLinesProfile: job != "BLM" ? null : sync ? CombatDsrLeyLinesRules.Profile90 : CombatDsrLeyLinesRules.Profile100,
            dsrPetBarrierProfile: sync && job == "SCH" ? CombatHealerBarrierRules.DsrPetStacking90 : null,
            dsrShakeProfile: sync && job == "WAR" ? CombatShieldDefinitions.DsrShakeProfile : null,
            selectedDsrCaster: sync, remotePlayer90: sync && player && !localPlayer,
            remotePlayer100: !sync && player && !localPlayer, edenSheltronProfile: !sync && job == "PLD" ? CombatJobModelBridge.HolySheltron100 : null,
            bardProfile: !sync && job == "BRD" ? CombatBardSongPolicy.Level100 : null,
            jobRotationProfile: sync ? null : CombatJobActionPolicy.Level100Rotation(job));
    }
}
