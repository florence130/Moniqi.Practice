using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Combat;

internal partial class CombatParty100
{
    protected sealed record PlayerInput(PlayerAction Action, SimPlayer Source, SimCharacter Target, string Key, uint ResolvedAction, DamageEventContext Context);
    protected readonly Dictionary<ushort, PlayerInput> pendingPlayer = [];
    private readonly ManualActionSeat manualQueue = new();
    internal Action<PlayerAction>? PlayerReleased { get; set; }
    internal bool PlayerSequenceReserved(ushort sequence) => manualQueue.Reserved(sequence) || pendingPlayer.ContainsKey(sequence);
    internal bool HasQueuedPlayerInput => manualQueue.HasPending;
    internal bool HasCommittedRelease(uint action, ulong target, bool selfOnly) => manualQueue.HasCommittedRelease(action, target, selfOnly);
    internal bool HasPlayerRequest(PlayerAction action) => manualQueue.Matches(action) ||
        pendingPlayer.TryGetValue(action.SourceSequence, out var pending) && ManualActionSeat.SameRequest(pending.Action, action);
    protected sealed record PeerCastInput(PeerCast Origin, uint ResolvedAction, SimCharacter Target, string Key);
    protected readonly Dictionary<SimCharacter, PeerCastInput> peerCasts = [];
    private readonly Dictionary<SimCharacter, Queue<ushort>> peerFinishedInputs = [];
    private readonly Dictionary<SimNetworkPuppet, (CombatActorToken Target, float Updated)> peerAutoTargets = [];

    internal Func<uint, ulong, ushort, bool>? OwnsSteeredRequest { get; set; }

    protected bool CanCastWhileSteering(SimCharacter actor) => CombatCastMovement.CanWalkDuringCast(actor) ||
        actor is SimPlayer && CombatCastMovement.IsMobileCaster(actor) && OwnsSteeredRequest != null && AutomaticPartyInput(actor);

    internal bool PermitsSteeredCast(uint action, ulong target, ushort sequence) =>
        !disposed && current() && sequence != 0 && pendingPlayer.TryGetValue(sequence, out var input) &&
        input.Action.Step == PlayerActionStep.CastStarted && input.Action.ActionId == action && input.Action.TargetId == target &&
        (input.Target is SimEnemy || ReferenceEquals(input.Target, input.Source)) && !input.Source.Dead &&
        input.Context == world.DamageContext && input.Source.IsAlive() &&
        CanCastWhileSteering(input.Source) && OwnsSteeredRequest?.Invoke(action, target, sequence) == true;

    protected static uint MudraButton(uint action) => CombatJobNativeData.MudraButton(action);

    // Status collection must never create a job session or advance the simulation.
    internal CombatJobModelBridge? ExistingPlayerModel(SimPlayer player) =>
        !disposed && current() && ReferenceEquals(world.Party.Player, player) && models.TryGetValue(player, out var existing) &&
        existing.Snapshot.GetProperty("level").GetInt32() == 100 ? existing : null;

    internal bool OwnsPlayerJobState => !disposed && current() && world.Party.Player is { } player &&
        Model(player) is { Faulted: false };

    internal void AdvancePlayerInput(SimPlayer player, CombatJobModelBridge model)
    {
        if (ExistingPlayerModel(player) == model && !model.Faulted)
            AdvanceModel(player, model, world.Events.Elapsed);
    }

    internal bool OwnsPlayerAction(PlayerAction action) => arena is not ILocalActionSet && !disposed && current() && action.ActionType == ActionType.Action &&
        action.SourceSequence != 0 && world.Party.Player is { } player && Model(player) is { Faulted: false } model &&
        (manualQueue.Matches(action) || pendingPlayer.TryGetValue(action.SourceSequence, out var held) &&
            held.Action.ActionId == action.ActionId && held.Action.TargetId == action.TargetId ||
            model.OwnsManualButton(action.ActionId));

    internal void AcceptPlayer(PlayerAction action) => AcceptPlayer(action, null);
    internal bool AcceptMedicineItem(PlayerAction action)
    {
        if (arena is ILocalActionSet || action.ActionType != ActionType.Item || action.Step != PlayerActionStep.Resolved ||
            world.Party.Player is not { } player || !player.IsAlive() || player.ActionsLocked ||
            Model(player) is not { } model) return false;
        return model.TryUseMedicineItem(action.ActionId);
    }

    private void AcceptPlayer(PlayerAction action, ManualActionQueue.Retry? retry)
    {
        if (world.Party.Player is not { } player || disposed || !current() ||
            retry == null && (!OwnsPlayerAction(action) || pendingPlayer.ContainsKey(action.SourceSequence) ||
                !manualQueue.Observe(action, out _)) || Model(player) is not { } model) return;
        AdvancePlayerInput(player, model);
        SimEnemy? Opener(CombatJobModelAction skill) => arena.CountdownTarget is { } opener &&
            action.TargetId == opener.GameObjectId.Id && action.Step == PlayerActionStep.CastStarted &&
            arena.CanPrecast(player, opener, skill.ActionId, skill.CastSeconds) ? opener : null;
        var candidates = world.Party.AllMembers().Concat(arena.DamageTargets)
            .Concat(world.Children.OfType<SimEnemy>().Where(e => !e.SpawnConfig.IsHostile));
        // A staged boss can be the hard target of a friendly spell. Recognition
        // never adds it to EligibleTargets or grants an offensive precast.
        if (Plugin.Game?.World == world && Plugin.Game.Opening != null)
            candidates = candidates.Concat(world.Children.OfType<SimEnemy>().Where(e => e.IsOpeningTarget && e.IsActive));
        else if (arena.PartyPreparation && arena.CountdownTarget is { IsActive: true } staged)
            candidates = candidates.Append(staged);
        if (manualQueue.Prepare(world, transport, player, model, action, retry, id => Metadata(player, id), candidates,
            skill => arena.EligibleTargets(world, player, skill.ActionId), Opener,
            (next, release) =>
            {
                if (disposed || !current() || !ReferenceEquals(world.Party.Player, player) ||
                    !ReferenceEquals(ExistingPlayerModel(player), model)) return;
                AcceptPlayer(action, next);
                if (release != null) ReleasePlayer(release);
            }, out var failure) is not { } selected)
        {
            if (failure != null) RestoreDeclinedInput(player, model);
            return;
        }
        var skill = selected.Skill;
        var key = $"player:{action.SourceSequence}:{++sequence}";
        try
        {
            if (PressManual(selected, model, key, action.SourceSequence))
            {
                pendingPlayer.Add(action.SourceSequence, new(action, player, selected.Target, key, selected.ReleaseAction, world.DamageContext));
                if (action.Step == PlayerActionStep.CastStarted && Plugin.Game?.CombatSession?.IsCombatRoom == true)
                    model.WatchRoomCast(key, action, skill.CastSeconds, () =>
                    {
                        if (ExistingPlayerModel(player) == model &&
                            pendingPlayer.TryGetValue(action.SourceSequence, out var input) && input.Key == key)
                            InterruptPlayer(action);
                    });
            }
            else
            {
                Core.DiagnosticLog.Info($"[PartyCast] input={action.SourceSequence} button={action.ActionId} action={skill.ActionId} key={skill.Key} declined={model.UnsupportedActionReason ?? "admission"}");
                RestoreDeclinedInput(player, model);
            }
        }
        catch (InvalidOperationException error)
        {
            Report(player, action.ActionId, error.Message);
            if (model.CanDeclineInput(key)) RestoreDeclinedInput(player, model);
        }
    }

    private void RestoreDeclinedInput(SimPlayer player, CombatJobModelBridge model)
    {
        if (model.Faulted || model.AwaitingInputResponse || ExistingPlayerModel(player) != model) return;
        SynchronizeMana(player, model);
        Natives.UserActions.PresentJobGauge(model);
    }

    private bool PressManual(ManualCombatInput manual, CombatJobModelBridge model, string key, ushort nativeSequence)
    {
        var pressed = manual.Press(model, key, nativeSequence);
        if (pressed && manual.Precast) countdownCasts.Add(key);
        return pressed;
    }

    protected bool Press(SimCharacter actor, SimCharacter target, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction skill, string key, ushort nativeSequence = 0, Vector3? ground = null, uint? acceptedMudraId = null)
    {
        var starInput = PlayerTargeting.IsStarInput(skill);
        if (starInput && !PlayerTargeting.TryResolveStarGround(actor, skill, ref ground)) return false;
        var optionalEnemies = PlayerTargeting.IsDualEffectCircle(skill, row);
        if (starInput || optionalEnemies) target = actor;
        if (!transport.TryBind(target, out var chosen) || chosen == null) return false;
        bool finishWithoutTarget = false;
        if (!starInput && !optionalEnemies && ReferenceEquals(target, actor) && row.CanTargetSelf && row.Range == 0 && row.EffectRange > 0 &&
            (skill.DamagePotency > 0 || skill.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean())))
        {
            var nearest = PlayerTargeting.NearestInCircle(actor, row.EffectRange, arena.DamageTargets.Where(enemy =>
                arena.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext)));
            if (nearest == null)
            {
                if (actor.Proxy?.ClassJob != 38 || skill.ActionId is not (16192 or 16196)) return false;
                finishWithoutTarget = true;
            }
            else
            {
                if (!transport.TryBind(nearest, out chosen) || chosen == null) return false;
                target = nearest;
            }
        }
        bool precast = false;
        var hostile = target is SimEnemy;
        if (hostile && target is SimEnemy enemy)
        {
            precast = arena.CanPrecast(actor, enemy, skill.ActionId, skill.CastSeconds);
            if (!precast && !arena.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext)) return false;
        }
        var party = world.Party.AllMembers().Where(a => a.Proxy is { Exists: true }).ToArray();
        CombatActorToken[] Tokens(IEnumerable<SimCharacter> actors) => actors.Select(member =>
            transport.TryBind(member, out var token) ? token : null).OfType<CombatActorToken>().ToArray();
        model.SetFriendlyParty(Tokens(party));
        var (targets, friends) = PlayerTargeting.PartyEffects(transport, party, actor, target, chosen, skill, row, hostile, ground.HasValue, manual: false);
        if (friends.Length == 0) return false;
        if (optionalEnemies)
        {
            // The caster remains the input target even when no eligible enemy survives admission.
            var enemies = arena.EligibleTargets(world, actor, skill.ActionId).ToArray();
            if (PlayerTargeting.NearestInCircle(actor, row.EffectRange, enemies) is { } nearest)
            {
                var hits = Tokens(PlayerTargeting.Hostile(PlayerTargeting.EffectArea(row), actor, nearest, enemies).Take(16));
                if (hits.Length > 0 && model.ReachableHostileTargets(hits[0], hits, row) is { Count: > 0 } reachable)
                {
                    targets = reachable.ToArray();
                    hostile = true;
                }
            }
        }
        else if (hostile && target is SimEnemy primary && PlayerTargeting.EffectArea(row) is { Active: true } area)
            targets = Tokens(PlayerTargeting.Hostile(area, actor, primary, arena.DamageTargets.Where(e =>
                arena.CanApplyPartyDamage(world, actor, e, skill.ActionId, world.DamageContext))).Take(16));
        if (hostile && !precast && !optionalEnemies)
        {
            var reachable = model.ReachableHostileTargets(chosen, targets, row, out var reason);
            if (reachable.Count == 0)
            {
                Report(actor, skill.ActionId, reason);
                return false;
            }
            if (reachable.Count < targets.Length) targets = reachable.ToArray();
        }
        if (targets.Length == 0) return false;
        inputWindows[key] = world.DamageContext;
        bool pressed = model.Press(skill.Key, key, targets, healing: !hostile, deferNative: true,
            friendlyTargets: friends, nativeSequence: nativeSequence, groundPosition: ground, acceptedMudraId: acceptedMudraId,
            redMageSwordId: skill.ActionId is >= 45960 and <= 45962 ? skill.ActionId : null, finishWithoutTarget: finishWithoutTarget);
        if (pressed && precast) countdownCasts.Add(key);
        return pressed;
    }

    internal PlayerActionResponseDisposition ReleasePlayer(PlayerAction action)
    {
        if (world.Party.Player?.ResurrectionActionLocked == true)
        {
            InterruptPlayer(action);
            return PlayerActionResponseDisposition.Owned;
        }
        if (manualQueue.TryCommit(action)) return PlayerActionResponseDisposition.Owned;
        // A foreign response must not consume the pending cast that owns this sequence.
        if (action.Step != PlayerActionStep.Resolved || !pendingPlayer.TryGetValue(action.SourceSequence, out var input) ||
            !ManualActionSeat.SameRequest(input.Action, action))
            return PlayerActionResponseDisposition.Uncertain;
        pendingPlayer.Remove(action.SourceSequence);
        var model = models[input.Source];
        if (!disposed && current() && !model.Faulted) AdvanceModel(input.Source, model, world.Events.Elapsed);
        if (!disposed && current() && !model.Faulted && input.Source.IsAlive() && ReferenceEquals(world.Party.Player, input.Source) &&
            input.Context == world.DamageContext && (input.Target is not SimEnemy { SpawnConfig.IsHostile: true } enemy ||
            model.GrantsKaeshiOnCompletion(input.ResolvedAction) || arena.CanApplyPartyDamage(world, input.Source, enemy, input.ResolvedAction, input.Context)))
        {
            if (!Release(input.Source, input.Target, model, input.Key, input.ResolvedAction)) return PlayerActionResponseDisposition.Uncertain;
            Core.UserActions.SprintHandler.ApplyConfirmed(input.Source, action, model, input.Key);
            PlayerReleased?.Invoke(input.Action with { Step = PlayerActionStep.Resolved, CastSeconds = 0, ActionId = input.ResolvedAction,
                TargetId = input.ResolvedAction is 7538 or 7551 or 3561 or 7568 or 7385 ? input.Target.GameObjectId.Id : input.Action.TargetId });
            return PlayerActionResponseDisposition.Owned;
        }
        Withdraw(model, input.Key);
        return PlayerActionResponseDisposition.Uncertain;
    }

    internal void InterruptPlayer(PlayerAction action)
    {
        manualQueue.Cancel(action);
        if (pendingPlayer.TryGetValue(action.SourceSequence, out var input) && ManualActionSeat.SameRequest(input.Action, action) &&
            pendingPlayer.Remove(action.SourceSequence) && !models[input.Source].Faulted)
        {
            Core.DiagnosticLog.Info($"[PartyCast] {input.Source.Role} input={action.SourceSequence} action={action.ActionId} interrupted");
            Withdraw(models[input.Source], input.Key);
        }
    }
    private void CancelPlayerCast()
    {
        manualQueue.Clear();
        foreach (var input in pendingPlayer.Values.ToArray()) InterruptPlayer(input.Action);
    }

    // At the pull boundary a friendly cast keeps the same recipient and damage
    // context. Only explicitly permitted offensive openers may cross with it.
    protected bool ContinuesOnPull(string key, SimCharacter target) =>
        target is ISimPartyMember || countdownCasts.Contains(key);

    protected void CancelPeerCasts(bool keepOpeners)
    {
        foreach (var (puppet, cast) in peerCasts.ToArray())
        {
            if (keepOpeners && ContinuesOnPull(cast.Key, cast.Target)) continue;
            peerCasts.Remove(puppet);
            if (models.TryGetValue(puppet, out var model)) Withdraw(model, cast.Key);
        }
    }

    internal void SetPeerAutoTarget(SimNetworkPuppet puppet, uint targetEntityId)
    {
        if (disposed || !current() || puppet.BotDriven) return;
        var enemy = targetEntityId == 0 ? null : arena.DamageTargets.FirstOrDefault(e => e.EntityId == targetEntityId &&
            CombatAttackTarget.Available(e) && arena.CanApplyPartyDamage(world, puppet, e, 7, world.DamageContext));
        if ((enemy != null || peerAutoTargets.ContainsKey(puppet)) && models.TryGetValue(puppet, out var existing) && !existing.Faulted &&
            (!peerAutoTargets.TryGetValue(puppet, out var old) || old.Target.EntityId != targetEntityId || enemy == null))
            AdvanceModel(puppet, existing, world.Events.Elapsed);
        if (enemy != null && transport.TryBind(enemy, out var token) && token != null && Model(puppet) != null)
            peerAutoTargets[puppet] = (token, world.Events.Elapsed);
        else
            peerAutoTargets.Remove(puppet);
    }

    internal bool ActPeer(SimCharacter puppet, AnoMech.Multiplayer.ActedMessage acted, SimCharacter? target)
    {
        if (disposed || !current() || puppet is not ISimPartyMember seat || puppet is SimNetworkPuppet { BotDriven: true } ||
            puppet is SimPartyNpc npc && IsCastingNpc(npc) || acted.Input == 0 || !puppet.IsAlive() || puppet.ActionsLocked ||
            Model(puppet) is not { Faulted: false } model) return false;
        if (!peerFinishedInputs.TryGetValue(puppet, out var finished)) peerFinishedInputs.Add(puppet, finished = new());
        if (finished.Contains(acted.Input)) return false;
        AdvanceModel(puppet, model, world.Events.Elapsed);
        if (model.Faulted) return false;
        void Finish(ushort input)
        {
            if (finished.Count >= 64) finished.Dequeue();
            finished.Enqueue(input);
        }
        if (peerCasts.TryGetValue(puppet, out var pending))
        {
            if (pending.Origin.Matches(acted))
            {
                Finish(acted.Input);
                peerCasts.Remove(puppet);
                if (acted.Step == PlayerActionStep.Interrupted)
                {
                    Withdraw(model, pending.Key);
                    return true; // The party must cancel the accepted cast.
                }
                if (!pending.Origin.IsCurrent(world) ||
                    pending.Target is SimEnemy { SpawnConfig.IsHostile: true } enemy && !model.GrantsKaeshiOnCompletion(pending.ResolvedAction) &&
                    !arena.CanApplyPartyDamage(world, puppet, enemy, pending.ResolvedAction, pending.Origin.Context))
                {
                    Withdraw(model, pending.Key);
                    return false;
                }
                return Release(puppet, pending.Target, model, pending.Key, pending.ResolvedAction);
            }
            if (acted.Step != PlayerActionStep.CastStarted || acted.Input == pending.Origin.Input) return false;
            Finish(pending.Origin.Input);
            peerCasts.Remove(puppet);
            Withdraw(model, pending.Key);
        }
        if (PeerCombatInput.Prepare(world, transport, model, puppet, acted, target, arena) is not { } manual) return false;
        target = manual.Target;
        var skill = manual.Skill;
        var key = $"peer:{seat.Role}:{acted.Input}:{++sequence}";
        try
        {
            if (!PressManual(manual, model, key, 0)) return false;
            Plugin.Multiplayer?.ObservePeerRelease(model, key, acted, manual.ReleaseAction);
            if (acted.Step == PlayerActionStep.CastStarted)
                peerCasts[puppet] = new(PeerCast.Start(world, acted, skill.CastSeconds), manual.ReleaseAction, target, key);
            else
            {
                Finish(acted.Input);
                return Release(puppet, target, model, key, manual.ReleaseAction);
            }
            return true;
        }
        catch (InvalidOperationException error) { Report(puppet, acted.ActionId, error.Message); return false; }
    }
}
