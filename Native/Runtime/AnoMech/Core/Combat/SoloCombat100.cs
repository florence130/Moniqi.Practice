using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

// Scenario moves use the existing actor tokens, stat profile, admission and HP
// readback. Their own roll stream cannot advance the equipped job's sequence.
internal sealed class SoloCombat100(SimWorld owner, ICombatEncounter100 encounter, Func<bool> active, string rollStream)
    : CombatParty100(owner, encounter, active)
{
    // The model is created by CombatParty100 using its level-100 contract.
    // Input and drawing poll this on every frame. Do not build a job snapshot here.
    internal bool Ready => !disposed && current() && PlayerGear is { } gear && PlayerNumeric != null &&
        world.Party.Player is { Proxy: { Exists: true, Level: 100 } proxy } player && proxy.ClassJob == gear.Job &&
        models.TryGetValue(player, out var model) && !model.Faulted;

    // Preserve the stat owner but leave the PvE rotation, pets and passive regen idle.
    protected override bool PrepareFrame(float now)
    {
        transport.TickPracticeBarriers();
        return false;
    }

    internal bool Barrier(ushort status, uint amount, float seconds) => Ready && world.Party.Player is { Dead: false } player &&
        transport.TryBind(player, out var source) && transport.RegisterPracticeBarrier(source!, status, amount, seconds);

    internal void ClearBarriers() => transport.ClearExactShields();
    internal event Action<CombatConfirmedShieldBreak> ShieldBroken
    {
        add => transport.ShieldBroken += value;
        remove => transport.ShieldBroken -= value;
    }

    internal static bool Admits(SimWorld world, SimCharacter source, SimEnemy target, uint action, DamageEventContext context,
        List<SimEnemy> enemies) => world.DamageContext == context && action != 0 && enemies.Contains(target) &&
        target is { IsActive: true, PacketSpawnPending: false, Dead: false, Targetable: true } &&
        source.Proxy is { Exists: true } && world.Party.Player is { Dead: false } player && ReferenceEquals(source, player);

    internal readonly record struct Result(uint Sequence, uint Damage, uint Healing, uint Drained, int Hits);
    private readonly record struct PlannedHit(CombatDamageAdmissionQuote Quote, CombatActorState Before, uint Amount);

    // One local release owns one animation and one ordered response. EffectResult
    // confirms the already bounded HP write. Never play a second timeline or flytext.
    internal Result Release(uint action, IReadOnlyList<(SimEnemy Enemy, int Potency)> victims, uint healing = 0,
        int drainPercent = 0, bool selfCentered = false, Vector3? ground = null, bool periodic = false,
        uint cost = 0, int strikes = 1, int healingBonus = 0, float animationLock = 0)
    {
        if (!Ready || action is 0 or > ushort.MaxValue || world.Party.Player is not { Dead: false } player ||
            PlayerGear is not { } gear || PlayerNumeric is not { } profile || !transport.TryBind(player, out var source) ||
            !transport.TryRead(source!, out var caster, out _) || caster is not { Alive: true } || cost >= caster.Health ||
            cost > 0 && (gear.Job != 32 || action is not (29091 or 29097)) || strikes is < 1 or > 4) return default;
        var formula = CombatJobCatalog.Find(gear.Job)?.Role is "caster" or "healer" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
        var attack = Natives.Data.Action(action)?.AttackType is >= 1 and <= 7 and var attackType ? (byte)attackType :
            formula == DirectFormula.CasterDamage ? (byte)5 : gear.Job is 22 or 23 or 31 ? (byte)2 : gear.Job == 20 ? (byte)3 : (byte)1;
        var at = world.Events.Elapsed;
        var targets = new List<ActionEffectTarget>(victims.Count + 1);
        var hits = new List<PlannedHit>(victims.Count);
        uint drain = 0;
        foreach (var (enemy, potency) in victims)
        {
            if (!transport.TryBind(enemy, out var target) || !transport.TryRead(target!, out var before, out _) ||
                before is not { Alive: true, Targetable: true } || hits.Exists(h => h.Before.Token == target)) continue;
            var quote = transport.QuoteDamage(source!, target!, action, periodic ? CombatDamageCategory.PeriodicTick : CombatDamageCategory.Direct);
            if (quote.Decision.State != CombatDamageAdmissionState.Allowed) continue;
            if (potency <= 0)
            {
                targets.Add(new(enemy.GameObjectId));
                hits.Add(new(quote, before, 0));
                continue;
            }
            var input = new CombatHitInput(CombatHitSettlement.Level100, 1, "direct", potency, 0, potency, [], 1, 0, 0,
                false, false, true, true, false, false, false, at, at, at,
                new(gear.CriticalHit, gear.DirectHit, gear.Determination, gear.SkillSpeed, gear.SpellSpeed));
            var entries = new List<ActionEffectEntry>(strikes);
            uint amount = 0;
            for (int part = 0; part < strikes; part++)
            {
                var hit = quote.Decision.Adjust(CombatHitSettlement.Direct(profile, formula, input,
                    CombatHitRolls.Draw(world.Stream(rollStream).NextDouble)));
                uint total = before.BoundedDamage(amount + hit.Amount);
                if (total == amount && part > 0) break;
                entries.Add(ActionEffectEntry.Damage(total - amount, attack) with { Param0 = hit.EffectFlags });
                amount = total;
            }
            targets.Add(new(enemy.GameObjectId, entries));
            hits.Add(new(quote, before, amount));
            drain += (uint)((ulong)amount * (uint)Math.Max(0, drainPercent) / 100);
        }
        uint missing = caster.MaxHealth - Math.Min(caster.Health - cost, caster.MaxHealth);
        uint Boost(uint value) => (uint)((ulong)value * (uint)(100 + healingBonus) / 100);
        healing = Math.Min(Boost(healing), missing);
        drain = Math.Min(Boost(drain), missing - healing);
        uint restore = healing + drain;
        if (restore > 0) targets.Add(new(player.GameObjectId, [ActionEffectEntry.Healing(restore)]));
        else if (cost > 0 || targets.Count == 0) targets.Add(new(player.GameObjectId));
        if (hits.Exists(h => !transport.DamageQuoteCurrent(h.Quote))) return default;
        var sequence = periodic ? 0 : transport.Emit(source!, new(action, ActionType.Action, animationLock, (ushort)action, 0, 0,
            caster.Rotation, ground is { } point ? world.Coordinates.ToGlobal(point) : caster.Position,
            AnimationTarget: ground.HasValue ? null : selfCentered ? player.GameObjectId : targets[0].Id, Targets: targets));
        if (sequence == 0 && !periodic) return default;
        if (cost > 0) player.PayPracticeHealth(caster.Health, cost);
        uint damage = 0;
        int connected = 0;
        for (byte i = 0; i < hits.Count; i++)
        {
            var hit = hits[i];
            uint delta = hit.Amount == 0 ? 0 : CombatDamageAdmission.Apply(transport, hit.Quote, hit.Amount, Guid.NewGuid());
            if (delta != hit.Amount || !transport.TryRead(hit.Before.Token, out var after, out _) || after?.Health != hit.Before.Health - delta)
                throw new InvalidOperationException("Practice action lost its target during settlement.");
            if (periodic) transport.PresentPeriodicTick(hit.Before.Token, delta, false);
            else transport.Confirm(hit.Before.Token, sequence, i, after.Health);
            damage += delta;
            if (delta > 0) connected++;
        }
        if (targets.Count > hits.Count)
        {
            if (restore != 0 && transport.ApplyHealing(source!, restore) != restore)
                throw new InvalidOperationException("Practice recovery did not match its admitted amount.");
            if (!transport.TryRead(source!, out var after, out _) || after?.Health != caster.Health - cost + restore)
                throw new InvalidOperationException("Practice action lost its caster during settlement.");
            if (!periodic) transport.Confirm(source!, sequence, (byte)hits.Count, after.Health);
            else if (restore > 0) transport.PresentPeriodicTick(source!, restore, true);
        }
        return new(sequence, damage, restore, drain, connected);
    }
}
