using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Uwu;

internal sealed class UwuPlumeParty : IDisposable
{
    private static readonly CombatJobNativeData Data = CombatJobNativeData.LoadEmbedded();
    private readonly EmbeddedJobEngine engine = new();
    private readonly OwnedWorldCombatTransport transport;
    private readonly SimWorld world;
    private readonly SimEnemy plume, garuda;
    private readonly IReadOnlyList<SimEnemy> satins;
    private readonly Dictionary<SimEnemy, CombatActorToken> actors = [];
    private readonly Dictionary<SimPartyNpc, CombatJobModelBridge> models = [];
    private sealed record Cast(string Key, SimEnemy Target, float BarEnd, Vector3 Origin);
    private readonly Dictionary<SimPartyNpc, Cast> pending = [];
    private int sequence;
    private bool disposed, failed;
    private float last;

    internal UwuPlumeParty(SimWorld world, SimEnemy plume, SimEnemy garuda, IReadOnlyList<SimEnemy> satins)
    {
        this.world = world;
        this.plume = plume;
        this.garuda = garuda;
        this.satins = satins;
        last = world.Events.Elapsed;
        transport = new(world, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread, () => !disposed) { UwuPlumeArea70 = true };
        foreach (var actor in satins.Append(plume).Append(garuda))
        {
            if (!transport.TryBind(actor, out var binding)) throw new InvalidOperationException("Missing original Garuda opening actor");
            actors.Add(actor, binding!);
        }
    }

    private static CombatJobActionMetadata? Metadata(SimPartyNpc npc, uint id) => Data.Action(id) is { } row
        ? row with { Range = row.Range < 0 ? npc.ClassJob == 38 ? 15 : 3 : row.Range, AttackType = row.AttackType == 0 ? (byte)1 : row.AttackType } : null;

    private CombatJobModelBridge Model(SimPartyNpc npc)
    {
        if (models.TryGetValue(npc, out var model)) return model;
        var job = CombatJobCatalog.Find(npc.ClassJob)!;
        var stat = UwuJobStats.Jobs[npc.ClassJob];
        if (!transport.TryBind(npc, out var source)) throw new InvalidOperationException("Missing UWU party member");
        model = new(engine.Dispatch, transport, id => Metadata(npc, id), result =>
        {
            if (result.State is "partial" or "failed" or "rejected") Plugin.Log.Warning($"UWU {job.Key} {result.ActionId}: {result.Reason}");
        }, $"uwu-{source!.InstanceId:N}", job.Key, source, stat.Numeric,
            job.Role is "healer" or "caster" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage,
            new { skillSpeed = stat.SkillSpeed, spellSpeed = stat.SpellSpeed, determination = stat.Numeric.Determination,
                criticalHit = stat.CriticalHit, directHit = stat.DirectHit }, nativeData: Data);
        models.Add(npc, model);
        return model;
    }

    private static readonly Dictionary<uint, uint[]> Attacks = new()
    {
        [32] = [16467, 3623, 3617, 3624], [37] = [16144, 16146, 16137, 16143],
        [24] = [7431], [28] = [7435, 17870], [22] = [3555, 96, 92, 84, 78, 75, 90],
        [20] = [74, 53], [38] = [15992, 15991, 15990, 15989], [35] = [7517, 7506, 7519, 7510, 7511, 7524],
    };

    private static readonly Dictionary<uint, uint[]> AreaAttacks = new()
    {
        [32] = [16466, 16468, 3621], [37] = [16144, 16149, 16141], [24] = [139], [28] = [16539],
        [22] = [96, 3555, 7397, 86], [20] = [70, 16473, 62], [38] = [16008, 15996, 15995, 15994, 15993],
        [35] = [7519, 16525, 16524],
    };

    private static uint MonkSingleTarget(CombatJobModelBridge model)
    {
        if (model.Resource("RAPTOR_FORM") > 0) return model.Resource("RAPTORS_FURY") > 0 ? 54u : 61u;
        if (model.Resource("COEURL_FORM") > 0) return model.Resource("COEURLS_FURY") > 0 ? 56u : 66u;
        return model.Resource("OPO_OPOS_FURY") > 0 ? 53u : 74u;
    }

    internal void Tick(SimCharacter? holder)
    {
        float now = world.Events.Elapsed;
        if (disposed || failed || now - last < .15f) return;
        try { Update(holder, now); }
        catch (InvalidOperationException error)
        {
            failed = true;
            Plugin.Log.Warning($"UWU plume input failed at {now:F3}: {error}");
            world.Fail("刺羽转火时职业技能未能结算。", freeze: true);
        }
    }

    private void Update(SimCharacter? holder, float now)
    {
        float delta = now - last;
        last = now;
        foreach (var (npc, model) in models)
        {
            if (pending.TryGetValue(npc, out var cast) && (!Valid(npc) || !Attackable(cast.Target) || now > cast.BarEnd + 1.5f ||
                now < cast.BarEnd - .5f && Vector3.DistanceSquared(npc.Proxy!.Position, cast.Origin) > .0025f))
            {
                pending.Remove(npc);
                model.CancelInput(cast.Key);
                world.Party.CancelAction(npc, CastCancelReason.Interrupted);
            }
            model.Advance(delta, false);
        }
        var tank = world.Party.Get(PartyRole.OffTank);
        var living = satins.Where(Attackable).ToArray();
        bool canHitSpiny = holder != null && holder == tank && Attackable(plume) &&
            (plume.Health >= plume.MaxHealth / 3 || (holder.FindStatus(UwuConstants.StatusId.ThermalLow)?.Stacks ?? 0) >= 2);
        bool returnToBoss = plume.Health == 0 && living.Length == 0 && Attackable(garuda) && !garuda.HasStatus(UwuConstants.StatusId.Woken);
        foreach (var npc in world.Party.AllMembers().OfType<SimPartyNpc>())
        {
            if (!Valid(npc) || npc.Casting.IsBusy || pending.ContainsKey(npc) || world.Party.IsUsingLimitBreak(npc) ||
                !Attacks.TryGetValue(npc.ClassJob, out var buttons)) continue;
            bool pulling = npc == tank && holder == null && Attackable(plume);
            if (!pulling && living.Length == 0 && !canHitSpiny && !returnToBoss) continue;
            var model = Model(npc);
            if (pulling) buttons = [16143];
            else
            {
                if (npc.ClassJob == 20) buttons = [MonkSingleTarget(model)];
                bool dualcast = npc.ClassJob == 35 && model.Resource("DUALCAST") > 0;
                if (dualcast) buttons = model.Resource("WHITE_MANA") < model.Resource("BLACK_MANA") ? [7507] : [7505];
                if (living.Length > 0)
                {
                    var group = AreaAttacks[npc.ClassJob];
                    if (npc.ClassJob == 20) group = model.Resource("RAPTOR_FORM") > 0 ? [16473u] : model.Resource("COEURL_FORM") > 0 ? [70u] : [62u];
                    if (dualcast) group = [7519, 16526];
                    buttons = [.. group, .. buttons];
                }
            }
            foreach (uint button in buttons.Distinct())
            {
                if (Metadata(npc, button) is not { } row) continue;
                var area = row.EffectRange > 0 && row.CastType > 1;
                var choices = returnToBoss ? new[] { garuda } : pulling || living.Length == 0 ? new[] { plume } : canHitSpiny && area ? living.Append(plume).ToArray() : living;
                var nearby = choices.Where(b => Attackable(b) && InRange(npc, b, row)).ToArray();
                if (nearby.Length == 0) continue;
                var skill = model.Actions(button).FirstOrDefault(a => a.Ready && a.ComboReady && a.DamagePotency > 0 && a.UnlockLevel <= 70);
                if (skill == null || skill.CastSeconds > .5f && npc.MoveDestination != null) continue;
                IReadOnlyList<CombatActorToken> Hits(SimEnemy main)
                {
                    var first = actors[main];
                    if (!area) return [first];
                    var candidates = actors.Where(a => a.Key != main && Attackable(a.Key)).Select(a => a.Value).Prepend(first).ToArray();
                    return model.ReachableHostileTargets(first, candidates, row);
                }
                var aim = nearby.Select(b => (Enemy: b, Targets: Hits(b)))
                    .Where(a => a.Targets.Count > 0 && (pulling || canHitSpiny || !a.Targets.Contains(actors[plume])))
                    .OrderByDescending(a => living.Count(b => a.Targets.Contains(actors[b])))
                    .ThenByDescending(a => a.Enemy.Health).FirstOrDefault();
                if (aim.Enemy == null) continue;
                if (button is 96 or 3555 && living.Length >= 3 && living.Count(b => aim.Targets.Contains(actors[b])) < 3) continue;
                var (primary, targets) = aim;
                string key = $"plume-{++sequence}";
                if (area && skill.CastSeconds > 0)
                    targets = actors.Where(a => a.Key != primary && a.Key.IsAlive() && a.Key.Health > 0)
                        .Select(a => a.Value).Prepend(actors[primary]).ToArray();
                if (!model.Press(skill.Key, key, targets, deferNative: true)) continue;
                var cast = new Cast(key, primary, now + skill.CastSeconds, npc.Proxy!.Position);
                pending.Add(npc, cast);
                world.Party.Act(npc, new EnemyAction(skill.ActionId)
                {
                    Cast = new() { CastSecondsOverride = skill.CastSeconds, FaceTarget = false },
                    CompleteSourceCastAtBarEnd = skill.CastSeconds > 0,
                    CanRelease = () => Valid(npc) && pending.GetValueOrDefault(npc) == cast && Attackable(primary) && InRange(npc, primary, row),
                    PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                    {
                        pending.Remove(npc);
                        return model.CompleteInput(key) ? EnemyActionResponseDisposition.Owned : EnemyActionResponseDisposition.Uncertain;
                    })
                }, primary);
                break;
            }
        }
    }

    private static bool InRange(SimPartyNpc npc, SimEnemy enemy, CombatJobActionMetadata row) => npc.Proxy is { Exists: true } source && enemy.Proxy is { Exists: true } add &&
        Vector3.Distance(source.Position, add.Position) <= row.EffectiveRange + source.HitboxRadius + add.HitboxRadius;
    private static bool Attackable(SimEnemy actor) => actor.IsAlive() && actor.Targetable && actor.Health > 0;
    private bool Valid(SimPartyNpc npc) => !disposed && !failed && npc.AiEnabled && npc.IsAlive() && !npc.ActionsLocked;

    public void Dispose()
    {
        if (disposed) return;
        foreach (var (npc, cast) in pending)
            if (!models[npc].Faulted) models[npc].CancelInput(cast.Key);
        foreach (var model in models.Values) model.Dispose();
        engine.Dispose();
        disposed = true;
    }
}


