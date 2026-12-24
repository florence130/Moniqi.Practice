using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void DragonsongFairyHealsFromItsOwnClockOnlyWhileTheOriginalModelIsCurrent(bool player, bool retire)
    {
        Start(player ? "WAR" : "SCH", sourceRole: player ? PartyRole.MainTank : PartyRole.ShieldHealer,
            numericalBarriers: true, playerJob: player ? (byte)28 : (byte)22);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        var scholar = player ? (SimCharacter)game.Player! : source;
        Assert.That(owned.TryBind(scholar, out var owner), Is.True);
        NpcCombatPresets.TryGet(28, out var preset);
        CombatJobModelBridge model;
        if (player)
        {
            model = runtime.CreatePlayerModel(owner!, CombatJobCatalog.Find(28)!, preset!, preset!.Profile, null, null, true);
            model.SetFriendlyParty(game.World.Party.AllMembers().Select(m => { owned.TryBind(m, out var t); return t!; }).ToArray());
            typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, model);
            typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.SetValue(runtime, scholar);
            typeof(ClientCombatRuntime).GetField("playerModelJob", Private)!.SetValue(runtime, 28u);
        }
        else
        {
            Models().Remove(source);
            bridge.Dispose();
            bridge = model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!
                .Invoke(runtime, [source, preset])!;
        }
        var tick = typeof(ClientCombatRuntime).GetMethod("TickEncounterFairies", Private)!;
        void Advance(int frames)
        {
            for (int i = 0; i < frames; ++i)
            {
                fake.Frame(.05f, game.Tick);
                model.Advance(.05);
                tick.Invoke(runtime, [game.World.Events.Elapsed]);
            }
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        var target = fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!;
        target.Health = target.MaxHealth / 3;
        var before = target.Health;
        Advance(8);
        Assert.That(model.Summons, Is.Empty, "Passive healing must never auto-summon for a manual seat.");
        Assert.That(recipient.Health, Is.EqualTo(before));
        recipient.SetPosition(new Vector3(35, 0, 0));
        Assert.That(model.Press("SUMMON_EOS", "eos", [owner!], true, true,
            nativeSequence: player ? (ushort)1 : (ushort)0), Is.True, model.Failure);
        Assert.That(model.CompleteInput("eos"), Is.True, model.Failure);
        Advance(75);
        var pet = model.Summons.Single();
        Assert.That(pet.State, Is.EqualTo("ready"), pet.Reason);
        int Embraces() => fake.BattleCharas.ActionEffects.Count(e =>
            e.Source == pet.Pawn!.EntityId && e.Effect.ActionId == OwnedWorldCombatTransport.EmbraceActionId);
        Assert.That(Embraces(), Is.Zero, "The wounded seat is out of fairy range.");
        if (!retire)
            Assert.That(boss.ApplyDamage(4200, 25865, source: scholar), Is.EqualTo(4200));
        recipient.SetPosition(Vector3.Zero);
        Advance(5);
        Assert.That(Embraces(), Is.EqualTo(1));
        Assert.That(recipient.Health, Is.EqualTo(before), "Release cannot apply the delayed heal early.");
        if (retire)
        {
            typeof(ClientCombatRuntime).GetMethod("ClearPlayerModel", Private)!.Invoke(runtime, null);
            for (int i = 0; i < 20; ++i) fake.Frame(.05f, game.Tick);
            Assert.That(recipient.Health, Is.EqualTo(before));
            Assert.That(runtime.Results.Any(r => r.ActionId == 802), Is.False);
            return;
        }
        Advance(14);
        var first = runtime.Results.Single(r => r.ActionId == 802);
        Assert.That(first.State, Is.EqualTo("applied"), first.Reason);
        Assert.That(first.SourceEntityId, Is.EqualTo(scholar.EntityId));
        Assert.That(first.NativeEmitterEntityId, Is.EqualTo(pet.Pawn!.EntityId));
        Assert.That(first.TargetEntityId, Is.EqualTo(recipient.EntityId));
        Assert.That(first.AppliedDelta, Is.Positive);
        Assert.That(first.HealthBefore, Is.EqualTo(before));
        Assert.That(recipient.Health, Is.EqualTo(before + first.AppliedDelta));
        Assert.That(first.HealthAfter, Is.EqualTo(recipient.Health));
        Advance(35);
        Assert.That(Embraces(), Is.EqualTo(1));
        Advance(27);
        Assert.That(Embraces(), Is.EqualTo(2));
        var heals = runtime.Results.Where(r => r.ActionId == 802).ToArray();
        Assert.That(heals, Has.Length.EqualTo(2));
        Assert.That(recipient.Health - before, Is.EqualTo(heals.Sum(h => (long)h.AppliedDelta)));
        Assert.That(boss.ApplyDamage(4800, 25865, source: scholar), Is.EqualTo(4800));
        var feed = game.World.SimEvents.Meter.Act.Read(null, 0)!;
        var recorded = feed.hits.Where(h => h.action == 802).ToArray();
        Assert.That(recorded.Select(h => h.amount), Is.EqualTo(heals.Select(h => h.AppliedDelta)));
        Assert.That(recorded.All(h => h.seat == (int)((ISimPartyMember)scholar).Role &&
            h.target == (int)PartyRole.OffTank), Is.True);
        Assert.That(feed.damage, Is.EqualTo(game.World.SimEvents.Meter.Capture(game.World.Events.Elapsed).rows.Sum(r => r.damage)));
        Assert.That(feed.healed, Is.EqualTo(recipient.Health - before));
        if (player)
            TestContext.Out.WriteLine("ACT practice fixture " + System.Text.Json.JsonSerializer.Serialize(feed,
                new System.Text.Json.JsonSerializerOptions { IncludeFields = true }));
        TestContext.Out.WriteLine($"i605 {(player ? "player" : "NPC")} Embrace: {before} -> {first.HealthAfter} -> {recipient.Health} HP");
    }
}
