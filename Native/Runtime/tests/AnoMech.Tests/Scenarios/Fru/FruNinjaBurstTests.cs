using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using Plans = AnoMech.Scenarios.Fru.Encounter.FruPartyCombat.NinjaPlans;

namespace AnoMech.Tests;

public sealed class FruNinjaBurstTests
{
    private const PartyRole Ninja = PartyRole.MeleeDpsA;

    [Test]
    public void CarriedSuitonMovesItsWeavesButNotAnUnrelatedSpender()
    {
        (uint Action, int TimeMs)[] inputs =
        [
            (2264, 1000), (16492, 2000), (7403, 3500), (18873, 4500), (18877, 5500), (18881, 6500),
            (7549, 6800), (7402, 7000), (16489, 7304), (36961, 9756), (7402, 11226), (7402, 14000)
        ];
        var shifted = CombatRaidBurstPlanner.CarryLevel100Recasts(30, inputs, action => action == 2264 ? (3, 60) : null);
        Assert.That(shifted, Is.EqualTo(new[] { 3000, 4000, 5500, 6500, 7500, 8500, 6800, 7000, 9304, 11756, 13226, 14000 }));
        Assert.That(CombatRaidBurstPlanner.CarryLevel100Recasts(30, inputs, _ => null),
            Is.EqualTo(inputs.Select(r => r.TimeMs)));
    }

    [Test]
    public void UsurperReturnsKeepBothPhantomsAndDoNotMoveSupport()
    {
        FruPartyProfile.Input[] inputs =
        [
            new(43032, Ninja, 25774, 1, 0), new(45000, Ninja, 2259, -5, 0),
            new(45500, Ninja, 18806, -5, 0), new(46000, Ninja, 2267, 1, 0),
            new(47500, Ninja, 25778, 1, 0), new(50000, Ninja, 7549, 1, 0),
            new(73777, Ninja, 2240, 1, 0), new(75895, Ninja, 2242, 1, 0),
            new(78055, Ninja, 3563, 1, 0), new(132986, Ninja, 25774, 1, 0),
            new(164416, Ninja, 2240, 1, 0)
        ];
        var plan = Plans.AlignUsurperReturns(inputs).OrderBy(r => r.TimeMs).ToArray();
        Assert.That(plan.Select(r => r.Action), Is.EqualTo(new uint[] { 7549, 25774, 2259, 18806, 2267, 25778, 25774 }));
        Assert.That(plan.Select(r => r.TimeMs), Is.EqualTo(new[] { 50000, 73777, 75895, 76395, 76895, 78395, 164416 }));
        Assert.That(Plans.ReserveThrough(EdenPhase.Usurper, 120109), Is.GreaterThanOrEqualTo(131646));
        Assert.That(Plans.ReserveThrough(EdenPhase.Oracle, 120109), Is.EqualTo(130109));
    }

    [Test]
    public void OnlyTheLateComboStarterYieldsToTheLastRaiton()
    {
        Assert.That(Plans.CrowdsFinalRaiton(87483, 88.02), Is.False);
        Assert.That(Plans.CrowdsFinalRaiton(87483, 89.41), Is.True);
        Assert.That(Plans.CrowdsFinalRaiton(85341, 89.41), Is.False);
        Assert.That(Plans.CrowdsFinalRaiton(87483, 150), Is.False);
    }

    [Test]
    public void JointSpenderWaitsForItsLateWeaponskillAndUsesTheFollowingWeave()
    {
        var spender = Plans.Joint.Single(r => r.Seat == Ninja && r.TimeMs == 77177 && r.Action == 7402);
        var combo = Plans.Joint.Single(r => r.Seat == Ninja && r.TimeMs == 76376 && r.Action == 2242);
        Assert.That(Plans.CrowdsJointWeaponskill(spender, [combo, spender], .04), Is.True);
        Assert.That(Plans.CrowdsJointWeaponskill(spender, [combo, spender], 1.2), Is.False);
        Assert.That(Plans.CrowdsJointWeaponskill(spender, [spender], 0), Is.False);
        Assert.That(Plans.CrowdsJointWeaponskill(spender, [combo with { Seat = PartyRole.MeleeDpsB }], 0), Is.False);
        Assert.That(Plans.CrowdsJointWeaponskill(spender, [combo with { TimeMs = 78000 }], 0), Is.False);
    }

    [Test]
    public void CarriedRaitonKeepsRaijuAfterTheMudrasAndLeavesSupportInPlace()
    {
        (uint Action, int TimeMs)[] inputs =
        [
            (2264, 21304), (18805, 26699), (18807, 27191), (16492, 27724), (7549, 28437),
            (2259, 29330), (18806, 29821), (2267, 30310), (25778, 31829), (7546, 32852),
            (2255, 33965), (25778, 73000)
        ];
        var shifted = CombatRaidBurstPlanner.CarryLevel100Recasts(30, inputs, action => action == 2264 ? (24.207, 60) : null);
        Assert.That(shifted, Is.EqualTo(new[] { 24207, 29602, 30094, 30627, 28437,
            32127, 32618, 33107, 34607, 32852, 33965, 73000 }));
        Assert.That(CombatRaidBurstPlanner.CarryLevel100Recasts(30, inputs, _ => null),
            Is.EqualTo(inputs.Select(input => input.TimeMs)));
    }

    [Test]
    public void MachinistPartyUsesOneDexterityDoseBeforeNinjaSigns()
    {
        var plan = Plans.Opening;
        Assert.That(plan.Select(r => r.TimeMs), Is.Ordered);
        var dose = plan.Single(r => r.Seat == Ninja && r.MedicineItem != 0);
        Assert.That(dose.MedicineItem, Is.EqualTo(49235u));
        var signs = plan.Where(r => r.Seat == Ninja && r.Action != 0).ToArray();
        Assert.That(signs.Select(r => r.Action), Is.EqualTo(new uint[] { 2259, 18806, 18807 }));
        Assert.That(signs.First().TimeMs - dose.TimeMs, Is.GreaterThan(1100));
        Assert.That(plan.Where(r => r.Seat != Ninja && r.MedicineItem != 0).Select(r => r.TimeMs),
            Is.EqualTo(new[] { 13600, 14000, 14200 }));
    }

    [Test]
    public void OracleFinishesSuitonBeforeReturnWithoutMovingFeintLimitBreakOrOtherSeats()
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle);
        var plan = Plans.Oracle;
        Assert.That(plan.Select(r => r.TimeMs), Is.Ordered);
        static bool Unchanged(FruPartyProfile.Input r) => r.Seat != Ninja || r.TimeMs is < 54895 or > 58541;
        Assert.That(plan.Where(Unchanged), Is.EqualTo(recorded.Where(Unchanged)));
        var chain = plan.Where(r => r.Seat == Ninja && r.TimeMs is >= 54895 and <= 58541).ToArray();
        Assert.That(chain.Select(r => r.Action), Is.EqualTo(new uint[] { 2259, 18806, 18807, 2271, 2240 }));
        int suiton = chain.Single(r => r.Action == 2271).TimeMs;
        Assert.That(suiton + 1500, Is.LessThan(59170));
        Assert.That(plan.First(r => r.Seat == Ninja && r.TimeMs > suiton && r.Action == 36958).TimeMs - suiton,
            Is.LessThan(20000));
    }

    [Test]
    public void BunshinHasNinkiAndRetryRoomForBothOracleUses()
    {
        var uses = Plans.Oracle.Where(r => r.Seat == Ninja && r.Action == 16493).ToArray();
        Assert.That(uses, Has.Length.EqualTo(2));
        Assert.That(Plans.ReserveForBunshin(EdenPhase.Oracle, 7866), Is.True);
        Assert.That(Plans.ReserveForBunshin(EdenPhase.Oracle, 32174), Is.False);
        Assert.That(Plans.ReserveForBunshin(EdenPhase.Both, 77177), Is.False);
        Assert.That(Plans.ReserveForBunshin(EdenPhase.Both, 155000), Is.True);
        Assert.That(Plans.ReserveForBunshin(EdenPhase.Pandora, 155000), Is.False);
        int latest = uses[0].TimeMs + Plans.BunshinRetry(16493, 2500);
        Assert.That(latest, Is.GreaterThan(uses[0].TimeMs + 2500));
        Assert.That(latest + 90000, Is.LessThanOrEqualTo(uses[1].TimeMs + Plans.BunshinRetry(16493, 2500)));
        var phantom = Plans.Oracle.First(r => r.Seat == Ninja && r.Action == 25774);
        Assert.That(latest + 2100, Is.LessThan(phantom.TimeMs + Plans.BunshinRetry(25774, 2500)));
        Assert.That(Plans.BunshinRetry(25774, 14000), Is.EqualTo(14000));
        Assert.That(Plans.BunshinRetry(7549, 2500), Is.EqualTo(2500));
    }

    [Test]
    public void JointReturnUsesOnlyOneMinuteCooldownsWithTimeToRecoverBeforePandora()
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Both);
        var plan = Plans.Joint;
        Assert.That(plan.Select(r => r.TimeMs), Is.Ordered);
        Assert.That(plan.Where(r => r.TimeMs >= Plans.ReturnMs && r.Seat != Ninja),
            Is.EqualTo(recorded.Where(r => r.TimeMs >= Plans.ReturnMs && r.Seat != Ninja)));
        Assert.That(plan.Where(r => r.Seat == Ninja && r.TimeMs < Plans.ReturnMs),
            Is.EqualTo(recorded.Where(r => r.Seat == Ninja && r.TimeMs < Plans.ReturnMs)));
        var tail = plan.Where(r => r.Seat == Ninja && r.TimeMs >= Plans.ReturnMs).ToArray();
        Assert.That(tail.Any(r => r.Action is 36957 or 7403 or 16493 or 36960 || r.MedicineItem != 0), Is.False);
        foreach (uint id in new uint[] { 36958, 2264, 3566 })
        {
            int previous = recorded.Last(r => r.Seat == Ninja && r.Action == id && r.TimeMs < Plans.ReturnMs).TimeMs;
            Assert.That(tail.Single(r => r.Action == id).TimeMs - previous, Is.GreaterThanOrEqualTo(60000));
        }
        Assert.That(FruJointSequence.PandoraCombatAt, Is.GreaterThan(60f));
    }

    private sealed class ReturnArena : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Ninja joint return";
        public IPhase Phase => FruZone.P4;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase => EdenPhase.Both;
        public SimEnemy Survivor = null!;
        public bool Hidden = true;
        public IReadOnlyList<SimEnemy> DamageTargets => Hidden ? [] : [Survivor];

        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("ninja-joint-return");
            Survivor = world.SpawnEnemy(new((uint)EdenActor.JointOracle, NameId: FruConstants.BNpcNameId.Oracle,
                Level: 100, Targetable: true, MaxHealth: FruEncounterRules.Maximum(EdenActor.JointOracle)))!;
        }

        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext context) =>
            !Hidden && context == world.DamageContext && ReferenceEquals(target, Survivor) && world.Party.AllMembers().Contains(source);
    }

    [Test]
    public void DelayedReturnWaitsForLiveOriginalAndEarnsRaijuOnTheSurvivor()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 31;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var arena = new ReturnArena();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(arena, FruRecordedParty.Create(31), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var party = FruPartyCombat.Of(game)!;
        var ninja = game.World.Party.Get(Ninja)!;
        ninja.SetPosition(arena.Survivor.Position);
        var accepted = new List<uint>();
        var landed = new List<uint>();
        party.ObserveRecordedInput = (input, _, used) =>
        {
            if (used && input.Seat == Ninja) accepted.Add(input.Action);
        };
        party.ObserveSettlement = hit =>
        {
            if (hit.SourceEntityId == ninja.EntityId && hit.TargetEntityId == arena.Survivor.EntityId && hit.HealthBefore > hit.HealthAfter)
                landed.Add(hit.ActionId);
        };
        game.Events.Advance(148.8f);
        fake.Frame(.04f, game.Tick);
        Assert.That(accepted, Is.Empty);
        arena.Hidden = false;
        for (int i = 0; i < 360; ++i) fake.Frame(.04f, game.Tick);
        Assert.That(accepted.Where(id => id is 2271 or 36958 or 2264 or 16492 or 3566 or 2267),
            Is.EqualTo(new uint[] { 2271, 36958, 2264, 16492, 3566, 2267 }));
        foreach (uint id in new uint[] { 2271, 36958, 16492, 2267, 25778 })
            Assert.That(landed, Does.Contain(id));
    }
}
