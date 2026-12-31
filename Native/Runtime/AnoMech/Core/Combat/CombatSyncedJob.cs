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
    private bool Synced80 => Contract.IsLevel80();
    private bool Synced90 => Contract.IsLevel90();
    private static bool InheritsOwner90(uint job, bool player) => job == 27 || player && job is 31 or 32;

    private CombatSyncedJob(CombatJobSync contract, uint job, CombatNumericProfile numeric, CombatHitAttributes attributes,
        DirectFormula formula, CombatAutoAttackProfile? weapon, bool player, CombatMedicineProfile? medicine,
        CombatAttributeSnapshot? frame = null, bool captured = false, int? piety = null, CombatPetOwnerStats? petOwner = null)
    {
        Job = CombatJobCatalog.Find(job) ?? throw new InvalidOperationException("Unknown combat job.");
        Numeric = numeric;
        Contract = contract;
        if (contract.IsLevel80() ? numeric.Level != 80 || frame != null && CombatJobContracts.ForEquipment80(frame) != contract
            : contract.IsLevel90() ? numeric.Level != 90 || frame != null && CombatJobContracts.ForEquipment90(frame) != contract
                || contract == CombatJobSync.Level90Item635V1 && frame == null
            : !contract.IsLevel100() || numeric.Level != 100)
            throw new InvalidOperationException("Selected equipment must match the combatant's level and item sync.");
        Attributes = attributes;
        this.formula = formula;
        Weapon = weapon;
        this.player = player;
        this.medicine = medicine;
        this.frame = frame;
        this.captured = captured;
        this.piety = piety;
        this.petOwner = petOwner;
        CombatHitSettlement.ValidateProfile(Synced80 ? CombatHitSettlement.Level80 : Synced90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100, numeric);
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
        return new(CombatJobSync.Level90Item605V1, job, preset.Profile, new(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination,
            preset.SkillSpeed, preset.SpellSpeed), preset.Action.Formula, CombatAutoAttackProfiles.Find(job), player, medicine, frame);
    }

    internal static CombatSyncedJob Equipped90(CombatEquipment90 gear, DirectFormula formula, bool enableMedicine = true, bool player = true)
    {
        var frame = gear.Attributes;
        return new(gear.Sync, frame.JobId, frame.Numeric, frame.HitAttributes, formula, gear.AutoAttack, player,
            enableMedicine ? CombatMedicineProfile.FromSnapshot(frame) : null, frame, captured: true);
    }

    internal static CombatSyncedJob Equipped80(CombatEquipment90 gear, DirectFormula formula, bool enableMedicine = true, bool player = true)
    {
        if (!gear.Sync.IsLevel80()) throw new InvalidOperationException("The selected equipment is not a level 80 contract.");
        var frame = gear.Attributes;
        return new(gear.Sync, frame.JobId, frame.Numeric, frame.HitAttributes, formula, gear.AutoAttack, player,
            enableMedicine ? CombatMedicineProfile.FromSnapshot(frame) : null, frame, captured: true);
    }

    internal static CombatSyncedJob Preset80(CombatJobIdentity job, IReadOnlyList<uint> jobs, bool player)
    {
        var gear = CombatGear475.For(job.JobId, jobs);
        return Equipped80(gear, job.Role is "healer" or "caster" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage,
            enableMedicine: false, player);
    }

    internal static CombatSyncedJob Preset100(CombatJobIdentity job, bool player,
        CombatJobSync contract = CombatJobSync.Level100Item735V1)
    {
        var gear = CombatGear100.For(job.JobId, contract);
        return Gear100(job.JobId, CombatGear100.Numeric(gear), gear.Hits,
            CombatGear100.Weapon(gear), gear.Piety, gear.MedicineItem, CombatGear100.PetOwner(gear), player, contract);
    }

    internal static CombatSyncedJob Gear100(uint job, CombatNumericProfile numeric, CombatHitAttributes attributes,
        CombatAutoAttackProfile? weapon, int piety, uint medicineItem, CombatPetOwnerStats? petOwner, bool player,
        CombatJobSync contract = CombatJobSync.Level100Item735V1)
    {
        var raid = contract == CombatJobSync.Level100Raid790V1;
        if (!contract.IsLevel100() || numeric.Level != 100 || numeric.WeaponDamage != (raid ? 158 : 146) ||
            raid != numeric.Source.StartsWith(CombatGear100.RaidVersion + ";", StringComparison.Ordinal) ||
            weapon != null && (weapon.PhysicalDamage != numeric.WeaponDamage || weapon.DelayMilliseconds <= 0) ||
            (petOwner != null && (petOwner.Job != job || !CombatPetSettlement.OwnerMatches(numeric, petOwner, 100) ||
                petOwner.PartyPercent == null)) ||
            (job is 27 or 31 or 32) != (petOwner != null))
            throw new InvalidOperationException("The level 100 gear and pet owner must match the selected job.");
        var formula = CombatJobCatalog.Find(job)?.Role is "healer" or "caster" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
        var medicine = medicineItem == 0 ? null : new CombatMedicineProfile(numeric, attributes, job, medicineItem, petOwner);
        return new(contract, job, numeric, attributes, formula, weapon, player, medicine, piety: piety, petOwner: petOwner);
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
        var sync = Synced90 || Synced80;
        // The i635 roster has a complete equipment snapshot for every seat.
        // Preserve the existing fallback for legacy i605 NPC presets.
        var heal = player || !sync || Contract == CombatJobSync.Level90Item635V1 || Synced80;
        var auto = sync ? frame != null : Weapon != null;
        var pet = sync ? frame != null && InheritsOwner90(Job.JobId, player || Synced80) : petOwner != null;
        var timeline = captured || sync && pet ? new CombatAttributeTimeline(frame!, medicine) : null;
        var barrage = auto && Job.Key == "BRD";
        var dream = (player || Synced80 || !sync) && Job.Key == "NIN";
        // Standalone callers retain the original combined modifier. Select both shadow shapes together.
        var bunshin = managed && (player || Synced80) && Job.Key == "NIN" &&
            (sync ? frame != null : CombatBunshinSettlement.RecordedOwner(Numeric, Weapon));
        var summoner = pet && Job.Key == "SMN";
        var numericProfile = Synced80 ? CombatHitSettlement.Level80 : sync ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100;
        var healingProfile = Synced80 ? CombatHealingSettlement.Level80 : sync ? CombatHealingSettlement.Level90 : CombatHealingSettlement.Level100;
        var periodicProfile = Synced80 ? CombatPeriodicSettlement.Level80 : sync ? CombatPeriodicSettlement.Level90 : CombatPeriodicSettlement.Level100;
        var autoProfile = Synced80 ? CombatAutoSettlement.Level80 : sync ? CombatAutoSettlement.Level90 : CombatAutoSettlement.Level100;
        var barrageProfile = Synced80 ? CombatBarrageSettlement.Level80 : sync ? CombatBarrageSettlement.Level90 : CombatBarrageSettlement.Level100;
        var dreamProfile = Synced80 ? CombatDreamSettlement.Level80 : sync ? CombatDreamSettlement.Level90 : CombatDreamSettlement.Level100;
        return new(numericProfile, Attributes, Hits("hits"),
            Medicine: timeline == null ? medicine : null, Timeline: timeline,
            HealingProfileId: !heal ? null : healingProfile,
            HealingRoll: heal ? Heals("heals") : null,
            PeriodicProfileId: periodicProfile,
            PeriodicDamageRoll: Hits("ticks"), PeriodicHealingRoll: heal ? Heals("hot") : null,
            AutoProfileId: !auto ? null : autoProfile,
            AutoRoll: auto ? Hits("swings") : null, PresetAutoAttributes: timeline == null ? frame : null,
            Weapon100: sync ? null : Weapon,
            PetProfileId: !pet ? null : summoner
                ? (Synced80 ? CombatSmnPetSettlement.Level80 : sync ? CombatSmnPetSettlement.Level90 : CombatSmnPetSettlement.Level100)
                : Synced80 ? CombatPetSettlement.Level80 : sync ? CombatPetSettlement.Level90 : CombatPetSettlement.Level100,
            PetRoll: pet ? Hits(Job.Key switch { "DRK" => "shadow", "MCH" => "queen", _ => "summoner" }) : null,
            SmnAutoApplicationProfileId: summoner ? $"cn-2026.10.06-smn-auto-application{Numeric.Level}-v1" : null,
            RecordedSummonerOwner: summoner ? petOwner : null, RecordedShadowOwner: Job.Key == "DRK" ? petOwner : null,
            RecordedQueenOwner: Job.Key == "MCH" ? petOwner : null,
            BarrageProfileId: !barrage ? null : barrageProfile,
            BarrageRoll: barrage ? Hits("barrage") : null,
            DreamProfileId: !dream ? null : dreamProfile,
            DreamRoll: dream ? Hits("dream") : null,
            BunshinProfileId: !bunshin ? null : Synced80 ? CombatBunshinSettlement.Level80 :
                sync ? CombatBunshinSettlement.Level90 : CombatBunshinSettlement.Level100,
            BunshinRoll: bunshin ? Hits("bunshin") : null);
    }

    internal CombatJobModelBridge Create(Func<object, JsonElement> dispatch, ICombatResolutionTransport transport,
        Func<uint, CombatJobActionMetadata?> metadata, Action<CombatResolutionResult> completed, string id,
        CombatActorToken source, CombatJobNativeData data, bool localPlayer, Func<string, Rng> stream,
        Func<long> revision, string? targetProfile = null, double? targetOrigin = null, bool prepareNpc = false)
    {
        if (transport is OwnedWorldCombatTransport { JobSync: not CombatJobSync.Standalone } world &&
            world.JobSync != Contract)
            throw new InvalidOperationException("Combatant and world use different level sync rules.");

        // Level 80 remote seats retain the automatic input rules of the 1.0.6 host.
        var remote = player && !localPlayer && !Synced80;
        var binding = CombatModelSource.ResolveBinding(localPlayer, remote, prepareNpc);
        var support = Level90JobSupport.Select(Job.Key, Numeric.Level, Synced90);
        data = Contract.Rules(data);
        if (support.Dragoon is { } dragoon)
            data = data.WithDsrDragoonStatus90(Job.Key, Numeric.Level, dragoon);
        var settlement = Settlement(stream, managed: true);
        var actor = new CombatModelSource(id, Job.Key, source, Numeric, formula)
        {
            Binding = binding,
            Stats = CombatModelSource.Attributes(Attributes, piety),
            Native = data,
            Weapon = Weapon,
            Settlement = settlement
        };
        var profiles = SynchronizedProfiles(support, settlement) with
        {
            TargetEffects = targetProfile,
            WorldOrigin = targetOrigin
        };
        return new(new CombatModelHost(dispatch, transport, metadata, completed, revision), actor, profiles);
    }

    private CombatModelProfiles SynchronizedProfiles(Level90JobSupport support, CombatHitSettlementContext settlement)
    {
        var job = Job.Key;
        var level = Numeric.Level;
        var level100 = Contract.IsLevel100();
        return new CombatModelProfiles
        {
            AutoApplication = settlement.AutoProfileId == null ? null : CombatModelProfiles.AutoFor(level),
            EnemyMitigation = CombatEnemyAreaMitigation.ProfileFor(job, level),
            Resistance = CombatRoleResistance.For(job, level) == null ? null : CombatRoleResistance.ProfileFor(level),
            PartyDefense = CombatEncounterPartyDefense.ProfileFor(Job.JobId, level),
            TankStatus = support.Tank,
            HealerSupport = support.Healer,
            LeyLines = job == "BLM" && level100 ? CombatDsrLeyLinesRules.Profile100 : support.LeyLines,
            PetBarrier = support.PetBarrier,
            Shake = support.Shake,
            SelectedJob90 = Synced90,
            Sheltron = level100 && job == "PLD" ? CombatJobModelBridge.HolySheltron100 : null,
            Bard = level100 && job == "BRD" ? CombatBardSongPolicy.Level100 : null,
            Rotation = level100 ? CombatJobActionPolicy.Level100Rotation(job) : null
        };
    }
}
