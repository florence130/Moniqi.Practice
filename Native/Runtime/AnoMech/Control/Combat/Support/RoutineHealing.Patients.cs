#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed partial class RoutineHealing
    {
        private SimCharacter[] Patients()
        {
            IReadOnlyList<SimEnemy> friends = runtime.game.ActiveScenario is DsrScenario scenario
                ? scenario.FriendlyCombatActors : rescue is { } forecast ? [forecast.Ally] : [];
            return World.Party.AllMembers().Concat(friends).Where(NeedsHealing)
                .OrderBy(Priority).ThenBy(RecoveryRatio).ToArray();
        }

        private int Priority(SimCharacter patient)
        {
            if (ReferenceEquals(patient, endangeredRescue)) return 0;
            if (rescuePulses && Source.ClassJob == 28 && patient is SimEnemy) return 1;
            return imminentRaidwide && patient is SimEnemy ? 3 : 2;
        }

        private bool NeedsHealing(SimCharacter patient)
        {
            if (patient.Dead || patient.Health == 0 || patient.MaxHealth == 0) return false;
            if (activeAkhWindow is { } left && DragonsongRecovery.TowerRecoveryCanWait(patient, left)) return false;
            var limit = rescuePulses && patient is SimEnemy ? .95m : threshold;
            if (RecoveryRatio(patient) >= limit || p1Healing && runtime.P1RecoveryDeferred(patient) || Covered(patient)) return false;
            if (adaptive && !PartyRecovery.Direct(Source.ClassJob).Any(id => input.Metadata(id) is { } row &&
                PartyRecovery.Reaches(Source, patient, row))) return false;
            var ratio = patient.Health / (decimal)patient.MaxHealth;
            return !NidhoggRecovery.ScholarCanWait(scholarClock, ratio, Core.EnemyActions.DamageCheck.IsTank(patient)) &&
                !NidhoggRecovery.AfterTethersCanWait(recoveryClock, ratio, ReferenceEquals(patient, tetherHolder), imminentRaidwide);
        }

        private decimal RecoveryRatio(SimCharacter member)
        {
            if (p1Healing) return Fight.P1RecoveryRatio(member);
            if (finalLead != null) return Fight.FinalRecoveryRatio(member.Health, member.ConfirmedShieldHp,
                member.MaxHealth, imminentRaidwide || activeAkhWindow != null);
            var shield = runtime.LocalEncounter90 != null && World.Numbers?.ConfirmsIncomingDamage == true ? member.ConfirmedShieldHp : 0;
            return (member.Health + (decimal)shield) / member.MaxHealth;
        }

        private bool Covered(SimCharacter patient)
        {
            if (level90 && fight is { SourceOwnsActions: true } &&
                (runtime.HasReleasedHeal(patient, 140) || RecoveryRatio(patient) > .45m &&
                    (!imminentRaidwide || activeAkhWindow == null && !fight.ObservesRaidwide(World, 3f)) &&
                    runtime.HasPendingHeal(Source, patient))) return true;
            if (runtime.LocalEncounter90 is { } local && World.Numbers?.ConfirmsIncomingDamage == true)
                return local.RecoveryCanWait(patient) || runtime.RoutineHealCovered(Source, patient, local) ||
                    !imminentRaidwide && CanSpendBloodLilyBeforeRoutineHeal(Source, Model, patient, hostile);
            if (finalLead is { } lead) return FinalHealCovered(patient, lead);
            if (!level90 || Source.ClassJob is not (24 or 28) || fight?.UsesNidhoggHealerPair != true ||
                fight.LogTime(World) is not { } now || imminentRaidwide || patient.Health <= .3m * patient.MaxHealth ||
                !NidhoggRecovery.HasAnotherGcd(now, Core.EnemyActions.DamageCheck.IsTank(patient))) return false;
            return NidhoggHealCovered(patient);
        }

        private bool FinalHealCovered(SimCharacter patient, float lead)
        {
            var ratio = RecoveryRatio(patient);
            var pending = !imminentRaidwide && ratio > .45m && lead <= 7f && runtime.activeModelPlans.Keys.Any(healer =>
                healer != Source && healer.IsAlive() && healer.Casting.ActionId is 135 or 185 or 190 or 3610 &&
                healer.Casting.TargetId == patient.GameObjectId && healer.Proxy is { Exists: true, IsCasting: true } proxy &&
                healer.Casting.ActionId == proxy.CastActionId);
            if (pending && activeAkhWindow == null && ratio >= .60m && lead > 2.5f) return true;
            return Fight.FinalRecoveryCanWait(lead, ratio, pending, imminentRaidwide || activeAkhWindow != null);
        }

        private bool NidhoggHealCovered(SimCharacter patient)
        {
            foreach (var healer in runtime.activeModelPlans.Keys)
            {
                if (healer == Source || !healer.IsAlive() || healer.Proxy is not { Exists: true, IsCasting: true } proxy ||
                    healer.Casting.ActionId != proxy.CastActionId || healer.Casting.Total - proxy.CurrentCastTime > 2.5f) continue;
                if (proxy.CastActionId is 135 or 185 or 190 or 3610 && healer.Casting.TargetId == patient.GameObjectId) return true;
                if (proxy.CastActionId is 124 or 133 or 186 && runtime.NpcModelActionMetadata(healer, proxy.CastActionId) is { EffectRange: > 0 } area &&
                    Vector3.Distance(healer.Position, patient.Position) <= area.EffectRange && patient.MoveDestination == null) return true;
            }
            return false;
        }
    }
}
