using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;

namespace AnoMech.Multiplayer;

internal enum SimAssetKind { Action, BNpcBase, EObj, Tether, Layout, EventId, ModelChara, Voice, Yell, BattleText, NpcName, ResidentName, Timeline }

// A peer rebuilds the world from raw engine ids the host sends and runs no scenario logic, so
// it cannot judge whether an id belongs to the fight. Handing the engine an id loads that
// content's files, and bad asset loads crash on the file thread (see CLAUDE.md), so an
// unconstrained id field would let a malicious host make someone else's client load anything.
//
// The allowlist is harvested by reflection: every constant in a class named for an id kind
// (UmadConstants.ActionId, ...) plus any static field whose own name names one.
// Declaring a constant is registering it; there is no manifest to drift.
//
// A keyword must be the id-suffixed form, never a bare noun: the field name wins over the class,
// so a plain word also claims any descriptively-named constant containing it.
//
// StatusId is not enforced: its sources are open-ended (a peer's real Rampart, chart
// abilities, Sprint) and a status id only resolves an icon.
internal static class SimAssets
{
    private static readonly Dictionary<SimAssetKind, string[]> Keywords = new()
    {
        [SimAssetKind.Action] = ["ActionId"],
        [SimAssetKind.BNpcBase] = ["BNpcBase"],
        [SimAssetKind.EObj] = ["EObjId"],
        [SimAssetKind.Tether] = ["TetherId"],
        [SimAssetKind.Layout] = ["LayoutId"],
        [SimAssetKind.EventId] = ["EventId"],
        [SimAssetKind.ModelChara] = ["ModelCharaId"],
        [SimAssetKind.Voice] = ["VoiceLineId"],
        [SimAssetKind.Yell] = ["NpcYellId"],
        [SimAssetKind.BattleText] = ["BattleTextId"],
        [SimAssetKind.NpcName] = ["BNpcNameId"],
        [SimAssetKind.ResidentName] = ["ResidentNameId"],
        [SimAssetKind.Timeline] = ["TimelineId"],
    };

    private static Dictionary<SimAssetKind, HashSet<ulong>>? numbers;
    private static readonly Dictionary<uint, (float Radius, int Steps)> growingCircles = [];
    private static readonly HashSet<(SimAssetKind, string)> warned = new();

    internal static (float Radius, int Steps)? CircleGrowth(uint actionId)
    {
        EnsureHarvested();
        return growingCircles.TryGetValue(actionId, out var growth) ? growth : null;
    }

    private static void RegisterAction(EnemyAction action)
    {
        numbers![SimAssetKind.Action].Add(action.ActionId);
        if (action.Area.CircleGrowth is { } growth)
            growingCircles[action.ActionId] = growth;
    }

    private static void EnsureHarvested()
    {
        if (numbers != null) return;
        numbers = Keywords.Keys.ToDictionary(k => k, _ => new HashSet<ulong>());

        // A type that fails to load must not blank the whole harvest.
        Type?[] types;
        try { types = typeof(SimAssets).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; DiagnosticLog.Warn($"[SimAssets] Some types failed to load: {e.Message}"); }

        foreach (var type in types)
        {
            if (type == null) continue;
            if (type.IsEnum && type.Name == "EdenActor")
            {
                try { foreach (var v in Enum.GetValues(type)) Absorb(SimAssetKind.BNpcBase, Convert.ToUInt32(v)); }
                catch (Exception) { }
                continue;
            }
            var typeKind = KindFor(type.Name);
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            {
                // Every action a scenario defines is one this build casts, whatever its field is called.
                if (field.FieldType == typeof(EnemyAction) || field.FieldType == typeof(EnemyAction[]))
                {
                    try
                    {
                        var defined = field.GetValue(null);
                        if (defined is EnemyAction action) RegisterAction(action);
                        if (defined is EnemyAction[] actions)
                            foreach (var entry in actions)
                                if (entry != null) RegisterAction(entry);
                    }
                    catch (Exception) { }
                    continue;
                }
                var kind = KindFor(field.Name) ?? (field.IsPublic ? typeKind : null);
                if (kind is not { } k) continue;
                object? value;
                try { value = field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null); }
                catch (Exception) { continue; }
                Absorb(k, value);
            }
        }
        // Companion / pet BNpcBaseIds (Scholar Eos/Seraph, Summoner Carbuncle/Demi, DRK Esteem, MCH Automaton Queen) and FRU visual cast range.
        foreach (var petBase in new ulong[] { 1398, 1399, 1400, 1401, 1402, 1403, 1404, 8227, 10261, 10262, 10263, 10264, 10265, 17819, 17820, 17821, 17822, 17823, 17824, 17825, 17826, 17827, 17828, 17829, 17830, 17831, 17832, 17833, 17834, 17835, 17836, 17837, 17838, 17839, 17840, 17841, 17842, 17843, 17844, 17845 })
            numbers[SimAssetKind.BNpcBase].Add(petBase);
        foreach (var pet in CombatJobModelBridge.SummonIdentities)
        {
            numbers[SimAssetKind.BNpcBase].Add(pet.BNpcBaseId);
            numbers[SimAssetKind.ModelChara].Add(pet.ModelCharaId);
            foreach (var helper in pet.Helpers) numbers[SimAssetKind.Action].Add(helper.ActionId);
        }
        foreach (var action in CombatBunshinSettlement.Shadows.Keys)
            numbers[SimAssetKind.Action].Add(action);
        foreach (var prop in new[] { GroundPresentation.Bell, GroundPresentation.Star })
        {
            numbers[SimAssetKind.BNpcBase].Add(prop.Base);
            numbers[SimAssetKind.ModelChara].Add(prop.Model);
        }
        foreach (var tether in new ulong[] { 8, 37, 59, 84, 112, 114, 249, 287 })
            numbers[SimAssetKind.Tether].Add(tether);
        for (uint fruAct = 40114; fruAct <= 40345; fruAct++)
            numbers[SimAssetKind.Action].Add(fruAct);

        DiagnosticLog.Info("[SimAssets] Harvested allowlist: "
            + string.Join(", ", numbers.Select(kv => $"{kv.Key}={kv.Value.Count}")) + ".");
    }

    private static SimAssetKind? KindFor(string name)
    {
        foreach (var (kind, keywords) in Keywords)
            if (keywords.Any(k => name.Contains(k, StringComparison.Ordinal)))
                return kind;
        return null;
    }

    private static void Absorb(SimAssetKind kind, object? value)
    {
        switch (value)
        {
            case null: return;
            case string: return;
            case byte or sbyte or short or ushort or int or uint or long or ulong:
                var n = Convert.ToInt64(value);
                if (n >= 0) numbers![kind].Add((ulong)n);
                return;
            case IEnumerable items:
                foreach (var item in items) Absorb(kind, item);
                return;
        }
    }

    public static bool IsKnown(SimAssetKind kind, ulong id)
    {
        EnsureHarvested();
        return numbers![kind].Contains(id);
    }

    // Upgraded PvE actions can lack the client sheet's IsPlayerAction flag.
    private static readonly Lazy<Core.Combat.CombatJobNativeData> JobData = new(Core.Combat.CombatJobNativeData.LoadEmbedded);

    // A cast or effect a peer plays: a scenario's own action, or one a party member presses.
    private static bool IsPlayable(uint actionId)
        => IsKnown(SimAssetKind.Action, actionId) || JobActions.Knows(actionId) || LimitBreakHandler.IsLimitBreak(actionId)
           // Adjusted signs and Manafication swords have no individual player-action flag.
           || Core.Combat.CombatJobNativeData.MudraButton(actionId) != actionId || actionId is 37037 or >= 45960 and <= 45962
           || Natives.Data.Action(actionId) is { } row && (row.IsPlayerAction || actionId != 0 && JobData.Value.Action(actionId) != null);

    internal static bool AllowsSpeech(SpeechPacket cue)
    {
        if (cue.Row == 0) return false;
        if (cue.Kind == SpeechKind.BattleTalk)
        {
            const uint yellText = 1u << 30;
            if (cue.Actor != PacketActor.None || cue.Style != 0 || cue.Duration is not (> 0 and <= 30) ||
                !IsKnown(cue.Resident ? SimAssetKind.ResidentName : SimAssetKind.NpcName, cue.Name)) return false;
            return (cue.Row & yellText) == 0
                ? IsKnown(SimAssetKind.BattleText, cue.Row)
                : !cue.Resident && IsKnown(SimAssetKind.Yell, cue.Row ^ yellText);
        }
        if (!PacketActor.IsSpawned(cue.Actor) || cue.Resident || cue.Style != 0 || cue.Duration != 0) return false;
        return cue.Kind switch
        {
            SpeechKind.Voice => cue.Name == 0 && IsKnown(SimAssetKind.Voice, cue.Row),
            SpeechKind.Balloon => cue.Name == 0 && IsKnown(SimAssetKind.Yell, cue.Row),
            SpeechKind.Yell => (cue.Name == 0 || IsKnown(SimAssetKind.NpcName, cue.Name)) && IsKnown(SimAssetKind.Yell, cue.Row),
            _ => false
        };
    }

    public static bool AllowAction(uint actionId, string context)
    {
        if (IsPlayable(actionId)) return true;
        WarnOnce(SimAssetKind.Action, actionId.ToString(), context, $"0x{actionId:X} ({actionId})");
        return false;
    }

    // Warned once per value: a peer sees the same one again and again.
    public static bool Allow(SimAssetKind kind, ulong id, string context)
    {
        if (IsKnown(kind, id)) return true;
        WarnOnce(kind, id.ToString(), context, $"0x{id:X} ({id})");
        return false;
    }

    private static void WarnOnce(SimAssetKind kind, string key, string context, string shown)
    {
        if (!warned.Add((kind, key))) return;
        DiagnosticLog.Warn($"[SimAssets] {context}: {kind} {shown} is not referenced anywhere in this build -- rejected. "
            + "If this is a real scenario asset, it needs to be a constant in a class or field named for its kind.");
    }

    // Host side: a harvest gap surfaces on the scenario developer's own machine rather than
    // as a missing visual on a peer.
    public static void WarnIfUnknown(SimAssetKind kind, ulong id, string context)
    {
        if (id == 0 || IsKnown(kind, id)) return;
        WarnOnce(kind, id.ToString(), $"Host: {context}", $"0x{id:X} ({id})");
    }

    public static void WarnIfUnplayable(uint actionId, string context)
    {
        if (actionId == 0 || IsPlayable(actionId)) return;
        WarnOnce(SimAssetKind.Action, actionId.ToString(), $"Host: {context}", $"0x{actionId:X} ({actionId})");
    }
}
