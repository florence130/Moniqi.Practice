#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

internal interface ICombatPlanningSource
{
    int Level { get; }
    bool Faulted { get; }
    CombatActorToken SourceActor { get; }
    CombatJobReadiness Readiness { get; }
    CombatCooldowns Cooldowns { get; }
    CombatBossModWindow? BossModWindow { get; }
}

internal enum PetPreparation { Unavailable, AlreadyReady, Pending, InCombat, Ready }

// A live view, so a long-lived reservation observes the latest confirmed input.
internal readonly struct CombatJobReadiness(CombatJobModelBridge model)
{
    internal decimal Oath => model.Resource("OATH_GAUGE");
    internal decimal Mana => model.Resource("MANA");
    internal decimal DarkArts => model.Resource("DARK_ARTS");
    internal decimal Aetherflow => model.Resource("AETHERFLOW");
    internal bool HasRecitation => model.Resource("RECITATION") > 0;
    internal decimal Addersgall => model.Resource("ADDERSGALL");
    internal decimal Lilies => model.Resource("LILLIES");
    internal bool MudraActive => model.Resource("MUDRA") > 0;
    internal bool CanStartMudra => model.Resource("MUDRA") == 0 && model.Resource("MUDRA_TRACKER") == 0 &&
        model.Resource("TEN_CHI_JIN") == 0;
    internal bool NoActiveSong => model.Resource("WANDERERS_MINUET") == 0 && model.Resource("MAGES_BALLAD") == 0 &&
        model.Resource("ARMYS_PAEON") == 0;
    internal bool UsesLeyLines90 => model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90;
    internal bool CanSpendFlow(uint action, int cost) => cost <= 0 || Aetherflow >= cost ||
        action == 3583 && HasRecitation;

    internal PetPreparation PreparePet(uint job, uint action)
    {
        var pet = model.PersistentSummonRules.SingleOrDefault(rule => rule.JobId == job && rule.InputActionId == action);
        if (pet == null) return PetPreparation.Unavailable;
        var summons = model.Summons;
        if (summons.Any(p => p.State == "ready")) return PetPreparation.AlreadyReady;
        var source = model;
        if (summons.Count > 0 || model.Resource(pet.Resource) > 0 ||
            pet.SuppressedResources.Any(key => source.Resource(key) > 0) ||
            pet.InputBlockedResources.Any(key => source.Resource(key) > 0)) return PetPreparation.Pending;
        return model.Resource("IN_COMBAT") > 0 ? PetPreparation.InCombat : PetPreparation.Ready;
    }

    internal bool HasFairy => model.Summons.Any(p => p.PetRow == 6 && p.State == "ready");
    internal bool HasFairyOrSeraph => model.Summons.Any(p => p.PetRow is 6 or 15 && p.State == "ready");
    internal bool HasSeraph => model.Summons.Any(p => p.PetRow == 15 && p.State == "ready");
    internal bool ActiveSeraph => model.Resource("SERAPH_SUMMON_TIMER") > 0 && HasSeraph;

    internal bool HasRequiredPet(uint action) => action switch
    {
        16543 or 16545 => HasFairy,
        16537 or 16538 => HasFairyOrSeraph,
        16546 => HasSeraph,
        _ => true
    };
}
