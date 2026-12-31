using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

internal sealed partial class LiveCombatParty100
{
    private readonly record struct Incoming(SimEnemy Boss, long? Revision, float Impact, SimCharacter? Target);
    private Incoming? raidwide;
    private readonly List<Incoming> busters = [];
    private PartyDefenseWindow planned;
    private readonly Dictionary<uint, (SimCharacter Source, long Life, float Until)> defenses = [];
    private readonly Dictionary<SimCharacter, (SimCharacter Healer, long Life, long RecipientLife, float Until)> healing = [];

    private void ClearSupport()
    {
        forecastAt = float.NegativeInfinity;
        raidwide = null;
        busters.Clear();
        planned = default;
        defenses.Clear();
        healing.Clear();
        risks = [];
    }

    private void Forecast(float now)
    {
        forecastAt = now;
        risks = PartyRecovery.Forecast(world, transport, encounter.Raidwide, observed: CombatNumbers);
        raidwide = null;
        busters.Clear();
        planned = encounter.DefenseWindow;
        if (planned.GroupAt > now && planned.GroupAt <= now + 5 &&
            encounter.DamageTargets.FirstOrDefault(b => b.IsAlive()) is { } owner)
            raidwide = new(owner, null, planned.GroupAt, null);
        // Full-HP members are absent from the lethal forecast. Prepare mitigation for an
        // actual cast on the current boss, with the same visibility limit on a room peer.
        foreach (var boss in encounter.DamageTargets)
        {
            var cast = boss.Casting;
            if (!boss.IsAlive() || !cast.IsBusy || !cast.IsCasting || boss.Proxy?.CastActionId != cast.ActionId) continue;
            var left = cast.Total * (1 - cast.Progress);
            if (!(left > 0 && left <= 5)) continue;
            if (encounter.Raidwide(cast.ActionId) != 0)
            {
                if (raidwide == null || now + left < raidwide.Value.Impact)
                    raidwide = new(boss, cast.Revision, now + left, null);
            }
            else if (cast.TargetId != null && CombatNumbers?.Hit(new(cast.ActionId), boss) is { ReferenceRecipients: 0 } &&
                world.Party.ActiveMembers().FirstOrDefault(a => a.GameObjectId == cast.TargetId) is { } victim)
                busters.Add(new(boss, cast.Revision, now + left, victim));
        }
    }

    private static uint SharedCooldown(uint id) => id switch
    {
        7405 or 16889 or 16012 => 7405,
        37013 or 37034 => 37013,
        _ => id
    };

    private void RememberSupport(SimCharacter actor, CombatJobModelAction action, SimCharacter target, float now)
    {
        var id = action.ActionId;
        if (id is 7535 or 7549 or 7560 or 7405 or 16889 or 16012 or 16536 or 25868 or 24298 or 16559 or 37013 or 37034 or 37030
            or 3540 or 7388 or 16471 or 16160)
            defenses[SharedCooldown(id)] = (actor, actor.LifeRevision, Math.Max(now + 1, raidwide?.Impact ?? now));
        if (actor.Proxy is not { ClassJob: 24 or 28 or 33 or 40 } caster ||
            id != 140 && !PartyRecovery.Direct(caster.ClassJob).Contains(id) && !PartyRecovery.Area(caster.ClassJob, 100).Contains(id)) return;
        var until = now + Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetSingle()) +
            (float)CombatAutomaticInput.ModelBatchSeconds;
        if (PartyRecovery.Area(caster.ClassJob, 100).Contains(id) && Metadata(actor, id) is { } row)
        {
            foreach (var ally in world.Party.ActiveMembers())
                if (ally.Health < ally.MaxHealth && Vector3.Distance(actor.Position, ally.Position) <= row.EffectRange)
                    healing[ally] = (actor, actor.LifeRevision, ally.LifeRevision, until);
        }
        else healing[target] = (actor, actor.LifeRevision, target.LifeRevision, until);
    }

    private void ForgetSupport(SimPartyNpc actor, uint action)
    {
        var id = SharedCooldown(action);
        if (defenses.TryGetValue(id, out var defense) && defense.Source == actor) defenses.Remove(id);
        foreach (var entry in healing.Where(p => p.Value.Healer == actor).ToArray()) healing.Remove(entry.Key);
    }

    private CombatJobModelAction? Support(SimCharacter actor, CombatJobModelBridge model, CombatJobIdentity job,
        float now, Func<CombatJobModelAction, bool> held, out SimCharacter? recipient, bool emergencyOnly = false)
    {
        var choice = new SupportTurn(this, actor, model, job, now, held).Select(emergencyOnly);
        recipient = choice?.Recipient;
        return choice?.Action;
    }
}
