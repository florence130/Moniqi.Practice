using System;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal bool P1Preparing { get; set; }
    internal bool WaitingForOpeningFormation { get; set; }
    internal bool P2Preparing { get; set; }
    internal bool OpeningPrecast { get; private set; }
    private float? pullAt;
    private float earliestPull;
    private bool fixedOpeningTime;
    private uint alternateOpeningSpell;
    private bool healerCanLeadPrecast;

    internal void FinishOpeningPreparation()
    {
        OpeningPrecast = P1Preparing = P2Preparing = WaitingForOpeningFormation = false;
        pullAt = null;
    }

    internal void WaitForOpeningCast(SimWorld world, Action pull, float? countdownEnd = null, bool fixedTime = false)
    {
        OpeningPrecast = true;
        alternateOpeningSpell = 0;
        healerCanLeadPrecast = false;
        earliestPull = countdownEnd ?? world.Events.Elapsed;
        fixedOpeningTime = fixedTime;
        pullAt = fixedTime ? earliestPull : null;
        var deadline = MathF.Max(world.Events.Elapsed, earliestPull) + 10;
        var generation = PhaseGeneration;
        void Poll()
        {
            if (!OpeningPrecast || generation != PhaseGeneration || Of(world) != this) return;
            var caster = world.Party.GetByJobSeat(PartyRole.CasterDps);
            var job = caster is SimPartyNpc bot ? bot.ClassJob : caster?.Proxy?.ClassJob ?? 0;
            if (world.Events.Elapsed >= earliestPull && job != 0 && CombatCountdown.Level90(job) == 0) { OpeningPrecast = false; pull(); return; }
            if (pullAt == null && world.Events.Elapsed >= deadline)
            {
                OpeningPrecast = false;
                if (Core.Game.PullCountdown.PlayerInitiated(world))
                {
                    DiagnosticLog.Warn($"[OpeningPrecast] {Phase}: caster unavailable at the transition deadline. Continuing without a cast.");
                    pull();
                }
                else world.Fail($"{Phase}: the opening caster did not start a spell within ten seconds.", freeze: true);
                return;
            }
            if (world.Events.Elapsed < (pullAt ?? deadline)) { world.Events.Add(.025f, Poll); return; }
            DiagnosticLog.Info($"[OpeningPrecast] {Phase} pull at {world.Events.Elapsed:F3}, caster confirmed={!fixedTime && pullAt.HasValue}");
            OpeningPrecast = false;
            pullAt = null;
            pull();
        }
        world.Events.Add(.025f, Poll);
    }

    internal CombatJobModelAction? SelectOpeningSpell(SimWorld world, SimCharacter actor, ICombatPrecast source)
    {
        var job = actor.Proxy?.ClassJob ?? 0;
        if (CombatCountdown.Level90(job) == 0) return null;
        var caster = actor == world.Party.GetByJobSeat(PartyRole.CasterDps);
        var allowAlternate = Phase == "P2" && caster && !pullAt.HasValue;
        var choice = source.SelectPrecast(job, allowAlternate);
        if (allowAlternate)
        {
            alternateOpeningSpell = choice.AlternateAction;
            healerCanLeadPrecast = choice.YieldToHealer;
        }
        var spell = choice.Spell;
        if (spell == null || world.Events.Elapsed + spell.CastSeconds < earliestPull) return null;
        if (!pullAt.HasValue && CanLeadPrecast(world, actor)) return spell;
        if (!fixedOpeningTime && caster) return null;
        return pullAt.HasValue && world.Events.Elapsed + spell.CastSeconds >= pullAt.Value ? spell : null;
    }

    private bool CanLeadPrecast(SimWorld world, SimCharacter actor) => actor == world.Party.GetByJobSeat(PartyRole.CasterDps) ||
        healerCanLeadPrecast && (actor == world.Party.Get(PartyRole.RegenHealer) || actor == world.Party.Get(PartyRole.ShieldHealer));

    internal void OpeningCastStarted(SimWorld world, SimCharacter actor, uint action, float seconds)
    {
        if (!OpeningPrecast || pullAt.HasValue || !CanLeadPrecast(world, actor) ||
            action == 0 || action != CombatCountdown.Level90(actor.Proxy?.ClassJob ?? 0) && (actor != world.Party.GetByJobSeat(PartyRole.CasterDps) || action != alternateOpeningSpell) ||
            !float.IsFinite(seconds) || seconds <= 0) return;
        if (world.Events.Elapsed + seconds < earliestPull) return;
        pullAt = world.Events.Elapsed + seconds;
        DiagnosticLog.Info($"[OpeningPrecast] {Phase} caster started {action} at {world.Events.Elapsed:F3}, pull due {pullAt:F3}");
    }
}
