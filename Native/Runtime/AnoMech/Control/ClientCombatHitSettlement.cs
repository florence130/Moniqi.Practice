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
        Actors = liveJobModels.Select(m => new { m.Key.EntityId, m.Value.NumericProfileId, m.Value.SettledDirectHits, m.Value.HealingProfileId, m.Value.SettledDirectHeals, m.Value.PeriodicProfileId, m.Value.SettledPeriodicDamage, m.Value.SettledPeriodicHealing, m.Value.AutoProfileId, m.Value.SettledAutoHits, m.Value.PetProfileId, m.Value.BunshinProfileId, m.Value.SettledPetHits, m.Value.DeferredNumericComponents }).ToArray(),
        Player = playerModel == null ? null : new { playerModel.NumericProfileId, playerModel.SettledDirectHits, playerModel.HealingProfileId, playerModel.SettledDirectHeals, playerModel.PeriodicProfileId, playerModel.SettledPeriodicDamage, playerModel.SettledPeriodicHealing, playerModel.AutoProfileId, playerModel.SettledAutoHits, playerModel.PetProfileId, playerModel.BunshinProfileId, playerModel.SettledPetHits, playerModel.DeferredNumericComponents },
        Scope = "Opt-in direct damage and DSR90 preset damage-over-time settlement. Selected Lv.90 player presets and configured DSR90 gear use their reviewed weapon frames. Actual DSR gear and selected player presets in training and Dragonsong also select versioned healing. Queen, Living Shadow and SMN select independent pet stat inheritance; selected SMN uses CN secondary-target potency and retained demi-auto clocks. SMN medicine/weakness remain unsupported. Bard selects independent Barrage arrows. Manual Ninja uses three independent Dream Within a Dream hits. A selected Bunshin profile counts independent single-target and area shadow hits in SettledPetHits. Other specialized components and retail numerical/presentation acceptance remain open."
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
        directHitsEnabled = RoomCombatHost || RoomCombatPeer || SelectedTrainingRun || LocalEncounter90 != null ||
            game.Opening != null && DragonsongFight && ConfirmedPracticeProfile is { Level: 90 } ||
            nextRunDirectHits is { } pending && ReferenceEquals(pending.World, game.World) && pending.Enabled;
        nextRunDirectHits = null;
    }
    private void ClearDirectHitSettlement() { nextRunDirectHits = null; directHitsEnabled = false; }

    // Retain each actor's original streams across the migration.
    private Scenarios.Rng CombatStream(string actor, string channel) => game.World.Stream((channel switch
    {
        "hits" => "combat-direct-hits-v1:",
        "heals" => "combat-direct-healing-v1:",
        "ticks" => "combat-periodic-damage-v1:",
        "hot" => "combat-periodic-healing-v1:",
        "swings" => "combat-auto-hits-v1:",
        "shadow" or "queen" or "summoner" => "combat-pet-hits-v1:",
        "barrage" => "combat-barrage-hits-v1:",
        "dream" => "combat-dream-hits-v1:",
        "bunshin" => "combat-bunshin-hits-v1:",
        _ => throw new InvalidOperationException("Unknown combat outcome stream.")
    }) + actor);

    // Standalone opt-in and the independent MNK capture have no party job owner.
    private CombatHitSettlementContext? StandaloneHits(CombatNumericProfile profile, CombatHitAttributes attributes, string actor)
    {
        if (!directHitsEnabled) return null;
        var id = profile.Level switch { 90 => CombatHitSettlement.Level90, 100 => CombatHitSettlement.Level100,
            _ => throw new InvalidOperationException("Per-hit numerical settlement has no contract for this level.") };
        var rng = CombatStream(actor, "hits");
        return new(id, attributes, () => CombatHitRolls.Draw(rng.NextDouble));
    }
}
