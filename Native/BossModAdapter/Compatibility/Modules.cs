using Moniqi.BossModAdapter;

namespace BossMod.Autorotation;

public enum Targeting { Manual, Auto, AutoPrimary, AutoTryPri }
public enum AOEStrategy { AOE, ForceST, ForceAOE }
public enum OffensiveStrategy { Automatic, Force, Delay }
public enum RotationModuleQuality { Basic, Ok, Good }
public readonly record struct BitMask
{
    public static BitMask Build(params Class[] jobs) => default;
}
public sealed record RotationModuleDefinition(string Name, string Description, string Category, string Author,
    RotationModuleQuality Quality, BitMask Classes, int MaxLevel)
{
    public RotationModuleDefinition WithStrategies<T>() => this;
}
public readonly record struct StrategyValueTrack(int Option);
public struct Track<T>
{
    public T Value;
    public StrategyValueTrack Raw => new(Convert.ToInt32(Value));
}
[AttributeUsage(AttributeTargets.Field)]
public sealed class TrackAttribute(string? name = null) : Attribute
{
    public string? Name => name;
    public string? InternalName { get; set; }
    public int MinLevel { get; set; }
    public float UiPriority { get; set; }
    public object? Action { get; set; }
    public object[] Actions { get; set; } = [];
    public uint Item { get; set; }
    public IEnumerable<ActionID> ActionIDs => Actions.Concat(Action == null ? [] : new[] { Action }).Select(a => new ActionID(Convert.ToUInt32(a)));
}
[AttributeUsage(AttributeTargets.Field)]
public sealed class OptionAttribute(string displayName) : Attribute
{
    public string DisplayName => displayName;
    public int MinLevel { get; set; }
    public ActionTargets Targets { get; set; }
    public float Effect { get; set; }
    public float DefaultPriority { get; set; }
}
public sealed class PlanExecution
{
    public float Downtime = float.MaxValue;
    public (bool, float) EstimateTimeToNextDowntime() => (Downtime == 0, Downtime);
}
public sealed class RotationModuleManager
{
    internal Blm90Frame Frame = null!;
    public WorldState WorldState { get; } = new();
    public AIHints Hints { get; } = new();
    public BossModuleManager Bossmods { get; } = new();
    public PlanExecution Planner { get; } = new();
    public DateTime CombatStart;
    public (DateTime, ActorCastEvent?) LastCast;
    public Actor? ResolveTargetOverride(object track) => null;
}
public abstract class TypedRotationModule<T>(RotationModuleManager manager, Actor player) where T : struct
{
    protected RotationModuleManager Manager => manager;
    protected Actor Player => player;
    protected WorldState World => manager.WorldState;
    protected AIHints Hints => manager.Hints;
    protected BossModuleManager Bossmods => manager.Bossmods;
    protected float GCD => manager.Frame.GcdRemaining;
    protected bool ActionUnlocked(ActionID action) => ActionDefinitions.Instance[action]?.IsUnlocked(World, player) == true;
    protected float StatusDuration(DateTime time) => Math.Max(0, (float)(time - World.CurrentTime).TotalSeconds);
    protected (float Left, int Stacks) StatusDetails<S>(Actor target, S sid, ulong source, float pendingDuration = 1000) where S : Enum
        => target.FindStatus(sid, source) is { } found ? (StatusDuration(found.ExpireAt), found.Extra) : (0, 0);
    protected float SelfStatusLeft<S>(S sid) where S : Enum => StatusDetails(player, sid, player.InstanceID).Left;
    protected Actor? ResolveTarget<S>(in Track<S> track) => null;
    protected float MaxChargesIn<A>(A action) where A : Enum => ActionDefinitions.Instance.Spell(action)?.ChargeCapIn([], [], player.Level) ?? float.MaxValue;
    public abstract void Execute(in T strategy, ref Actor? target, float estimatedAnimLockDelay, bool isMoving);
}
