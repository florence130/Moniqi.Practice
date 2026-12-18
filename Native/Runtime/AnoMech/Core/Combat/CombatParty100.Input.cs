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
    internal bool HasPlayerRequest(PlayerAction action) => manualQueue.Matches(action) ||
        pendingPlayer.TryGetValue(action.SourceSequence, out var pending) && ManualActionSeat.SameRequest(pending.Action, action);
    protected sealed record PeerCastInput(ushort Input, uint ActionId, uint ResolvedAction, SimCharacter Target, string Key, DamageEventContext Context, float Expires);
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

    internal bool OwnsPlayerAction(PlayerAction action) => !disposed && current() && action.ActionType == ActionType.Action &&
        action.SourceSequence != 0 && world.Party.Player is { } player && Model(player) is { Faulted: false } model &&
        (manualQueue.Matches(action) || pendingPlayer.TryGetValue(action.SourceSequence, out var held) &&
            held.Action.ActionId == action.ActionId && held.Action.TargetId == action.TargetId ||
            model.Actions(model.ManualButton(action.ActionId)).Any(a => a.Kind != "limitbreak"));

    internal void AcceptPlayer(PlayerAction action) => AcceptPlayer(action, null);
    internal bool AcceptMedicineItem(PlayerAction action)
    {
        if (action.ActionType != ActionType.Item || action.Step != PlayerActionStep.Resolved ||
            world.Party.Player is not { } player || !player.IsAlive() || player.ActionsLocked ||
            Model(player) is not { } model) return false;
        return model.TryUseMedicineItem(action.ActionId);
    }

    private void AcceptPlayer(PlayerAction action, ManualActionQueue.Retry? retry)
    {
        if (world.Party.Player is not { } player || disposed || !current() ||
            retry == null && (!OwnsPlayerAction(action) || pendingPlayer.ContainsKey(action.SourceSequence) ||
                !manualQueue.Observe(action, out _)) || Model(player) is not { } model) return;
        AdvanceModel(player, model, world.Events.Elapsed);
        SimEnemy? Opener(CombatJobModelAction skill) => arena.CountdownTarget is { } opener &&
            action.TargetId == opener.GameObjectId.Id && action.Step == PlayerActionStep.CastStarted &&
            arena.CanPrecast(player, opener, skill.ActionId, skill.CastSeconds) ? opener : null;
        var candidates = world.Party.AllMembers().Concat(arena.DamageTargets)
            .Concat(world.Children.OfType<SimEnemy>().Where(e => !e.SpawnConfig.IsHostile));
        if (manualQueue.Select(world, player, model, action, retry, id => Metadata(player, id), candidates, Opener,
            (next, release) =>
            {
                if (disposed || !current() || !ReferenceEquals(world.Party.Player, player) ||
                    !ReferenceEquals(ExistingPlayerModel(player), model)) return;
                AcceptPlayer(action, next);
                if (release != null) ReleasePlayer(release);
            }, out _) is not { } selected) return;
        var (skill, row, resolved, precast) = selected;
        var target = resolved.Actor;
        var key = $"player:{action.SourceSequence}:{++sequence}";
        try
        {
            if (PressManual(player, resolved, model, row, skill, key, action.ActionId, precast, action.SourceSequence))
                pendingPlayer.Add(action.SourceSequence, new(action, player, target, key, skill.ActionId, world.DamageContext));
            else Core.DiagnosticLog.Info($"[PartyCast] input={action.SourceSequence} button={action.ActionId} action={skill.ActionId} key={skill.Key} declined={model.UnsupportedActionReason ?? "admission"}");
        }
        catch (InvalidOperationException error) { Report(player, action.ActionId, error.Message); }
    }

    private bool PressManual(SimCharacter actor, PlayerTargeting.ManualTarget input, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction skill, string key, uint action, bool precast, ushort nativeSequence)
    {
        var target = input.Actor;
        bool Eligible(SimEnemy e) => CombatAttackTarget.Available(e) &&
            arena.CanApplyPartyDamage(world, actor, e, skill.ActionId, world.DamageContext);
        if (!precast && input.Offensive && target is SimEnemy enemy && !Eligible(enemy)) return false;
        var manual = ManualCombatInput.Prepare(transport, model, actor, input, skill, row, action,
            world.Party.AllMembers(), arena.DamageTargets.Where(Eligible), precast);
        if (manual == null) return false;
        inputWindows[key] = world.DamageContext;
        var pressed = false;
        try
        {
            pressed = manual.Press(model, key, nativeSequence);
            if (pressed && precast) countdownCasts.Add(key);
            return pressed;
        }
        finally
        {
            if (!pressed) inputWindows.Remove(key);
        }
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
            var enemies = arena.DamageTargets.Where(e => CombatAttackTarget.Available(e) &&
                arena.CanApplyPartyDamage(world, actor, e, skill.ActionId, world.DamageContext)).ToArray();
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
            arena.CanApplyPartyDamage(world, input.Source, enemy, input.ResolvedAction, input.Context)))
        {
            if (!Release(input.Source, input.Target, model, input.Key, input.ResolvedAction)) return PlayerActionResponseDisposition.Uncertain;
            Core.UserActions.SprintHandler.ApplyConfirmed(input.Source, action, model, input.Key);
            PlayerReleased?.Invoke(input.Action with { Step = PlayerActionStep.Resolved, CastSeconds = 0, ActionId = input.ResolvedAction });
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

    protected void CancelPeerCasts(bool keepOpeners)
    {
        foreach (var (puppet, cast) in peerCasts.ToArray())
        {
            if (keepOpeners && countdownCasts.Contains(cast.Key)) continue;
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
            if (acted.Input == pending.Input && acted.ActionId == pending.ActionId && acted.Step != PlayerActionStep.CastStarted)
            {
                Finish(acted.Input);
                peerCasts.Remove(puppet);
                if (acted.Step == PlayerActionStep.Interrupted)
                {
                    Withdraw(model, pending.Key);
                    return true; // The party must cancel the accepted cast.
                }
                if (pending.Context != world.DamageContext || world.Events.Elapsed >= pending.Expires ||
                    pending.Target is SimEnemy { SpawnConfig.IsHostile: true } enemy && !arena.CanApplyPartyDamage(world, puppet, enemy, pending.ResolvedAction, pending.Context))
                {
                    Withdraw(model, pending.Key);
                    return false;
                }
                return Release(puppet, pending.Target, model, pending.Key, pending.ResolvedAction);
            }
            if (acted.Step != PlayerActionStep.CastStarted || acted.Input == pending.Input) return false;
            Finish(pending.Input);
            peerCasts.Remove(puppet);
            Withdraw(model, pending.Key);
        }
        if (acted.Step == PlayerActionStep.Interrupted) return false;
        if (acted.ActionId is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics &&
            acted.Step != PlayerActionStep.Resolved) return false;
        var skill = AnoMech.Multiplayer.MultiplayerManager.SelectPeerButton(model, puppet, acted);
        if (skill == null || Metadata(puppet, skill.ActionId) is not { } row ||
            !CombatCastMovement.HasRequiredBar(AnoMech.Multiplayer.MultiplayerManager.PeerButton(acted), skill.CastSeconds)) return false;
        var precast = arena.CountdownTarget is { } opener && acted.Target == opener.EntityId &&
            acted.Step == PlayerActionStep.CastStarted && arena.CanPrecast(puppet, opener, skill.ActionId, skill.CastSeconds) ? opener : null;
        if (PlayerTargeting.ResolveManual(puppet, skill, row, target ?? precast, acted.Target == AnoMech.Multiplayer.PacketActor.None,
            acted.Ground, precast) is not { } resolved) return false;
        target = resolved.Actor;
        if (!(Plugin.Multiplayer?.PeerButtonReady(puppet, target, acted, skill) ?? skill.Ready)) return false;
        var key = $"peer:{seat.Role}:{acted.Input}:{++sequence}";
        try
        {
            if (!PressManual(puppet, resolved, model, row, skill, key, acted.ActionId, precast != null, 0))
                return false;
            Plugin.Multiplayer?.ObservePeerRelease(model, key, acted, skill.ActionId);
            if (acted.Step == PlayerActionStep.CastStarted)
                peerCasts[puppet] = new(acted.Input, acted.ActionId, skill.ActionId, target, key, world.DamageContext, world.Events.Elapsed + skill.CastSeconds + 2f);
            else
            {
                Finish(acted.Input);
                return Release(puppet, target, model, key, skill.ActionId);
            }
            return true;
        }
        catch (InvalidOperationException error) { Report(puppet, acted.ActionId, error.Message); return false; }
    }
}
