using BossMod;
using BossMod.Autorotation;
using BossMod.Autorotation.kage;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moniqi.BossModAdapter;

public sealed record RotationAction(uint Id, bool Unlocked, bool Ready, float ReadyIn, float BaseCast,
    float AnimationLock, float Recast, int Charges, int MaxCharges, float ChargeCapIn,
    float Range, bool Self, bool Ground, bool Ability);
public sealed record RotationStatus(uint Id, ulong Source, double? Remaining, int Stacks = 1);
public sealed record RotationActor(ulong Id, int Level, Vector3 Position, float Radius, uint Hp, uint MaxHp,
    uint Mp, uint MaxMp, bool InCombat, bool Targetable, bool Dummy, IReadOnlyList<RotationStatus> Statuses);
public sealed record Blm90Frame(double Time, double CombatStart, float? Countdown, RotationActor Player,
    IReadOnlyList<RotationActor> Targets, IReadOnlyList<RotationAction> Actions,
    int Astral, int Umbral, int Hearts, int Polyglot, int AstralSoul, bool Paradox, float NextPolyglot,
    float GcdRemaining, float GcdLength, float SourceLock, float MaxCastTime, bool Moving,
    [property: JsonIgnore] Func<uint, ulong, bool> Admitted, float DowntimeIn = float.MaxValue, float RaidBuffsLeft = 0,
    float RaidBuffsIn = float.MaxValue, bool DamageIncoming = false);
public sealed record RotationCandidate(uint Action, ulong Target, float Priority, float CastTime, float Delay, bool Ground);
public sealed record Blm90Decision(RotationCandidate? Selected, IReadOnlyList<RotationCandidate> Candidates);

public sealed class Blm90Session
{
    public const string Profile = "cn-2026.10.06-bossmod-kage-blm90-v1";
    public const string Commit = "6e410ef8bb912fc70e3c1f97eedfb77a7dc4dfc0";
    private readonly RotationModuleManager manager = new();
    private readonly Actor player = new();
    private readonly KageBLM module;
    private readonly Dictionary<ulong, Actor> actors = [];
    private double lastTime = double.NegativeInfinity;
    private ulong owner;

    public Blm90Session() => module = new(manager, player);

    public string DecideJson(string input, Func<uint, ulong, bool> admitted)
    {
        var frame = JsonSerializer.Deserialize<Blm90Frame>(input, new JsonSerializerOptions { IncludeFields = true })
            ?? throw new InvalidOperationException("Actor frame missing.");
        return JsonSerializer.Serialize(Decide(Profile, frame with { Admitted = admitted }));
    }

    public Blm90Decision Decide(string profile, Blm90Frame frame)
    {
        if (profile != Profile || frame.Player.Level != 90 || !double.IsFinite(frame.Time) ||
            frame.Time < lastTime || owner != 0 && owner != frame.Player.Id || frame.Player.Id == 0)
            throw new InvalidOperationException("BossMod session requires its original selected90 actor and monotonic source clock.");
        owner = frame.Player.Id;
        lastTime = frame.Time;
        manager.Frame = frame;
        using var scope = AdapterScope.Enter(frame);
        Copy(player, frame.Player, frame.Time);
        manager.WorldState.CurrentTime = AdapterScope.Epoch.AddSeconds(frame.Time);
        manager.CombatStart = AdapterScope.Epoch.AddSeconds(frame.CombatStart);
        manager.WorldState.Frame.Index++;
        manager.WorldState.Client.Frame = frame;
        manager.WorldState.Actors.Items.Clear();
        manager.WorldState.Actors.Items.Add(player);
        manager.WorldState.Party.Members.Clear();
        manager.WorldState.Party.Members.Add(player);
        manager.Hints.PriorityTargets.Clear();
        manager.Hints.GoalZones.Clear();
        manager.Hints.ActionsToExecute.Clear();
        manager.Hints.MaxCastTime = frame.MaxCastTime;
        foreach (var target in frame.Targets)
        {
            if (!actors.TryGetValue(target.Id, out var actor)) actors.Add(target.Id, actor = new());
            Copy(actor, target, frame.Time);
            manager.WorldState.Actors.Items.Add(actor);
            if (target.Targetable && target.Hp > 0) manager.Hints.PriorityTargets.Add(new(actor));
        }
        Actor? primary = manager.Hints.PriorityTargets.FirstOrDefault()?.Actor;
        manager.Bossmods.ActiveModule = primary == null ? null : new BossModule(primary);
        manager.Planner.Downtime = frame.DowntimeIn;
        var fireCast = frame.Actions.First(a => a.Id == 3577).BaseCast * frame.GcdLength / 2.5f;
        bool Has(uint status) => frame.Player.Statuses.Any(s => s.Id == status && s.Remaining is null or > 0);
        var prepareMovementInField = !frame.Moving && frame.MaxCastTime < frame.GcdRemaining + fireCast &&
            Has(738) && frame.Polyglot == 0 && !Has(165) && !Has(3870);
        var strategy = new KageBLM.Strategy
        {
            Targeting = new() { Value = Targeting.Manual }, AOE = new() { Value = AOEStrategy.ForceST },
            Thunder = new() { Value = OffensiveStrategy.Automatic }, LeyLines = new() { Value = OffensiveStrategy.Automatic },
            Manafont = new() { Value = OffensiveStrategy.Automatic }, Amplifier = new() { Value = OffensiveStrategy.Automatic },
            Polyglot = new() { Value = KageBLM.PolyglotStrategy.Automatic },
            Downtime = new() { Value = KageBLM.DowntimeStrategy.Both },
            Triplecast = new() { Value = prepareMovementInField ? OffensiveStrategy.Force : OffensiveStrategy.Automatic },
            Swiftcast = new() { Value = OffensiveStrategy.Automatic },
            Manaward = new() { Value = KageBLM.ManawardStrategy.Delay },
            Manipulation = new() { Value = KageBLM.ManipulationStrategy.None }, Potion = new() { Value = KageBLM.PotionStrategy.Manual },
            Opener = new() { Value = KageBLM.OpenerStrategy.Standard },
        };
        module.Execute(strategy, ref primary, 0, frame.Moving);
        var entries = manager.Hints.ActionsToExecute.Entries;
        RotationCandidate Convert(ActionQueue.Entry e) => new(e.Action.ID, e.Target?.InstanceID ?? 0,
            e.Priority, e.CastTime, e.Delay, frame.Actions.First(a => a.Id == e.Action.ID).Ground);
        var candidates = entries.Select(Convert).ToArray();
        entries.RemoveAll(e => e.Action.ID == 0 ||
            frame.Actions.FirstOrDefault(a => a.Id == e.Action.ID)?.Ready != true ||
            !frame.Admitted(e.Action.ID, e.Target?.InstanceID ?? 0));
        var best = manager.Hints.ActionsToExecute.FindBest(manager.WorldState, player,
            [], frame.SourceLock, manager.Hints, 0, false);
        var selected = best.Action.ID != 0 ? Convert(best) : null;
        return new(selected, candidates);
    }

    private static void Copy(Actor actor, RotationActor from, double time)
    {
        actor.InstanceID = from.Id; actor.Level = from.Level; actor.Position = new(from.Position.X, from.Position.Z);
        actor.PosRot = from.Position; actor.HitboxRadius = from.Radius; actor.HPMP = new(from.Hp, from.MaxHp, from.Mp, from.MaxMp);
        actor.InCombat = from.InCombat; actor.IsTargetable = from.Targetable; actor.IsStrikingDummy = from.Dummy;
        actor.Statuses.Clear();
        foreach (var status in from.Statuses.Where(s => s.Remaining == null || s.Remaining > 0))
            actor.Statuses.Add(new(status.Id, status.Source,
                status.Remaining is { } left ? AdapterScope.Epoch.AddSeconds(time + left) : DateTime.MaxValue, status.Stacks));
    }
}
