using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatWeaponHitRecoveryPolicyTests
{
    [Test] public void NewWarRecoveryIsExplicitAndNascentDoesNotBecomeAnAutomaticOpeningLink()
    {
        using var f = new Fixture(21, "WAR"); var actions = f.Model.Actions();
        var bloodwhetting = actions.Single(a => a.ActionId == 25751);
        var nascent = actions.Single(a => a.ActionId == 16464);
        foreach (var action in new[] { bloodwhetting, nascent })
        {
            Assert.That(action.Ready, Is.True, action.Availability.GetRawText());
            Assert.That(action.HitRecovery, Is.True);
            Assert.That(action.ExplicitHitRecovery, Is.True);
        }
        f.Injure();
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(f.Actor, [bloodwhetting], f.Data.Action, _ => false), Is.Null);
        Assert.That(nascent.FriendlyLink, Is.True);
        Assert.That(nascent.ExplicitFriendlyLink, Is.True);
        Assert.That(ClientCombatRuntime.SelectAutomaticFriendlyLinkAction([nascent]), Is.Null);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions, f.Data.Action, "WAR", 25751, 90), Is.SameAs(bloodwhetting));
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions, f.Data.Action, "WAR", 16464, 90, false), Is.SameAs(nascent));
    }

    [Test] public void ExistingMeleeBloodbathKeepsItsPriorEligibility()
    {
        using var f = new Fixture(20, "MNK"); var action = f.Model.Actions().Single(a => a.ActionId == 7542);
        Assert.That(action.Ready, Is.True, action.Availability.GetRawText());
        Assert.That(action.HitRecovery, Is.True);
        Assert.That(action.ExplicitHitRecovery, Is.False);
        f.Injure();
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(f.Actor, [action], f.Data.Action, _ => false), Is.SameAs(action));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly FakeGame fake = FakeGame.Install();
        private readonly Game game = new();
        private readonly EmbeddedJobEngine engine = new();
        internal readonly CombatJobNativeData Data = CombatJobNativeData.LoadEmbedded();
        internal readonly SimPartyNpc Actor;
        internal readonly CombatJobModelBridge Model;
        internal Fixture(uint job, string key)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
            game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
            game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
            Actor = (SimPartyNpc)game.World.Party.Get(0)!; fake.BattleCharas.ActorAt(Actor.Proxy!.Slot)!.ClassJob = (byte)job;
            var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
            Assert.That(transport.TryBind(Actor, out var source), Is.True); NpcCombatPresets.TryGet(job, out var preset);
            Model = new(engine.Dispatch, transport, Data.Action, _ => { }, "explicit-weapon-hit-" + key, key,
                source!, preset!.Profile, preset.Action.Formula, nativeData: Data);
            Assert.That(transport.TryBind(game.World.Party.Get(1)!, out var friend), Is.True);
            Model.SetFriendlyParty([source!, friend!]);
        }
        internal void Injure() => fake.BattleCharas.ActorAt(Actor.Proxy!.Slot)!.Health = Actor.MaxHealth * 6 / 10;
        public void Dispose() { Model.Dispose(); engine.Dispose(); game.Dispose(); }
    }
}
