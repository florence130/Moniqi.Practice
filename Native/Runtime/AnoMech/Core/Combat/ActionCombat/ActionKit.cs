using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat.ActionCombat;

internal enum ActionButton { Light, Heavy, Job3, Job4, Job5, Job6, Job7, Job8, Job9, Step, Comet, Blade, Role, Opening }
internal enum ActionDefense { Outside, Hit, Evaded }
internal enum ActionResponse { Started, Buffered, Recovering, Spent, Blocked }

internal readonly record struct ActionArea(Placement Pose, CastType Shape, float Reach, float HalfAngle = 0, float HalfWidth = 0)
{
    internal bool Covers(Vector3 center, float radius = 0) =>
        AoeQuery.DistanceToShape(Shape, Pose, Reach, HalfAngle, HalfWidth, center) <= radius;
}

internal sealed record ActionMove(ActionButton Button, uint Root, uint SheetId, string Name, int Potency, float Windup,
    float Recovery, CastType Shape, float Reach, float HalfAngle, float HalfWidth, bool Single, float Splash,
    bool Ground, bool Hostile, bool Finisher, bool Riposte)
{
    internal bool SelfCentered => Shape == CastType.Circle || !Hostile && Splash == 0;
    internal ActionArea Aim(Placement pose) => new(pose, Shape, Reach, HalfAngle, HalfWidth);
}

internal readonly record struct ActionSwing(ActionMove Move, float Heading, float Start, Vector3? Point = null, ulong Target = 0)
{
    internal float Impact => Start + Move.Windup;
    internal ActionArea Area(Vector3 origin) => Move.Aim(new(origin, Heading));
}

// All timers, including charges and the input buffer, use the owning world's clock.
internal sealed class ActionKit
{
    internal const float BufferSeconds = .50f, ChainSeconds = 30, RiposteSeconds = 4;
    internal const float StepDistance = 5.6f, StepRefill = 2.8f, EvadeSeconds = .24f;
    internal const int MaxSteps = 2;
    internal ActionBook? Book { get; private set; }
    internal void Equip(ActionBook book) => Book = book;
    private readonly record struct Recast(float ReadyAt, float Interval, int Spent)
    {
        internal Recast At(float now)
        {
            if (Spent == 0 || now < ReadyAt) return this;
            int recovered = 1 + (int)((now - ReadyAt) / Interval);
            return recovered >= Spent ? default : new(ReadyAt + recovered * Interval, Interval, Spent - recovered);
        }
    }
    private readonly Dictionary<uint, Recast> recasts = [];
    private float readyAt, gcdUntil, gcdDuration, evadeUntil, stepReady, riposteUntil, queuedUntil;
    private uint queuedAction;
    private int steps = MaxSteps;
    internal ActionButton? Queued { get; private set; }
    internal ActionSwing? Windup { get; private set; }
    internal Vector3 StepOrigin { get; private set; }
    internal int Steps => steps;
    internal int Chain(float now) => Book!.Rotation.Chain(now);
    internal float Recovery(float now) => Math.Max(0, readyAt - now);
    internal float Refill(float now) => steps < MaxSteps ? Math.Max(0, stepReady - now) : 0;
    internal float CounterRemaining(float now) => Math.Max(0, riposteUntil - now);
    internal bool Evading(float now) => now < evadeUntil;
    internal bool Learned(ActionButton button) => button switch
    {
        ActionButton.Opening => Book is { Adventure: true, OpeningAction: > 0 },
        ActionButton.Comet => Book?.Rules.Rank(ActionBoon.Comet) > 0,
        ActionButton.Blade => Book?.Rules.Rank(ActionBoon.Blade) > 0,
        _ => true
    };
    internal ActionMove Next(bool heavy, float now) => Next(heavy ? ActionButton.Heavy : ActionButton.Light, now);
    internal ActionMove Next(ActionButton button, float now) => Book!.Resolve(button, now, CounterRemaining(now) > 0);
    private const byte GlobalGroup = 58;
    private uint Group(uint id)
    {
        if (PvpRotation.Limit(id)) return 0;
        if (id is ActionLoadout.Bloodbath or ActionLoadout.Kick or ActionLoadout.DoubleEdge) return id;
        if (id is ActionLoadout.Comet or ActionLoadout.Meteor) return ActionLoadout.Comet;
        if (id is ActionLoadout.Stone or ActionLoadout.Flare) return ActionLoadout.Stone;
        var group = Book!.Row(id).CooldownGroup;
        return group == 0 ? id : group;
    }
    private static bool Global(ActionRow row) => row.CooldownGroup == GlobalGroup || row.AdditionalCooldownGroup == GlobalGroup;
    private int Capacity(uint id) => Math.Max(1, (int)Book!.Row(id).MaxCharges);
    private Recast Timer(uint id, float now) => recasts.GetValueOrDefault(Group(id)).At(now);
    private void Spend(uint id, float start)
    {
        var row = Book!.Row(id);
        if (row.CooldownGroup == GlobalGroup) return;
        float interval = PvpRotation.Limit(id) ? PvpRotation.LimitSeconds(id) : row.RecastSeconds * Book.TimingScale(row, start);
        if (interval <= 0) return;
        var time = Timer(id, start);
        recasts[Group(id)] = new(time.Spent > 0 ? time.ReadyAt : start + interval, interval,
            id == 41464 ? Capacity(id) : Math.Min(Capacity(id), time.Spent + 1));
    }
    internal int Charges(uint id, float now) => Capacity(id) - Timer(id, now).Spent;
    internal void Reduce(uint id, float seconds, float now)
    {
        var timer = Timer(id, now);
        if (timer.Spent > 0) recasts[Group(id)] = (timer with { ReadyAt = timer.ReadyAt - seconds }).At(now);
    }
    internal void Reset(uint id) => recasts.Remove(Group(id));
    internal float Cooldown(ActionButton button, float now)
    {
        if (button == ActionButton.Step) return steps > 0 ? 0 : Refill(now);
        var id = Book!.Display(button, now);
        var timer = Timer(id, now);
        float individual = timer.Spent < Capacity(id) ? 0 : Math.Max(0, timer.ReadyAt - now);
        return Global(Book.Row(id)) ? Math.Max(individual, gcdUntil - now) : individual;
    }

    internal LocalActionSlot Slot(int index, float now)
    {
        if (Book == null || index < 0 || index >= Book.CellCount) return default;
        var button = Book.Cell(index);
        if (!Learned(button)) return default;
        uint root = Book.Root(button), id = Book.Display(button, now);
        var row = Book.Row(id);
        bool counter = ActionBook.CanCounter(button, id) && CounterRemaining(now) > 0;
        var timer = Timer(id, now);
        int capacity = Capacity(id), charges = capacity - timer.Spent;
        float left = Math.Max(0, timer.ReadyAt - now), total = timer.Interval;
        if (button == ActionButton.Step) { capacity = MaxSteps; charges = Steps; left = Refill(now); total = StepRefill; }
        else if (Global(row) && gcdUntil > now && (charges > 0 || gcdUntil > timer.ReadyAt))
        { left = gcdUntil - now; total = gcdDuration; }
        bool enabled = Book.Armed(id, now) && Cooldown(button, now) == 0;
        return new(id, row.Icon, enabled, left, total, enabled && (counter || id != root || PvpRotation.Limit(id)),
            capacity > 1 ? charges : 0, capacity > 1 ? capacity : 0);
    }

    internal void Advance(float now)
    {
        while (steps < MaxSteps && now >= stepReady) { steps++; stepReady += StepRefill; }
        if (now > queuedUntil) Queued = null;
    }
    internal ActionResponse Attack(float now, ActionButton button, float heading, Vector3? point = null, ulong target = 0)
    {
        if (Book == null || !float.IsFinite(heading) || !Learned(button) || !Book.Armed(Book.Display(button, now), now)) return ActionResponse.Blocked;
        float cooldown = Cooldown(button, now), wait = Math.Max(cooldown, Recovery(now));
        if (wait > 0)
        {
            if (cooldown > BufferSeconds) return ActionResponse.Spent;
            if (wait > BufferSeconds || Queued.HasValue) return ActionResponse.Recovering;
            Queued = button;
            queuedAction = Book.Display(button, now);
            queuedUntil = now + wait + .25f;
            return ActionResponse.Buffered;
        }
        if (Windup != null) return ActionResponse.Recovering;
        Queued = null;
        var move = Next(button, now);
        var row = Book.Row(move.SheetId);
        if (Global(row))
        {
            gcdDuration = (row.CooldownGroup == GlobalGroup ? row.RecastSeconds : 2.5f) * Book.TimingScale(row, now);
            gcdUntil = now + gcdDuration;
        }
        Windup = new(move, heading, now, point, target);
        readyAt = now + move.Recovery;
        return ActionResponse.Started;
    }

    internal ActionButton? TakeQueued(float now)
    {
        if (Queued is not { } next) return null;
        if (now > queuedUntil || Book!.Display(next, now) != queuedAction || !Book.Armed(queuedAction, now))
        { Queued = null; return null; }
        if (Windup != null || Recovery(now) > 0 || Cooldown(next, now) > 0) return null;
        Queued = null;
        return next;
    }
    internal void CancelAttack()
    {
        if (Windup is { } swing)
        {
            if (Global(Book!.Row(swing.Move.SheetId))) gcdUntil = 0;
            readyAt = 0;
        }
        Windup = null;
        Queued = null;
    }
    internal void BetweenBattles()
    {
        CancelAttack();
        evadeUntil = riposteUntil = 0;
        Book!.ResetRotation();
    }
    internal ActionResponse Dodge(float now, Vector3 from)
    {
        Advance(now);
        if (steps == 0) return ActionResponse.Spent;
        if (Evading(now)) return ActionResponse.Recovering;
        if (steps-- == MaxSteps) stepReady = now + StepRefill;
        CancelAttack();
        StepOrigin = from;
        evadeUntil = now + EvadeSeconds;
        readyAt = Math.Max(readyAt, now + .32f);
        return ActionResponse.Started;
    }
    internal ActionDefense Defend(float now, bool inside, bool leftDuringStep)
    {
        if (Book?.Rotation.Airborne == true && inside || Evading(now) && (inside || leftDuringStep)) return ActionDefense.Evaded;
        return inside ? ActionDefense.Hit : ActionDefense.Outside;
    }
    internal void RewardDefense(float now) => riposteUntil = now + RiposteSeconds;
    internal void Complete(ActionSwing swing, float now, bool connected)
    {
        if (Windup != swing) return;
        Windup = null;
        var move = swing.Move;
        if (connected && !Book!.Adventure) Book.Rules.OnRelease(move.Finisher);
        Spend(move.SheetId, swing.Start);
        if (move.Riposte && connected) riposteUntil = 0;
        Book!.Rotation.Complete(move, now, connected);
        if (move.SheetId == 39189) { Reset(39168); Reset(39185); }
        if (connected && move.SheetId is 29391 or 29392) Reduce(41464, 4, now);
        if (connected && move.SheetId is >= 39174 and <= 39182) Reduce(39190, 3, now);
    }
}
