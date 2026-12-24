#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AnoMech.Control;

namespace AnoMech.Core.Combat;

public sealed record CombatBossModWindow(float? Countdown = null, float MaxCastTime = float.MaxValue,
    float DowntimeIn = float.MaxValue, bool Dummy = false, string? Phase = null, float Now = 0f,
    float RaidBuffsLeft = 0f, float RaidBuffsIn = float.MaxValue, float UntargetableDuration = 0f, float? PhaseElapsed = null,
    bool HasMovementPlan = false, float CastWindowAfterArrival = 0, bool TargetWillChange = false,
    float SlideSeconds = CombatCastMovement.MaximumSlideSeconds, float? SecondTargetIn = null,
    float? ProjectedKillMargin = null)
{
    internal bool CastFits(double seconds) => Math.Max(0, seconds - SlideSeconds) <= MaxCastTime;
}

public static class CombatBossModBlm90
{
    public const string Profile90 = "cn-2026.10.06-bossmod-kage-blm90-v1";
    public const string NativeStateProfile90 = "cn-2026.10.06-bossmod-blm-state90-v1";
    public const string NativeInputProfile90 = "cn-2026.10.06-bossmod-blm-input90-v1";
    public static bool NativeInputReady(string profile, bool casting, bool queued, float animationLock, bool managedCast, bool areaTargeting)
    {
        if(profile!=NativeInputProfile90)throw new InvalidOperationException("BLM battle input requires its selected native90 contract.");
        return CombatAutomaticInput.ControlsReady(casting, queued, animationLock, managedCast, areaTargeting);
    }
    private sealed class Session(double start) : IDisposable
    {
        internal readonly EmbeddedBossModRotation Engine = new();
        internal readonly double Start = start;
        internal JsonElement Last;
        public void Dispose() => Engine.Dispose();
    }
    private static readonly ConditionalWeakTable<CombatJobModelBridge, Session> sessions = new();
    public static JsonElement? Snapshot(CombatJobModelBridge model) => sessions.TryGetValue(model, out var session) ? session.Last : null;
    internal static void Release(CombatJobModelBridge model)
    { if (sessions.TryGetValue(model, out var session)) { sessions.Remove(model); session.Dispose(); } }

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model, CombatActorToken? target,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> admitted,
        Func<CombatJobModelAction, bool>? held = null, bool moving = false, CombatBossModWindow? window = null)
    {
        window ??= model.BossModWindow;
        var state = model.Snapshot;
        if (profile != Profile90 || state.GetProperty("job").GetString() != "BLM" || state.GetProperty("level").GetInt32() != 90 ||
            model.DsrLeyLinesProfile != CombatDsrLeyLinesRules.Profile90)
            throw new InvalidOperationException("BossMod BLM requires its independently selected numerical90 and original ground contract.");
        if (!CombatDragonsong90ActionPolicy.SourceCanAct(model)) return null;
        var source = model.BossModActor(model.SourceActor);
        if (source is not { Alive: true }) return null;
        var enemy = target == null ? null : model.BossModActor(target);
        var actions = model.Actions();
        var rows = actions.GroupBy(a => a.ActionId).Select(g => g.OrderByDescending(a => a.ResolvedKey == a.Key).First()).ToArray();
        var cooldowns = state.GetProperty("cooldowns").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!);
        var astral = (int)model.Resource("ASTRAL_FIRE");
        var umbral = (int)model.Resource("UMBRAL_ICE");
        var gcdRemaining = CombatDragonsongP1Offense.GcdRemaining(model);
        double? Remaining(string key, bool enabled = true)
        {
            var resource = state.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").GetString() == key &&
                r.GetProperty("value").GetDecimal() > 0 && (!enabled || r.GetProperty("enabled").GetBoolean()));
            if (resource.ValueKind == JsonValueKind.Undefined) return 0;
            return resource.GetProperty("remaining").ValueKind == JsonValueKind.Number ? resource.GetProperty("remaining").GetDouble() : null;
        }
        var now = state.GetProperty("time").GetDouble();
        var nextGcd = actions.First(a => a.Key == "FIRE_IV").RecastSeconds;
        float CastBase(CombatJobModelAction action)
        {
            var fire = action.ActionId is 141 or 152 or 3577 or 147 or 25794 or 162 or 16505 or 36989;
            var ice = action.ActionId is 142 or 154 or 3576 or 25793 or 25795 or 159;
            var opposite = fire && umbral == 3 || ice && astral == 3;
            // Upstream applies speed and AF/UI itself. Normalize the original source capture
            // so its forecast reproduces this version's cast, including original rounding.
            return action.Availability.GetProperty("castTime").GetSingle() * 2.5f / nextGcd * (opposite ? 2 : 1);
        }
        var session = sessions.GetValue(model, _ => new(now + (window?.Countdown ?? 0)));
        object[] Statuses() => new (uint Id, string Key)[] { (165,"FIRESTARTER"), (3870,"THUNDERHEAD"), (1211,"TRIPLECAST"), (167,"SWIFTCAST"),
                (737,"LEY_LINES"), (738,"LEY_LINES") }.Where(s => Remaining(s.Key, s.Id != 737) is null or > 0)
            .Select(s => (object)new { s.Id, Source = model.SourceActor.EntityId, Remaining = Remaining(s.Key, s.Id != 737), Stacks = (int)model.Resource(s.Key) }).ToArray();
        object Actor(CombatActorState actor, bool player) => new { Id = (ulong)actor.Token.EntityId, Level = 90,
            actor.Position, Radius = actor.HitboxRadius, Hp = actor.Health, MaxHp = actor.MaxHealth,
            Mp = player ? (uint)model.Resource("MANA") : 0, MaxMp = player ? 10000u : 0u,
            InCombat = window?.Countdown == null, actor.Targetable, Dummy = !player && window?.Dummy == true,
            Statuses = player ? Statuses() : model.HostileEffectRemaining("THUNDER_III", target!) > 0 ? new object[] {
                new { Id = 163u, Source = model.SourceActor.EntityId, Remaining = model.HostileEffectRemaining("THUNDER_III", target!), Stacks = 1 } } : [] };
        var queries = rows.Where(a => metadata(a.ActionId) != null).Select(a =>
        {
            var native = metadata(a.ActionId)!;
            var cd = a.CooldownKey is { } key && cooldowns.TryGetValue(key, out var cooldown) ? cooldown : default;
            var stacks = cd.ValueKind == JsonValueKind.Undefined ? 1 : cd.GetProperty("stacks").GetInt32();
            var max = cd.ValueKind == JsonValueKind.Undefined ? 1 : cd.GetProperty("maxStacks").GetInt32();
            var next = cd.ValueKind == JsonValueKind.Undefined ? 0 : cd.GetProperty("nextStack").GetDouble();
            var remaining = stacks > 0 ? 0 : next;
            if (a.Kind != "ability") remaining = Math.Max(remaining, gcdRemaining);
            return new { Id = a.ActionId, Unlocked = a.UnlockLevel <= 90 && (a.LevelResolvedKey == null || a.LevelResolvedKey == a.Key), a.Ready,
                ReadyIn = (float)remaining, BaseCast = CastBase(a), AnimationLock = a.ActionId is 155 or 7419 ? .8f : .7f,
                Recast = a.RecastSeconds, Charges = stacks, MaxCharges = max, ChargeCapIn = (float)(stacks == max ? 0 : next + (max - stacks - 1) * a.RecastSeconds),
                Range = native.EffectiveRange, Self = native.CanTargetSelf || a.ActionId == 3573, Ground = a.ActionId == 3573, Ability = a.Kind == "ability" };
        }).ToArray();
        var nextPoly = state.GetProperty("resources").EnumerateArray().First(r => r.GetProperty("key").GetString() == "POLYGLOT");
        var frame = new { Time = now, CombatStart = session.Start, Countdown = window?.Countdown, Player = Actor(source, true),
            Targets = enemy is { Alive: true, Targetable: true } ? new[] { Actor(enemy, false) } : Array.Empty<object>(), Actions = queries,
            Astral = astral, Umbral = umbral, Hearts = (int)model.Resource("UMBRAL_HEART"),
            Polyglot = (int)model.Resource("POLYGLOT"), AstralSoul = 0, Paradox = model.Resource("PARADOX") > 0,
            NextPolyglot = nextPoly.GetProperty("remaining").ValueKind == JsonValueKind.Number ? nextPoly.GetProperty("remaining").GetSingle() : 30,
            GcdRemaining = (float)gcdRemaining, GcdLength = nextGcd,
            SourceLock = 0, MaxCastTime = moving ? 0 : window?.MaxCastTime ?? float.MaxValue, Moving = moving,
            DowntimeIn = window?.DowntimeIn ?? float.MaxValue, RaidBuffsLeft = window?.RaidBuffsLeft ?? 0,
            RaidBuffsIn = window?.RaidBuffsIn ?? float.MaxValue, DamageIncoming = false };
        bool CanUse(uint action, ulong recipient) => rows.FirstOrDefault(a => a.ActionId == action) is { } chosen &&
            chosen.Ready && held?.Invoke(chosen) != true && admitted(chosen) &&
            (recipient == model.SourceActor.EntityId || recipient == target?.EntityId);
        session.Last = session.Engine.Decide(frame, CanUse);
        if (session.Last.GetProperty("Selected") is not { ValueKind: JsonValueKind.Object } selected) return null;
        return rows.Single(a => a.ActionId == selected.GetProperty("Action").GetUInt32());
    }
}

public sealed partial class CombatJobModelBridge
{
    public CombatBossModWindow? BossModWindow { get; set; }
    internal CombatActorState? BossModActor(CombatActorToken actor) => transport.TryRead(actor, out var state, out _) ? state : null;
}
