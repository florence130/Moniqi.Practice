using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruSupportSchedulingTests
{
    [TestCase(EdenPhase.Usurper, 21304)]
    [TestCase(EdenPhase.Usurper, 117211)]
    [TestCase(EdenPhase.Pandora, 104179)]
    public void AddleGetsOnlyItsOwnLiveRetryWindow(EdenPhase phase, int at)
    {
        var addle = FruPartyProfile.Instance.Inputs(phase).Single(r => r.TimeMs == at && r.Action == 7560);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(addle, 25), Is.True);
        FruPartyProfile.Input[] queue = [addle with { Action = 3577 }, addle with { TimeMs = at - 6501 }, addle];
        Assert.That(FruPartyCombat.PendingDebuff([addle], addle.Seat, at - 1), Is.EqualTo(-1));
        Assert.That(FruPartyCombat.PendingDebuff(queue, PartyRole.ShieldHealer, at), Is.EqualTo(-1));
        Assert.That(FruPartyCombat.PendingDebuff(queue, addle.Seat, at), Is.EqualTo(2));
        Assert.That(FruPartyCombat.PendingDebuff(queue, addle.Seat, at + 6500), Is.EqualTo(2));
        Assert.That(FruPartyCombat.PendingDebuff(queue, addle.Seat, at + 6501), Is.EqualTo(-1));
    }

    [TestCase(EdenPhase.Usurper, 58657)]
    [TestCase(EdenPhase.Usurper, 154618)]
    [TestCase(EdenPhase.Both, 48225)]
    [TestCase(EdenPhase.Both, 146626)]
    public void MovingShieldLeavesTimeForTheRealSwiftcastLock(EdenPhase phase, int at)
    {
        var plan = FruPartyProfile.Instance.Inputs(phase);
        var shield = plan.Single(r => r.TimeMs == at && r.Seat == PartyRole.ShieldHealer);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, shield, at - 1), Is.False);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, shield, at), Is.True);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, shield, at + 1600), Is.True);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, shield, at + 1601), Is.False);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(EdenPhase.Oracle, shield, at), Is.False);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, shield with { Action = 25865 }, at), Is.False);
        Assert.That(plan.Any(r => r.Seat == shield.Seat && r.Action == 7561 && r.TimeMs > at && r.TimeMs < at + 41600), Is.False);
        var otherAt = phase == EdenPhase.Usurper ? 157736 : 152198;
        var other = plan.Single(r => r.Seat == shield.Seat && r.Action == 37013 && r.TimeMs == otherAt);
        Assert.That(FruPartyCombat.CanSwiftcastMovingShield(phase, other, otherAt), Is.False);
    }

    [Test]
    public void DueBellPrecedesBackloggedGlareAndPreservesOtherAssignments()
    {
        var plan = FruPartyProfile.Instance.Inputs(EdenPhase.Pandora);
        var bell = plan.Single(r => r.TimeMs == 259933 && r.Action == 25862);
        var glare = plan.Single(r => r.TimeMs == 258283 && r.Action == 25859);
        var other = glare with { Seat = PartyRole.ShieldHealer };
        var plenary = plan.Single(r => r.TimeMs == 257437 && r.Action == 7433);
        List<FruPartyProfile.Input> queue = [other, plenary, glare];
        FruPartyCombat.QueueRecordedInput(queue, EdenPhase.Pandora, bell);
        Assert.That(queue, Is.EqualTo(new[] { other, plenary, bell, glare }));
        var firstBell = plan.Single(r => r.TimeMs == 75349 && r.Action == 25862);
        var firstGlare = plan.Last(r => r.Seat == firstBell.Seat && r.TimeMs < firstBell.TimeMs && r.Action == 25859);
        queue.Clear();
        queue.Add(firstGlare);
        FruPartyCombat.QueueRecordedInput(queue, EdenPhase.Pandora, firstBell);
        Assert.That(queue, Is.EqualTo(new[] { firstGlare, firstBell }));
        queue.Clear();
        FruPartyCombat.QueueRecordedInput(queue, EdenPhase.Both, glare);
        FruPartyCombat.QueueRecordedInput(queue, EdenPhase.Both, bell);
        Assert.That(queue, Is.EqualTo(new[] { glare, bell }));
    }

    private sealed class Arena : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Usurper support timing";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase => EdenPhase.Usurper;
        public SimEnemy Boss = null!;
        public bool Open;
        public IReadOnlyList<SimEnemy> DamageTargets => Open ? [Boss] : [];
        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("fru-addle-priority");
            Boss = world.SpawnEnemy(new((uint)EdenActor.Usurper, NameId: 9707, Level: 100, Targetable: true,
                MaxHealth: FruEncounterRules.Maximum(EdenActor.Usurper)))!;
        }
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint action, DamageEventContext context) =>
            Open && context == world.DamageContext && ReferenceEquals(target, Boss) && world.Party.AllMembers().Contains(source);
    }

    [Test]
    public void FirstFreeBlackMageFrameSubmitsAddleOnceAndWaitsForItsStatus()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var parties = NpcControlService.For(game);
        var jobs = parties.PartySetup().Select(s => s.job).ToArray();
        jobs[(int)PartyRole.CasterDps] = 25;
        parties.SetPartySetup(new() { dutyId = "fru", playerJob = 30, role = 4, partyJobs = jobs });
        var arena = new Arena();
        game.StartScenario(new(arena, parties.CreateEncounterParty(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var mage = (SimPartyNpc)game.World.Party.Get(PartyRole.CasterDps)!;
        mage.SetPosition(arena.Boss.Position);
        var receipts = new List<bool>();
        FruPartyCombat.Of(game)!.ObserveRecordedInput = (input, _, accepted) =>
        {
            if (input is { Seat: PartyRole.CasterDps, Action: 7560, TimeMs: 21304 }) receipts.Add(accepted);
        };
        for (int i = 0; i < 540; i++) fake.Frame(.04f, game.Tick);
        Assert.That(receipts, Is.Empty);
        arena.Open = true;
        mage.AiEnabled = true;
        fake.Frame(.04f, game.Tick);
        Assert.That(receipts, Is.EqualTo(new[] { true }), string.Join("\n", log.Warnings));
        Assert.That(arena.Boss.FindStatus(1203, mage.GameObjectId), Is.Null);
        for (int i = 0; i < 30; i++) fake.Frame(.04f, game.Tick);
        Assert.That(arena.Boss.FindStatus(1203, mage.GameObjectId), Is.Not.Null);
        Assert.That(receipts, Has.Count.EqualTo(1));
    }
}
