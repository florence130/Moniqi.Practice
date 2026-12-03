using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrNpcCombatTests
{
    private sealed class RepresentativeRoster : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var seats = new LocalPartyProvider().Roster(playerJob).ToArray();
            seats[7] = new BotSlot(PartyPresets.Standard[7] with { ClassJob = 27, Name = "Summoner" });
            return seats;
        }
    }
    private sealed class RecordingResolver : IDsrNpcCombatResolver
    {
        public uint ActionOverride;
        public float CastSeconds;
        public uint ManaCost;
        public int Resolved;
        public int Cancelled;
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancelled++;
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = new(CastSeconds, 2.5f, ManaCost, 30, ActionOverride); return true; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        {
            Resolved++;
            var action = ActionOverride != 0 ? ActionOverride : preset.Action.ActionId;
            source.Casting.NativeActionEffect(action, .6f, (ushort)action, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId, targets: [new(target.GameObjectId,
                    [ActionEffectEntry.Damage(100, 1), ActionEffectEntry.ActionMarker(action)])]);
            target.ApplyDamage(100, preset.Action.ActionId);
            return true;
        }
    }
    private sealed class ActionListener(SimCharacter source) : IWorldEventListener
    {
        public readonly List<uint> Actions = new();
        public void OnActionResolved(ActionResolved resolved) { if (ReferenceEquals(resolved.Caster, source)) Actions.Add(resolved.Action.ActionId); }
    }

    [TestCase(false, 0f, false)] [TestCase(true, 0f, false)]
    [TestCase(true, 1.5f, false)] [TestCase(true, 1.5f, true)]
    public void NpcCastHonoursAiEnableCooldownAndMovement(bool aiEnabled, float castSeconds, bool move)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); Frame();
        var scenario = new DsrScenario(DsrStart.P1Knights);
        game.StartScenario(new(scenario, new RepresentativeRoster(), null, 0, 7), _ => { }); Frame();
        for (var slot = 0; slot < 8; slot++) if (game.World.Party.Get(slot) is SimPartyNpc npc) npc.AiEnabled = false;
        var source = (SimPartyNpc)game.World.Party.Get(castSeconds > 0 ? 7 : 0)!; source.AiEnabled = aiEnabled;
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.Mana = 10000;
        fake.BattleCharas.ActorAt(source.Proxy.Slot)!.MaxMana = 10000;
        var actors = scenario.Encounter.Actors.ToDictionary(a => a.Key,
            a => game.World.Children.OfType<SimEnemy>().Single(native => native.BNpcBaseId == a.OID));
        var resolver = new RecordingResolver { CastSeconds = castSeconds, ManaCost = 100, ActionOverride = castSeconds == 0 ? 9u : 0 }; var combat = new DsrNpcCombat(resolver);
        var listener = new ActionListener(source); game.World.SimEvents.Listener = listener;
        var manaBefore = source.Proxy!.Mana;
        Assert.That(source.TrySpendMana(uint.MaxValue), Is.False);
        Assert.That(source.RestoreMana(uint.MaxValue), Is.Zero);
        Assert.That(source.Proxy.Mana, Is.EqualTo(manaBefore));
        var hpBefore = actors.Values.Sum(actor => (long)actor.Health);
        combat.Update(scenario.Encounter, game.World, actors); combat.Update(scenario.Encounter, game.World, actors);
        Assert.That(actors.Values.Sum(actor => (long)actor.Health), Is.EqualTo(hpBefore));
        if (move) source.MoveTo(source.Position + new System.Numerics.Vector3(5, 0, 0));
        for (var frame = 0; frame < (castSeconds + .4f) * 60; frame++) { Frame(); combat.Update(scenario.Encounter, game.World, actors); }
        var expected = aiEnabled && !move ? 1 : 0;
        Assert.That(resolver.Resolved, Is.EqualTo(expected));
        Assert.That(source.Proxy.Mana, Is.EqualTo(manaBefore - expected * 100));
        Assert.That(actors.Values.Sum(actor => (long)actor.Health), Is.EqualTo(hpBefore - expected * 100));
        source.StopMoving();
        for (var frame = 0; frame < 151; frame++) Frame();
        combat.Update(scenario.Encounter, game.World, actors);
        for (var frame = 0; frame < (castSeconds + .4f) * 60; frame++) Frame();
        Assert.That(resolver.Resolved, Is.EqualTo(expected + (aiEnabled ? 1 : 0)));
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] is "9" or "3579"), Is.EqualTo(resolver.Resolved));
        Assert.That(listener.Actions, Is.All.EqualTo(castSeconds == 0 ? 9u : 3579u));
        var missingMana = source.Proxy.MaxMana - source.Proxy.Mana;
        Assert.That(source.RestoreMana(uint.MaxValue), Is.EqualTo(missingMana));
        Assert.That(source.Proxy.Mana, Is.EqualTo(source.Proxy.MaxMana));
        game.Leave(); Frame();
        Assert.That(source.TrySpendMana(1), Is.False);
        Assert.That(source.RestoreMana(100), Is.Zero);
    }

    [TestCase("untargetable")]
    [TestCase("range")]
    [TestCase("different-cast")]
    public void RejectedReleaseEndsOnlyItsOwnedNativeCastAndAllowsLaterActions(string rejection)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { }); Frame();
        var scenario = new DsrScenario(DsrStart.P1Knights);
        game.StartScenario(new(scenario, new RepresentativeRoster(), null, 0, 7), _ => { }); Frame();
        for (var slot = 0; slot < 8; slot++) if (game.World.Party.Get(slot) is SimPartyNpc npc) npc.AiEnabled = false;
        var source = (SimPartyNpc)game.World.Party.Get(7)!; source.AiEnabled = true;
        var native = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        native.Mana = native.MaxMana = 10000; native.HoldCastUntilResponse = true;
        var actors = scenario.Encounter.Actors.ToDictionary(a => a.Key,
            a => game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == a.OID));
        var targetKey = DsrNpcCombat.SelectTarget(scenario.Encounter, 7)!;
        var target = actors[targetKey];
        var ruleTarget = scenario.Encounter.Actors.Single(a => a.Key == targetKey);
        var resolver = new RecordingResolver { CastSeconds = 1.5f, ManaCost = 100 };
        var combat = new DsrNpcCombat(resolver);
        combat.Update(scenario.Encounter, game.World, actors);
        Assert.That(native.IsCasting, Is.True);
        Assert.That(native.CastActionId, Is.EqualTo(3579));
        var mana = native.Mana; var health = target.Health;
        var targetPosition = ruleTarget.Position;
        if (rejection == "range")
        {
            ruleTarget.Position = new(100, 100);
            target.SetPosition(new System.Numerics.Vector3(100, 0, 100));
        }
        else ruleTarget.Targetable = false;
        if (rejection == "different-cast")
            source.Casting.NativeCast(135, ActionType.Action, 0, 10, false);
        // The pending release itself must handle rejection even without a planner update.
        for (var i = 0; i < 115; i++) Frame();
        Assert.Multiple(() =>
        {
            Assert.That(resolver.Cancelled, Is.EqualTo(1));
            Assert.That(resolver.Resolved, Is.Zero);
            Assert.That(native.Mana, Is.EqualTo(mana));
            Assert.That(target.Health, Is.EqualTo(health));
            Assert.That(native.IsCasting, Is.EqualTo(rejection == "different-cast"));
            Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId), Is.False);
        });
        if (rejection == "different-cast") return;
        ruleTarget.Targetable = true; ruleTarget.Position = targetPosition;
        target.SetPosition(new System.Numerics.Vector3(targetPosition.X, 0, targetPosition.Y));
        for (var i = 0; i < 75; i++) Frame();
        combat.Update(scenario.Encounter, game.World, actors);
        Assert.That(native.IsCasting, Is.True, "The next valid action must start after the rejected cast.");
        for (var i = 0; i < 115; i++) Frame();
        Assert.That(resolver.Resolved, Is.EqualTo(1));
        Assert.That(native.IsCasting, Is.False);
    }

    [Test]
    public void KnightsBalanceByRemainingHealthWithoutAttackingTheUntargetableObserver()
    {
        var e = new Rules.DsrEncounter(7);
        Assert.That(DsrNpcCombat.SelectTarget(e, 0), Is.Not.EqualTo(DsrNpcCombat.SelectTarget(e, 1)));
        e.Actors.Single(a => a.Key == "SerAdelphel").HP = 30;
        Assert.That(Enumerable.Range(0, 8).Select(slot => DsrNpcCombat.SelectTarget(e, slot)), Is.All.EqualTo("SerGrinnaux"));
    }

    [Test]
    public void MeteorAddsTakePriorityAndRescueAttacksCharibertBeforeTheSpearAppears()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P5Thordan);
        e.Actors.Add(new Rules.Actor { Key = "Meteor0", OID = 0x3660, Targetable = true });
        Assert.That(DsrNpcCombat.SelectTarget(e, 0), Is.EqualTo("Meteor0"));
        e.SelectPhase(Rules.Phase.P4Rescue);
        Assert.That(DsrNpcCombat.SelectTarget(e, 0), Is.Null);
        e.Actors.Single(a => a.Key == "SerCharibert").Targetable = true;
        e.Actors.Single(a => a.Key == "Haurchefant").Targetable = true;
        Assert.That(DsrNpcCombat.SelectTarget(e, 0), Is.EqualTo("SerCharibert"));
        e.Actors.Single(a => a.Key == "Spear").Targetable = true;
        e.Actors.Single(a => a.Key == "Haurchefant").Targetable = true;
        Assert.That(DsrNpcCombat.SelectTarget(e, 0), Is.EqualTo("Spear"));
    }
}
