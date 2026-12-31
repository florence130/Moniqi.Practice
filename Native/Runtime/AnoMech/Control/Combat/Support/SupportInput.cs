#nullable enable
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private uint ShieldAt(SimCharacter target, double at) =>
        transport != null && transport.TryBind(target, out var token) ? transport.ExactShieldHp(token!, at) : 0;

    internal readonly struct SupportInput(ClientCombatRuntime runtime, SimPartyNpc source, CombatJobModelBridge model)
    {
        internal SimWorld World => runtime.game.World;
        internal SimPartyNpc Source => source;
        internal CombatJobModelBridge Model => model;
        internal CombatJobActionMetadata? Metadata(uint id) => runtime.NpcModelActionMetadata(source, id);
        internal double Gcd => runtime.ProjectedGcdRemaining(model);
        internal bool CanWeave => CanWeaveP1Support(Gcd);

        internal PartySupportPlan? Prepare(CombatJobModelAction? action, SimCharacter? target = null,
            bool healing = true, Vector3? ground = null, bool observedGroup = false, Func<bool>? validAtRelease = null)
        {
            if (action == null || !runtime.BuildModelPlan(source, target ?? source, model, action, healing, out var cast,
                groundPosition: ground, observedGroupRecovery: observedGroup)) return null;
            if (validAtRelease != null)
                runtime.modelPlans[cast!] = runtime.modelPlans[cast!] with { ConfirmAtRelease = true, Valid = validAtRelease };
            return runtime.ModelSupport(cast!);
        }

        internal PartySupportPlan? Direct(SimCharacter target, float deadline = float.PositiveInfinity) =>
            runtime.TryPrepareDirectHealerRecovery(source, model, target, out var plan, deadline) ? plan : null;

        internal PartySupportPlan? Group(SimCharacter[] patients, bool split = false,
            float deadline = float.PositiveInfinity, bool coverFirst = false) =>
            runtime.TryPrepareRaidwideRecovery(source, model, patients, out var plan, split, deadline, coverFirst) ? plan : null;

        internal PartySupportPlan? Benediction(SimCharacter patient, float deadline) =>
            runtime.TryPrepareEmergencyBenediction(source, model, patient, deadline, out var plan) ? plan : null;

        internal SupportDecision Deployment(float seconds)
        {
            if (!runtime.TryPrepareCriticalDeployment(source, model, seconds, out var plan)) return SupportDecision.Continue;
            return plan == null ? SupportDecision.Wait : SupportDecision.Selected(plan);
        }
    }
}
