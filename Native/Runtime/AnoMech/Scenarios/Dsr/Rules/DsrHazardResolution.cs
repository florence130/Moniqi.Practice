using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void ResolveHazard(Hazard hazard)
    {
        var pinnedPierce = IsPinnedFirstHazard(hazard) && hazard.ActionId == 27530 && hazard.TargetSlot >= 0;
        if (pinnedPierce)
            hazard.Length = Vec2.Distance(hazard.Origin, Party[hazard.TargetSlot].Position);
        var cue = Emit(hazard.ActionId, "Resolve", hazard.ActorKey, hazard.Label, hazard.Origin, hazard.TargetSlot);
        cue.AssociatedHazard = hazard;
        cue.NativeCastAlreadyPresented = hazard.NativeCastAlreadyPresented;
        // Several helpers can share the same origin with different bait directions.
        cue.Facing = hazard.Facing;
        cue.HasFacing = hazard.Shape is Shape.Rect or Shape.Cone or Shape.Cross;

        var inside = HazardOccupants(hazard, pinnedPierce);
        if (hazard.IsWildCharge && FindActor("NidhoggP6") is { } dark && FindActor("HraesvelgrP6") is { } light)
            inside = inside.Where(p => (Vec2.Distance(p.Position, dark.Position) < Vec2.Distance(p.Position, light.Position)) ==
                (hazard.ActionId == 27966)).ToArray();
        cue.ResolvedHitSlots = inside.Where(p => CountsAsHit(hazard, p)).Select(p => p.Slot).ToArray();
        hazard.ResolvedHitSlots = cue.ResolvedHitSlots;
        ResolveStrengthBash(hazard, cue.ResolvedHitSlots);
        if (ResolveSourceWroth(hazard, inside) || ResolveCounterGeirskogul(hazard, inside, cue) ||
            ResolveSoulHazard(hazard, inside, cue) || ResolvePinnedWrath(hazard, inside, cue) ||
            ResolveSourceHyperdimensional(hazard, inside))
            return;
        if (hazard.ActionId == 25369)
            ResolveBrightwing(hazard, inside);
        if (hazard.IsWildCharge)
            ResolveWildCharge(hazard, inside);
        else if (hazard.Label != "净化池")
            ResolveShape(hazard, inside);
    }

    private PartyMember[] HazardOccupants(Hazard hazard, bool pinnedPierce)
    {
        if (wrothHits.TryGetValue(hazard, out var hits))
            return hits;
        if (IsCounterGeirskogul(hazard))
            return CounterGeirskogulHits(hazard);
        if (SoulState(hazard) != null)
            return SoulHits(hazard);
        return Party.Where(p => p.Alive && (hazard.Shape == Shape.Knockback || pinnedPierce && p.Slot == hazard.TargetSlot ||
            hazard.Contains(p.Position))).ToArray();
    }

    private static bool CountsAsHit(Hazard hazard, PartyMember member)
        => (hazard.AllowOppositeBreath || (hazard.ExemptMask & (1 << member.Slot)) == 0) &&
            (hazard.Shape != Shape.Gaze || FacesGaze(hazard, member));

    private static bool FacesGaze(Hazard hazard, PartyMember member)
        => Vec2.Dot(Vec2.Direction(member.Facing), (hazard.Origin - member.Position).Normalized) > 0;

    private void ResolveBrightwing(Hazard hazard, PartyMember[] inside)
    {
        foreach (var member in inside)
        {
            if (member.Status == "光翼已承接")
                Fail(member.Slot, "重复承接光翼");
            member.Status = "光翼已承接";
            if (SourcePureHeart && Phase == Phase.P1PureHeart)
            {
                MarkSourceSkyblind(hazard, member.Slot);
                continue;
            }
            if (Hazards.Any(other => other.ActionId == 25370 && other.BaitedSlot == member.Slot &&
                Math.Abs(other.Resolve - hazard.Resolve - 2.5f) < .001f))
                continue;
            var puddle = H(Shape.Circle, 25370, "天之盲目落点", member.Position, hazard.Resolve + 2.5f, 3);
            puddle.BaitedSlot = member.Slot;
            puddle.Evidence = "Actual Brightwing hits with the retained 2.5-second rehearsal puddle delay; original Skyblind expiration remains uncalibrated.";
        }
    }

    private void ResolveShape(Hazard hazard, PartyMember[] inside)
    {
        switch (hazard.Shape)
        {
            case Shape.Tower or Shape.Stack:
                ResolveSoak(hazard, inside);
                break;
            case Shape.Gaze:
                foreach (var member in Party)
                    if (member.Alive && FacesGaze(hazard, member))
                        Fail(member.Slot, hazard.Label + "：面向凝视源");
                break;
            case Shape.Knockback:
                ResolveKnockback(hazard);
                break;
            case Shape.Spread:
                foreach (var member in inside)
                    if (member.Slot != hazard.TargetSlot)
                        Fail(member.Slot, hazard.Label + "：分散重叠");
                break;
            default:
                foreach (var member in inside)
                    ResolveDirectHit(hazard, member);
                break;
        }
    }

    private void ResolveSoak(Hazard hazard, PartyMember[] inside)
    {
        if (inside.Length < hazard.RequiredCount || inside.Length > hazard.MaxCount)
            Fail(-1, $"{hazard.Label}：人数错误（{inside.Length}/{hazard.RequiredCount}）");
        foreach (var member in inside)
        {
            if ((hazard.AllowedMask & (1 << member.Slot)) == 0 || hazard.TankOnly && member.Slot > 1 ||
                hazard.RequiredEyeColor != "" && member.EyeColor != hazard.RequiredEyeColor)
                Fail(member.Slot, hazard.Label + "：角色/状态不允许承接");
            if (hazard.ActionId == 25575 && OverlapsHiemalStorms(member, hazard.Resolve))
                Fail(member.Slot, hazard.Label + "：同时承接多个分摊");
        }
    }

    private bool OverlapsHiemalStorms(PartyMember member, float at)
    {
        // Simultaneous stacks use the current target positions even before their tick.
        var hits = 0;
        foreach (var other in Hazards)
            if (other is { ActionId: 25575, Shape: Shape.Stack, TargetSlot: >= 0 } && Math.Abs(other.Resolve - at) < .001f &&
                Vec2.Distance(member.Position, Party[other.TargetSlot].Position) <= other.Radius && ++hits > 1)
                return true;
        return false;
    }

    public bool BlocksKnockback(PartyMember member, Hazard hazard) =>
        hazard.ActionId == 25308 && ConfirmedKnockbackImmunity?.Invoke(member.Slot) == true;

    private void ResolveKnockback(Hazard hazard)
    {
        foreach (var member in Party)
        {
            if (!member.Alive || BlocksKnockback(member, hazard)) continue;
            member.Position += (member.Position - hazard.Origin).Normalized * hazard.KnockbackDistance;
            CheckBoundary(member);
        }
    }

    private void ResolveDirectHit(Hazard hazard, PartyMember member)
    {
        if ((hazard.ExemptMask & (1 << member.Slot)) != 0)
            return;
        var tank = hazard.Label.Contains("坦克");
        if (hazard.TargetSlot != member.Slot || !(tank || hazard.Label.Contains("诱导")))
        {
            Fail(member.Slot, hazard.Label + "：命中");
            return;
        }
        if (tank && (member.Slot > 1 || member.MitigationUntil < Time && !member.ObservedDamageReduction))
            Fail(member.Slot, hazard.Label + "：非坦克或未减伤");
        if (hazard.ActionId == 25541 && member.HeavenlyHeelVulnerable)
            Fail(member.Slot, "天踵后未换坦：原目标继续承接阿斯卡隆之威");
        if (hazard.ActionId == 25543)
            member.HeavenlyHeelVulnerable = true;
    }
}
