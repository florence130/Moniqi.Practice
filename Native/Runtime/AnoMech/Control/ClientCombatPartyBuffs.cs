#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatPartyBuffCoordinator? partyBuffs;
    private HashSet<uint>? partyBuffStatusIds;
    private HashSet<uint>? partyDebuffStatusIds;
    private readonly Dictionary<CombatJobModelBridge, long> partyBuffRevisions = [];
    private string? partyBuffFailure;

    private void TickPartyBuffs(double now)
    {
        if (transport is not { Ready: true }) return;
        var recipients = new List<(SimCharacter Actor, CombatActorToken Token, CombatJobModelBridge Model)>();
        foreach (var (actor, model) in liveJobModels)
            if (!actor.Dead && !model.Faulted && transport.TryBind(actor, out var token))
                recipients.Add((actor, token!, model));
        if (playerModel is { Faulted: false } && playerModelActor is { Dead: false } &&
            transport.TryBind(playerModelActor, out var player))
            recipients.Add((playerModelActor, player!, playerModel));
        if (recipients.Count == 0) return;
        try
        {
            if (partyBuffs == null)
            {
                var catalog = recipients[0].Model.PartyBuffCatalog();
                partyBuffStatusIds = catalog.GetProperty("buffs").EnumerateArray()
                    .Select(buff => buff.GetProperty("statusId").GetUInt32()).ToHashSet();
                partyDebuffStatusIds = catalog.GetProperty("bossStatusIds").EnumerateArray()
                    .Select(status => status.GetUInt32()).ToHashSet();
                var ownerToken = recipients[0].Token;
                partyBuffs = new(ownerToken.WorldId, ownerToken.Generation, partyBuffStatusIds, partyDebuffStatusIds);
                transport.ConfigurePartyEffectStatuses(partyBuffStatusIds);
            }
            foreach (var (_, token, model) in recipients)
                transport.SynchronizePartyEffects(token, model.ConfirmedGrants(), ModelActionMetadata);
            var party = game.World.Party.AllMembers().Where(actor => actor.IsActive).ToArray();
            var actors = party.Where(actor => !actor.Dead).Concat(game.World.Children.OfType<SimEnemy>()
                .Where(actor => actor.IsActive && !actor.Dead && actor.ActiveStatuses.Any(status => partyBuffStatusIds!.Contains(status.StatusId))))
                .Distinct().ToArray();
            var tokens = new Dictionary<ulong, CombatActorToken>();
            foreach (var actor in party.Concat(actors).Distinct())
                if (transport.TryBind(actor, out var token)) tokens.TryAdd(actor.GameObjectId.Id, token!);
            var observations = new List<CombatPartyBuffObservation>();
            foreach (var actor in actors)
            {
                if (!tokens.TryGetValue(actor.GameObjectId.Id, out var target)) continue;
                var hostile = actor is SimEnemy enemy && enemy.SpawnConfig.IsHostile;
                foreach (var status in actor.ActiveStatuses)
                    if (status.IsActive && status.RemainingTime > 0 && partyBuffStatusIds!.Contains(status.StatusId) &&
                        tokens.TryGetValue(status.SourceObject.Id, out var source))
                        observations.Add(new(source, target, status.StatusId, status.Stacks, status.RemainingTime,
                            status.Revision, hostile));
            }
            partyBuffs.Observe(now, observations);
            foreach (var (_, token, model) in recipients)
            {
                if (partyBuffRevisions.TryGetValue(model, out var revision) && revision == partyBuffs.Revision) continue;
                model.SetPartyEffects(partyBuffs.ForRecipient(token, model.Snapshot.GetProperty("time").GetDouble()));
                partyBuffRevisions[model] = partyBuffs.Revision;
            }
            partyBuffFailure = null;
        }
        catch (Exception error)
        {
            partyBuffFailure = error.Message;
        }
    }

    private float ActiveRaidBuffsLeft(CombatJobModelBridge model, CombatActorToken? target)
    {
        if (partyBuffs == null) return 0;
        var now = model.Snapshot.GetProperty("time").GetDouble();
        return (float)partyBuffs.ForRecipient(model.SourceActor, now)
            .Where(window => window.Start <= now && window.End > now &&
                (window.Target == null || window.Target == target))
            .Select(window => window.End - now).DefaultIfEmpty(0).Max();
    }

    private void ClearPartyBuffs()
    {
        partyBuffs = null;
        partyBuffStatusIds = null;
        partyDebuffStatusIds = null;
        partyBuffRevisions.Clear();
        partyBuffFailure = null;
    }
}
