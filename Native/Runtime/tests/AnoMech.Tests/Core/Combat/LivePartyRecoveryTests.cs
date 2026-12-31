using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Umad;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class LivePartyRecoveryTests
{
    private sealed class Arena : IScenario, ILiveCombatEncounter100
    {
        public string Name => "Live party recovery";
        public IPhase Phase => UmadZone.P1;
        public bool CanComplete => false;
        public bool FreezeOnPartyDeath => false;
        public bool PartyEngaged => true;
        public bool NeedsFullHealth { get; set; }
        public (bool Ordered, SimCharacter? Target) RecoveryOrder { get; set; }
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public IReadOnlyList<SimEnemy> DamageTargets => [];
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId,
            DamageEventContext acceptedContext) => false;
        public void Run(SimWorld world, int? ai) { }
    }

    [TestCase(20, 2, true, "ordinary")]
    [TestCase(80, 2, false, "ordinary")]
    [TestCase(20, 60, false, "ordinary")]
    [TestCase(80, 2, false, "waiting")]
    [TestCase(20, 2, true, "waiting")]
    [TestCase(80, 2, true, "assigned")]
    [TestCase(80, 2, true, "full")]
    [TestCase(80, 2, false, "ordinary", true)]
    [TestCase(80, 2, false, "waiting", true)]
    [TestCase(20, 2, true, "ordinary", true)]
    [TestCase(20, 60, false, "ordinary", true)]
    public void OnlyAnAvailableEmergencyHealPrecedesTheRaise(int percent, int distance, bool healFirst, string window,
        bool local = false)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { AiHealingPriority = 3 });
        game.ZoneIn(UmadZone.P1.Zone, SessionMode.Local);
        var arena = new Arena();
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        var party = game.World.Party;
        foreach (var bot in party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        for (var i = 0; i < 10; i++) fake.Frame(.04f, game.Tick);
        var healer = (SimPartyNpc)party.Get(PartyRole.RegenHealer)!;
        var patient = party.Get(PartyRole.MeleeDpsB)!;
        SimCharacter fallen = local ? game.Player! : (SimPartyNpc)party.Get(PartyRole.MeleeDpsA)!;
        Assert.That(fallen, Is.Not.SameAs(patient));
        healer.SetPosition(Vector3.Zero);
        fallen.SetPosition(Vector3.UnitZ);
        patient.SetPosition(Vector3.UnitX * distance);
        fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = patient.MaxHealth * (uint)percent / 100;
        arena.NeedsFullHealth = window == "full";
        arena.RecoveryOrder = window switch
        {
            "waiting" => (true, null),
            "assigned" => (true, patient),
            _ => default
        };
        Assert.That(game.Kill((ISimPartyMember)fallen, "priority 3"), Is.True);
        var start = fake.BattleCharas.ActionEffects.Count;
        healer.AiEnabled = true;
        for (var i = 0; i < 125; i++) fake.Frame(.04f, game.Tick);
        var actions = fake.BattleCharas.ActionEffects.Skip(start).Where(e => e.Source == healer.EntityId).ToArray();
        var index = Array.FindIndex(actions, e => e.Effect.ActionId is 7561 or 125 or 140 ||
            PartyRecovery.Direct(healer.ClassJob).Contains(e.Effect.ActionId));
        Assert.That(index, Is.GreaterThanOrEqualTo(0), string.Join(",", actions.Select(e => e.Effect.ActionId)));
        var first = actions[index];
        Assert.That(first.Effect.ActionId is 7561 or 125, Is.EqualTo(!healFirst));
        if (healFirst)
            Assert.That(first.Effect.Targets?.Any(t => t.Id.Id == patient.GameObjectId.Id), Is.True);
        if (local)
        {
            if (!healFirst)
                Assert.That(actions.Count(e => e.Effect.ActionId == 125 &&
                    e.Effect.Targets?.Any(t => t.Id.Id == fallen.GameObjectId.Id) == true), Is.EqualTo(1));
            for (var i = 0; i < 125 && !fallen.ResurrectionPending; ++i) fake.Frame(.04f, game.Tick);
            Assert.That(fallen.Dead && fallen.ResurrectionPending, Is.True,
                $"dead={fallen.Dead} mana={fallen.Proxy!.Mana}/{fallen.Proxy.MaxMana}\n" +
                string.Join("\n", log.Lines.Where(l => l.Contains("Resurrection") || l.Contains("WARN") ||
                    l.Contains("raise", StringComparison.OrdinalIgnoreCase)).TakeLast(12)));
            var death = fallen.LifeRevision;
            Assert.That(fallen.DecideResurrection(true), Is.True);
            for (var i = 0; i < 125 && fallen.Dead; ++i) fake.Frame(.04f, game.Tick);
            Assert.That(fallen.IsAlive(), Is.True, string.Join("\n", log.Warnings.TakeLast(6)));
            Assert.That(fallen.LifeRevision, Is.EqualTo(death + 1));
        }
    }
}
