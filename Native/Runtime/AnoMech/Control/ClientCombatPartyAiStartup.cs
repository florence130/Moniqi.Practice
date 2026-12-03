#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private (SimWorld World, bool Enabled)? nextRunNpcAi;
    private object? partyAiStartup;
    private object? PartyAiStartupSnapshot => partyAiStartup;
    private void ClearNextRunNpcAi() { nextRunNpcAi = null; partyAiStartup = null; }

    public bool CanConfigureNextRunNpcAi => game.Zone == DsrZone.Instance && game.ActiveScenario == null &&
        game.Mode == SessionMode.Local && ZoneControl.Current?.IsContained == true;

    public object ConfigureNextRunNpcAi(bool enabled)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !CanConfigureNextRunNpcAi)
            throw new InvalidOperationException("A ready contained local DSR world is required.");
        nextRunNpcAi = (game.World, enabled);
        return partyAiStartup = new
        {
            State = "queued", Enabled = enabled,
            Scope = "One upcoming run in this owned world; configure the newly seated party before its first combat planner tick. Existing forced mechanic motion remains. No statuses, skills, resources or cooldowns are changed."
        };
    }

    public void ConfigurePartyAtStart(SimWorld world)
    {
        var pending = nextRunNpcAi;
        nextRunNpcAi = null;
        if (pending == null || !ReferenceEquals(pending.Value.World, world) || !ReferenceEquals(game.World, world) ||
            game.Mode != SessionMode.Local) return;
        var bots = world.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        foreach (var bot in bots) bot.AiEnabled = pending.Value.Enabled;
        partyAiStartup = new
        {
            State = "applied", pending.Value.Enabled, world.DamageContext,
            Bots = bots.Select(bot => new { bot.Role, bot.EntityId, bot.AiEnabled }).ToArray(),
            Scope = "Applied once to this run's actual seated party before the first combat planner tick; not retained for another run."
        };
    }
}
