using Moniqi.BossModAdapter;

namespace BossMod;

public enum ActionType { Spell, Item }
public readonly record struct ActionID(uint ID, ActionType Type = ActionType.Spell)
{
    public static ActionID MakeSpell<T>(T value) where T : Enum => new(Convert.ToUInt32(value));
}
[Flags] public enum ActionTargets { Self = 1, Hostile = 2, Party = 4, Area = 8 }
public sealed class ActionDefinition(RotationAction action)
{
    public ActionID ID => new(action.Id);
    public float TotalDuration => action.AnimationLock;
    public float Range => action.Range;
    public float Cooldown => action.Recast;
    public float CastTime => action.BaseCast;
    public bool RequiresLineOfSight => !action.Self;
    public ActionTargets AllowedTargets => action.Ground ? ActionTargets.Area : action.Self ? ActionTargets.Self : ActionTargets.Hostile;
    public Func<WorldState, Actor, float>? GetAdjustedRange => null;
    public Func<WorldState, Actor, ActionQueue.Entry, AIHints, bool> AllowExecute => (_, _, entry, _) =>
        action.Ready && AdapterScope.Frame.Admitted(action.Id, entry.Target?.InstanceID ?? 0);
    public bool IsUnlocked(WorldState world, Actor player) => action.Unlocked;
    public float ReadyIn(ReadOnlySpan<Cooldown> cooldowns, uint[] dutyActions) => action.ReadyIn;
    public float ChargeCapIn(ReadOnlySpan<Cooldown> cooldowns, uint[] dutyActions, int level) => action.ChargeCapIn;
    public int MaxChargesAtLevel(int level) => action.MaxCharges;
}
public sealed class ActionDefinitions
{
    public static readonly ActionDefinitions Instance = new();
    public static readonly ActionID IDPotionInt = new(1049237, ActionType.Item);
    public ActionDefinition? this[ActionID action] => action.ID == 0 ? null :
        AdapterScope.Frame.Actions.FirstOrDefault(a => a.Id == action.ID) is { } row ? new(row) : null;
    public ActionDefinition? Spell<T>(T action) where T : Enum => this[ActionID.MakeSpell(action)];
}
public sealed class ActionTweaksConfig { public bool CountdownHold = true; }
public sealed class ConfigRoot { public T Get<T>() where T : new() => new(); }
public static class Service
{
    public static readonly ConfigRoot Config = new();
    public static void Log(string value) => throw new InvalidOperationException(value);
}
public static class AutoDismountTweak { public static bool IsMountPreventingAction(WorldState world, ActionID action) => false; }
public static class ApplicationDelay { public static float Get(ActionID action) => 0; }
public static class ClassShared
{
    public enum AID : uint { Sprint = 3, Skyshard = 203, Starstorm = 204, Addle = 7560, Sleep = 25880, LucidDreaming = 7562, Swiftcast = 7561, Surecast = 7559, TrueNorth = 7546 }
    public enum SID : uint { Addle = 1203, Surecast = 160, LucidDreaming = 1204, Swiftcast = 167, TrueNorth = 1250 }
}
