#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;
using Role = AnoMech.Core.Game.Party.PartyRole;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using RescueForecast = AnoMech.Scenarios.Dragonsong.P45Rescue.DragonsongP45RescueScenario.RescueForecast;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed partial class RoutineHealing
    {
        private readonly ClientCombatRuntime runtime;
        private readonly SupportInput input;
        private readonly Fight? fight;
        private readonly SimEnemy? hostile;
        private readonly bool level90, adaptive, p1Healing, p6Healing, imminentRaidwide, deadlineDamage, rescuePulses;
        private readonly float? activeAkhWindow, finalLead, recoveryClock, scholarClock;
        private readonly decimal threshold;
        private readonly SimCharacter? endangeredRescue, tetherHolder;
        private readonly RescueForecast? rescue;
        private SimWorld World => input.World;
        private SimPartyNpc Source => input.Source;
        private CombatJobModelBridge Model => input.Model;

        internal RoutineHealing(ClientCombatRuntime runtime, SupportInput input, NpcCombatPreset preset, Fight? fight, SimEnemy? hostile)
        {
            this.runtime = runtime;
            this.input = input;
            this.fight = fight;
            this.hostile = hostile;
            level90 = preset.Profile.Level == 90;
            adaptive = level90 && (fight?.SourceOwnsActions == true || runtime.LocalEncounter90 != null);
            p1Healing = runtime.UsesP1SupportPlan(preset);
            p6Healing = runtime.UsesP6HealerSupport(Source, preset);
            activeAkhWindow = fight?.AkhMornRecoveryRemaining(World);
            imminentRaidwide = fight?.ObservesRaidwide(World, 8f) == true || activeAkhWindow is > 1f;
            var scenario = fight?.ActiveRescue;
            rescue = scenario?.ForecastRescue();
            deadlineDamage = fight?.TwinBurnHealingCanWait(World) == true || !imminentRaidwide &&
                (scenario?.ObservesFinalPierce == true || level90 && fight?.ClosingDamageWindow(World) == true);
            rescuePulses = !deadlineDamage && rescue is { UnderFire: true };
            endangeredRescue = rescue is { Emergency: true } danger ? danger.Ally : null;
            var raiseThreshold = p1Healing && fight?.P1NextSupportHit(World) is >= 0 and <= 6 || !p6Healing && imminentRaidwide;
            threshold = PartyRecovery.Threshold(PartyRecovery.Priority, raiseThreshold ? .95m : .7m);
            if (!level90 || Source.ClassJob is not (24 or 28) || fight == null) return;
            finalLead = fight.FinalRecoveryLead(World);
            if (!fight.UsesNidhoggHealerPair) return;
            if (hostile is { BNpcBaseId: Boss.Nidhogg }) tetherHolder = fight.Holder(hostile);
            if (tetherHolder is { Dead: false }) recoveryClock = fight.LogTime(World);
            if (Source.ClassJob == 28 && World.Party.Get(Role.RegenHealer) is SimPartyNpc { ClassJob: 24 } whm &&
                whm.IsAlive() && whm.AiEnabled) scholarClock = fight.LogTime(World);
        }

        internal PartySupportPlan? Select()
        {
            var injured = Patients();
            if (injured.Length == 0 || !runtime.transport!.TryBind(injured[0], out var recipient)) return SpendLily(injured.Length == 0);
            var patient = injured[0];
            if (Emergency(patient) is { } instant) return instant;
            if (level90 && PhaseRecovery.AncientQuaga(input, fight, injured) is { } response) return response;
            var sage = p1Healing && Source.ClassJob == 40;
            var reserve = sage ? fight!.P1SageReservations(World, Source, Model) : default;
            var opening = !p1Healing || runtime.P1NeedsRecoveryGcd(injured, sage);
            var twins = !p6Healing || runtime.P6HealingFallbackNeeded(patient);
            if (p6Healing && twins && Source.ClassJob == 28 && injured.Count(m =>
                m is not SimEnemy && m.FindStatus(1917, Source.GameObjectId) == null) >= 3 &&
                runtime.TryPrepareP6Consolation(Source, Model, out var consolation)) return consolation;
            var limits = Reservations(patient, opening, twins, reserve);
            if (ChooseHeal(injured, recipient!, limits) is { } heal) return heal;
            if (adaptive && hostile == null && input.Prepare(runtime.RecoveryThinAir(Source, Model, patient, input.Metadata)) is { } free) return free;
            return SpendLily(false);
        }

        private PartySupportPlan? SpendLily(bool noInjuries)
        {
            if (deadlineDamage || Source.ClassJob != 24 || !level90) return null;
            if (fight?.ReserveRoutineLily(World, Source, Model.Resource("LILLIES"), Model.Resource("BLOOD_LILY"),
                noInjuries, imminentRaidwide) == true) return null;
            if (runtime.LocalEncounter90 != null) return input.Prepare(runtime.OptionalEncounterLily(Source, Model, hostile));
            if (fight is not { SourceOwnsActions: true, Phase: not "P1" } || Model.Resource("LILLIES") <= 0) return null;
            return input.Prepare(Model.Actions(16534).FirstOrDefault(a => a.Key == "AFFLATUS_RAPTURE" && a.Ready));
        }

        private PartySupportPlan? Emergency(SimCharacter patient)
        {
            if (fight?.ReserveBenediction(World, patient) == true) return null;
            if (patient != endangeredRescue && (rescue?.ReserveBenediction == true || patient.Health > .3m * patient.MaxHealth)) return null;
            var action = Model.AbsoluteHealingActions().FirstOrDefault(a => a.Ready && a.AbsoluteHealing &&
                (patient is not SimEnemy || input.Metadata(a.ActionId)?.CanTargetAlly == true));
            return input.Prepare(action, patient);
        }
    }
}
