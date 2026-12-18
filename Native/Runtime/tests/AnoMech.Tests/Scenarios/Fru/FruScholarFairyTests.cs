using System.Globalization;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruScholarFairyTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private SimCharacter Tank => game.World.Party.Get(PartyRole.MainTank)!;
    private SimCharacter Scholar => game.World.Party.Get(PartyRole.ShieldHealer)!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
    }

    [TearDown] public void Stop() => game.Dispose();

    private void Advance(int frames, CombatJobModelBridge? model = null)
    {
        for (int i = 0; i < frames; i++)
        {
            model?.Advance(.04);
            fake.Frame(.04f, game.Tick);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PullPreparationRecoversAnInterruptedEosWithoutDoubleSummoning(bool interrupt)
    {
        game.StartScenario(new FruEncounterScenario().CreateRun(1079));
        Advance(24);
        Assert.That(Scholar.Casting.ActionId, Is.Not.EqualTo(17215));
        for (var i = 0; i < 60 && Scholar.Casting.ActionId != 17215; ++i) Advance(1);
        Assert.That(Scholar.Casting.ActionId, Is.EqualTo(17215));
        if (interrupt) game.World.Party.CancelAction((SimPartyNpc)Scholar, CastCancelReason.Interrupted);
        Advance(265);
        Assert.That(fake.BattleCharas.ReadOwnedPets(Scholar.EntityId), Has.Count.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == Scholar.EntityId && e.Effect.ActionId == 17215), Is.EqualTo(1));
    }

    [Test]
    public void DirectEntryCastsSummonEosOnceAndEmbraceUsesThePetClockAndRecipient()
    {
        game.StartScenario(FruEncounterScenario.FromStage(EdenPhase.Usurper).CreateRun(1079));
        Advance(90);
        var eos = fake.BattleCharas.ReadOwnedPets(Scholar.EntityId)!.Single();
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == Scholar.EntityId && e.Effect.ActionId == 17215), Is.EqualTo(1));
        Assert.That(eos.ModelCharaId, Is.EqualTo(407u));
        var observed = new List<(float Time, CombatResolutionResult Hit)>();
        FruPartyCombat.Of(game)!.ObserveSettlement = hit => { if (hit.ActionId == 802) observed.Add((game.Events.Elapsed, hit)); };
        Tank.ApplyDamage(90_000, 40176);
        Advance(152); // Before the first boss slap. Two Eos recasts fit this window.
        var casts = fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "802" && r["actor"] == eos.EntityId.ToString("X8")).ToArray();
        Assert.That(casts.Length, Is.GreaterThanOrEqualTo(2));
        static double Time(Dictionary<string, string> r) => double.Parse(r["t"], CultureInfo.InvariantCulture);
        Assert.That(Time(casts[1]) - Time(casts[0]), Is.InRange(2.999, 3.18));
        var first = observed.First();
        Assert.That(first.Time - Time(casts[0]), Is.EqualTo(.624).Within(.05));
        Assert.That(first.Hit.State, Is.EqualTo("applied"));
        Assert.That(first.Hit.SourceEntityId, Is.EqualTo(Scholar.EntityId));
        Assert.That(first.Hit.NativeEmitterEntityId, Is.EqualTo(eos.EntityId));
        Assert.That(first.Hit.TargetEntityId, Is.EqualTo(Tank.EntityId));
        Assert.That(first.Hit.GlobalSequence, Is.Positive);
        Assert.That(first.Hit.HealthAfter - first.Hit.HealthBefore, Is.EqualTo(first.Hit.AppliedDelta).And.Positive);
    }

    private sealed class Room : IScenario
    {
        public string Name => "Eden fairy receipt verification";
        public IPhase Phase => FruZone.P2;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public bool CanComplete => false;
        public void Run(SimWorld world, int? selectedAi) => world.SetDamageContext("Eden fairy receipt verification");
    }

    private void StartRoom()
    {
        game.StartScenario(new(new Room(), FruRecordedParty.Create(), null, 0, 1079));
        Advance(2);
    }

    [Test]
    public void FairyChoosesAnInjuredLivingMemberWithinThirtyYalmsOfItself()
    {
        StartRoom();
        var party = game.World.Party;
        Assert.That(FruPartyCombat.FairyTarget(game.World, Vector3.Zero), Is.Null);
        var off = party.Get(PartyRole.OffTank)!;
        Tank.ApplyDamage(Tank.MaxHealth / 2, 40176);
        off.ApplyDamage(off.MaxHealth / 4, 40176);
        off.SetPosition(Vector3.UnitX * 2);
        Tank.SetPosition(Vector3.UnitX * 30);
        Assert.That(FruPartyCombat.FairyTarget(game.World, Vector3.Zero), Is.SameAs(Tank));
        Tank.SetPosition(Vector3.UnitX * 30.1f);
        Assert.That(FruPartyCombat.FairyTarget(game.World, Vector3.Zero), Is.SameAs(off));
        off.ApplyDamage(off.Health, 40176);
        Assert.That(FruPartyCombat.FairyTarget(game.World, Vector3.Zero), Is.Null);
    }

    [Test]
    public void SeraphReleasesAnAbsorbableVeilBeforeItsOneShotHealingReceipt()
    {
        StartRoom();
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
            { JobSync = CombatJobSync.Level100Item735V1 };
        Assert.That(transport.TryBind(Scholar, out var owner), Is.True);
        Assert.That(transport.TryBind(Tank, out var target), Is.True);
        Assert.That(CombatGear100.TryStats(28, out var stats), Is.True);
        using var engine = new EmbeddedJobEngine();
        var data = CombatJobNativeData.LoadEmbedded();
        using var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "eden-fairy-test", "SCH", owner!,
            CombatGear100.Numeric(stats), DirectFormula.CasterDamage, nativeData: data);
        void Summon(string spell, int frames)
        {
            Assert.That(model.Press(spell, spell, [owner!], true, true), Is.True, model.Failure);
            Assert.That(model.CompleteInput(spell), Is.True, model.Failure);
            Advance(frames, model);
        }
        Summon("SUMMON_EOS", 80);
        Assert.That(transport.TryGetScholarFairy(owner!, out var eos, out var embrace), Is.True);
        Assert.That(embrace, Is.EqualTo(802u));
        Tank.ApplyDamage(40_000, 40176);
        var retired = transport.ReleaseScholarFairyHeal(owner!, eos!, target!, embrace, new(.99m, 1m));
        Assert.That(retired, Is.Not.Null);
        Summon("SUMMON_SERAPH", 14);
        Assert.That(retired!(), Is.Null, "An Eos release cannot land from its replacement.");
        Assert.That(transport.TryGetScholarFairy(owner!, out var seraph, out var veil), Is.True);
        Assert.That(veil, Is.EqualTo(16548u));
        Assert.That(seraph!.EntityId, Is.Not.EqualTo(eos!.EntityId));
        var hp = Tank.Health;
        var finish = transport.ReleaseScholarFairyHeal(owner!, seraph, target!, veil, new(.99m, 1m));
        Assert.That(finish, Is.Not.Null);
        var shield = Tank.ConfirmedShieldHp;
        Assert.That(shield, Is.EqualTo(9553u));
        Assert.That(Tank.Health, Is.EqualTo(hp));
        var incoming = transport.PrepareEncounterShieldAbsorption(Tank, 3000)!;
        var execution = Guid.NewGuid();
        Assert.That(incoming.Commit(execution), Is.True);
        incoming.Confirm(execution);
        Assert.That(incoming.HealthDamage, Is.Zero);
        Assert.That(Tank.ConfirmedShieldHp, Is.EqualTo(shield - 3000));
        Advance(26, model);
        var receipt = finish!();
        Assert.That(receipt, Is.Not.Null);
        Assert.That(receipt!.NativeEmitterEntityId, Is.EqualTo(seraph.EntityId));
        Assert.That(receipt.GlobalSequence, Is.Positive);
        Assert.That(receipt.NominalAmount, Is.EqualTo(shield));
        Assert.That(receipt.HealthAfter, Is.EqualTo(hp + shield));
        Assert.That(finish(), Is.Null);
        Assert.That(Tank.ConfirmedShieldHp, Is.EqualTo(shield - 3000));
        transport.ClearExactShields();
    }
}
