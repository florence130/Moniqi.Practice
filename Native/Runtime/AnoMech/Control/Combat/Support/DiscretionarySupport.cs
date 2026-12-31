#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private PartySupportPlan? DiscretionarySupport(SupportInput input, NpcCombatPreset preset, Fight? fight)
    {
        var source = input.Source;
        var model = input.Model;
        var level90 = preset.Profile.Level == 90;
        var scholar = level90 && source.ClassJob == 28 && fight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true };
        if (level90 && source.ClassJob == 28 && fight != null && ScholarSupport.Select(input, fight, scholar) is { } plan) return plan;

        var ceaseFire = DragonsongPartyCombat.CeaseFire(input.World);
        if (ceaseFire && level90 && source.ClassJob == 25 && fight != null &&
            DragonsongUtility.SurrenderRefill(input, fight) is { } refill) return refill;
        var hostile = ceaseFire ? null : LocalEncounter90 is { } encounter ? encounter.PreferredTarget(source) :
            input.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && !e.Dead && e.Targetable && e.SpawnConfig.IsHostile);
        if (source.ClassJob == 25 && fight != null)
        {
            var result = DragonsongUtility.BlackMage(input, fight, hostile != null, game.ActiveScenario is DragonsongRun, level90);
            if (result.Complete) return result.Plan;
        }
        if (level90 && source.ClassJob == 23 && fight != null &&
            DragonsongUtility.Song(input, fight, hostile != null) is { } song) return song;
        if (source.ClassJob == 24 && hostile != null && input.Prepare(HealerThinAir(model)) is { } thinAir) return thinAir;

        var recovery = UsesP6HealerSupport(source, preset) && (input.World.Party.AllMembers().Any(m =>
            !m.Dead && m.MaxHealth > 0 && m.Health < .7m * m.MaxHealth) ||
            fight?.TryObserveP6AkhMorn(input.World, float.PositiveInfinity, out _, out _) == true);
        if (!recovery && hostile != null && transport!.TryBind(hostile, out var opponent))
        {
            if (UtilityWeave(input, preset, fight, hostile, opponent!, scholar) is { } weave) return weave;
        }
        else if (!recovery && !ceaseFire && fight != null && DragonsongUtility.Downtime(input, fight) is { } idle) return idle;
        if (DragonsongOffenseWindow.UsesNinjaRotation(fight, source, preset) && (model.Resource("MUDRA") > 0 || model.Resource("TEN_CHI_JIN") > 0)) return null;
        if (CombatJobCatalog.Find(source.ClassJob)?.Role != "healer") return PersonalRecovery(input, preset, fight);
        if (source.ClassJob is 24 or 28 && level90 &&
            (game.ActiveScenario is DragonsongRun run ? run.Current : game.ActiveScenario) is DragonsongP7Scenario { ExecutingFinalSwords: true }) return null;
        return new RoutineHealing(this, input, preset, fight, hostile).Select();
    }

    private PartySupportPlan? UtilityWeave(SupportInput input, NpcCombatPreset preset, Fight? fight,
        SimEnemy hostile, CombatActorToken opponent, bool reserveChain)
    {
        var source = input.Source;
        var model = input.Model;
        var planned = (UsesP1Offense(preset) || FixedDragoonPlan(source, model) != null) &&
            CombatWeave90.Supports(model.Snapshot.GetProperty("job").GetString()!);
        var action = !planned && NeedsLucidDreaming(source, preset, model)
            ? model.Actions(7562).FirstOrDefault(a => a.Key == "LUCID_DREAMING" && a.Ready) : null;
        action ??= SelectNpcOffense(source, preset, model, opponent, false);
        if (planned && !UsesP1ReferenceHealer(source, model)) action = SelectP1Utility(source, hostile, preset, model, action) ?? action;
        if (action == null || reserveChain && action.ActionId == 7436 || action.DamagePotency != 0 ||
            action.OverTime.GetArrayLength() != 0 || action.HealingPotency != 0) return null;

        // A zero-potency debuff still belongs to a legal hostile target.
        var enemyOnly = preset.Profile.Level == 90 && (LocalEncounter90 != null ||
            fight is { SourceOwnsActions: true, SourceOwnsP1Support: true }) &&
            input.Metadata(action.ActionId) is { HasTargetPermissions: true, CanTargetHostile: true,
                CanTargetSelf: false, CanTargetParty: false, CanTargetAlly: false };
        if (!enemyOnly) return input.Prepare(action);
        var target = LocalEncounter90 != null ? hostile :
            DragonsongPartyCombat.Target(input.World, source, CombatJobActionPolicy.RequiresMeleeTarget(model));
        return target == null ? null : input.Prepare(action, target, healing: false);
    }

    private PartySupportPlan? PersonalRecovery(SupportInput input, NpcCombatPreset preset, Fight? fight)
    {
        var source = input.Source;
        if (!NeedsSelfRecoverySupport(source) || !transport!.TryBind(source, out var self)) return null;
        bool Held(CombatJobModelAction action) => input.Model.EffectActive(action, self!) ||
            action.ActionId == CombatMnkEarthRules.Rule.RiddleAction && source.ClassJob == 20 && preset.Profile.Level == 90 &&
                fight is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } && fight.LogTime(input.World) is >= 0 and < 88.62f ||
            action.ActionId == 3552 && LocalEncounter90 != null && source.Health > source.MaxHealth * .5f &&
                Core.EnemyActions.IncomingDamage.HasSelfFloor(source) || fight?.HoldSelfRecovery(input.World, source, action.ActionId) == true;
        return input.Prepare(SelectSelfRecoverySupportAction(source, input.Model.Actions(), input.Metadata, Held));
    }
}
