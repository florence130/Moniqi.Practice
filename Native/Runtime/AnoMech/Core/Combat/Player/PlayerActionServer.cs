using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using LAction = Lumina.Excel.Sheets.Action;

namespace AnoMech.Core.Combat.Player;

// Stands in for the retail server on the local player's own actions when their job has a kit.
// Each accepted request is answered after a network delay with the ActionEffect retail sends:
// the header lock, damage entries with crit/direct-hit flags and the bonus percentage, status
// entries and the combo marker. Damage, healing and statuses then land at the action's own hit
// delay, the way the server applies them, and the client confirms each target from EffectResult.
public sealed class PlayerActionServer
{
    // Retail answers a request in 30-110 ms; this is the median of a recorded rotation.
    private const float ResponseDelay = 0.06f;
    private const float ComboWindow = 30f;
    private const byte CritFlag = 0x20;
    private const byte DirectHitFlag = 0x40;
    private const byte LargeValueFlag = 0x40;
    private const byte AtSourceFlag = 0x80;
    private const byte UnaspectedElement = 7;
    private const float PartyBuffRadius = 30f;

    private static readonly JobKit[] Kits = [new DragoonKit()];

    private readonly Random rng = new();
    private KitState? state;
    private int generation;
    private uint comboAction;
    private float comboRemaining;

    private static bool SimActive => Plugin.Game?.World.Map.IsInInstance ?? false;
    private static uint CurrentJob => Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0;
    private static JobKit? KitFor(uint job) => Kits.FirstOrDefault(k => k.JobId == job);

    public bool OwnsCurrentJob => SimActive && KitFor(CurrentJob) != null;

    public bool Owns(ActionType type, uint actionId)
        => type == ActionType.Action && SimActive && KitFor(CurrentJob)?.Actions.ContainsKey(actionId) == true;

    public void Reset()
    {
        generation++;
        comboAction = 0;
        comboRemaining = 0;
        if (state != null && KitFor(CurrentJob) is { } kit)
        {
            state.Generation = generation;
            kit.Reset(state);
        }
        state = null;
    }

    public void Tick(float deltaSeconds)
    {
        if (comboRemaining <= 0) return;
        comboRemaining -= deltaSeconds;
        if (comboRemaining <= 0) comboAction = 0;
    }

    public void Accept(PlayerAction action)
    {
        if (Plugin.Game is not { } game) return;
        var accepted = generation;
        var eden = game.EdenParty != null && game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario encounter &&
            game.Player?.Proxy is { Exists: true } actor && Scenarios.Fru.Encounter.FruDragoonPlayer.Supports(actor.ClassJob, actor.Level)
            ? encounter : null;
        var context = game.World.DamageContext;
        bool edenFeint = eden != null && action.ActionId == 7549;
        var caster = edenFeint && game.Player != null ? Game.ActionActorSnapshot.Capture(game.Player) : null;
        var aimed = edenFeint && game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => (ulong)e.GameObjectId == action.TargetId) is { } target
            ? Game.ActionActorSnapshot.Capture(target) : null;
        game.World.Events.AddUnowned(ResponseDelay, () => { if (accepted == generation) Respond(action, eden, context, caster, aimed); });
    }

    private void Respond(PlayerAction action,
        Scenarios.Fru.Encounter.FruEncounterScenario? eden, Game.DamageEventContext context,
        Game.ActionActorSnapshot? caster, Game.ActionActorSnapshot? aimed)
    {
        var game = Plugin.Game;
        if (game?.Player is not { Dead: false, Proxy: { Exists: true } proxy } player || KitFor(CurrentJob) is not { } kit) return;
        var world = game.World;
        if (eden != null && (!ReferenceEquals(game.ActiveScenario, eden) || world.DamageContext != context || eden.PartyPreparation)) return;
        bool Admitted(SimEnemy enemy) => eden == null || ReferenceEquals(game.ActiveScenario, eden) &&
            eden.CanApplyPartyDamage(world, player, enemy, action.ActionId, context);
        if (state == null || !ReferenceEquals(state.Player, player) || !ReferenceEquals(state.World, world))
            state = new KitState(world, player) { Generation = generation };
        state.Level = Plugin.ObjectTable.LocalPlayer?.Level ?? 0;
        if (kit.Find(action.ActionId, state.Level) is not { } def || def.Requires?.Invoke(state) == false) return;
        if (!Plugin.DataManager.GetExcelSheet<LAction>().TryGetRow(action.ActionId, out var row)) return;

        var continuation = def.ComboFrom.Contains(comboAction) && comboRemaining > 0;
        if (eden == null) AdvanceCombo(def, continuation);

        var enemies = world.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.Targetable && !e.Dead && Admitted(e)).ToList();
        var primaryEnemy = enemies.FirstOrDefault(e => (ulong)e.GameObjectId == action.TargetId);
        var selfTargeted = row.CanTargetSelf && !row.CanTargetHostile;
        var damaging = def.PotencyAt(state.Level) is not null;
        bool edenFeint = eden != null && def.Id == 7549;
        if (damaging && primaryEnemy == null) return;
        if (edenFeint && !Scenarios.Fru.Encounter.FruDragoonPlayer.CanReceiveFeint(caster, aimed, player, primaryEnemy)) return;

        if (eden != null) AdvanceCombo(def, continuation);

        var targets = new List<(SimCharacter Actor, List<ActionEffectEntry> Entries)>();
        var hits = new List<(SimEnemy Target, uint Amount)>();
        if (damaging)
        {
            var stats = ReadStats(eden);
            if (stats == null) return;
            var potency = def.PotencyAt(state.Level)!.Value;
            var total = potency.Resolve(continuation) + kit.PotencyAdd(state, def);
            var bonus = potency.BonusPercent(total);
            var forceCrit = def.Weaponskill && kit.GuaranteedCritStatus != 0 && state.HasStatus(kit.GuaranteedCritStatus);
            var victims = def.Falloff is null ? new List<SimEnemy> { primaryEnemy! } : PlayerTargeting.Hostile(row, player, primaryEnemy!, enemies);
            for (var i = 0; i < victims.Count; i++)
            {
                var each = i == 0 ? total : total * (1 - def.Falloff!.Value);
                var roll = eden != null && game.EdenParty is { } party
                    ? Scenarios.Fru.Encounter.FruDragoonPlayer.DirectDamage(party.SnapshotDragoonPartyEffects(
                        Scenarios.Fru.Encounter.FruDragoonPlayer.AttackSnapshot(world.Events.Elapsed, (int)Math.Round(total),
                            i == 0 ? 1m : 1m - (decimal)def.Falloff!.Value, kit.DamageMultiplier(state), kit.CritRateBonus(state), forceCrit),
                        player, victims[i]), CombatHitRolls.Draw(rng.NextDouble))
                    : PlayerDamage.Damage((int)Math.Round(each), stats, kit.WeaponModifier, kit.DamageMultiplier(state),
                        kit.CritRateBonus(state), forceCrit, rng);
                targets.Add((victims[i], new List<ActionEffectEntry> { DamageEntry(roll, Element(row, kit), i == 0 ? bonus : (byte)0) }));
                hits.Add((victims[i], roll.Amount));
            }
            if (def.Weaponskill && forceCrit) state.RemoveStatus(kit.GuaranteedCritStatus);
        }
        else
        {
            SimCharacter primary = selfTargeted || primaryEnemy == null ? player : primaryEnemy;
            targets.Add((primary, new List<ActionEffectEntry>()));
        }

        var spring = eden != null && def.Id == 25772 && continuation && game.EdenParty is { } edenParty
            ? edenParty.SnapshotDragoonPartyEffects(Scenarios.Fru.Encounter.FruDragoonPlayer.SpringSnapshot(
                world.Events.Elapsed, kit.DamageMultiplier(state), kit.CritRateBonus(state)), player, primaryEnemy!) : null;
        var grants = def.Grants.Where(g => g.MinLevel <= state.Level && (!g.ComboOnly || continuation)).ToList();
        var granted = new List<(SimCharacter Target, StatusGrant Grant)>();
        foreach (var grant in grants)
        {
            if (grant.Party)
            {
                foreach (var member in PlayerTargeting.PartyAround(world, player, PartyBuffRadius))
                {
                    var index = targets.FindIndex(t => ReferenceEquals(t.Actor, member));
                    if (index < 0) { targets.Add((member, new List<ActionEffectEntry>())); index = targets.Count - 1; }
                    targets[index].Entries.Add(StatusEntry(grant));
                    granted.Add((member, grant));
                }
                continue;
            }
            targets[0].Entries.Add(StatusEntry(grant));
            granted.Add((grant.Shape == GrantShape.AtSource ? player : targets[0].Actor, grant));
        }

        DamageRoll? heal = null;
        if (def.HealPotency > 0 && ReadStats(eden) is { } healStats)
        {
            heal = PlayerDamage.Healing(def.HealPotency, healStats, kit.WeaponModifier, rng);
            targets[0].Entries.Add(new(4, 0, 0, 0, (byte)(heal.Value.Amount >> 16),
                heal.Value.Amount > ushort.MaxValue ? LargeValueFlag : (byte)0, (ushort)heal.Value.Amount));
        }

        foreach (var extra in def.Extra)
            targets[0].Entries.Add(new(extra.Type, extra.Param0, extra.Param1, extra.Param2, extra.Param3, extra.Param4, extra.Value));
        if (def.Weaponskill && (def.ComboStarter || continuation))
            targets[0].Entries.Add(ActionEffectEntry.ActionMarker(def.Id, continuation));

        foreach (var consumed in def.Consumes) state.RemoveStatus(consumed);

        var sequence = proxy.ReceiveActionEffect(new ActionEffectData(
            def.Id, ActionType.Action, def.Lock, (ushort)def.Id, 0, 0, proxy.Rotation, proxy.Position,
            AnimationTarget: targets[0].Actor.GameObjectId,
            Targets: targets.Select(t => new ActionEffectTarget(t.Actor.GameObjectId, t.Entries.ToArray())).ToArray(),
            SourceSequence: action.SourceSequence));

        if (edenFeint && sequence == 0) return;
        if (eden != null && sequence != 0 && damaging && primaryEnemy != null)
            game.EdenParty?.ConfirmKitTarget(player, primaryEnemy);
        def.OnResolve?.Invoke(state, continuation);

        var source = player.GameObjectId;
        var kitState = state;
        kitState.After((float)def.HitDelay, () =>
        {
            foreach (var (target, amount) in hits)
                if (target.IsActive && !target.Dead && Admitted(target)) target.ApplyDamage(amount, def.Id, source: player);
            if (heal is { } healed) player.ApplyHealing(healed.Amount);
            for (var i = 0; i < targets.Count; i++)
                if (targets[i].Actor is { IsActive: true, Proxy: { } targetProxy } actor)
                    targetProxy.ReceiveEffectResult(sequence, (byte)i, actor.Health);
        });
        foreach (var (target, grant) in granted)
        {
            var duration = grant.DurationAtLevel?.Invoke(kitState.Level) ?? grant.Duration;
            if (grant.Predicted)
            {
                target.GrantFrom(grant.StatusId, duration, grant.Param2, source);
                continue;
            }
            kitState.After((float)grant.Delay, () =>
            {
                if (!target.IsActive || target.Dead || eden != null && target is SimEnemy enemy && !Admitted(enemy)) return;
                if (edenFeint && !Scenarios.Fru.Encounter.FruDragoonPlayer.CanReceiveFeint(caster, aimed, player, target as SimEnemy)) return;
                var status = target.GrantFrom(grant.StatusId, duration, grant.Param2, source);
                if (edenFeint && status is { IsActive: true } && ReferenceEquals(target.FindStatus(1195, source), status))
                    DiagnosticLog.Info($"[EdenPlayerStatus] phase={context.Phase} action={def.Id} status={status.StatusId} source={source.Id:X} target={target.GameObjectId.Id:X} sequence={sequence} time={world.Events.Elapsed:F3}");
                if (spring != null && grant.StatusId == 2719 && status != null && target is SimEnemy boss)
                    Scenarios.Fru.Encounter.FruDragoonPlayer.StartSpring(kitState, boss, status, spring, () => Admitted(boss));
            });
        }
    }

    private void AdvanceCombo(KitAction def, bool continuation)
    {
        if (!def.Weaponskill || def.KeepsCombo) return;
        comboAction = def.ComboStarter || continuation ? def.Id : 0;
        comboRemaining = comboAction == 0 ? 0 : ComboWindow;
    }

    private static CombatStatsSnapshot? ReadStats(Scenarios.Fru.Encounter.FruEncounterScenario? eden)
    {
        if (!new CombatStatsReader().TryRead(out var stats, out var reason) || stats == null) return Fail(reason);
        if (eden == null) return stats;
        return Scenarios.Fru.Encounter.FruDragoonPlayer.Supports(stats.ClassJobId, stats.EffectiveLevel)
            ? Scenarios.Fru.Encounter.FruDragoonPlayer.EncounterStats(stats) : null;
    }

    private static CombatStatsSnapshot? Fail(string reason)
    {
        DiagnosticLog.Warn("[PlayerActionServer] Player attributes unavailable: " + reason);
        return null;
    }

    // Retail's damage entry Param1: the sheet aspect in the high nibble (7 unaspected, 1 fire for
    // Dragonfire Dive) over the attack type, which is the weapon's when the sheet says -1.
    private static byte Element(LAction row, JobKit kit)
    {
        var attackType = row.AttackType.RowId is >= 1 and <= 7 ? (byte)row.AttackType.RowId : kit.WeaponAttackType;
        var aspect = row.Aspect is >= 1 and <= 7 ? row.Aspect : UnaspectedElement;
        return (byte)(aspect << 4 | attackType);
    }

    internal (double Damage, double Crit) WeaponBonuses(SimWorld world, SimPlayer player)
    {
        var kit = KitFor(player.Proxy!.ClassJob)!;
        var owner = state != null && ReferenceEquals(state.Player, player) && ReferenceEquals(state.World, world)
            ? state : new KitState(world, player) { Level = player.Proxy.Level };
        return (kit.DamageMultiplier(owner), kit.CritRateBonus(owner));
    }

    internal static ActionEffectEntry DamageEntry(DamageRoll roll, byte element, byte bonusPercent)
    {
        var flags = (byte)((roll.Critical ? CritFlag : 0) | (roll.DirectHit ? DirectHitFlag : 0));
        return new(3, flags, element, bonusPercent, (byte)(roll.Amount >> 16),
            roll.Amount > ushort.MaxValue ? LargeValueFlag : (byte)0, (ushort)roll.Amount);
    }

    private static ActionEffectEntry StatusEntry(StatusGrant grant) => grant.Shape == GrantShape.AtSource
        ? new(0x0F, grant.Param0, grant.Param1, grant.Param2, 0, AtSourceFlag, grant.StatusId)
        : new(0x0E, grant.Param0, grant.Param1, grant.Param2, 0, 0, grant.StatusId);
}
