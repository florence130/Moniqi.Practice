using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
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
    internal static bool IsMeleeDamage(uint action) => action is 200 or 201 || IsMeleeThree(action);
    internal static bool IsCasterDamage(uint action) => action is 203 or 204 or 205 or 4246 or 7862 or 16578 or 34867;
    internal static bool IsHealerLimitBreak(uint action, out int level)
    {
        level = action switch
        {
            206 => 1,
            207 => 2,
            208 or 4247 or 4248 or 24859 => 3,
            _ => 0
        };
        return level > 0;
    }
    internal static bool IsDamageLimitBreak(uint action) => IsMeleeDamage(action) || RangedDamage(action).Damage > 0 || IsCasterDamage(action);
    internal static uint FallbackDamage(SimCharacter user, uint actionId)
    {
        uint baseThree = user.Proxy?.Level >= 100 ? 1_090_000u : MeleeThreeDamage;
        return DamageAtMeleeReference(actionId, baseThree);
    }
    internal static uint DamageAtMeleeReference(uint actionId, uint baseThree)
    {
        if (IsMeleeThree(actionId)) return baseThree;
        return actionId switch
        {
            200 => baseThree * 1000 / 3500,
            201 => baseThree * 2200 / 3500,
            4238 => baseThree * 540 / 3500,
            4239 => baseThree * 1170 / 3500,
            4244 or 4245 or 17106 => baseThree * 1890 / 3500,
            203 => baseThree * 600 / 3500,
            204 => baseThree * 1300 / 3500,
            205 or 4246 or 7862 or 16578 or 34867 => baseThree * 2100 / 3500,
            _ => 0,
        };
    }
    // UNVERIFIED: Last Bastion currently shares the WAR/DRK application delay.
    internal static float SupportImpactDelay(uint action) => action == 17105 ? 1.16f : 1.33f;

    internal const float MeleeThreeRange = 8f;
    internal const uint MeleeThreeDamage = 380_000;

    private (SimParty Party, SimPlayer Player, uint Action, int Level, long Revision, Game.DamageEventContext Context)? pending;
    private sealed record AcceptedCast(PlayerAction Input, ActionActorSnapshot Caster, ActionActorSnapshot? Target,
        long? Targetability);
    private AcceptedCast? accepted;
    private (ushort Sequence, uint Action)? lastRelease;
    internal static bool CanUse(SimParty party, SimCharacter user, uint actionId) => user.Health > 0 && !user.ResurrectionActionLocked
        && party.LimitBreak.FilledBars > 0 && ActionId(user.Proxy?.ClassJob ?? 0, party.LimitBreak.FilledBars) == actionId
        && !party.AllMembers().Any(party.IsUsingLimitBreak);
    public void OnScenarioStart()
    {
        pending = null;
        accepted = null;
        lastRelease = null;
    }
    public void OnCastInterrupted(ActionType actionType, uint actionId)
    {
        if (pending?.Action != actionId) return;
        pending = null;
        accepted = null;
    }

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

    internal void OnEncounterCastStart(PlayerAction input)
    {
        pending = null;
        accepted = null;
        if (input is not { Step: PlayerActionStep.CastStarted, ActionType: ActionType.Action, SourceSequence: > 0 } ||
            Plugin.Game?.World.Party is not { Player: { } player, LimitBreakEncounter: { } encounter } ||
            ActionActorSnapshot.Capture(player) is not { } source) return;
        SimEnemy? aim = null;
        if (IsCasterDamage(input.ActionId))
        {
            if (!input.GroundPosition.HasValue) return;
        }
        else if (IsDamageLimitBreak(input.ActionId))
        {
            aim = encounter.LimitBreakTargets(player).FirstOrDefault(e => e.GameObjectId.Id == input.TargetId);
            if (aim == null) return;
        }
        OnCastStart(input.ActionType, input.ActionId);
        if (pending != null)
            accepted = new(input, source, aim == null ? null : ActionActorSnapshot.Capture(aim), aim?.TargetabilityRevision);
    }

    public void OnAction(PlayerAction action)
    {
        var actionType = action.ActionType;
        var actionId = action.ActionId;
        if (actionType != ActionType.Action || !IsLimitBreak(actionId)) return;
        if (Plugin.Game?.World.Party is not { Player: { } player } party) return;
        var cast = pending;
        pending = null;
        var originalInput = accepted;
        accepted = null;
        // The last meteor can die before the bar finishes. An accepted encounter
        // cast must never be retargeted by the generic fallback in the next window.
        if (originalInput != null && party.LimitBreakEncounter == null) return;
        // A room guest has already forwarded this point through Acted. Only
        // the host can confirm which original meteors the circle caught.
        if (IsCasterDamage(actionId) && Scenarios.Dragonsong.DragonsongFight.Of(Plugin.Game.World) is
            { RoomProjection: true, Phase: "P5" }) return;
        if (!CanUse(party, player, actionId) || cast is { } previous &&
            (!ReferenceEquals(previous.Party, party) || !ReferenceEquals(previous.Player, player)
             || previous.Action != actionId || previous.Level != party.LimitBreak.FilledBars || previous.Revision != party.LimitBreak.CastRevision)) return;
        if (party.LimitBreakEncounter != null)
        {
            if (action.Step != PlayerActionStep.Resolved || action.SourceSequence == 0 ||
                lastRelease == (action.SourceSequence, actionId)) return;
            if (Natives.Data.Action(actionId) is { CastSeconds: > 0 })
            {
                if (cast == null || cast.Value.Context != Plugin.Game.World.DamageContext ||
                    originalInput is not { Caster.IsCurrent: true } start || start.Input.SourceSequence != action.SourceSequence ||
                    start.Input.TargetId != action.TargetId || start.Input.GroundPosition != action.GroundPosition ||
                    start.Targetability is { } revision && (start.Target is not { IsCurrent: true, Actor: SimEnemy enemy } ||
                        enemy.TargetabilityRevision != revision)) return;
            }
            lastRelease = (action.SourceSequence, actionId);
            party.ReleaseEncounterLimitBreak(player, action);
            return;
        }
        if (IsMeleeThree(actionId) && Plugin.Game.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario eden)
        {
            var arena = Plugin.Game.World;
            if (cast is not { } started || started.Context != arena.DamageContext ||
                eden.DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == action.TargetId) is not { } original ||
                !eden.CanApplyPartyDamage(arena, player, original, actionId, started.Context))
                return;
            if (arena.Numbers?.MeleeLimitBreakDamage(player, original, actionId) != null)
            {
                party.ReleasePlayerDamageLimitBreak(player, actionId, action.TargetId, action.SourceSequence);
                return;
            }
            Resolve(party, player, actionId);
            original.ApplyDamage(FallbackDamage(player, actionId), actionId, "Limit Break", player);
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
        ApplyFallbackLimitBreakEffect(Plugin.Game?.World, party, player, actionId, action.TargetId);
    }

    internal static void ApplyFallbackLimitBreakEffect(SimWorld? world, SimParty party, SimCharacter user, uint actionId, ulong targetGameObjectId)
    {
        if (world == null) return;
        if (IsHealerLimitBreak(actionId, out var healLevel))
        {
            float range = healLevel == 3 ? 50f : 30f;
            float ratio = healLevel switch { 1 => 0.25f, 2 => 0.60f, _ => 1.0f };
            foreach (var member in party.AllMembers())
            {
                if (System.Numerics.Vector3.Distance(user.Position, member.Position) > range + member.HitboxRadius) continue;
                if (member.Dead)
                {
                    if (healLevel == 3) member.ReviveFromLimitBreak();
                }
                else if (member.MaxHealth > 0)
                {
                    member.ApplyHealing((uint)System.Math.Round(member.MaxHealth * ratio));
                }
            }
            return;
        }
        var fallback = DamageLimitBreaks.TryGetValue(actionId, out var legacy) ? legacy : FallbackDamage(user, actionId);
        if (fallback == 0) return;
        if (Plugin.Game?.ActiveScenario is Scenarios.Fru.Encounter.FruEncounterScenario eden)
        {
            var targets = IsCasterDamage(actionId)
                ? eden.DamageTargets.Where(e => eden.CanApplyPartyDamage(world, user, e, actionId, world.DamageContext)).ToArray()
                : eden.DamageTargets.Where(e => (targetGameObjectId == 0 || e.GameObjectId.Id == targetGameObjectId) &&
                    eden.CanApplyPartyDamage(world, user, e, actionId, world.DamageContext)).Take(1).ToArray();
            foreach (var enemy in targets)
                enemy.ApplyDamage(fallback, actionId, "Limit Break", user);
            return;
        }
        var candidates = world.Children.OfType<SimEnemy>()
            .Where(e => e.IsActive && !e.Dead && e.Targetable && e.SpawnConfig.IsHostile)
            .OrderByDescending(e => e.GameObjectId.Id == targetGameObjectId)
            .ThenByDescending(e => e.Health)
            .ToArray();
        if (candidates.Length == 0) return;
        if (IsCasterDamage(actionId))
        {
            var center = candidates[0].Position;
            float radius = actionId switch { 203 => 8f, 204 => 10f, _ => 15f };
            foreach (var enemy in candidates.Where(e => System.Numerics.Vector3.Distance(center, e.Position) <= radius + e.HitboxRadius))
                enemy.ApplyDamage(fallback, actionId, "Limit Break", user);
        }
        else
        {
            DiagnosticLog.Info($"[LimitBreak] {Natives.Data.ActionName(actionId)} hit {candidates[0].DisplayName} for {candidates[0].ApplyDamage(fallback, actionId, "Limit Break", user)}.");
        }
    }
}

