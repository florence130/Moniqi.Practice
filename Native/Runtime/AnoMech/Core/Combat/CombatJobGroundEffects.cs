#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record GroundPlacement(CombatGroundEffectRule Rule, string Instance, string Origin, Vector3 Position,
        ImmutableArray<CombatActorToken> Recipients = default)
    {
        internal readonly HashSet<string> IncomingOrigins = [];
        internal HashSet<double>? DamageTicks;
        internal int LastInsideMask = -1;
        internal int LastProjectedCount = -1;
        internal GroundPresentation? Presentation;
        internal (uint Sequence, uint Emitter)? Explosion;
        internal bool Started;
        internal double ConfirmedAt;
        internal double? RetiredAt;
        internal bool UsesSourceInstance => Rule.Kind is "periodic" or "bell";
    }

    private readonly Dictionary<string, GroundPlacement> pendingGroundPlacements = [];
    private readonly Dictionary<string, GroundPlacement> groundPlacements = [];
    // A callback can arrive after consumption. Only the star needs its visual
    // actor for that callback. Neither retired placement authorizes another press.
    private GroundPlacement? lastBell;
    private GroundPlacement? detonatingStar;
    private string? detonationOrigin;
    private bool matureOnDetonation;
    private RoomGroundView? pendingStarView;
    internal bool CanDetonateStar => !disposed && !Faulted && job == "AST" && (selectedJob90 || UsesLevel100JobRules) &&
        TryGetGroundCenter(CombatGroundEffectRules.Star.Resource, out _);
    public string? GroundEffectReason { get; private set; }
    public CombatJobActionMetadata? NativeMetadata(uint actionId) => nativeData?.Action(actionId) ?? metadata(actionId);

    private string? PrepareGroundPlacement(CombatJobModelAction skill, string sequence, Vector3? position, CombatActorState caster)
    {
        if ((job == "AST" && skill.ActionId is 7439 or 8324 || job == "DRK" && skill.ActionId == 3639) &&
            !selectedJob90 && !UsesLevel100JobRules) return null;
        if (job == "AST" && skill.ActionId == 8324)
        {
            if (!CanDetonateStar || !groundPlacements.TryGetValue("EARTHLY_DOMINANCE", out var star))
                throw new InvalidOperationException("Stellar Detonation requires a current Earthly Star.");
            detonationOrigin = sequence;
            detonatingStar = star;
            matureOnDetonation = Resource("GIANT_DOMINANCE") > 0;
            return null;
        }
        var rule = CombatGroundEffectRules.Embedded.Placement(job, skill.ActionId, profile.Level);
        if (job == "DRK" && skill.ActionId == 3639 && profile.Level >= CombatGroundEffectRules.Salt.MinimumLevel)
        {
            rule = CombatGroundEffectRules.Salt;
            position = caster.Position;
        }
        if (rule == null) return null;
        if (position is not { } point || !float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z) ||
            Vector3.Distance(caster.Position, point) > rule.PlacementRange + caster.HitboxRadius)
            throw new InvalidOperationException("A ground action requires its actual finite, in-range accepted native position.");
        if (rule.Kind == "periodic" && NativeMetadata(skill.ActionId) is not { HasTargetPermissions: true, CastType: 7 })
            throw new InvalidOperationException("A reviewed ground field requires its actual native area action.");
        var placement = new GroundPlacement(rule, Guid.NewGuid().ToString("N"), sequence, point,
            rule.Kind == "periodic" ? friendlyParty : default);
        pendingGroundPlacements.Add(sequence, placement);
        return placement.UsesSourceInstance ? placement.Instance : null;
    }

    private Vector3 ReleasePosition(string sequence, Vector3 fallback)
    {
        if (pendingGroundPlacements.TryGetValue(sequence, out var placement)) return placement.Position;
        if (sequence == detonationOrigin && detonatingStar != null) return detonatingStar.Position;
        foreach (var active in groundPlacements.Values)
            if (active.Origin == sequence) return active.Position;
        if (job == "WHM" && inputActions.GetValueOrDefault(sequence) == "LITURGY_POP" &&
            (groundPlacements.GetValueOrDefault("LITURGY_OF_THE_BELL") ?? lastBell) is { } bell) return bell.Position;
        return fallback;
    }

    internal bool TryGetGroundCenter(string resource, out Vector3 center)
    {
        center = default;
        if (resource == "GIANT_DOMINANCE") resource = "EARTHLY_DOMINANCE";
        if (resource == "STARRY_MUSE") resource = "INSPIRATION";
        if (resource == "LEY_LINES") SynchronizeLeyBoundary();
        if (!groundPlacements.TryGetValue(resource, out var placement) || !GroundOwnerCurrent(placement) ||
            !GroundResourceActive(placement)) return false;
        center = placement.Position;
        return true;
    }

    private bool GroundOwnerCurrent(GroundPlacement placement) => !cancelledInputs.Contains(placement.Origin) &&
        IsInputCurrent(placement.Origin) && transport.TryRead(source, out var owner, out _) && owner is { Alive: true };

    private bool GroundResourceActive(GroundPlacement placement) => placement.Rule.Kind switch
    {
        "ley" => transport is OwnedWorldCombatTransport native && native.TryLeyCenter(source, placement.Instance, out var center) &&
            center == placement.Position,
        "landscape" or "return" or "damage" => IndicatorStacks(placement.Rule.Resource, out var origin) > 0 && origin == placement.Origin,
        "periodic" =>
            FieldState(placement) is { ValueKind: JsonValueKind.Object } state && state.GetProperty("remaining").GetDouble() > 0,
        _ => Resource(placement.Rule.Resource) > 0 ||
            placement.Rule.Kind == "star" && Resource("GIANT_DOMINANCE") > 0
    };

    private void ConfirmGroundPlacement(string sequence)
    {
        if (!pendingGroundPlacements.Remove(sequence, out var placement)) return;
        if (placement.Rule.Kind == "landscape" && UsesPainterLandscape)
        {
            if (painterLandscape is { } field && field.Origin == sequence) placement = placement with { Position = field.Point };
            else painterLandscape = (sequence, placement.Position);
        }
        if (groundPlacements.TryGetValue(placement.Rule.Resource, out var previous)) RetirePlacement(previous);
        if (placement.UsesSourceInstance)
        {
            var result = dispatch(new { op = "confirmGroundEffect", id, origin = sequence, instance = placement.Instance });
            if (!result.GetProperty("confirmed").GetBoolean())
                throw new InvalidOperationException("The ground instance was not confirmed by its source resource.");
        }
        if (placement.Rule.Kind == "bell") lastBell = null;
        if (placement.Rule.Kind == "star")
        {
            pendingStarView = null;
            ClearDetonation();
        }
        placement.ConfirmedAt = snapshot.GetProperty("time").GetDouble();
        groundPlacements[placement.Rule.Resource] = placement;
        GroundEffectReason = $"{placement.Rule.PlacementKey} confirmed at its accepted world position.";
        SynchronizeGroundRecipients();
    }

    private void RetirePlacement(GroundPlacement placement)
    {
        groundPlacements.Remove(placement.Rule.Resource);
        // Resource expiry can precede either half of an automatic detonation. Both
        // callbacks share one immutable center, even when the source omits the origin.
        if (!disposed && placement.Rule.Kind is ("star" or "bell") && GroundOwnerCurrent(placement))
        {
            placement.RetiredAt = snapshot.GetProperty("time").GetDouble();
            if (placement.Rule.Kind == "star")
            {
                detonatingStar = placement;
                return; // The visual actor must survive until the source potency callback.
            }
            else lastBell = placement;
        }
        placement.Presentation?.Dispose();
        placement.Presentation = null;
        if (placement.Rule.Kind == "periodic") RetireGroundField(placement);
        if (placement.UsesSourceInstance)
            dispatch(new { op = "retireGroundEffect", id, resource = placement.Rule.Resource, instance = placement.Instance });
    }

    private void ClearDetonation()
    {
        if (detonatingStar?.RetiredAt != null) detonatingStar.Presentation?.Dispose();
        detonatingStar = null;
        detonationOrigin = null;
    }

    private GroundPlacement? PresentDetonation()
    {
        var star = groundPlacements.GetValueOrDefault(CombatGroundEffectRules.Star.Resource) ?? detonatingStar;
        if (star == null || star.Explosion.HasValue || transport is not OwnedWorldCombatTransport) return star;
        // Manual use consumes dominance at press. Automatic expiry is always
        // mature. Neither callback may read the now-empty resource as an early pop.
        var mature = detonationOrigin == null || matureOnDetonation;
        star.Explosion = star.Presentation?.Detonate(mature) ?? default;
        // The damage and healing callbacks can retire the field within one owner
        // tick. Publish its existing room identity on the next collection.
        pendingStarView = star.Presentation?.RoomView();
        if (star.Explosion.Value.Sequence == 0) GroundEffectReason = "Stellar visual actor unavailable at detonation.";
        return star;
    }

    private ImmutableArray<CombatActorToken> GroundRecipients(GroundPlacement placement) => friendlyParty.Where(token =>
        InField(placement, token)).ToImmutableArray();

    private bool RetainGroundCallback(GroundPlacement placement, double delay)
    {
        if (!GroundOwnerCurrent(placement)) return false;
        if (placement.RetiredAt is not { } end || snapshot.GetProperty("time").GetDouble() <= end + delay) return true;
        return pendingEvents.Any(e =>
        {
            var payload = e.GetProperty("args")[0];
            if (placement.Rule.Kind == "star")
                return payload.TryGetProperty("skill", out var skill) && skill.ValueEquals("STELLAR_DETONATION") &&
                    (OriginOf(payload) is not { } origin || origin == placement.Origin || origin == detonationOrigin);
            return payload.TryGetProperty("groundEffect", out var tag) && tag.ValueKind == JsonValueKind.Object &&
                tag.GetProperty("instance").ValueEquals(placement.Instance);
        });
    }

    private void SynchronizeGroundRecipients()
    {
        SynchronizeLeyBoundary();
        foreach (var p in pendingGroundPlacements.Values.ToArray())
        {
            if (!cancelledInputs.Contains(p.Origin) && (!sequences.TryGetValue(p.Origin, out var input) || input.Accepted)) continue;
            pendingGroundPlacements.Remove(p.Origin);
            if (p.Rule.Kind == "periodic") RetireGroundField(p);
        }
        if (lastBell != null && !RetainGroundCallback(lastBell, .71)) lastBell = null;
        detonatingStar?.Presentation?.CheckModel();
        if (detonatingStar != null && (!RetainGroundCallback(detonatingStar, .53) || detonationOrigin != null &&
            (cancelledInputs.Contains(detonationOrigin) || sequences.TryGetValue(detonationOrigin, out var pop) && !pop.Accepted)))
            ClearDetonation();
        foreach (var placement in groundPlacements.Values.ToArray())
        {
            if (!GroundOwnerCurrent(placement)) { RetirePlacement(placement); continue; }
            if (!GroundResourceActive(placement))
            {
                // Salt has a source-side application delay. Never display the field before it lands.
                if (placement.Rule.Kind == "salt" && !placement.Started &&
                    snapshot.GetProperty("time").GetDouble() - placement.ConfirmedAt <= .76) continue;
                if (placement.Rule.Kind == "periodic") continue; // The source field owns its lingering recipient statuses.

                RetirePlacement(placement);
                continue;
            }
            if (!placement.Started)
            {
                placement.Started = true;
                if (transport is OwnedWorldCombatTransport native)
                    placement.Presentation = native.ShowGround(source, placement.Rule, placement.Position, (byte)profile.Level,
                        reason => GroundEffectReason = reason);
            }
            placement.Presentation?.CheckModel();
            if (placement.Rule.Kind != "bell") continue;
            var recipients = GroundRecipients(placement);
            SetFriendlySequence("ground:" + placement.Instance, recipients);
            if (placement.LastProjectedCount == recipients.Length) continue;
            dispatch(new { op = "groundRecipients", id, resource = placement.Rule.Resource, instance = placement.Instance, count = recipients.Length });
            placement.LastProjectedCount = recipients.Length;
        }
        SynchronizeFieldGeometry();
    }

    private GroundPlacement? GroundEventOwner(JsonElement tag)
    {
        var resource = tag.GetProperty("resource").GetString()!;
        var placement = groundPlacements.GetValueOrDefault(resource);
        if (placement == null && resource == "LITURGY_OF_THE_BELL") placement = lastBell;
        return placement != null && tag.GetProperty("instance").ValueEquals(placement.Instance) ? placement : null;
    }

    private string ContextOrigin(JsonElement emitted, string origin)
    {
        var payload = emitted.GetProperty("args")[0];
        if (job == "AST" && string.IsNullOrEmpty(origin) && payload.TryGetProperty("skill", out var action) &&
            action.ValueEquals("STELLAR_DETONATION") && (groundPlacements.GetValueOrDefault("EARTHLY_DOMINANCE") ?? detonatingStar) is { } star)
            return star.Origin;
        if (emitted.GetProperty("kind").ValueEquals("healing") &&
            payload.TryGetProperty("groundEffect", out var ground) && ground.ValueKind == JsonValueKind.Object &&
            GroundEventOwner(ground) is { } placement &&
            (placement.IncomingOrigins.Contains(origin) || origin == "ground:" + placement.Instance))
            return placement.Origin;
        return origin;
    }

    private bool TryGroundEvent(JsonElement potency, out Vector3 position)
    {
        position = default;
        CaptureSlipstreamImpact(potency);
        if (ManualDamageField(potency) is { } zone)
        {
            position = zone.Position;
            return true;
        }
        if (job == "AST" && potency.TryGetProperty("skill", out var skill) && skill.ValueEquals("STELLAR_DETONATION"))
        {
            var origin = OriginOf(potency);
            var star = groundPlacements.GetValueOrDefault("EARTHLY_DOMINANCE") ?? detonatingStar;
            if (star == null || !GroundOwnerCurrent(star) ||
                !string.IsNullOrEmpty(origin) && origin != star.Origin && origin != detonationOrigin) return false;
            position = star.Position;
            return true;
        }
        if (!potency.TryGetProperty("groundEffect", out var effect) || effect.ValueKind != JsonValueKind.Object) return false;
        var placement = GroundEventOwner(effect) ?? throw new InvalidOperationException("A ground healing event lost its confirmed placement.");
        position = placement.Position;
        return true;
    }
}
