using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class FruScholarEmergencyTacticsTests
{
    private sealed class Party : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = FruRecordedParty.Create().Roster(playerJob).ToArray();
            if (playerJob != 28) slots[(int)PartyRole.ShieldHealer] = new PuppetSlot(FruRecordedParty.RecordedMember(28));
            return slots;
        }
    }

    private sealed class Arena : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Manual Emergency Tactics";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase => EdenPhase.Training;
        public SimEnemy Boss = null!;
        public IReadOnlyList<SimEnemy> DamageTargets => [Boss];
        public void Run(SimWorld world, int? selectedAi) => Boss = world.SpawnEnemy(new((uint)EdenActor.Fatebreaker,
            NameId: 9707, Level: 100, Targetable: true, MaxHealth: FruEncounterRules.Maximum(EdenActor.Fatebreaker)))!;
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId,
            DamageEventContext acceptedContext) => target == Boss && acceptedContext == world.DamageContext;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ManualInputRequiresOwnedSeraphismAndAnswersWithOriginalButton(bool remote)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)(remote ? 35 : 28);
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        void Advance(int frames) { for (var i = 0; i < frames; i++) fake.Frame(.05f, game.Tick); }
        Advance(2);
        var arena = new Arena();
        game.StartScenario(new(arena, new Party(), null, 0, 1079), error => Assert.That(error, Is.Null));
        Advance(10);
        var driver = FruPartyCombat.Of(game)!;
        var releases = new List<PlayerAction>();
        driver.PlayerReleased = releases.Add;
        var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
        Assert.That(scholar is SimNetworkPuppet, Is.EqualTo(remote));
        arena.Boss.SetPosition(scholar.Position);
        var model = driver.Model(scholar)!;
        Assert.That(model.SeraphismEnabled100, Is.True);
        ushort sequence = 0;
        var peer = Guid.NewGuid();
        bool Submit(uint action, SimCharacter target, float cast = 0, bool queued = false)
        {
            ++sequence;
            var step = cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved;
            if (remote)
            {
                var message = new ActedMessage(peer, step, ActionType.Action, action, target.EntityId, cast, Input: sequence);
                if (!driver.ActPeer(scholar, message, target)) return false;
                if (cast > 0)
                {
                    Advance((int)Math.Ceiling(cast * 20) + 2);
                    message = message with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
                    Assert.That(driver.ActPeer(scholar, message, target), Is.True, model.Failure);
                }
                Assert.That(driver.ActPeer(scholar, message, target), Is.False, "Duplicate peer input");
                return true;
            }
            var input = new PlayerAction(step, ActionType.Action, action, target.GameObjectId.Id, cast, sequence);
            Assert.That(driver.OwnsPlayerAction(input), Is.True, $"Ownership {action}");
            driver.AcceptPlayer(input);
            if (cast > 0) Advance((int)Math.Ceiling(cast * 20) + 2);
            var resolved = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            if (action == 37037)
                Assert.That(driver.ReleasePlayer(resolved with { ActionId = 3586 }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            var result = driver.ReleasePlayer(resolved);
            Assert.That(driver.HasQueuedPlayerInput, Is.EqualTo(queued), $"Queue ownership for {action} at {sequence}");
            // A queued receipt is owned until unlock. A replay must neither reschedule it nor emit a second effect.
            var duplicate = queued ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain;
            Assert.That(driver.ReleasePlayer(resolved), Is.EqualTo(duplicate));
            return result == PlayerActionResponseDisposition.Owned;
        }
        void Tactics(uint action, bool accepted, SimCharacter? target = null)
        {
            var offset = fake.BattleCharas.ActionEffects.Count;
            Assert.That(Submit(action, target ?? scholar), Is.EqualTo(accepted), $"Action {action}, input {sequence}, {model.Failure}");
            var replies = fake.BattleCharas.ActionEffects.Skip(offset).Where(e => e.Source == scholar.EntityId &&
                e.Effect.ActionId is 3586 or 37037).Select(e => e.Effect).ToArray();
            Assert.That(replies, Has.Length.EqualTo(accepted ? 1 : 0));
            if (!accepted) return;
            var reply = replies.Single();
            Assert.That(reply.ActionId, Is.EqualTo(action));
            Assert.That(reply.SpellId, Is.EqualTo(action));
            Assert.That(reply.SourceSequence, Is.EqualTo(remote ? 0 : sequence));
            if (!remote)
                Assert.That(releases.Single(r => r.SourceSequence == sequence).ActionId, Is.EqualTo(action),
                    "The room must see the same button as the local client.");
            Assert.That(reply.Targets!.Single().Id.Id, Is.EqualTo(scholar.GameObjectId.Id));
            Assert.That(reply.Targets!.Single().Effects!.Single(), Is.EqualTo(ActionEffectEntry.ActionMarker(action)));
            Assert.That(model.Resource("EMERGENCY_TACTICS"), Is.EqualTo(1));
        }

        Tactics(37037, false);
        Assert.That(Submit(17215, scholar, model.ActionByKey("SUMMON_EOS")!.CastSeconds), Is.True);
        Advance(70);
        Assert.That(Submit(25865, arena.Boss, model.ActionByKey("BROIL_IV")!.CastSeconds), Is.True);
        Advance(60);
        Tactics(3586, true);
        Advance(25);
        Assert.That(Submit(37014, scholar), Is.True, model.Failure);
        Advance(25);
        Assert.That(scholar.FindStatus(3884, scholar.GameObjectId), Is.Not.Null);
        Tactics(3586, false);
        Tactics(37037, false, game.World.Party.Get(PartyRole.MainTank));
        Tactics(37037, true);
        Advance(7);
        Tactics(37037, false); // Outside the half-second input queue.
        Advance(9);
        if (remote)
        {
            // ActPeer alone has no room queue. The driver may only spend a ready action.
            Tactics(37037, false);
            Advance(9);
            Tactics(37037, true);
        }
        else
        {
            var before = fake.BattleCharas.ActionEffects.Count;
            Assert.That(Submit(37037, scholar, queued: true), Is.True, "An issued input inside the queue must retain its response");
            Assert.That(fake.BattleCharas.ActionEffects.Skip(before).Any(e => e.Effect.ActionId == 37037), Is.False);
            Advance(9);
            Assert.That(driver.HasQueuedPlayerInput, Is.False);
            var queued = fake.BattleCharas.ActionEffects.Skip(before).Single(e => e.Source == scholar.EntityId && e.Effect.ActionId == 37037);
            Assert.That(queued.Effect.SourceSequence, Is.EqualTo(sequence));
            Assert.That(model.Resource("EMERGENCY_TACTICS"), Is.EqualTo(1));
        }
        Advance(25);
        Assert.That(scholar.FindStatus(3884, scholar.GameObjectId), Is.Not.Null);
        scholar.RemoveStatus(3884, scholar.GameObjectId);
        Assert.That(scholar.FindStatus(3884, scholar.GameObjectId), Is.Null);
        Assert.That(model.Resource("SERAPHISM"), Is.Positive);
        Tactics(37037, false);
        Advance(420);
        Tactics(37037, false);
        Tactics(3586, true);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
}
