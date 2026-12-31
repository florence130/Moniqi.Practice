using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

internal sealed class ManualJobPractice : IDisposable
{
    internal readonly FakeGame Fake = FakeGame.Install();
    internal readonly Game Game = new();
    internal readonly ClientCombatRuntime Runtime;
    internal readonly CombatJobModelBridge Model;
    internal SimPlayer Player => Game.Player!;
    internal readonly SimEnemy Dummy;
    private readonly Action<double>? advance;
    internal readonly List<(ushort Sequence, uint Action)> Issued = [];
    private readonly OwnedWorldCombatTransport? syncTransport;
    internal CombatActorToken SyncedEnemy()
    {
        Assert.That(syncTransport!.TryBind(Dummy, out var token), Is.True);
        return token!;
    }
    private ushort sequence;

    internal ManualJobPractice(int level, uint job, bool solo = true)
    {
        var native = Fake.BattleCharas.Player;
        native.ClassJob = checked((byte)job);
        native.Level = (byte)level;
        native.Health = native.MaxHealth = 150000;
        native.Mana = native.MaxMana = 10000;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), Game);
        Runtime = new(Game);
        Game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Wait(.1);
        var party = new LocalPartyProvider { Solo = solo };
        if (level == 90) Game.StartScenario(new(new TrainingScenario(1, 90) { UsesSelectedProfile = true }, party, null, 0, 7));
        else Game.StartScenario(new(new Training100Scenario(1, false), party, null, 0, 7));
        Wait(.5);
        Dummy = Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive);
        Player.SetPosition(Dummy.Position);
        Wait(.05);
        Model = level == 90 ? CombatAllJobsManualInputTests.BindPreset(Runtime, Player, job, out advance, out syncTransport) :
            Game.PartyCombat!.Model(Player)!;
    }

    internal void Wait(double duration)
    {
        while (duration > .00001)
        {
            var delta = Math.Min(.05, duration);
            Fake.Frame((float)delta, Game.Tick);
            advance?.Invoke(Game.Events.Elapsed);
            duration -= delta;
        }
    }

    internal EnemyDamageConfirmation Hit(SimCharacter recipient, uint amount, uint global = 790)
    {
        const uint attack = 40001;
        var before = recipient.Health;
        recipient.ApplyDamage(amount, attack, source: Dummy);
        var hit = new EnemyDamageConfirmation(Guid.NewGuid(), attack, global, 0, Game.World.DamageContext,
            Game.Events.Elapsed, new(Dummy, Dummy.EntityId, Dummy.GameObjectId.Id), Dummy.Proxy!, Dummy.LifeRevision,
            new(recipient, recipient.EntityId, recipient.GameObjectId.Id), recipient.Proxy!, recipient.LifeRevision,
            before, recipient.Health, recipient.MaxHealth, amount, recipient.PracticeProtected, DamageKind.Physical);
        Assert.That(hit.IsCurrent(Game.World), Is.True);
        Deliver(hit);
        return hit;
    }

    internal void Deliver(EnemyDamageConfirmation hit)
    {
        if (syncTransport == null)
        {
            Game.World.ConfirmEnemyDamage([hit]);
            return;
        }
        // The synced dummy has no encounter handler. Its input is a confirmed transport hit.
        Assert.That(syncTransport.TryBind(hit.Source.Actor, out var enemy), Is.True);
        Assert.That(syncTransport.TryBind(hit.Target.Actor, out var target), Is.True);
        syncTransport.ConfirmIncomingDamage(hit.ExecutionId, enemy!, target!, hit.ActionId, hit.GlobalSequence,
            hit.TargetIndex, hit.HealthBefore, hit.HealthAfter, hit.NominalHealthDamage, 0, hit.Protected);
        // FakeGame ticks the world. The live plugin also drains model feedback before advancing input.
        typeof(ClientCombatRuntime).GetMethod("TickIncomingFeedback",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(Runtime, null);
    }

    internal void Use(uint button, uint expected, bool self, double wait, bool checkEffect = true)
    {
        Press(button, self ? Player : Dummy, wait, replacement: expected);
        if (checkEffect) Effect(sequence, expected);
    }

    internal CombatResolutionResult[] Press(uint button, SimCharacter target, double wait = 2, bool ground = false,
        uint? replacement = null)
    {
        var action = replacement ?? button;
        var label = $"Input #{++sequence} {button} -> {action}";
        var skill = Model.SelectManualAction(button, allowQueue: false)
            ?? throw new AssertionException($"{label} unavailable: {Model.Failure}");
        Assert.That(skill.ActionId, Is.EqualTo(action), label);
        var cast = skill.CastSeconds;
        var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, button, target.GameObjectId.Id, cast, sequence);
        if (ground)
        {
            var point = Player.Proxy!.Position;
            Fake.PlayerInput.AcceptedGroundAction = (sequence, action, point);
            input = input with { TargetId = CombatDsrLeyLinesRules.GroundTarget, GroundPosition = point };
        }
        var previous = Runtime.Results.LastOrDefault();
        Assert.That(Runtime.OwnsAction(input), Is.True, label);
        if (advance != null) Assert.That(Runtime.BeginPlayerModelInput(input, false, () => { }), Is.True, label);
        else Runtime.ObserveAccepted(input);
        Wait(cast);
        var release = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
        var response = advance != null ? Runtime.CompletePlayerModelInput(release, () => { }) : Runtime.Prepare(release)?.Commit();
        Assert.That(response, Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{label} {Model.Failure}");
        Issued.Add((sequence, action));
        Wait(wait);
        Assert.That(Model.Faulted, Is.False, $"{label} {Model.Failure}");
        // Eight-player regen can fill the rolling 64-result window during one command.
        var rows = Runtime.Results.ToArray();
        return rows.Skip(Array.FindLastIndex(rows, r => ReferenceEquals(r, previous)) + 1).ToArray();
    }

    internal void Effect(ushort request, uint expected) =>
        Assert.That(Fake.BattleCharas.ActionEffects.Count(e => e.Source == Player.EntityId &&
            e.Effect.SourceSequence == request && e.Effect.ActionId == expected), Is.EqualTo(1), $"Release {request} of {expected}");

    internal void Status(ushort id, int? expected)
    {
        var status = Player.FindStatus(id, Player.GameObjectId);
        if (expected == null) Assert.That(status, Is.Null, $"Status {id}");
        else Assert.That(status?.Stacks, Is.EqualTo(expected), $"Status {id} at {Game.Events.Elapsed:F2}");
        var slots = Fake.BattleCharas.Player.Statuses.Values.Where(s => s.StatusId == id &&
            s.SourceEntityId == Player.EntityId).Select(s => (int)s.Param).ToArray();
        Assert.That(slots, Is.EqualTo(expected is { } value ? new[] { value } : Array.Empty<int>()),
            $"Native status {id} at {Game.Events.Elapsed:F2}");
    }

    public void Dispose()
    {
        Runtime.Dispose();
        Game.Dispose();
    }
}
