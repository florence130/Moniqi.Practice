#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public interface ICombatPartyEffectTransport
{
    void ConfigurePartyEffectStatuses(IReadOnlySet<uint> statuses);
    void SynchronizePartyEffects(CombatActorToken source, IReadOnlyList<CombatJobConfirmedGrant> grants,
        Func<uint, CombatJobActionMetadata?> metadata);
    void ClearPartyEffects(CombatActorToken source);
}

public sealed partial class OwnedWorldCombatTransport : ICombatPartyEffectTransport, ICombatEncounterPartyDefenseTransport
{
    private readonly Dictionary<CombatActorToken, string> encounterPartyDefenseSources = [];
    public void ConfigureEncounterPartyDefenseSource(CombatActorToken source, string profile, int level)
    {
        if (!TryRead(source, out var actor, out _) ||
            actor is not { Alive: true, PartyMember: true, Hostile: false } ||
            (profile is CombatEncounterPartyDefense.PartyDefense100 or CombatEncounterPartyDefense.DarkMissionary100) && !UsesLevel100Rules || !CombatEncounterPartyDefense.Supports(profile, Get(source).Proxy.ClassJob, level))
            throw new InvalidOperationException("Encounter party defense requires the actual owned party defense provider.");
        encounterPartyDefenseSources[source] = profile;
    }
    public bool IsConfirmedPartyEffect(CombatActorToken source, CombatActorToken target, uint statusId) =>
        partyEffectStates.Any(p => p.Key.Grant.Source == source && p.Key.Target == target && p.Key.Grant.StatusId == statusId && p.Value.Status.IsActive &&
            ReferenceEquals(Get(target).Actor.FindStatus((ushort)statusId, Get(source).Actor.GameObjectId), p.Value.Status));
    private sealed record PartyGrantKey(CombatActorToken Source, string Sequence, string SourceKey, long Revision, uint StatusId);
    private sealed record PartyStatusKey(PartyGrantKey Grant, CombatActorToken Target);
    private sealed record PartyStatus(SimStatus Status, double Expires, int Stacks,int SourceLevel);
    private readonly HashSet<uint> partyEffectStatuses = [];
    public string? PartyEffectReason {get;private set;}
    private readonly Dictionary<PartyGrantKey, (CombatActorToken Target, long Life)[]> partyGrantRecipients = [];
    private readonly Dictionary<PartyStatusKey, PartyStatus> partyEffectStates = [];
    private readonly HashSet<PartyStatusKey> removedPartyEffects = [];
    private bool CurrentPartner(CombatActorToken source, CombatActorToken target) =>
        dancePartners.TryGetValue(source, out var link) && link.Partner == target && link.Closed.IsActive && link.PartnerStatus.IsActive;

    public void ConfigurePartyEffectStatuses(IReadOnlySet<uint> statuses)
    {
        partyEffectStatuses.UnionWith(statuses);
        if (statuses.Contains(1297)) partyEffectStatuses.Add(1239);
        if (statuses.Contains(2105)) partyEffectStatuses.Add(1821);
        foreach (var (key, value) in modelStatuses.Where(pair => partyEffectStatuses.Contains(pair.Value.Id)).ToArray())
        {
            if (value.Status.IsActive) value.Status.Despawn();
            modelStatuses.Remove(key);
            removedModelStatuses.Remove(key);
        }
    }

    public static float? PartyEffectRadius(uint actionId, CombatJobActionMetadata metadata) => actionId switch
    {
        114 or 116 or 3559 => 50,
        16004 or 16193 or 16194 or 16195 or 16196 => 30,
        _ => metadata.CastType == 2 && metadata.EffectRange > 0 ? metadata.EffectRange : null,
    };

    public void SynchronizePartyEffects(CombatActorToken source, IReadOnlyList<CombatJobConfirmedGrant> grants,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (!TryRead(source, out var caster, out _) || caster is not { Alive: true }) return;
        var wanted = new HashSet<PartyStatusKey>();
        var activeGrants = new HashSet<PartyGrantKey>();
        foreach (var grant in grants)
        {
            if (!partyEffectStatuses.Contains(grant.StatusId)) continue;
            if (encounterPartyDefenseSources.TryGetValue(source, out var profile) && CombatEncounterPartyDefense.Rules.Any(rule => rule.StatusId == grant.StatusId))
            {
                if (profile != grant.Profile) throw new InvalidOperationException("The grant differs from the selected defense profile.");
                CombatEncounterPartyDefense.Validate(grant, Get(source).Proxy.ClassJob);
            }
            if (grant.StatusId > ushort.MaxValue || grant.Stacks is < 1 or > ushort.MaxValue ||
                !double.IsFinite(grant.Remaining) || grant.Remaining is <= 0 or > 86400 ||
                metadata(grant.ActionId) is not { } action)
                throw new InvalidOperationException("The confirmed party effect has no valid native delivery payload.");
            if(CombatPartyMitigationRules.Embedded.ByStatus((ushort)grant.StatusId) is{} defense&&
                (caster.Hostile||Get(source).Proxy.ClassJob!=defense.JobId||grant.SourceLevel<defense.UnlockLevel||grant.SourceLevel>100||grant.SourceKey!=defense.Resource||grant.ActionId!=defense.ActionId||grant.Scope!="party"))
                throw new InvalidOperationException("Party mitigation grant does not match its reviewed source provider/resource/level/scope.");
            if (grant.StatusId == CombatMantraRules.Embedded.Rule.StatusId &&
                (caster.Hostile || Get(source).Proxy.ClassJob != 20 || grant.SourceLevel < CombatMantraRules.Embedded.Rule.MinimumLevel ||
                 grant.SourceLevel > 100 || grant.SourceKey != "MANTRA" || grant.ActionId != CombatMantraRules.Embedded.Rule.ActionId ||
                 grant.Scope != "party" || grant.Stacks != 1 || grant.Remaining > CombatMantraRules.Embedded.Rule.DurationSeconds))
                throw new InvalidOperationException("Mantra grant does not match its reviewed provider/resource/level/scope/window.");
            if (grant.StatusId == 1182 &&
                (caster.Hostile || Get(source).Proxy.ClassJob != 20 || (grant.SourceLevel is < 70 or > 90 && !(UsesLevel100Rules && grant.SourceLevel == 100)) ||
                 grant.SourceKey != "MEDITATIVE_BROTHERHOOD" || grant.ActionId != 7396 || grant.Scope != "party" ||
                 grant.Stacks != 1 || grant.Remaining > 20))
                throw new InvalidOperationException("Meditative Brotherhood grant does not match its reviewed provider/resource/level/scope/window.");
            var identity = new PartyGrantKey(source, grant.Sequence, grant.SourceKey, grant.Revision, grant.StatusId);
            activeGrants.Add(identity);
            if (!partyGrantRecipients.TryGetValue(identity, out var targets))
            {
                targets = grant.Recipients.Distinct().Where(target =>
                {
                    if (!TryRead(target, out var actor, out _) || actor is not { Alive: true }) return false;
                    if(!PartyMitigationRecipientAvailable(source,target,grant.StatusId))return false;
                    var distance = Vector3.Distance(caster.Position, actor.Position);
                    var reach = caster.HitboxRadius + actor.HitboxRadius;
                    return grant.Scope switch
                    {
                        "self" => target == source,
                        "party" => actor.PartyMember && !actor.Hostile && PartyEffectRadius(grant.ActionId, action) is { } radius &&
                            (grant.RangeCheckedAtRelease || distance <= radius + reach),
                        "selected" => !actor.Hostile && (target == source && action.CanTargetSelf ||
                            target != source && (actor.PartyMember && action.CanTargetParty || action.CanTargetAlly)) && distance <= action.EffectiveRange + reach,
                        "partner" => CurrentPartner(source, target) && actor.PartyMember && !actor.Hostile,
                        "enemy" => actor.Hostile && (action.CanTargetHostile || action.CastType == 2 && action.EffectRange > 0) && distance <= action.EffectiveRange + reach,
                        _ => throw new InvalidOperationException("Unknown confirmed party-effect recipient scope."),
                    };
                }).Select(target => (target, Get(target).Actor.LifeRevision)).ToArray();
                partyGrantRecipients.Add(identity, targets);
            }
            foreach (var (target, life) in targets)
            {
                var key = new PartyStatusKey(identity, target);
                // A grant belongs to the original life even if no source
                // update observed the interval between death and a raise.
                if (BoundLife(target) != life) continue;
                if (!TryRead(target, out var actor, out _) || actor is not { Alive: true } ||
                    grant.Scope == "partner" && !CurrentPartner(source, target)) continue;
                wanted.Add(key);
                if (removedPartyEffects.Contains(key)) continue;
                var recipient = Get(target).Actor;
                var nativeStatus = target == source ? grant.StatusId switch
                {
                    1297 when grant.ActionId == 7520 => (ushort)1239,
                    2105 => (ushort)1821,
                    _ => (ushort)grant.StatusId,
                } : (ushort)grant.StatusId;
                foreach (var (oldKey, oldValue) in partyEffectStates.Where(pair => pair.Key != key &&
                    pair.Key.Grant.Source == source && pair.Key.Target == target && pair.Key.Grant.StatusId == grant.StatusId).ToArray())
                {
                    if (oldValue.Status.IsActive) oldValue.Status.Despawn();
                    partyEffectStates.Remove(oldKey);
                    removedPartyEffects.Remove(oldKey);
                }
                if (partyEffectStates.TryGetValue(key, out var prior))
                {
                    if (!prior.Status.IsActive || !ReferenceEquals(recipient.FindStatus(prior.Status.StatusId, Get(source).Actor.GameObjectId), prior.Status))
                    { removedPartyEffects.Add(key); continue; }
                    if (prior.Stacks == grant.Stacks && Math.Abs(prior.Expires - (world.Events.CombatElapsed + grant.Remaining)) < .2) continue;
                }
                // Expedience uses the same movement magnitude as Sprint. The source
                // resource stays at one while the native status carries the speed.
                var parameter = nativeStatus == 2712 && grant.ActionId == 25868
                    ? UserActions.SprintHandler.SprintStatusParam : grant.Stacks;
                var added = recipient.AddStatus(nativeStatus, (float)grant.Remaining, parameter, true,
                    Get(source).Actor.GameObjectId, broadcastAddEvent: false);
                if (added != null)
                {
                    partyEffectStates[key] = new(added, world.Events.CombatElapsed + grant.Remaining, grant.Stacks, grant.SourceLevel);
                    // A party action can check Meditative Brotherhood before this recipient's next world tick.
                    if (grant.StatusId == 1182 || grant.RangeCheckedAtRelease) recipient.FlushPendingStatuses();
                }
            }
        }
        foreach (var (key, value) in partyEffectStates.Where(pair => pair.Key.Grant.Source == source && !wanted.Contains(pair.Key)).ToArray())
        {
            if (value.Status.IsActive) value.Status.Despawn();
            partyEffectStates.Remove(key);
        }
        foreach (var key in partyGrantRecipients.Keys.Where(key => key.Source == source && !activeGrants.Contains(key)).ToArray())
            partyGrantRecipients.Remove(key);
        removedPartyEffects.RemoveWhere(key => key.Grant.Source == source && !activeGrants.Contains(key.Grant));
    }

    public void ClearPartyEffects(CombatActorToken source)
    {
        encounterPartyDefenseSources.Remove(source);
        foreach (var (key, value) in partyEffectStates.Where(pair => pair.Key.Grant.Source == source).ToArray())
        {
            if (value.Status.IsActive) value.Status.Despawn();
            partyEffectStates.Remove(key);
        }
        foreach (var key in partyGrantRecipients.Keys.Where(key => key.Source == source).ToArray()) partyGrantRecipients.Remove(key);
        removedPartyEffects.RemoveWhere(key => key.Grant.Source == source);
    }
}
