using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private sealed record PlayerInput(PlayerAction Action, SimPlayer Source, SimCharacter Target, string Key, DamageEventContext Context);
    private readonly Dictionary<ushort, PlayerInput> pendingPlayer = [];
    private readonly HashSet<ushort> observedPlayer = [];

    internal bool OwnsPlayerAction(PlayerAction action) => !disposed && current() && action.ActionType == ActionType.Action &&
        action.SourceSequence != 0 && world.Party.Player is { } player && Model(player) is { Faulted: false } model &&
        model.Actions(action.ActionId).Any(a => a.Kind != "limitbreak");

    internal void AcceptPlayer(PlayerAction action)
    {
        if (!OwnsPlayerAction(action) || !observedPlayer.Add(action.SourceSequence) || world.Party.Player is not { } player ||
            !player.IsAlive() || player.ActionsLocked || Model(player) is not { } model || Metadata(player, action.ActionId) is not { } row) return;
        var skill = model.Actions(action.ActionId).FirstOrDefault(a => a.Ready);
        if (skill == null) return;
        var target = world.Party.AllMembers().Concat(encounter.DamageTargets).FirstOrDefault(a => a.GameObjectId.Id == action.TargetId);
        if (target == null && encounter.CountdownTarget is { } opener && action.TargetId == opener.GameObjectId.Id &&
            action.Step == PlayerActionStep.CastStarted && encounter.CanPrecast(player, opener, action.ActionId, skill.CastSeconds)) target = opener;
        if (target == null && action.TargetId is 0 or 0xe0000000 && (row.CanTargetSelf ||
            row.CastType == 7 && action.GroundPosition.HasValue && CombatGroundEffectRules.Embedded.Placement(
                model.Snapshot.GetProperty("job").GetString()!, action.ActionId, 100) != null)) target = player;
        if (target == null || target.IsAlive() == skill.Resurrection) return;
        var key = $"fru-player:{action.SourceSequence}";
        try
        {
            if (Press(player, target, model, row, skill, key, action.SourceSequence, action.GroundPosition))
                pendingPlayer.Add(action.SourceSequence, new(action, player, target, key, world.DamageContext));
        }
        catch (InvalidOperationException error) { Report(player, action.ActionId, error.Message); }
    }

    private bool Press(SimCharacter actor, SimCharacter target, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction skill, string key, ushort nativeSequence = 0, Vector3? ground = null)
    {
        if (!transport.TryBind(target, out var chosen) || chosen == null) return false;
        bool finishWithoutTarget = false;
        if (ReferenceEquals(target, actor) && row.CanTargetSelf && row.Range == 0 && row.EffectRange > 0 &&
            (skill.DamagePotency > 0 || skill.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean())))
        {
            var centre = actor.Position;
            var victims = encounter.DamageTargets.Where(enemy => encounter.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext) &&
                Vector3.Distance(centre, enemy.Position) <= row.EffectRange + enemy.HitboxRadius)
                .OrderBy(enemy => Vector3.DistanceSquared(centre, enemy.Position)).ToArray();
            if (victims.Length == 0)
            {
                if (actor.Proxy?.ClassJob != 38 || skill.ActionId is not (16192 or 16196)) return false;
                finishWithoutTarget = true;
            }
            else
            {
                if (!transport.TryBind(victims[0], out chosen) || chosen == null) return false;
                target = victims[0];
            }
        }
        bool precast = false;
        var hostile = target is SimEnemy;
        if (target is SimEnemy enemy)
        {
            precast = encounter.CanPrecast(actor, enemy, skill.ActionId, skill.CastSeconds);
            if (!precast && !encounter.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext)) return false;
            if (actor.Proxy?.ClassJob is 30 or 39)
            {
                var (rear, flank) = ClientCombatRuntime.Side(actor, enemy);
                model.SetPositional(rear, flank);
            }
        }
        var party = world.Party.AllMembers().Where(a => a.Proxy is { Exists: true }).ToArray();
        CombatActorToken[] Tokens(IEnumerable<SimCharacter> actors) => actors.Select(member =>
            transport.TryBind(member, out var token) ? token : null).OfType<CombatActorToken>().ToArray();
        model.SetFriendlyParty(Tokens(party));
        CombatActorToken[] targets = [chosen];
        CombatActorToken[] friends = hostile ? Tokens(party.Where(a => a.IsAlive())) : targets;
        // A fairy command targets the owner. Its helper snapshots the living party
        // in range of the actual pet when it resolves, independently of the command's range.
        if (skill.PetCommandEffectActionId != 0 && !hostile)
            friends = Tokens(party.Where(a => a.IsAlive()));
        else if (!ground.HasValue && skill.AoeHeal && !hostile && row.EffectRange > 0)
        {
            var centre = row.Range == 0 ? actor : target;
            friends = Tokens(party.Where(a => a.IsAlive() && Vector3.Distance(a.Position, centre.Position) <= row.EffectRange + a.HitboxRadius));
            if (skill.PetCommandEffectActionId == 0 && !skill.MultiCenterHealing && !skill.DynamicAuraHealing && !skill.LayeredBarrier) targets = friends;
        }
        // Phantom Kamaitachi targets one enemy with 25774. Its shadow's 25775 supplies the splash.
        var shape = hostile ? Natives.Data.Action(skill.ActionId == 25774 ? 25775u : skill.ActionId) : null;
        var castType = skill.ActionId == 25774 && shape != null ? (byte)shape.CastType : row.CastType;
        var radius = skill.ActionId == 25774 && shape != null ? shape.EffectRange : row.EffectRange;
        if (shape != null && radius > 0 && castType is 2 or 3 or 4 or 5 or 7 or 8 or 12 or 13)
        {
            targets = Tokens(new[] { target }.Concat(encounter.DamageTargets.Where(e => !ReferenceEquals(e, target) &&
                encounter.CanApplyPartyDamage(world, actor, e, skill.ActionId, world.DamageContext) &&
                PlayerTargeting.SecondaryHit(castType, radius, shape.XAxisModifier, row.Range == 0,
                    actor.Position, actor.Rotation, target.Position, e.Position, e.HitboxRadius))));
        }
        if (targets.Length == 0) return false;
        inputWindows[key] = world.DamageContext;
        bool pressed = model.Press(skill.Key, key, targets, healing: !hostile, deferNative: true,
            friendlyTargets: friends, nativeSequence: nativeSequence, groundPosition: ground,
            edenSwordId: skill.ActionId is >= 45960 and <= 45962 ? skill.ActionId : null, edenEmptyDance: finishWithoutTarget);
        if (pressed && precast) countdownCasts.Add(key);
        return pressed;
    }

    internal PlayerActionResponseDisposition ReleasePlayer(PlayerAction action)
    {
        if (!pendingPlayer.Remove(action.SourceSequence, out var input)) return PlayerActionResponseDisposition.Uncertain;
        var model = models[input.Source];
        if (!disposed && current() && !model.Faulted && input.Source.IsAlive() && ReferenceEquals(world.Party.Player, input.Source) &&
            action.Step == PlayerActionStep.Resolved && input.Action.ActionId == action.ActionId && input.Action.TargetId == action.TargetId &&
            input.Context == world.DamageContext && (input.Target is not SimEnemy enemy ||
            encounter.CanApplyPartyDamage(world, input.Source, enemy, action.ActionId, input.Context)))
            return Release(input.Source, input.Target, model, input.Key, action.ActionId) ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain;
        Withdraw(model, input.Key);
        return PlayerActionResponseDisposition.Uncertain;
    }

    internal void InterruptPlayer(PlayerAction action)
    {
        if (pendingPlayer.TryGetValue(action.SourceSequence, out var input) && input.Action.ActionId == action.ActionId &&
            input.Action.TargetId == action.TargetId && pendingPlayer.Remove(action.SourceSequence) && !models[input.Source].Faulted)
            Withdraw(models[input.Source], input.Key);
    }
    private void CancelPlayerCast()
    {
        foreach (var input in pendingPlayer.Values.ToArray()) InterruptPlayer(input.Action);
    }
}
