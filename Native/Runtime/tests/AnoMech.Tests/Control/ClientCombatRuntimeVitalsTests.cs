using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using static AnoMech.Control.ClientCombatRuntime;

namespace AnoMech.Tests;

public sealed class ClientCombatRuntimeVitalsTests
{
    private static (FakeGame Fake, Game Game, SimPartyNpc Bot, OwnedWorldCombatTransport Transport) Ready(int spawnFrames = 0)
    {
        var fake = FakeGame.Install(); var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60, game.Tick);
        fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        var bot = (SimPartyNpc)game.World.Party.Get(0)!;
        return (fake, game, bot, new(game.World, Guid.NewGuid(), () => 1, () => true, () => game.Zone != null));
    }

    [Test]
    public void DelayedNativeObjectKeepsPendingThenReceivesDerivedMaximumOnce()
    {
        var (fake, game, bot, transport) = Ready(3); using var owner = game;
        Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
        var expected = preset!.MaxHealth;
        int writes = 0;
        bool Configure(uint maximum)
        {
            writes++;
            var actor = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
            actor.MaxHealth = actor.Health = maximum;
            return true;
        }
        NpcVitalsInitialization Step() => TryInitializeNpcVitals(bot, expected, transport.TryBind(bot, out _), Configure);
        Assert.That(Step(), Is.EqualTo(NpcVitalsInitialization.Pending));
        Assert.That(writes, Is.Zero);
        for (int i = 0; i < 4; i++) fake.Frame(1f / 60, game.Tick);
        fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!.MaxMana = 10000;
        Assert.That(Step(), Is.EqualTo(NpcVitalsInitialization.Complete));
        Assert.That(bot.MaxHealth, Is.EqualTo(expected));
        Assert.That(bot.Health, Is.EqualTo(expected));
        Assert.That(Step(), Is.EqualTo(NpcVitalsInitialization.Complete));
        Assert.That(writes, Is.EqualTo(1));
        game.Leave(); fake.Frame(1f / 60, game.Tick);
        Assert.That(Step(), Is.EqualTo(NpcVitalsInitialization.Pending));
        Assert.That(writes, Is.EqualTo(1));
    }

    [Test]
    public void DamageIsRetiredBeforeWaitingForManaAndCannotHealOnALaterTick()
    {
        var (fake, game, bot, transport) = Ready(); using var owner = game;
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
        native.MaxMana = 0;
        native.Health = native.MaxHealth - 100;
        int writes = 0;
        var pending = true;
        void Tick()
        {
            if (!pending) return;
            var state = TryInitializeNpcVitals(bot, 50000, transport.TryBind(bot, out _), _ => { writes++; return true; });
            pending = state == NpcVitalsInitialization.Pending;
        }
        Tick();
        Assert.That(pending, Is.False);
        Assert.That(native.Health, Is.EqualTo(native.MaxHealth - 100));
        native.Health = native.MaxHealth;
        native.MaxMana = 10000;
        Tick();
        Assert.That(writes, Is.Zero);
    }

    [TestCase(0u, 0u, (int)NpcVitalsInitialization.Pending)]
    [TestCase(0u, 100000u, (int)NpcVitalsInitialization.SkippedDead)]
    [TestCase(99999u, 100000u, (int)NpcVitalsInitialization.SkippedAfterDamage)]
    public void ZeroOrDamagedVitalsNeverCauseAFullHeal(uint health, uint maximum, int expected)
    {
        var (fake, game, bot, transport) = Ready(); using var owner = game;
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
        native.Health = health; native.MaxHealth = maximum; native.MaxMana = 10000;
        Assert.That(TryInitializeNpcVitals(bot, 50000, transport.TryBind(bot, out _), _ => throw new Exception("Must not initialize")), Is.EqualTo((NpcVitalsInitialization)expected));
        Assert.That(native.Health, Is.EqualTo(health));
        Assert.That(native.MaxHealth, Is.EqualTo(maximum));
    }

    [Test]
    public void FailedApplicationRetriesWhileUntouchedAndStopsAfterDamage()
    {
        var (fake, game, bot, transport) = Ready(); using var owner = game;
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!; native.MaxMana = 10000;
        int writes = 0;
        bool Configure(uint _) { writes++; return false; }
        Assert.That(TryInitializeNpcVitals(bot, 50000, transport.TryBind(bot, out _), Configure), Is.EqualTo(NpcVitalsInitialization.Pending));
        native.Health--;
        Assert.That(TryInitializeNpcVitals(bot, 50000, transport.TryBind(bot, out _), Configure), Is.EqualTo(NpcVitalsInitialization.SkippedAfterDamage));
        Assert.That(writes, Is.EqualTo(1));
    }
}
