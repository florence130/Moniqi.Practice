using System;
using System.Linq;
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

    internal static uint OpeningSpell(uint job) => job switch
    {
        25 => 152, 27 => 3579, 35 => 25855, 42 => 34650,
        24 => 25859, 28 => 25865, 33 => 25871, 40 => 24312, _ => 0
    };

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
            if (world.Events.Elapsed >= earliestPull && job != 0 && OpeningSpell(job) == 0) { OpeningPrecast = false; pull(); return; }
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

    internal CombatJobModelAction? SelectOpeningSpell(SimWorld world, SimCharacter actor, CombatJobModelBridge model)
    {
        var id = OpeningSpell(actor.Proxy?.ClassJob ?? 0);
        if (id == 0) return null;
        CombatJobModelAction? Hardcast(uint actionId) => model.Actions(actionId).FirstOrDefault(a => a.ActionId == actionId &&
            a.Ready && a.ComboReady && a.Kind == "spell" && a.CastSeconds > 0 && a.DamagePotency > 0);
        var spell = Hardcast(id);
        if (spell == null && Phase == "P2" && id == 152 && actor == world.Party.GetByJobSeat(PartyRole.CasterDps) &&
            pullAt == null && model.Resource("FIRESTARTER") > 0)
        {
            // Firestarter carries across the checkpoint and makes Fire III instant. Open with a real elemental cast.
            spell = Hardcast(model.Resource("ASTRAL_FIRE") > 0 ? 3577u : 3576u) ?? Hardcast(154);
            alternateOpeningSpell = spell?.ActionId ?? 0;
        }
        if (spell == null && Phase == "P2" && id == 34650 && actor == world.Party.GetByJobSeat(PartyRole.CasterDps) && pullAt == null)
        {
            spell = model.Actions().FirstOrDefault(a => a.ActionId is >= 34651 and <= 34655 && a.Ready &&
                a.ComboReady && a.Kind == "spell" && a.CastSeconds > 0 && a.DamagePotency > 0);
            alternateOpeningSpell = spell?.ActionId ?? 0;
        }
        if (Phase == "P2" && actor == world.Party.GetByJobSeat(PartyRole.CasterDps) && !pullAt.HasValue)
        {
            bool ReadyInstant(uint actionId) => model.Actions(actionId).Any(a => a.ActionId == actionId && a.Ready &&
                a.ComboReady && a.Kind == "spell" && a.DamagePotency > 0 && a.CastSeconds == 0);
            // Three Mana Stacks replace Verthunder III. Let a healer lead while the finisher stays earned.
            healerCanLeadPrecast = spell == null && (ReadyInstant(id) ||
                id == 25855 && model.Resource("MANA_STACKS") == 3 && (ReadyInstant(7525) || ReadyInstant(7526)));
        }
        if (spell == null || world.Events.Elapsed + spell.CastSeconds < earliestPull) return null;
        if (!pullAt.HasValue && CanLeadPrecast(world, actor)) return spell;
        if (!fixedOpeningTime && actor == world.Party.GetByJobSeat(PartyRole.CasterDps)) return null;
        return pullAt.HasValue && world.Events.Elapsed + spell.CastSeconds >= pullAt.Value ? spell : null;
    }

    private bool CanLeadPrecast(SimWorld world, SimCharacter actor) => actor == world.Party.GetByJobSeat(PartyRole.CasterDps) ||
        healerCanLeadPrecast && (actor == world.Party.Get(PartyRole.RegenHealer) || actor == world.Party.Get(PartyRole.ShieldHealer));

    internal void OpeningCastStarted(SimWorld world, SimCharacter actor, uint action, float seconds)
    {
        if (!OpeningPrecast || pullAt.HasValue || !CanLeadPrecast(world, actor) ||
            action == 0 || action != OpeningSpell(actor.Proxy?.ClassJob ?? 0) && (actor != world.Party.GetByJobSeat(PartyRole.CasterDps) || action != alternateOpeningSpell) ||
            !float.IsFinite(seconds) || seconds <= 0) return;
        if (world.Events.Elapsed + seconds < earliestPull) return;
        pullAt = world.Events.Elapsed + seconds;
        DiagnosticLog.Info($"[OpeningPrecast] {Phase} caster started {action} at {world.Events.Elapsed:F3}, pull due {pullAt:F3}");
    }
}
