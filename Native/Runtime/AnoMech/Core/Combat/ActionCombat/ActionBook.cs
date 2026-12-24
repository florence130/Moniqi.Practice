using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.ActionCombat;

internal enum ActionBoon { Drain, Haste, Comet, Blade, Surge }

// The SimCharacter owns stacks and timed buffs. These ids never take native status slots.
internal sealed class ActionRules(SimPlayer player)
{
    private const ushort First = SimOnlyStatus.First + 0x100, Burst = First + 5;
    private static ushort Id(ActionBoon boon) => (ushort)(First + (int)boon);
    internal int Rank(ActionBoon boon) => player.FindStatus(Id(boon))?.Stacks ?? 0;
    internal static int Limit(ActionBoon boon) => boon switch
    {
        ActionBoon.Drain or ActionBoon.Haste => 5,
        ActionBoon.Comet or ActionBoon.Blade => 2,
        ActionBoon.Surge => 1,
        _ => 0
    };
    internal int Points { get; private set; } = 1;
    internal int Progress { get; private set; }
    internal const int HitsPerPoint = 4;
    internal int DrainPercent => 8 * Rank(ActionBoon.Drain);
    internal int HastePercent => 15 * Rank(ActionBoon.Haste);
    internal float Speed => 1 + HastePercent * .01f;
    internal float BurstRemaining => player.FindStatus(Burst)?.RemainingTime ?? 0;
    internal bool Grant(ActionBoon boon)
    {
        int rank = Rank(boon);
        if (Points <= 0 || rank >= Limit(boon)) return false;
        if (player.AddStatus(Id(boon), stacks: rank + 1, overrideStacks: true, hidden: true) == null) return false;
        Points--;
        return true;
    }
    internal uint OnHit(uint applied) => (uint)((ulong)applied * (uint)DrainPercent / 100);
    // One award per connected release. Healing and secondary effects never feed this counter.
    internal void OnRelease(bool finisher)
    {
        if (++Progress == HitsPerPoint) { Progress = 0; Points++; }
        if (Rank(ActionBoon.Surge) > 0 && finisher)
            player.AddStatus(Burst, 3, overrideStacks: true, hidden: true);
    }
    internal void Clear()
    {
        for (ushort id = First; id <= Burst; id++) player.RemoveStatus(id);
        Points = Progress = 0;
    }
}

internal sealed class ActionBook
{
    private readonly SimPlayer owner;
    private readonly Dictionary<uint, ActionRow> rows = [];
    private readonly ActionButton[] cells;
    internal ActionLoadout Loadout { get; }
    internal ActionRules Rules { get; }
    internal PvpRotation Rotation { get; private set; }
    internal bool Adventure { get; }
    internal uint OpeningAction { get; set; }
    internal void ResetRotation() => Rotation = new(Loadout);
    internal uint[] RoleActions { get; }
    internal int SelectedRole { get; set; }
    internal int CellCount => cells.Length;
    internal ActionButton Cell(int index) => cells[index];
    internal ActionRow Row(uint id) => rows[id];
    internal string Name(uint id) => rows.TryGetValue(id, out var row) ? row.Name : id.ToString();

    internal ActionBook(SimPlayer player, IGameData data, CombatJobIdentity job, bool adventure = false)
    {
        owner = player;
        Adventure = adventure;
        Rules = new(player);
        Loadout = ActionLoadout.For(job.Key);
        RoleActions = ActionLoadout.RoleActions(job.Role);
        Rotation = new(Loadout);
        var ordered = new List<ActionButton>();
        for (int i = 0; i < Loadout.Buttons.Length; i++) ordered.Add((ActionButton)i);
        ordered.AddRange([ActionButton.Step, ActionButton.Role]);
        if (adventure) ordered.Add(ActionButton.Opening);
        else ordered.AddRange([ActionButton.Comet, ActionButton.Blade]);
        cells = ordered.ToArray();
        void Read(uint id)
        {
            if (data.Action(id) is not { Icon: > 0, Name.Length: > 0 } row)
                throw new InvalidOperationException($"Missing practice action {id}.");
            rows[id] = row;
        }
        foreach (var id in Loadout.JobActions) Read(id);
        foreach (var id in ActionLoadout.Common) Read(id);
        foreach (var id in adventure ? ActionLoadout.Openers : ActionLoadout.Rewards) Read(id);
        foreach (var id in RoleActions) Read(id);
    }

    internal uint Root(ActionButton button) => button switch
    {
        ActionButton.Step => ActionLoadout.Sprint, ActionButton.Role => RoleActions[SelectedRole],
        ActionButton.Opening => OpeningAction,
        ActionButton.Comet => ActionLoadout.Comet, ActionButton.Blade => ActionLoadout.Stone,
        _ => Loadout.Buttons[(int)button]
    };

    internal uint Display(ActionButton button, float now) => button switch
    {
        ActionButton.Comet => Rules.Rank(ActionBoon.Comet) == 2 ? ActionLoadout.Meteor : ActionLoadout.Comet,
        ActionButton.Blade => Rules.Rank(ActionBoon.Blade) == 2 ? ActionLoadout.Flare : ActionLoadout.Stone,
        _ => Rotation.Current(Root(button), now)
    };

    internal ActionButton? Map(uint action, float now)
    {
        if (action == 0) return null;
        foreach (var button in cells)
            if (Display(button, now) == action) return button;
        return null;
    }

    internal bool Armed(uint id, float now) => Rotation.Armed(id, now) &&
        (id != 29091 || owner.Health > 12000 || owner.FindStatus(3034, owner.GameObjectId) != null);
    internal static bool CanCounter(ActionButton button, uint id) =>
        button is >= ActionButton.Light and <= ActionButton.Job9 && ActionLoadout.Potency(id) > 0;

    internal ActionMove Resolve(ActionButton button, float now, bool counter)
    {
        var root = Root(button);
        var id = Display(button, now);
        var row = Row(id);
        int potency = ActionLoadout.Potency(id);
        bool basic = button == ActionButton.Light && Array.IndexOf(Loadout.Combo, id) >= 0;
        bool finisher = basic && Loadout.Combo.Length > 1 && id == Loadout.Combo[^1] || id is 29492 or 29495 or 29499 or 41450;
        bool riposte = counter && CanCounter(button, id);
        if (Adventure) potency = AdventureBalance.Potency(id, potency, riposte);
        else if (riposte) potency = Math.Max(960, potency * 2);
        if (Rules.BurstRemaining > 0) potency = potency * 3 / 2;
        float windup = row.CastSeconds * TimingScale(row, now);
        // Simulation lock, separate from the sheet's shared and individual recasts.
        // Keep the native release animation at its own speed even with a haste relic.
        float recovery = windup > 0 ? windup + .10f : .60f;
        bool area = row.CastType is CastType.Circle or CastType.Circle2 or CastType.GroundCircle or CastType.Cross;
        bool point = area && (row.Range > 0 || row.TargetArea && row.Range != 0);
        bool single = row.CastType == CastType.SingleTarget && row.Range > 0 && row.CanTargetHostile;
        bool hostile = row.CanTargetHostile || potency > 0 && !area || id is 29081 or 29234 or 29484 or 29660 or 29261 or 39184;
        var shape = area && !point ? CastType.Circle : row.CastType is CastType.Rectangle or CastType.Rectangle2 ? CastType.Rectangle : CastType.Cone;
        float reach = area && !point ? row.EffectRange : Math.Max(row.Range, shape == CastType.Rectangle ? row.EffectRange : 0);
        if (reach == 0 && hostile) reach = row.EffectRange > 0 ? row.EffectRange : 5;
        if (id is 29094 or 29514) { shape = CastType.Circle; reach = id == 29094 ? 10 : 5; }
        if (id == 29095) { shape = CastType.Circle; reach = 5; single = false; }
        if (id == 29234) { single = false; point = true; reach = 25; }
        float halfAngle = single || point ? MathF.PI * .32f : MathF.PI * .25f;
        return new(button, root, id, row.Name, potency, windup, Math.Max(windup + .08f, recovery), shape, reach,
            halfAngle, Math.Max(1, row.XAxisModifier * .5f), single, point ? Math.Max(1, (int)row.EffectRange) : 0,
            row.TargetArea, hostile, finisher || riposte, riposte);
    }

    internal float TimingScale(ActionRow row, float now) => Rotation.TimeScale(row.ActionCategory, now) / Rules.Speed;
}
