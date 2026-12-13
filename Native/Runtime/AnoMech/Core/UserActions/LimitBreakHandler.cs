using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.UserActions;

// Sends the party the server's limit break ActorControls: one as the cast starts, one when it
// resolves, which empties the gauge. A cast interrupted before the slidecast window never
// resolves, so it costs nothing. What the limit break does is an ordinary JobActions row.
internal sealed class LimitBreakHandler : IUserActionHandler
{
    private const uint LimitBreakCategory = 9;
    // Damage Limit Breaks have no JobActions row (it holds the tank ones' statuses), so nothing damaged the boss. The kills' melee
    // cast one 3-stage Limit Break each in P7: Dragonsong Dive 380,007 (tVrc), Final Heaven 381,497 (JTYX), Chimatsuri 107,674 (TH9p).
    private static readonly Dictionary<uint, uint> DamageLimitBreaks = new() { [4242] = 380_000u };
    // DSR level 90 uses the same reference weapon baseline as the observed melee LB3.
    internal static (uint Damage, float Delay, float Lock) RangedDamage(uint actionId) => actionId switch
    {
        4238 => (380_000u * 540 / 3500, 2.23f, 3.1f),
        4239 => (380_000u * 1170 / 3500, 2.49f, 3.1f),
        4244 or 4245 or 17106 => (380_000u * 1890 / 3500, 3.16f, 3.7f),
        _ => default,
    };

    // All six level-90 melee LB3 rows have an 8y range, a 4.5s cast and one hostile target.
    // The archived P7 casts apply damage 2.22–2.24s after release at the same reference weapon level.
    internal static bool IsMeleeThree(uint action) => action is 202 or 4242 or 4243 or 7861 or 24858 or 34866;
    internal const float MeleeThreeRange = 8f;
    internal const uint MeleeThreeDamage = 380_000;

    private (SimParty Party, SimPlayer Player, uint Action, int Level, long Revision, Game.DamageEventContext Context)? pending;
    internal static bool CanUse(SimParty party, SimPlayer user, uint actionId) => user.Health > 0
        && party.LimitBreak.FilledBars > 0 && ActionId(user.Proxy?.ClassJob ?? 0, party.LimitBreak.FilledBars) == actionId
        && !party.AllMembers().Any(party.IsUsingLimitBreak);
    public void OnScenarioStart() => pending = null;
    public void OnCastInterrupted(ActionType actionType, uint actionId)
    { if (pending?.Action == actionId) pending = null; }

    public static bool IsLimitBreak(uint actionId)
        => Natives.Data.Action(actionId)?.ActionCategory == LimitBreakCategory;

    // level 1-3; 0 when the job has none at that level.
    public static uint ActionId(uint classJob, int level)
    {
        if (Natives.Data.ClassJob(classJob) is not { } job) return 0;
        return level switch
        {
            1 => job.LimitBreak1,
            2 => job.LimitBreak2,
            3 => job.LimitBreak3,
            _ => 0,
        };
    }

    internal static void StartCast(SimParty party, SimCharacter user, uint actionId)
    {
        foreach (var member in party.AllMembers()) member.ActorControl.LimitBreakCast(actionId, member == user);
    }

    // The client's handler empties the HUD gauge; Spend only keeps FilledBars in step.
    internal static void Resolve(SimParty party, SimCharacter user, uint actionId)
    {
        var group = Group(user is ISimPartyMember caster ? party.SwapJobSeat(caster.Role) : null, party.LimitBreak.FilledBars);
        foreach (var member in party.AllMembers()) member.ActorControl.LimitBreakResolve(actionId, member == user, group);
        party.LimitBreak.Spend();
    }

    // The server's 0x48 p3. Only tank LB1-3, physical-DPS LB3 and magic LB3 were observed; the
    // non-tank LB1/LB2 values are UNVERIFIED.
    private static uint Group(PartyRole? role, int level) => role switch
    {
        PartyRole.MainTank or PartyRole.OffTank => level == 1 ? 18u : 37u,
        PartyRole.RegenHealer or PartyRole.ShieldHealer or PartyRole.CasterDps => 80u,
        _ => 36u,
    };

    public void OnCastStart(ActionType actionType, uint actionId)
    {
        if (actionType != ActionType.Action || !IsLimitBreak(actionId)) return;
        if (Plugin.Game?.World.Party is not { Player: { } player } party) return;
        if (!CanUse(party, player, actionId)) return;
        pending = (party, player, actionId, party.LimitBreak.FilledBars, party.LimitBreak.CastRevision, Plugin.Game.World.DamageContext);
        StartCast(party, player, actionId);
    }

    public void OnAction(PlayerAction action)
    {
        var actionType = action.ActionType;
        var actionId = action.ActionId;
        if (actionType != ActionType.Action || !IsLimitBreak(actionId)) return;
        if (Plugin.Game?.World.Party is not { Player: { } player } party) return;
        var cast = pending;
        pending = null;
        if (!CanUse(party, player, actionId) || cast is { } previous &&
            (!ReferenceEquals(previous.Party, party) || !ReferenceEquals(previous.Player, player)
             || previous.Action != actionId || previous.Level != party.LimitBreak.FilledBars || previous.Revision != party.LimitBreak.CastRevision)) return;
        if (IsMeleeThree(actionId) && Plugin.Game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario eden)
        {
            var arena = Plugin.Game.World;
            if (cast is { } started && started.Context == arena.DamageContext &&
                eden.DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == action.TargetId) is { } original &&
                arena.Numbers?.MeleeLimitBreakDamage(player, original, actionId) != null &&
                eden.CanApplyPartyDamage(arena, player, original, actionId, started.Context))
                party.ReleasePlayerDamageLimitBreak(player, actionId, action.TargetId, action.SourceSequence);
            return;
        }
        if (RangedDamage(actionId).Damage > 0 || IsMeleeThree(actionId) &&
            Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game!.World) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true })
        {
            if (cast.HasValue) party.ReleasePlayerDamageLimitBreak(player, actionId, action.TargetId, action.SourceSequence);
            return;
        }
        Resolve(party, player, actionId);
        DiagnosticLog.Info($"[LimitBreak] {Natives.Data.ActionName(actionId)} ({actionId}) resolved -- the gauge is spent.");
        if (DamageLimitBreaks.TryGetValue(actionId, out var damage) && Plugin.Game?.World is { } world &&
            world.Children.OfType<SimEnemy>().Where(e => e.IsActive && !e.Dead && e.Targetable && e.SpawnConfig.IsHostile)
                .OrderByDescending(e => e.Health).FirstOrDefault() is { } boss)
            DiagnosticLog.Info($"[LimitBreak] {Natives.Data.ActionName(actionId)} hit {boss.DisplayName} for {boss.ApplyDamage(damage, actionId, "Limit Break", player)}.");
    }
}

