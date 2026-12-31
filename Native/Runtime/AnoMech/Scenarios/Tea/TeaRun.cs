using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea.I1LimitCut;
using AnoMech.Scenarios.Tea.P1LivingLiquid;
using AnoMech.Scenarios.Tea.P2BruteJustice;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using AnoMech.Scenarios.Tea.P4PerfectAlexander;

namespace AnoMech.Scenarios.Tea;

internal enum TeaStep { Liquid, LimitCut, Robots, Prime, Perfect }

public abstract partial class TeaRun : IScenario, ICombatEncounter90, IPartyEnmityControl, IEncounterLimitBreak
{
    private sealed class CnRoute : IScenarioAi
    {
        public string Name => "CN 鱼子酱";
        public string Group => "国服";
    }

    private static readonly IReadOnlyList<IScenarioAi> Routes = [new CnRoute()];
    private readonly TeaStep entry;
    private SimWorld world = null!;
    private EventScheduler.Scope? scope;
    private IDutyNumbers? previousNumbers;
    private TeaDutyNumbers? numbers;
    private bool useRoute, cleared, failed, gaugeStarted;
    internal TeaStep Step { get; private set; }
    internal TeaStage? Stage { get; private set; }
    internal TeaP3AlexanderPrimeScenario? Prime { get; private set; }
    internal string OpeningId { get; }
    internal bool Numerical { get; init; }
    public IReadOnlyList<IScenarioAi> AiStrats => Routes;
    public bool CanComplete => cleared;
    public bool SupportsSolo => !Numerical;
    public string Name => entry switch
    {
        TeaStep.Liquid => "P1 有生命活水 · CN 鱼子酱",
        TeaStep.Robots => "P2 残暴正义号 / 巡航驱逐者 · CN 鱼子酱",
        _ => "P4 完美亚历山大 · CN 鱼子酱"
    };
    public IPhase PreparationPhase => Arena(entry);
    public IPhase Phase => Prime?.Phase ?? Arena(Step);

    private protected TeaRun(string openingId, bool numerical = false)
    {
        OpeningId = openingId;
        Numerical = numerical;
        Step = entry = openingId switch
        {
            TeaControlDuty.P1 => TeaStep.Liquid,
            TeaControlDuty.P2 => TeaStep.Robots,
            TeaControlDuty.P4 => TeaStep.Perfect,
            _ => throw new ArgumentOutOfRangeException(nameof(openingId))
        };
    }

    private static IPhase Arena(TeaStep step) => step switch
    {
        TeaStep.Liquid or TeaStep.LimitCut => TeaZone.P1,
        TeaStep.Robots => TeaZone.P2,
        TeaStep.Prime => TeaZone.I2,
        _ => TeaZone.P4
    };

    public void Run(SimWorld instance, int? selectedAi)
    {
        world = instance;
        useRoute = selectedAi == 0;
        cleared = failed = false;
        previousNumbers = world.Numbers;
        if (Numerical) world.Numbers = numbers = new(world, this);
        StartGauge(instance);
        Begin(entry);
    }

    public void RunInstanceEvents(SimWorld instance) => StartGauge(instance);

    private void StartGauge(SimWorld instance)
    {
        if (!Numerical || gaugeStarted) return;
        var roster = instance.Party.FilledSlots().Select(slot => new LimitBreakPartyMember(slot.member is SimPartyNpc bot
            ? bot.ClassJob : slot.member.Proxy?.ClassJob ?? 0, slot.role)).ToArray();
        if (roster.Length != 8 || roster.Any(member => member.JobId == 0)) return;
        var gauge = instance.Party.LimitBreak;
        gauge.Set(entry == TeaStep.Robots ? 1f : 0f);
        gauge.ConfigureEncounterPassive(roster, 3, 220, instance.Events.Elapsed);
        gaugeStarted = true;
    }

    private void Begin(TeaStep step)
    {
        Retire();
        Step = step;
        var arena = Arena(step);
        if (step != entry)
        {
            world.SetDamageContext(step == TeaStep.LimitCut ? "I1" : arena.Name);
            if (arena.Weather is { } weather) world.Map.SetWeather(weather, 0);
            arena.Run(world);
            if (step is TeaStep.Prime or TeaStep.Perfect && !Plugin.Config.SuppressBgm) world.PlayPhaseBgm(arena.Bgm);
        }
        scope = world.Events.CreateScope();
        scope.OwnMechanicObjects();
        scope.Run(StartStep);
    }

    private void StartStep()
    {
        if (Step == TeaStep.Prime)
        {
            Prime = new(true) { OpeningId = TeaControlDuty.P3Cn, ParentRun = this };
            Prime.Run(world, useRoute ? 1 : null);
            Prime.RunInstanceEvents(world);
            return;
        }
        Stage = Step switch
        {
            TeaStep.Liquid => new LivingLiquid(world, Numerical, useRoute),
            TeaStep.LimitCut => new LimitCut(world, Numerical, useRoute),
            TeaStep.Robots => new BruteJustice(world, Numerical, useRoute),
            TeaStep.Perfect => new PerfectAlexander(world, Numerical, useRoute, directEntry: entry == TeaStep.Perfect),
            _ => throw new InvalidOperationException("Missing TEA phase.")
        };
        Stage.Start();
    }

    public void Tick(float delta, float elapsed)
    {
        if (failed || cleared || scope == null) return;
        scope.Run((Stage, Prime, delta, elapsed), static frame =>
        {
            frame.Stage?.Tick(frame.delta);
            frame.Prime?.Tick(frame.delta, frame.elapsed);
        });
        if (Stage?.Failed == true || Prime is ICombatEncounter90 { CombatComplete: true } && !Prime.CanComplete)
        {
            failed = true;
            return;
        }
        if (Stage?.Complete != true && Prime?.CanComplete != true) return;
        if (Step == TeaStep.Perfect || !Numerical && Step != TeaStep.Liquid)
        {
            cleared = true;
            Retire();
        }
        else Begin(Step + 1);
    }

    public void OnDamageApplied(DamageApplied damage)
    {
        if (!Numerical || failed || cleared) return;
        scope?.Run((run: this, damage), static hit => hit.run.ApplyDamage(hit.damage));
    }

    private void ApplyDamage(DamageApplied damage)
    {
        if (Prime != null) Prime.OnDamageApplied(damage);
        else Stage?.Damaged(damage);
    }

    public void OnActionResolved(ActionResolved resolved)
        => scope?.Run((Stage, Prime, resolved), static cast =>
        {
            cast.Prime?.OnActionResolved(cast.resolved);
            cast.Stage?.Resolved(cast.resolved);
        });

    public void OnStatusLost(StatusLost lost)
        => scope?.Run((Stage, lost), static status => status.Stage?.StatusLost(status.lost));

    private void Retire()
    {
        Prime?.OnRunEnd(world);
        Prime = null;
        Stage?.End();
        Stage = null;
        scope?.Dispose();
        scope = null;
    }

    public void OnRunEnd(SimWorld instance)
    {
        gaugeStarted = false;
        if (!ReferenceEquals(instance, world)) return;
        Retire();
        if (Step == TeaStep.Prime)
            foreach (var member in instance.Party.AllMembers()) member.RemoveStatus(TeaConstants.StatusId.EnigmaCodex);
        if (numbers != null && ReferenceEquals(instance.Numbers, numbers)) instance.Numbers = previousNumbers;
        numbers = null;
        previousNumbers = null;
    }
}
