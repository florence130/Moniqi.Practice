using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using static AnoMech.Scenarios.Dsr.DsrArena;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrCuePresenter(
    DsrEncounter encounter,
    SimWorld world,
    DsrSceneSet scenes,
    DsrActorRoster roster,
    Action<Cue, EnemyActionContext> prepareIncoming,
    Action<DsrEyeFeedbackResult> recordFeedback)
{
    private readonly DsrCastInstances<SimEnemy> submittedCasts = new();
    private IReadOnlyDictionary<string, SimEnemy> Actors => roster.Actors;
    internal int NextCue { get; private set; }

    internal void Reset()
    {
        submittedCasts.Clear();
        NextCue = 0;
    }

    internal void Present()
    {
        PresentHazardCasts();
        while (NextCue < encounter.Cues.Count)
            PresentCue(encounter.Cues[NextCue++]);
    }

    private void PresentHazardCasts()
    {
        var ownedCasts = encounter.Hazards.Where(h => h.ActionId is 27966 or 27967 && !h.IsWildCharge && !h.Resolved &&
                !h.NativeCastAlreadyPresented && Actors.ContainsKey(h.ActorKey))
            .Select(h => (Hazard: h, Actor: Actors[h.ActorKey]));
        foreach (var (hazard, actor) in scenes.HazardActors.PendingCasts().Concat(ownedCasts))
        {
            var remaining = hazard.Resolve - encounter.Time;
            var duration = Natives.Data.Action((uint)hazard.ActionId)?.CastSeconds ?? 0;
            if (duration <= 0 || remaining > duration || remaining <= CastSpec.ActionEffectOffset) continue;
            var cue = new Cue { ActionId = hazard.ActionId, Kind = "CastStart", ActorKey = hazard.ActorKey,
                Position = hazard.Origin, TargetSlot = hazard.TargetSlot, HasFacing = true, Facing = hazard.Facing,
                AssociatedHazard = hazard };
            actor.TurnTo(hazard.Facing);
            actor.Cast(PresentedAction(cue, remaining - CastSpec.ActionEffectOffset) with
                { Timing = new() { ResolveSnapshotOffset = CastSpec.ActionEffectOffset } },
                encounter.Phase == Rules.Phase.P2Thordan && hazard.ActionId == 25545 ? actor : Target(cue));
            hazard.NativeCastAlreadyPresented = true;
        }
    }

    private void PresentCue(Cue cue)
    {
        if (HandleActorCue(cue)) return;
        if (cue.ActionId == 26971 && cue.Kind == "CastEnd" && !encounter.ProtectedPractice &&
            Actors.GetValueOrDefault("Haurchefant") is { IsActive: true } ally)
            ally.ApplyDamage(ally.Health, 26971, "圣枪贯穿：明确处决");

        var action = PresentedAction(cue, 0);
        if (PresentSceneCue(cue, action) || cue.NativeCastAlreadyPresented || submittedCasts.Complete(cue)) return;
        if (cue.ActionId is 26821 or 26822 && (scenes.Soul.Source(cue.SourceActorOID) == null ||
            cue.ActionId == 26822 && scenes.Soul.Actor("Alphinaud") == null)) return;
        if (cue.ActionId <= 0 || Natives.Data.Action((uint)cue.ActionId) == null) return;
        scenes.SanctityPuddle.Observe(cue, encounter, world);
        if (DsrSanctityCometScene.Applies(cue, encounter) &&
            scenes.SanctityComet.TryPrepare(cue, encounter, world, action, HitTargets(cue).ToArray())) return;

        var sources = FindSources(cue, out var strength, out var sanctity);
        if (sources.Owned && sources.Actor == null) return;
        var source = sources.Actor ?? scenes.HazardActors.Source(cue) ?? Actors.GetValueOrDefault(cue.ActorKey ?? "");
        var actor = roster.Resolve(encounter, world, scenes, cue, source);
        if (actor == null) return;
        if (cue.HasFacing) actor.TurnTo(cue.Facing);
        if (cue.Kind == "CastStart")
        {
            BeginCast(cue, actor, action);
            return;
        }
        if (cue.Kind is not ("CastEnd" or "Resolve" or "Raidwide" or "AutoAttack")) return;
        var self = encounter.Phase == Rules.Phase.P1Knights && cue.ActionId is 25299 or 25303 or 25582;
        actor.Cast(action, self ? actor : Target(cue));
        scenes.FirstTrio.AfterPresented(cue, encounter, world);
        if (strength) scenes.StrengthFinale.OnPresented(cue, actor, world);
        if (sanctity) scenes.SanctityRoute.OnPresented(cue, actor);
    }

    private bool HandleActorCue(Cue cue)
    {
        var key = cue.ActorKey ?? "";
        switch (cue.Kind)
        {
            case "GrinnauxTeleport" or "GrinnauxSecondSlash" when encounter.SourcePureHeart:
                ReleaseMovement(cue, "SerGrinnaux", 0x313A, cue.Kind == "GrinnauxSecondSlash");
                return true;
            case "ThordanDeparture" or "ThordanWalkIn" when encounter.SourcePureHeart:
                ReleaseMovement(cue, "BossP2", 0x313C, false);
                return true;
            case "ActorStatus":
                if (cue.ActorStatusId != 0 && Actors.GetValueOrDefault(key) is { IsActive: true, Dead: false, Health: > 0 } holder &&
                    holder.BNpcBaseId == cue.SourceActorOID)
                    holder.AddStatus(cue.ActorStatusId, stacks: cue.ActorStatusParam, overrideStacks: true);
                return true;
            case "ActionTimeline":
                if (cue.TimelineId != 0 && Actors.GetValueOrDefault(key) is { IsActive: true } body)
                    body.PlayActionTimeline(cue.TimelineId);
                return true;
            case "RetirePracticeActor":
                roster.Retire(world, key);
                return true;
            case "CastCancel":
                Actors.GetValueOrDefault(key)?.CancelCast(CastCancelReason.Interrupted);
                foreach (var emitter in submittedCasts.Cancel(key)) emitter.CancelCast(CastCancelReason.Interrupted);
                return true;
            case "Rescue" when cue.ActionId == 25367:
                if (Actors.TryGetValue("Haurchefant", out var rescued)) scenes.RescuePresentation.Play(rescued);
                return true;
            case "Surrender" when cue.ActionId == 26215:
                if (Actors.GetValueOrDefault("BossP5") is { IsActive: true, Dead: false } boss)
                    boss.Cast(new EnemyAction(26215) { Effects = [new DsrVisualHitEffect(() => [boss])] }, boss);
                return true;
            default:
                return false;
        }
    }

    private void ReleaseMovement(Cue cue, string key, uint oid, bool self)
    {
        if (encounter.Time >= cue.ReleaseAt || Actors.GetValueOrDefault(key) is not
            { IsActive: true, Dead: false, Health: > 0, Proxy.Exists: true } actor || actor.BNpcBaseId != oid) return;
        var action = new EnemyAction((uint)cue.ActionId) { Cast = new() { FaceTarget = false } };
        actor.TryResolveAndReleaseNow(action, self ? actor : (CastTarget)Position(cue.Position));
    }

    private bool PresentSceneCue(Cue cue, EnemyAction action) =>
        scenes.Hyperdimensional.Present(cue, encounter, action) ||
        scenes.HazardActors.PresentMercy(cue, encounter, world, action) ||
        scenes.BroadSwing.Present(cue, encounter, world, action) ||
        scenes.PlanarPrison.Present(cue, encounter, world, action) ||
        scenes.Skyblind.Present(cue, encounter, world, action) ||
        scenes.PureHeartSpear.Present(cue, encounter, world, action) ||
        scenes.WrothSource.Present(cue, world, action) ||
        scenes.MornAfahTower.Present(cue, world, action) ||
        scenes.AkhMornTower.Present(cue, world, action) ||
        scenes.CounterGeirskogul.Present(cue, encounter, world, action) ||
        scenes.SoulTether.Present(cue, encounter, world, action) ||
        scenes.P5Finale.PresentHolyChain(cue, world, action) ||
        scenes.FirstTrio.PresentLightning(cue, encounter, world, scenes.P5Wrath);

    private struct CueSources
    {
        internal bool Owned { get; private set; }
        internal SimEnemy? Actor { get; private set; }

        internal void Include(bool owns, SimEnemy? actor)
        {
            Owned |= owns;
            Actor ??= actor;
        }
    }

    private CueSources FindSources(Cue cue, out bool strength, out bool sanctity)
    {
        // All owners observe the original cue. A claimed but unavailable source suppresses fallback.
        var sources = new CueSources();
        sources.Include(scenes.P7Transition.TrySource(cue, encounter, out var actor), actor);
        var first = scenes.FirstTrio.TrySource(cue, encounter, world, out var firstActor);
        sources.Include(scenes.HazardActors.TryWrothSource(cue, out actor), actor);
        sources.Include(first, firstActor);
        sources.Include(scenes.P5Finale.TrySource(cue, out actor), actor);
        sources.Include(scenes.P5Death.TrySource(cue, out actor), actor);
        sources.Include(scenes.P5Wrath.TrySource(cue, out actor), actor);
        sources.Include(scenes.Ward.TrySource(cue, out actor), actor);
        sources.Include(scenes.HeavyImpact.TrySource(cue, out actor), actor);
        strength = scenes.StrengthFinale.TrySource(cue, world, out actor);
        sources.Include(strength, actor);
        sanctity = scenes.SanctityRoute.TrySource(cue, world, out actor);
        sources.Include(sanctity, actor);
        sources.Include(scenes.SanctityGround.TrySource(cue, out actor), actor);
        return sources;
    }

    private void BeginCast(Cue cue, SimEnemy actor, EnemyAction action)
    {
        submittedCasts.Begin(cue, actor);
        if (!UseNativeDuration(cue))
            action = action with { Cast = action.Cast with { CastSecondsOverride = cue.Duration } };
        actor.Cast(action, Target(cue));
        if (cue.ActionId is not (25543 or 27974) && cue.AssociatedHazard is not { IsWildCharge: true } &&
            !IsOpeningSnapshot(cue)) return;
        cue.NativeCastAlreadyPresented = true;
        if (cue.AssociatedHazard != null) cue.AssociatedHazard.NativeCastAlreadyPresented = true;
    }

    private CastTarget Target(Cue cue)
    {
        if (IsSourceSelfVisual(cue)) return Actors.GetValueOrDefault(cue.ActorKey ?? "");
        if (encounter.Phase == Rules.Phase.P7DragonKing && scenes.P7Transition.TryDestination(cue, out var body)) return body;
        if (scenes.FirstTrio.TryDestination(cue, out var point) ||
            scenes.P5Finale.TryDestination(cue, out point) ||
            scenes.P5Death.TryDestination(cue, out point) ||
            scenes.P5Wrath.TryDestination(cue, out point) ||
            scenes.SanctityRoute.TryDestination(cue, out point)) return point;
        if (encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId == 25299) return Position(cue.Position);
        if (cue.ActionId == 26822) return scenes.Soul.Actor("Alphinaud");
        return cue.TargetSlot >= 0 ? world.Party.Get(cue.TargetSlot) : Position(cue.Position);
    }

    private bool IsSourceSelfVisual(Cue cue) => encounter.SourcePureHeart &&
        (encounter.Phase == Rules.Phase.P1Knights && cue.ActionId == 25302 ||
         encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId == 25552);

    private bool UseNativeDuration(Cue cue) => cue.ActionId == 27544 ||
        encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId is 25299 or 25570 or 25571;

    private bool IsOpeningSnapshot(Cue cue) => encounter.Phase == Rules.Phase.P1Knights &&
        cue.Kind == "CastStart" && cue.ActionId is 25306 or 25307 or 25308 or 25309;

    private EnemyAction PresentedAction(Cue cue, float castSeconds) => new((uint)cue.ActionId)
    {
        Cast = new() { CastSecondsOverride = UseNativeDuration(cue) ? null : castSeconds, FaceTarget = !cue.HasFacing },
        Timing = new() { ResolveSnapshotOffset = IsOpeningSnapshot(cue) ? CastSpec.ActionEffectOffset : 0 },
        Area = new() { AdjustTargets = (_, _) => HitTargets(cue).ToArray() },
        Effects = Effects(cue),
        PrepareExternalResponse = context => prepareIncoming(cue, context)
    };

    private IEnumerable<SimCharacter> HitTargets(Cue cue)
    {
        if (IsSourceSelfVisual(cue))
            return Actors.GetValueOrDefault(cue.ActorKey ?? "") is { IsActive: true, Dead: false } visual ? [visual] : [];
        return Recipients(cue).Distinct();
    }

    private IEnumerable<SimCharacter> Recipients(Cue cue)
    {
        foreach (var slot in DsrVisualHitEffect.HitSlots(encounter, cue))
        {
            var target = world.Party.Get(slot);
            if (target == null) continue;
            if (cue.ActionId is 26821 or 26822 && target is not { IsActive: true, Dead: false, Health: > 0 }) continue;
            yield return target;
        }
        if (cue.Kind == "CastStart" && cue.ActionId is 26814 or 26819 &&
            Actors.GetValueOrDefault(cue.ActorKey ?? "") is { IsActive: true, Dead: false, Proxy: { Exists: true, Health: > 0 } } self)
            yield return self;
        foreach (var key in cue.ResolvedActorKeys ?? [])
        {
            var actor = Actors.GetValueOrDefault(key) ?? scenes.Soul.Actor(key);
            if (actor is { IsActive: true, SpawnConfig.IsHostile: false, Dead: false, Proxy: { Exists: true, Health: > 0 } })
                yield return actor;
        }
    }

    private IReadOnlyList<IEnemyActionEffect> Effects(Cue cue)
    {
        var visual = new DsrVisualHitEffect(() => HitTargets(cue));
        if (encounter.Phase == Rules.Phase.P4Eyes && cue.ActionId is 26821 or 26822)
            return [visual, EnemyActionEffects.ApplyStatus((ushort)(cue.ActionId == 26821 ? 2748 : 2749), Rules.SoulRules.Duration)];
        if (encounter.Phase != Rules.Phase.P4Eyes || cue.ActionId is not (26815 or 26817 or 26820)) return [visual];
        if (!encounter.CoverageGaps.Contains(DsrEyeFeedbackEffect.CoverageGap))
            encounter.CoverageGaps.Add(DsrEyeFeedbackEffect.CoverageGap);
        return [visual, new DsrEyeFeedbackEffect(world, world.DamageContext,
            () => Actors.GetValueOrDefault("LeftEyeP4"), recordFeedback)];
    }
}
