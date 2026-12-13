#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private (SimWorld World, bool Enabled)? nextRunDirectHits;
    private bool directHitsEnabled;
    public bool CanConfigureNextRunDirectHits => CanConfigureNextRunNpcAi;
    public object DirectHitSettlementSnapshot => new
    {
        Enabled = directHitsEnabled, Pending = nextRunDirectHits?.Enabled, Revision = CombatHitSettlement.Revision,
        ActualPlayerProfile = AnoMech.Core.Native.Implementations.PracticeJobOverride.Current?.ConfirmedActualDsr?.Attributes.Profile,
        Actors = liveJobModels.Select(m => new { m.Key.EntityId, m.Value.NumericProfileId, m.Value.SettledDirectHits, m.Value.HealingProfileId, m.Value.SettledDirectHeals, m.Value.PeriodicProfileId, m.Value.SettledPeriodicDamage, m.Value.SettledPeriodicHealing, m.Value.AutoProfileId, m.Value.SettledAutoHits, m.Value.PetProfileId, m.Value.SettledPetHits, m.Value.DeferredNumericComponents }).ToArray(),
        Player = playerModel == null ? null : new { playerModel.NumericProfileId, playerModel.SettledDirectHits, playerModel.HealingProfileId, playerModel.SettledDirectHeals, playerModel.PeriodicProfileId, playerModel.SettledPeriodicDamage, playerModel.SettledPeriodicHealing, playerModel.AutoProfileId, playerModel.SettledAutoHits, playerModel.PetProfileId, playerModel.SettledPetHits, playerModel.DeferredNumericComponents },
        Scope = "Opt-in direct damage and DSR90 preset damage-over-time settlement. Configured DSR90 gear selects weapon-auto settlement for its actual party. Actual DSR gear also selects versioned healing. Queen, Living Shadow and SMN select independent pet stat inheritance; selected SMN uses CN secondary-target potency and retained demi-auto clocks. SMN medicine/weakness remain unsupported. Bard selects independent Barrage arrows. Other specialized components and retail numerical/presentation acceptance remain open."
    };

    public object ConfigureNextRunDirectHits(bool enabled)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !CanConfigureNextRunDirectHits)
            throw new InvalidOperationException("Configure numerical settlement in the ready contained local DSR world before a run.");
        nextRunDirectHits = (game.World, enabled);
        return new { State = "queued", Enabled = enabled, Level90 = CombatHitSettlement.Level90, OwnedLevel100 = CombatHitSettlement.Level100,
            Scope = "One upcoming owned run; existing confirmed profile and exclusive job-state owner only. No unlock, quest or learned-action changes." };
    }

    private void ActivateDirectHitSettlement()
    {
        directHitsEnabled = RoomCombatHost || nextRunDirectHits is { } pending && ReferenceEquals(pending.World, game.World) && pending.Enabled;
        nextRunDirectHits = null;
    }
    private void ClearDirectHitSettlement() { nextRunDirectHits = null; directHitsEnabled = false; }

    private CombatHitSettlementContext? HitSettlementFor(CombatNumericProfile profile, CombatHitAttributes attributes, string actor, CombatActualDsrProfile? actual=null, NpcCombatPreset? npc=null)
    {
        if (!directHitsEnabled&&actual==null) return null;
        var id = profile.Level switch { 90 => CombatHitSettlement.Level90, 100 => CombatHitSettlement.Level100,
            _ => throw new InvalidOperationException("Per-hit numerical settlement has no contract for this level.") };
        CombatHitSettlement.ValidateProfile(id, profile); CombatHitSettlement.ValidateAttributes(attributes, profile);
        var rng = game.World.Stream("combat-direct-hits-v1:" + actor);
        var healingRng = actual == null ? null : game.World.Stream("combat-direct-healing-v1:" + actor);
        var selectedPreset = npc != null && UsesNumericalDsrSupport90(profile.Level, directHitsEnabled);
        var periodicDamageRng = actual != null || selectedPreset ? game.World.Stream("combat-periodic-damage-v1:" + actor) : null;
        var periodicHealingRng = actual == null ? null : game.World.Stream("combat-periodic-healing-v1:" + actor);
        var presetWeapon = selectedPreset && DragonsongFight && actual == null &&
            npc!.Profile.Source.StartsWith(CombatConfiguredPartyAttributes.NpcContract90 + ";", StringComparison.Ordinal)
            ? CombatAutoAttackProfiles.ConfiguredWeaponFrame(npc, CurrentPartyJobs()) : null;
        var autoRng = actual == null && presetWeapon == null ? null : game.World.Stream("combat-auto-hits-v1:" + actor);
        var ownerAttributes = actual?.Attributes;
        if (presetWeapon is { JobId: 27 } && npc != null)
            ownerAttributes = CombatConfiguredPartyAttributes.SummonerPetOwner(presetWeapon, npc);
        var petRng = ownerAttributes?.JobId is 27 or 31 or 32 ? game.World.Stream("combat-pet-hits-v1:" + actor) : null;
        var barrageRng = actual?.Attributes.JobId == 23 || presetWeapon?.JobId == 23
            ? game.World.Stream("combat-barrage-hits-v1:" + actor) : null;
        var selectedMedicine=UsesNumericalDsrSupport90(profile.Level,directHitsEnabled||actual!=null)
            ?ownerAttributes!=null?CombatMedicineProfile.FromSnapshot(ownerAttributes):npc!=null?CombatMedicineProfile.FromNpc(npc):null:null;
        return new(id, attributes, () => CombatHitRolls.Draw(rng.NextDouble),Medicine:ownerAttributes==null?selectedMedicine:null,
            Timeline:ownerAttributes==null?null:new CombatAttributeTimeline(ownerAttributes,selectedMedicine),
            HealingProfileId:actual==null?null:CombatHealingSettlement.Level90,
            HealingRoll:healingRng==null?null:()=>CombatHealingRolls.Draw(healingRng.NextDouble),
            PeriodicProfileId:periodicDamageRng==null?null:CombatPeriodicSettlement.Level90,
            PeriodicDamageRoll:periodicDamageRng==null?null:()=>CombatHitRolls.Draw(periodicDamageRng.NextDouble),
            PeriodicHealingRoll:periodicHealingRng==null?null:()=>CombatHealingRolls.Draw(periodicHealingRng.NextDouble),
            AutoProfileId:autoRng==null?null:CombatAutoSettlement.Level90, PresetAutoAttributes:ownerAttributes==null?presetWeapon:null,
            AutoRoll:autoRng==null?null:()=>CombatHitRolls.Draw(autoRng.NextDouble),
            PetProfileId:petRng==null?null:ownerAttributes!.JobId==27?CombatSmnPetSettlement.Level90:CombatPetSettlement.Level90,
            PetRoll:petRng==null?null:()=>CombatHitRolls.Draw(petRng.NextDouble),
            BarrageProfileId:barrageRng==null?null:CombatBarrageSettlement.Level90,
            BarrageRoll:barrageRng==null?null:()=>CombatHitRolls.Draw(barrageRng.NextDouble),
            SmnAutoApplicationProfileId:ownerAttributes?.JobId==27?"cn-2026.10.06-smn-auto-application90-v1":null);
    }
}
