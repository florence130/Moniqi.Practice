#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatJobModelAction? SelectNpcOffense(SimPartyNpc source, NpcCombatPreset preset,
        CombatJobModelBridge model, CombatActorToken target, bool respectLegacyHold)
    {
        var fight = Fight.Of(game.World);
        if (fight != null && liveJobModels.Count == 7)
        {
            var party = playerModel is { Faulted: false } ? liveJobModels.Values.Append(playerModel) : liveJobModels.Values;
            fight.InitializeFinalRaidPlan(game.World, party);
        }
        return new NpcOffense(this, source, preset, model, target, fight, respectLegacyHold).Select();
    }

    private readonly record struct NpcCastWindow(bool Mobile, bool Moving, float Departure, float? SlideBudget, float Slide)
    {
        internal bool MissesMove(CombatJobModelAction action) =>
            SlideBudget.HasValue && action.CastSeconds > 0 && action.CastSeconds - Slide + .1f > SlideBudget.Value;

        internal float Budget(bool ordinary)
        {
            if (Mobile) return float.MaxValue;
            if (Moving) return 0;
            if (SlideBudget.HasValue) return SlideBudget.Value;
            if (ordinary || Departure == float.MaxValue) return Departure;
            return Math.Max(0f, Departure - .2f);
        }
    }

    private sealed class NpcOffense(ClientCombatRuntime runtime, SimPartyNpc source, NpcCombatPreset preset,
        CombatJobModelBridge model, CombatActorToken target, Fight? fight, bool respectLegacyHold)
    {
        private static readonly uint[] WhiteMageFinishers = [16535, 25859, 16532];
        private static readonly uint[] ScholarFinishers = [25865, 17870];
        private SimWorld World => runtime.game.World;
        private bool AtLevel90 => preset.Profile.Level == 90;
        private readonly ICombatEncounter90? encounter = runtime.LocalEncounter90;
        private bool Ordinary => encounter != null;
        private readonly DragonsongOffenseWindow? dragons = fight != null ? new(fight, runtime.game.World, source) : null;
        private NpcCastWindow cast;
        private float? positionClock;
        private bool saveGauge;
        private bool saveAssize;
        private bool redMageLeaving;
        private bool reserveBurst;
        private bool saveHealerDot;
        private bool skipShortDot;
        private float? finishingSeconds;

        internal CombatJobModelAction? Select()
        {
            positionClock = runtime.P1PositionClock(preset.Profile.Level);
            saveAssize = source.ClassJob == 24 && runtime.UsesP6HealerSupport(source, preset) && runtime.ProjectedGcdRemaining(model) < .75;
            saveGauge = AtLevel90 && dragons?.PreparingThordan(runtime.game.ActiveScenario) == true;
            cast = CastWindow();
            redMageLeaving = source.ClassJob == 35 && LeavesMeleeRange();
            SetCombatWindow();
            if (AtLevel90 && SelectFinisher() is { } finishing) return finishing;
            if (runtime.TryUseEncounterMedicine(model, source.ClassJob) || runtime.TryUseDsrBurstMedicine(model, source.ClassJob)) return null;
            return SelectRotation();
        }

        private NpcCastWindow CastWindow()
        {
            var now = World.Events.Elapsed;
            var departure = source.PlannedDepartureAt is { } planned ? Math.Max(0f, planned - now) : float.MaxValue;
            if (encounter != null && source.ClassJob is 24 or 25 or 28 or 34 or 35)
                departure = Math.Min(departure, encounter.NextImmediateMoveIn(source));
            if (AtLevel90 && dragons is { } raid) departure = Math.Min(departure, raid.DepartureIn(runtime.game.ActiveScenario));
            var mobile = CombatCastMovement.CanWalkDuringCast(source);
            if (mobile && source.ClassJob is 24 or 28 or 33 or 40) departure = float.MaxValue;
            var moving = !mobile && source.MoveDestination != null;
            if (!moving || !AtLevel90 || !(Ordinary || fight is { SourceOwnsActions: true }) || !source.CastMoveDeadline.HasValue)
                return new(mobile, moving, departure, null, 0);
            var budget = source.CastMoveBudget(now);
            if (budget < 1.1f) return new(false, true, departure, null, 0);
            var slide = Ordinary ? Plugin.Config.CastInterruptThreshold : CombatCastMovement.MaximumSlideSeconds;
            return new(false, false, departure, budget, slide);
        }

        private bool LeavesMeleeRange()
        {
            if (cast.Departure < 4.4f) return true;
            if (source.MoveDestination is not { } destination || !runtime.transport!.TryRead(target, out var boss, out _) || boss == null)
                return false;
            return Vector3.Distance(World.Coordinates.ToGlobal(destination), boss.Position) > 2.92f + source.HitboxRadius + boss.HitboxRadius;
        }

        private void SetCombatWindow()
        {
            if (encounter != null)
            {
                model.BossModWindow = runtime.EncounterWindow(encounter, source, model, target, cast.Budget(ordinary: true), cast.Moving);
                reserveBurst = encounter.NextBurstIn.HasValue;
            }
            else if (AtLevel90 && fight != null)
                model.BossModWindow = DragonsongCombatWindows.ForActor(fight, World, source, source.ClassJob,
                    runtime.ActiveRaidBuffsLeft(model, target), cast.Budget(ordinary: false));
        }

        private bool HoldsBase(CombatJobModelAction action)
        {
            if (encounter?.HoldsAttack(source, action.ActionId) == true) return true;
            if (reserveBurst && CombatRaidBurstPlanner.ReserveForReturn(action, model)) return true;
            if (cast.MissesMove(action) || redMageLeaving && action.ActionId == 7527) return true;
            if (saveGauge && DragonsongOffenseWindow.SavesGauge(action.Key) || saveAssize && action.ActionId == 3571) return true;
            if (runtime.HoldsP1Displacement(action.ActionId, positionClock)) return true;
            if (source.ClassJob == 28 && Ordinary) return runtime.HoldScholarFlow(source, model, action);
            if (dragons is not { } raid) return false;
            if (action.CastSeconds > 0 && runtime.HoldingP3JumpFacing(source, (float)action.CastSeconds)) return true;
            var drain = action.Key == "ENERGY_DRAIN";
            if (drain && runtime.ReserveSecondGigaflareFlow(source, model, damage: true)) return true;
            if (raid.PlanDecision(action, model, respectLegacyHold || DragonsongOffenseWindow.UsesNinjaRotation(fight, source, preset)) is { } decision) return decision;
            return drain && runtime.HoldsFinalSoilStack(source, model) || raid.Fight.HoldsP1Axis(World, source, model, action);
        }

        private bool Held(CombatJobModelAction action)
        {
            if (skipShortDot && ShortLivedDot(action, cast.Moving)) return true;
            if (saveHealerDot && action.Key is "BIOLYSIS" or "DIA") return true;
            return MissesImpact(action) || HoldsBase(action);
        }

        private bool DirectSpellFits(float untilDeparture)
        {
            var id = source.ClassJob == 28 ? 25865u : 25859u;
            return model.Actions(id).Any(action => action.Ready && action.CastSeconds + .8f <= untilDeparture &&
                action.CastSeconds - .5f <= cast.Departure && !HoldsBase(action));
        }

        private CombatJobModelAction? SelectFinisher()
        {
            saveHealerDot = !cast.Moving && dragons?.HealerDepartureIn() is > 0 and <= 6f and var until && DirectSpellFits(until);
            var (remaining, pierce, finish) = dragons?.Burn(target.EntityId) ?? (null, false, false);
            if (Ordinary) remaining = model.BossModWindow?.DowntimeIn;
            if ((Ordinary || finish) && remaining is > 0 and <= 4f) finishingSeconds = remaining;

            // A last White Mage impact is considered before suppressing short-lived DoTs.
            if (source.ClassJob == 24 && finishingSeconds.HasValue && FirstFinisher(WhiteMageFinishers) is { } whiteMage)
                return whiteMage;
            skipShortDot = remaining is <= 15f && (!pierce || !cast.Moving && cast.Departure >= 1.5f);
            if (skipShortDot && source.ClassJob == 25 && !Ordinary &&
                model.Actions(16507).FirstOrDefault(action => action.Key == "XENOGLOSSY" && action.Ready) is { } xeno && !Held(xeno))
                return xeno;
            return source.ClassJob == 28 && finishingSeconds.HasValue ? FirstFinisher(ScholarFinishers) : null;
        }

        private CombatJobModelAction? FirstFinisher(uint[] ids)
        {
            foreach (var id in ids)
            {
                var spell = model.Actions(id).FirstOrDefault(action => action.Ready && action.ComboReady && !Held(action) &&
                    (action.CastSeconds == 0 || !cast.Moving && action.CastSeconds - .5f <= cast.Departure));
                if (spell != null) return spell;
            }
            return null;
        }

        // Damage lands after the cast. A completed spell can still miss detonation.
        private bool MissesImpact(CombatJobModelAction action)
        {
            if (finishingSeconds is not { } time) return false;
            return (source.ClassJob, action.ActionId, action.Key) switch
            {
                (24, 25859 or 16532, _) => action.CastSeconds + 1.29f >= time,
                (24, 16535, _) => .58f >= time,
                (28, _, "BROIL_IV") => action.CastSeconds + .8f >= time,
                (28, _, "RUIN_II") => .94f >= time,
                (28, _, "ENERGY_DRAIN") => 1.07f >= time,
                _ => false,
            };
        }

        private CombatJobModelAction? SelectRotation()
        {
            if (runtime.LocalEncounter90?.Sync.IsLevel80() == true) return runtime.SelectP1NpcOffense(source, model, target, Held, p1: false);
            if (runtime.TrySelectFixedDragoonNpc(source, preset, model, target, Held, out var dragoon)) return dragoon;
            if (runtime.UsesP1Offense(preset)) return runtime.SelectP1NpcOffense(source, model, target, Held);
            if (runtime.UsesEncounterWeave(model) || runtime.UsesDragonsongWeave(source, preset, model))
                return runtime.SelectP1NpcOffense(source, model, target, Held, p1: false);
            if (AtLevel90 && (fight != null || Ordinary))
                return CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, Metadata, Held,
                    movementRequired: !cast.Mobile && (cast.Moving || cast.Departure < 2f), moving: cast.Moving);
            return CombatJobActionPolicy.Select(CombatJobCatalog.Find(source.ClassJob)!.Key, model, target, Metadata, Held);
        }

        private CombatJobActionMetadata? Metadata(uint id) => runtime.NpcModelActionMetadata(source, id);
    }
}
