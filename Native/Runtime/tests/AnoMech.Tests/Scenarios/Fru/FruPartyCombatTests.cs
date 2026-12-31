using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P2LightRampant;

namespace AnoMech.Tests;

public sealed partial class FruPartyCombatTests
{
    [TestCase(56.2f, 1f, true)]
    [TestCase(57.1f, 1f, false)]
    [TestCase(174.8f, 1f, false)]
    [TestCase(174.8f, 0f, true)]
    [TestCase(177.9f, 1f, true)]
    [TestCase(180.5f, 1f, false)]
    [TestCase(181.6f, 1f, true)]
    public void PandoraHealerCastAccountsForBothWingDepartures(float at, float stationary, bool fits) =>
        Assert.That(FruPandoraSequence.HealerCastFitsWings(at, stationary), Is.EqualTo(fits));

    [TestCase(144.34f, 2484914, 2406053)]
    [TestCase(144.06f, 2393633, 2128851)]
    [TestCase(153.41f, 1821887, 1846130)]
    [TestCase(155.68f, 1499101, 1599238)]
    public void PandoraCarryUsesBothOriginalsDuringTheMeasuredFullPull(float time, int first, int second)
    {
        var maximum = FruEncounterRules.Maximum(EdenActor.JointUsurper);
        Assert.That(FruJointSequence.CanCarryBurst(time, (uint)first, (uint)second, maximum, false), Is.True);
        Assert.That(FruJointSequence.CanCarryBurst(time, (uint)second, (uint)first, maximum, true), Is.False);
    }

    [TestCase(30f, 15, 15, false, false)]
    [TestCase(145f, 19, 16, false, true)]
    [TestCase(145f, 17, 20, false, true)]
    [TestCase(145f, 17, 22, false, false)]
    [TestCase(145f, 20, 21, false, true)]
    [TestCase(145f, 21, 21, false, true)]
    [TestCase(145f, 21, 22, false, false)]
    [TestCase(154f, 16, 17, false, true)]
    [TestCase(154f, 17, 17, false, false)]
    [TestCase(155f, 12, 13, false, true)]
    [TestCase(160f, 12, 8, false, false)]
    [TestCase(166f, 3, 2, true, false)]
    [TestCase(166f, 3, 2, false, true)]
    public void PandoraCarryUsesBothOriginalsAndReleasesForEnrage(float time, int first, int second, bool pressure, bool carry) =>
        Assert.That(FruJointSequence.CanCarryBurst(time, (uint)first, (uint)second, 100, pressure), Is.EqualTo(carry));

    [TestCase((byte)27, "ENERGY_DRAIN", null, 2701, "RUIN_IV")]
    [TestCase((byte)42, "FIRE_IN_RED", null, 3675, "AERO_IN_GREEN")]
    [TestCase((byte)39, "SOUL_SLICE", "BLOOD_STALK", 2587, "GIBBET")]
    [TestCase((byte)41, "VICEWINDER", "HUNTERS_COIL", 3657, "TWINFANG_BITE")]
    [TestCase((byte)27, "SWIFTCAST", null, 167, "RUIN_III")]
    [TestCase((byte)24, "SWIFTCAST", null, 167, "GLARE_III")]
    [TestCase((byte)28, "SWIFTCAST", null, 167, "BROIL_IV")]
    [TestCase((byte)33, "SWIFTCAST", null, 167, "FALL_MALEFIC")]
    [TestCase((byte)40, "SWIFTCAST", null, 167, "DOSIS_III")]
    [TestCase((byte)33, "DIVINATION", null, 3893, "ORACLE")]
    [TestCase((byte)24, "PRESENCE_OF_MIND", null, 3879, "GLARE_IV")]
    [TestCase((byte)31, "WILDFIRE", "DRILL", 1946, "DETONATOR")]
    [TestCase((byte)33, "LIGHTSPEED", null, 841, "FALL_MALEFIC")]
    [TestCase((byte)31, "REASSEMBLE", null, 851, "DRILL")]
    [TestCase((byte)42, "FIRE_IN_RED", "STARRY_MUSE", 3681, "STAR_PRISM")]
    public void EquippedFollowUpConsumesItsVisibleGrantOnOriginal(byte job, string first, string? second, int status, string spender)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var arena = new Training();
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.Player!;
        player.SetPosition(arena.Boss.Position);
        var model = driver.Model(player)!;
        var hits = new List<CombatResolutionResult>();
        driver.ObserveSettlement = hits.Add;
        ushort sequence = 90;
        void Advance(float seconds) { for (int i = 0; i < Math.Ceiling(seconds / .05); i++) fake.Frame(.05f, game.Tick); }
        uint Press(string key)
        {
            var action = model.Actions().Single(a => a.Key == key);
            for (int i = 0; !action.Ready && i < 40; i++)
            {
                Advance(.05f);
                action = model.Actions(action.ActionId).Single(a => a.Key == key);
            }
            Assert.That(action.Ready, Is.True, key);
            var input = new PlayerAction(action.CastSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action.ActionId,
                driver.Metadata(player, action.ActionId) is { CanTargetSelf: true, CanTargetHostile: false } ? player.GameObjectId.Id : arena.Boss.GameObjectId.Id, action.CastSeconds, ++sequence);
            if (action.ActionId == 34675)
                input = input with { TargetId = CombatDsrLeyLinesRules.GroundTarget, GroundPosition = player.Proxy!.Position };
            driver.AcceptPlayer(input);
            if (action.CastSeconds > 0) Advance(action.CastSeconds + .05f);
            Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
            Advance(1.25f);
            return action.ActionId;
        }
        CombatStatusReadback? Grant() => ((ICombatStatusReadback)player.Proxy!).ReadCombatStatuses()!.SingleOrDefault(s => s.StatusId == status && s.SourceEntityId == player.EntityId);
        Assert.That(Grant(), Is.Null);
        double CastTime() => model.Actions().Single(a => a.Key == spender).CastSeconds;
        if (status is 167 or 841) Assert.That(CastTime(), Is.Positive);
        Press(first);
        if (second != null) Press(second);
        Assert.That(Grant(), Is.Not.Null, "The character must receive its earned prerequisite before the next button.");
        if (status is 167 or 841) Assert.That(CastTime(), Is.Zero);
        var charges = status == 3879 ? 3 : 1;
        for (int remaining = charges; remaining > 0; remaining--)
        {
            if (charges > 1) Assert.That(Grant()?.Param, Is.EqualTo(remaining));
            hits.Clear();
            uint id = Press(spender);
            bool IsOriginalHit(CombatResolutionResult h) => h.ActionId == (status == 1946 ? 2878u : id) &&
                h.SourceEntityId == player.EntityId && h.TargetEntityId == arena.Boss.EntityId &&
                h.State == "applied" && h.HealthBefore > h.HealthAfter;
            for (int frame = 0; !hits.Any(IsOriginalHit) && frame < 60; frame++) Advance(.05f);
            Assert.That(hits.Count(IsOriginalHit), Is.EqualTo(1), spender);
            var hit = hits.Single(IsOriginalHit);
            if (status == 851)
            {
                Assert.That(hit.CalculationSteps!["critical"], Is.EqualTo(1));
                Assert.That(hit.CalculationSteps["direct"], Is.EqualTo(1));
            }
        }
        if (status == 841)
        {
            Assert.That(Grant(), Is.Not.Null, "Lightspeed applies to multiple spells during its duration.");
            Advance(15);
            Assert.That(CastTime(), Is.Positive);
        }
        Assert.That(Grant(), Is.Null, "The status must expire or be consumed by its spender.");
        if (status == 167) Assert.That(CastTime(), Is.Positive);
    }

    [TestCase((byte)24, 25861u, 2708, true)]
    [TestCase((byte)21, 25751u, 2679, false)]
    [TestCase((byte)20, 7394u, 1179, false)]
    [TestCase((byte)23, 7548u, 1209, false)]
    [TestCase((byte)33, 7559u, 160, false)]
    public void EquippedDefenseReachesItsRecipientAndExpires(byte job, uint action, int status, bool onTank)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(new Training(), FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.Player!;
        var target = onTank ? game.World.Party.Get(PartyRole.MainTank)! : player;
        player.SetPosition(target.Position);
        var driver = FruPartyCombat.Of(game)!;
        var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
            action, target.GameObjectId.Id, 0, 10);
        Assert.That(target.FindStatus((ushort)status, player.GameObjectId), Is.Null);
        driver.AcceptPlayer(input);
        Assert.That(driver.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        for (int i = 0; i < 32; i++) fake.Frame(.05f, game.Tick);
        Assert.That(target.FindStatus((ushort)status, player.GameObjectId), Is.Not.Null);
        if (onTank)
        {
            Assert.That(player.FindStatus((ushort)status, player.GameObjectId), Is.Null);
            Assert.That(driver.Model(player)!.ConfirmedGrants().Single(g => g.StatusId == status).Recipients.Single().EntityId, Is.EqualTo(target.EntityId));
        }
        if (action is 7548 or 7559) Assert.That(player.HasConfirmedKnockbackImmunity, Is.True);
        for (int i = 0; i < 330; i++) fake.Frame(.05f, game.Tick);
        Assert.That(target.FindStatus((ushort)status, player.GameObjectId), Is.Null);
        Assert.That(player.HasConfirmedKnockbackImmunity, Is.False);
    }

    [TestCase((byte)20)]
    [TestCase((byte)21)]
    [TestCase((byte)37)]
    [TestCase((byte)33)]
    [TestCase((byte)40)]
    public void EquippedAlternateUsesItsOwnRepeatedAttacks(byte job)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var arena = new Training();
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.Player!;
        player.SetPosition(arena.Boss.Position);
        var party = FruPartyCombat.Of(game)!;
        var hits = new List<CombatResolutionResult>();
        party.ObserveSettlement = hits.Add;
        DriveRecordedPlayer(game, party);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            for (int i = 0; i < 360; i++) fake.Frame(.05f, game.Tick);
            var own = hits.Where(h => h.State == "applied" && h.SourceEntityId == player.EntityId && h.TargetEntityId == arena.Boss.EntityId &&
                h.HealthBefore > h.HealthAfter && h.FormulaRevision == CombatHitSettlement.Revision).ToArray();
            Assert.That(own.Length, Is.GreaterThanOrEqualTo(3), $"{job}, accepted {party.AcceptedPlayerRequests}: {string.Join(",", hits.Where(h => h.SourceEntityId == player.EntityId).Select(h => h.ActionId))}");
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [TestCase((byte)27, 2701)]
    [TestCase((byte)42, 3675)]
    public void ReplacementCasterEarnsItsOwnStatusAndHitsTheOriginal(byte job, int status)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var control = NpcControlService.For(game);
        var jobs = control.PartySetup().Select(slot => slot.job).ToArray();
        jobs[(int)PartyRole.CasterDps] = job;
        control.SetPartySetup(new() { dutyId = "fru", playerJob = 30, role = 4, partyJobs = jobs });
        var arena = new Training();
        game.StartScenario(new(arena, control.CreateEncounterParty(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        caster.SetPosition(arena.Boss.Position);
        bool landed = false, granted = false;
        FruPartyCombat.Of(game)!.ObserveSettlement = hit => landed |= hit.State == "applied" && hit.SourceEntityId == caster.EntityId &&
            hit.TargetEntityId == arena.Boss.EntityId && hit.HealthAfter < hit.HealthBefore;
        for (int i = 0; i < 1000 && !(landed && granted); i++)
        {
            fake.Frame(.05f, game.Tick);
            granted |= caster.FindStatus((ushort)status, caster.GameObjectId) != null;
        }
        Assert.That((landed, granted), Is.EqualTo((true, true)));
    }

    [TestCase(20u)]
    [TestCase(22u)]
    [TestCase(34u)]
    [TestCase(41u)]
    public void ReplacingEitherMeleeRetainsTheAssignedMedicineAndD1LimitBreak(uint job)
    {
        var profile = FruPartyProfile.Instance;
        foreach (var seat in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
        {
            var dose = profile.Inputs(EdenPhase.Pandora).First(r => r.Seat == seat && r.MedicineItem != 0);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(dose, job), Is.True);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(dose with { Action = 4243, MedicineItem = 0 }, job), Is.EqualTo(seat == PartyRole.MeleeDpsA));
        }
    }

    [Test]
    public void ReturningCasterHasTimeForBlackestNightBeforeCyclonicBreak()
    {
        var shield = FruPartyProfile.Instance.Inputs(EdenPhase.Fatebreaker)
            .Single(r => r.Seat == PartyRole.MainTank && r.Action == 7393 && r.Target == -8 && r.TimeMs is > 50000 and < 58000);
        Assert.That(shield.TimeMs, Is.EqualTo(54500));
        Assert.That(shield.TimeMs + 1200, Is.LessThan(56950));
        var heal = FruPartyProfile.Instance.Inputs(EdenPhase.Fatebreaker)
            .Where(r => r.Seat == PartyRole.RegenHealer && r.TimeMs is >= 52680 and < 56950).ToArray();
        Assert.That(heal.Select(r => r.Action), Is.EqualTo(new uint[] { 16534, 7561, 37010 }));
        Assert.That(heal[1].TimeMs - heal[0].TimeMs, Is.GreaterThan(800));
        Assert.That(heal[2].TimeMs - heal[1].TimeMs, Is.GreaterThan(800));
    }

    [Test]
    public void PartySetupSavesDragoonAndSummonerWithTheirLevel100Models()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var control = NpcControlService.For(game);
        var slots = control.PartySetup();
        Assert.That(slots[5].choices, Does.Contain(22));
        Assert.That(slots[7].choices, Does.Contain(27));
        var jobs = slots.Select(slot => slot.job).ToArray();
        jobs[5] = 22;
        jobs[7] = 27;
        control.SetPartySetup(new() { dutyId = "fru", playerJob = 30, role = 4, partyJobs = jobs, dancePartnerSeat = -1 });
        Assert.That(control.PartySetup().Select(slot => slot.job), Is.EqualTo(jobs));
        Assert.That(FruRecordedParty.RecordedMember(22).EncounterMaximumHealth, Is.EqualTo(FruDragoonPlayer.Gear.Hp));
        Assert.That(FruRecordedParty.RecordedMember(27).EncounterMaximumHealth, Is.EqualTo(CombatGear100.For(27).Hp));
    }

    [TestCase(-2)]
    [TestCase(5)]
    public void CustomEdenPartyActsAndDancerBindsChosenMember(int partner)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var parties = NpcControlService.For(game);
        var jobs = parties.PartySetup().Select(s => s.job).ToArray();
        jobs[5] = 34;
        jobs[(int)PartyRole.PhysRangedDps] = 38;
        var setup = new Moniqi.Control.Protocol.ControlCommand { dutyId = "fru", playerJob = 30, role = 4,
            partyJobs = jobs, dancePartnerSeat = partner };
        parties.SetPartySetup(setup);
        setup.dancePartnerSeat = 6;
        Assert.That(() => parties.SetPartySetup(setup), Throws.InvalidOperationException);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079) with { Party = parties.CreateEncounterParty() });
        fake.Frame(.04f, game.Tick);
        var party = game.World.Party;
        party.Player!.SetPosition(party.Get(PartyRole.PhysRangedDps)!.Position);
        for (int i = 0; i < 115; i++) fake.Frame(.04f, game.Tick);
        var sam = party.Get(PartyRole.MeleeDpsB)!;
        var dancer = party.Get(PartyRole.PhysRangedDps)!;
        Assert.That(sam.Proxy!.ClassJob, Is.EqualTo(34));
        var chosen = partner == -2 ? party.Player : sam;
        Assert.That(chosen!.FindStatus(1824, dancer.GameObjectId), Is.Not.Null);
        Assert.That(party.AllMembers().Count(m => m.FindStatus(1824, dancer.GameObjectId) != null), Is.EqualTo(1));
        for (int i = 115; i < 1500; i++) fake.Frame(.04f, game.Tick);
        var actions = fake.BattleCharas.ActionEffects.Where(e => e.Source == sam.EntityId).Select(e => e.Effect.ActionId).ToArray();
        Assert.That(actions, Does.Contain(36963u), $"{scenario.CombatPhase}, level {sam.Proxy.Level}, actions {string.Join(",",actions)}");
    }

    [Test]
    public void CarriedBurstRespectsActualCooldownsAndKeepsAssignmentsAtTheirOwnTime()
    {
        var dance = CombatRaidBurstPlanner.CarryLevel100Recasts(38,
            [(15998,81536),(16001,83056),(16002,84082),(15999,85111),(16000,86094),(16196,87113),(16012,88000)],
            action => action == 15998 ? (84.233,120) : null);
        Assert.That(dance, Is.EqualTo(new[] {84233,85753,86779,87808,88791,89810,88000}));
        var whiteMage = CombatRaidBurstPlanner.CarryLevel100Recasts(24,
            [(136,86803),(16534,87500),(37009,89612)], action => (89.809,120));
        Assert.That(whiteMage, Is.EqualTo(new[] {89809,87500,92618}));
        var ninja = CombatRaidBurstPlanner.CarryLevel100Recasts(30,
            [(2264,21304),(18805,26699),(18807,27191),(16492,27724),(7549,28437),(2264,83725)],
            action => action == 2264 ? (24.220,60) : null);
        Assert.That(ninja, Is.EqualTo(new[] {24220,29615,30107,30640,28437,84220}));
        var collision = CombatRaidBurstPlanner.CarryLevel100Recasts(30,
            [(2264,22087), (18805,27482), (18807,27974), (16492,28507), (7549,28437),
             (2259,29330), (18806,29821), (2267,30310), (7403,31000), (18873,31848)],
            action => action == 2264 ? (26.326,60) : null);
        Assert.That(collision, Is.EqualTo(new[] {26326,31721,32213,32746,28437,34246,34737,35226,36726,37726}));
    }

    [TestCase(23u)]
    [TestCase(31u)]
    public void AlternateRangedOnlyQueuesItsOwnMedicineAndPartyMitigation(uint job)
    {
        var input = new FruPartyProfile.Input(0, PartyRole.PhysRangedDps, 16012, -7, 0);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input, job), Is.True);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input with { Action = 16005 }, job), Is.False);
        var dose = input with { Action = 0, MedicineItem = CombatGear100.Find(job)!.MedicineItem };
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(dose, job), Is.True);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(dose with { MedicineItem = 49237 }, job), Is.False);
    }

    private sealed class Training : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Recorded party verification";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase { get; set; } = EdenPhase.Fatebreaker;
        public SimEnemy Boss = null!;
        public IReadOnlyList<SimEnemy> DamageTargets => [Boss];
        public readonly List<DamageApplied> Damage = [];
        public bool Admit = true;
        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("eden-fatebreaker-party-test");
            var original = CombatPhase == EdenPhase.Usurper ? EdenActor.Usurper : EdenActor.Fatebreaker;
            Boss = world.SpawnEnemy(new((uint)original, NameId: 9707, Level: 100, Targetable: true,
                MaxHealth: FruEncounterRules.Maximum(original)))!;
        }
        public void OnDamageApplied(DamageApplied hit) => Damage.Add(hit);
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint action, DamageEventContext context) =>
            Admit && context == world.DamageContext && world.Party.AllMembers().Contains(source) && ReferenceEquals(target, Boss);
    }

    internal static void DriveRecordedPlayer(Game game, FruPartyCombat driver)
    {
        ushort testSequence = 0;
        var limitBreak = new AnoMech.Core.UserActions.LimitBreakHandler();
        bool Submit(uint action, ulong target, float cast, System.Numerics.Vector3? point)
        {
            var accepted = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target, cast, ++testSequence, point);
            if (point is { } ground && Natives.PlayerInput is FakeLocalPlayerInput local)
                local.AcceptedGroundAction = (testSequence, action, ground);
            if (AnoMech.Core.UserActions.LimitBreakHandler.IsLimitBreak(action))
            {
                var party = game.World.Party;
                if (party.Player is not { } player || !AnoMech.Core.UserActions.LimitBreakHandler.CanUse(party, player, action)) return false;
                if (cast > 0) limitBreak.OnCastStart(accepted.ActionType, action);
                void ReleaseLimitBreak()
                {
                    if (!ReferenceEquals(party.Player, player) || !AnoMech.Core.UserActions.LimitBreakHandler.CanUse(party, player, action)) return;
                    // The ordinary release applies the job's action row before the gauge handler.
                    var released = accepted with { Step = PlayerActionStep.Resolved };
                    Assert.That(driver.OwnsPlayerAction(released), Is.False);
                    AnoMech.Core.UserActions.JobActions.ApplyEffects(player, action, target, game.World.Rng);
                    limitBreak.OnAction(released);
                }
                if (cast > 0) game.Events.AddUnowned(cast, ReleaseLimitBreak); else ReleaseLimitBreak();
                return true;
            }
            driver.AcceptPlayer(accepted);
            void FinishCast()
            {
                var resolved = accepted with { Step = PlayerActionStep.Resolved };
                driver.ReleasePlayer(resolved);
                ((FakeUserActions)Natives.UserActions).Act(resolved);
            }
            if (cast > 0) game.Events.AddUnowned(cast, FinishCast); else FinishCast();
            return true;
        }
        driver.RequestPlayerInput = (action, player, target, cast) => Submit(action, target.GameObjectId.Id, cast, null);
        driver.RequestPlayerField = (action, player, point, cast) => Submit(action, CombatPlannedNativeInput.GroundTarget, cast, point);
    }

    [Test]
    public void ActionQueriesReuseOnlyTheUnchangedEdenPartyMember()
    {
        using var pull = FruOfflineParty.Start(1079);
        var models = new Dictionary<PartyRole, CombatJobModelBridge>();
        FruPartyCombat.Of(Plugin.Game)!.ObserveRecordedInput = (input, model, _) =>
        {
            if (model != null) models[input.Seat] = model;
        };
        for (int frame = 0; frame < 900 && (!models.ContainsKey(PartyRole.MainTank) || !models.ContainsKey(PartyRole.OffTank)); frame++)
            pull.Advance(1);
        var darkKnight = models[PartyRole.MainTank];
        var paladin = models[PartyRole.OffTank];
        darkKnight.Advance(.04);
        EmbeddedJobEngine.Timing.Drain();
        var first = darkKnight.Actions(3617).Single();
        Assert.That(EmbeddedJobEngine.Timing.Drain(), Does.Contain("actions:n1/"));
        Assert.That(darkKnight.ActionByKey(first.Key)!.Availability.GetRawText(), Is.EqualTo(first.Availability.GetRawText()));
        Assert.That(EmbeddedJobEngine.Timing.Drain(), Is.EqualTo("none"));
        paladin.Advance(.04);
        Assert.That(paladin.Actions(9), Is.Not.Empty);
        EmbeddedJobEngine.Timing.Drain();
        Assert.That(darkKnight.Actions(3617).Single().Availability.GetRawText(), Is.EqualTo(first.Availability.GetRawText()));
        Assert.That(EmbeddedJobEngine.Timing.Drain(), Is.EqualTo("none"));
        darkKnight.Advance(.04);
        EmbeddedJobEngine.Timing.Drain();
        Assert.That(darkKnight.Actions(3617), Is.Not.Empty);
        Assert.That(EmbeddedJobEngine.Timing.Drain(), Does.Contain("actions:n1/"));
    }

    [Test]
    public void EquippedDragoonUsesEncounterHealthAndRestoresItsOwnPoolOnLeave()
    {
        var fake = FakeGame.Install();
        var actor = fake.BattleCharas.Player;
        actor.ClassJob = 22;
        actor.Level = 100;
        actor.Health = actor.MaxHealth = 140_381;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new FruEncounterScenario().CreateRun(1079));
        fake.Frame(.04f, game.Tick);
        Assert.That((actor.Health, actor.MaxHealth), Is.EqualTo((161_601u, 161_601u)));
        game.Leave();
        fake.Frame(.04f, game.Tick);
        Assert.That((actor.Health, actor.MaxHealth), Is.EqualTo((140_381u, 140_381u)));
    }

    [Test]
    public void EquippedDragoonDoseUsesItsRealApplicationDelayAndSharedWeaponClock()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        bool dosed = false;
        for (int i = 0; i < 700; i++)
        {
            fake.Frame(.04f, game.Tick);
            if (FruPartyCombat.Of(game) is not { } driver) continue;
            driver.DragoonAiActive = true;
            if (scenario.DamageTargets.Count != 0 && game.World.Party.Player is { } owner && driver.TryDragoonMedicine(owner))
            {
                dosed = true;
                break;
            }
        }
        Assert.That(dosed, Is.True);
        var player = game.World.Party.Player!;
        var party = FruPartyCombat.Of(game)!;
        var boss = scenario.DamageTargets.Single();
        var direct = FruDragoonPlayer.AttackSnapshot(0, 400, 1, 1, 0, false);
        var rolls = new CombatHitRolls(.99m, .99m, 1m);
        Assert.That(party.SnapshotDragoonPartyEffects(direct, player, boss).TinctureRequiresAttributeProfile, Is.False);
        for (int i = 0; i < 20; i++) fake.Frame(.04f, game.Tick);
        var dot = FruDragoonPlayer.SpringSnapshot(0, 1, 0);
        var swing = FruDragoonPlayer.SwingSnapshot(0, 1, 0);
        var buffed = party.SnapshotDragoonPartyEffects(direct, player, boss);
        Assert.That(buffed.TinctureRequiresAttributeProfile, Is.True);
        Assert.That(FruDragoonPlayer.DirectDamage(buffed, rolls).Amount, Is.GreaterThan(FruDragoonPlayer.DirectDamage(buffed with { TinctureRequiresAttributeProfile = false }, rolls).Amount));
        Assert.That(FruDragoonPlayer.SpringDamage(dot with { TinctureRequiresAttributeProfile = true }, rolls), Is.GreaterThan(FruDragoonPlayer.SpringDamage(dot, rolls)));
        Assert.That(FruDragoonPlayer.RollSwing(swing with { TinctureRequiresAttributeProfile = true }, rolls).Amount, Is.GreaterThan(FruDragoonPlayer.RollSwing(swing, rolls).Amount));
        Assert.That(party.TryDragoonMedicine(player), Is.False);
        Assert.That(party.OwnsAutomaticSwings(player), Is.True);
        Assert.That(party.OwnsPlayerJobState, Is.True);
    }

    [Test]
    public void EquippedDragoonUsesOneClockAndDropsRetiredTargets()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        for (int i = 0; i < 460; i++) fake.Frame(.04f, game.Tick);
        var party = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var boss = scenario.DamageTargets.Single();
        player.SetPosition(boss.Position);
        var caster = ActionActorSnapshot.Capture(player);
        var aimed = ActionActorSnapshot.Capture(boss);
        Assert.That(FruDragoonPlayer.CanReceiveFeint(caster, aimed, player, boss), Is.True);
        Assert.That(FruDragoonPlayer.CanReceiveFeint(caster, aimed, player, null), Is.False);
        Assert.That(FruDragoonPlayer.CanReceiveFeint(caster, null, player, boss), Is.False);
        Assert.That(FruDragoonPlayer.CanReceiveFeint(caster, aimed! with { LifeRevision = aimed.LifeRevision - 1 }, player, boss), Is.False);
        Assert.That(FruDragoonPlayer.CanReceiveFeint(caster! with { LifeRevision = caster.LifeRevision - 1 }, aimed, player, boss), Is.False);
        var weapon = new AnoMech.Core.UserActions.AutoAttackHandler();
        var hits = 0;
        weapon.Swung += (_, _) => hits++;
        var model = party.Model(player)!;
        var before = boss.Health;
        fake.PlayerInput.AutoAttackTargetId = boss.GameObjectId.Id;
        Assert.That(party.ManualSwingTarget(player)?.EntityId, Is.EqualTo(boss.EntityId));
        foreach (var automatic in new[] { true, false, true, false })
        {
            party.DragoonAiActive = automatic;
            Assert.That(party.OwnsAutomaticSwings(player), Is.True);
            Assert.That(party.Model(player), Is.SameAs(model));
            weapon.OnTick(3f);
            Assert.That(hits, Is.Zero);
            Assert.That(boss.Health, Is.EqualTo(before));
        }
        fake.PlayerInput.AutoAttackTargetId = 0;
        Assert.That(party.ManualSwingTarget(player), Is.Null);
        fake.PlayerInput.AutoAttackTargetId = player.GameObjectId.Id;
        Assert.That(party.ManualSwingTarget(player), Is.Null);
        fake.PlayerInput.AutoAttackTargetId = boss.GameObjectId.Id;
        game.World.SetDamageContext("replacement");
        Assert.That(party.ManualSwingTarget(player), Is.Null);
    }

    [TestCase((byte)23, 7406u)]
    [TestCase((byte)31, 7411u)]
    public void EquippedPhysicalRangedRequestsOwnShotsOnTheOriginalBoss(byte job, uint rangedShot)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        const uint originalHealth = 127549;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = originalHealth;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(CombatGear100.Find(job)!.Hp));
            var hits = new List<CombatResolutionResult>();
            driver.ObserveSettlement = hits.Add;
            var presented = new HashSet<string>();
            ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
            {
                Assert.That(model.SourceActor.EntityId, Is.EqualTo(game.World.Party.Player!.EntityId));
                foreach (var key in new[] { "WANDERERS_MINUET", "WANDERERS_CODA", "PITCH_PERFECT", "SOUL_VOICE" })
                    if (model.Resource(key) > 0) presented.Add(key);
            };
            var recorded = new List<FruPartyProfile.Input>();
            driver.ObserveRecordedInput = (input, _, _) =>
            {
                if (input.Seat == PartyRole.PhysRangedDps) recorded.Add(input);
            };
            DriveRecordedPlayer(game, driver);
            DebugBotControl.Enabled = false;
            for (int i = 0; i < 460; i++) fake.Frame(.04f, game.Tick);
            Assert.That(driver.AcceptedPlayerRequests, Is.Zero);
            DebugBotControl.Enabled = true;
            for (int i = 0; i < 720; i++) fake.Frame(.04f, game.Tick);
            var player = game.World.Party.Player!;
            var boss = scenario.DamageTargets.Single();
            Assert.That(driver.AcceptedPlayerRequests, Is.GreaterThan(0));
            Assert.That(driver.OwnsAutomaticSwings(player), Is.True, "The equipped player must have an active, healthy job model");
            Assert.That(recorded.All(input => FruPartyCombat.AcceptsAlternateRecording(input, job)), Is.True);
            Assert.That(driver.Metadata(player, rangedShot)?.EffectiveRange, Is.EqualTo(25));
            var landed = hits.Where(r => r.SourceEntityId == player.GameObjectId.Id && r.TargetEntityId == boss.GameObjectId.Id && r.AppliedDelta > 0).ToList();
            if (job == 23)
            {
                Assert.That(presented, Is.EquivalentTo(new[] { "WANDERERS_MINUET", "WANDERERS_CODA", "PITCH_PERFECT", "SOUL_VOICE" }));
                Assert.That(landed.Any(r => r.FormulaRevision == CombatPeriodicSettlement.DamageRevision), Is.True);
                var barrage = landed.Where(r => r.FormulaRevision == CombatBarrageSettlement.Revision).ToList();
                Assert.That(barrage.Select(r => r.ActionId), Is.EqualTo(new uint[] { 7409, 7409, 7409 }));
                Assert.That(barrage.Select(r => r.ParentExecutionId).Distinct().Count(), Is.EqualTo(1));
            }
            else
            {
                var queenHits = landed.Where(r => r.FormulaRevision == CombatPetSettlement.Revision).ToArray();
                Assert.That(queenHits.Any(r => r.ActionId == 16504 && r.NativeEmitterEntityId != 0 && r.NativeEmitterEntityId != player.EntityId), Is.True);
                Assert.That(presented, Is.Empty);
                Assert.That(landed.Any(r => r.ActionId is 16498 or 16500 or 25788), Is.True, "Machinist tools hit the original boss.");
                Assert.That(landed.Any(r => r.ActionId == 2878), Is.True, "Wildfire detonates on the original target.");
            }
            Assert.That(landed.Any(r => r.FormulaRevision == CombatAutoSettlement.Revision), Is.True);
            Assert.That(landed.Select(r => r.ActionId).Distinct().Count(), Is.GreaterThan(3));
            fake.BattleCharas.Player.Level = 90;
            Assert.That(FruPartyCombat.UsesAlternateRotation(player), Is.False);
            game.Leave();
            fake.Frame(.04f, game.Tick);
            Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(originalHealth));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(25859u, .2f, false)]
    [TestCase(25859u, 1.2f, true)]
    [TestCase(120u, .2f, false)]
    [TestCase(120u, 1.2f, true)]
    public void PartyCastObservesDisplacementWithoutNavigation(uint action, float moveAfter, bool completes)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { CastInterruptThreshold = 5 });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var arena = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var healer = game.World.Party.Get(PartyRole.RegenHealer)!;
        var ally = game.World.Party.Get(PartyRole.MainTank)!;
        ally.ApplyDamage(10000, 1);
        var victim = action == 120 ? ally : arena.Boss;
        var deltas = new List<long>();
        int interruptions = 0;
        game.World.Party.Act(healer, new AnoMech.Core.EnemyActions.EnemyAction(action)
        {
            Cast = new() { CastSecondsOverride = 1.5f }, CompleteSourceCastAtBarEnd = true,
            OnCastMoved = () => interruptions++,
            PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
            {
                var before = victim.Health;
                if (action == 120) victim.ApplyHealing(500); else victim.ApplyDamage(500, action);
                deltas.Add((long)victim.Health - before);
                return AnoMech.Core.EnemyActions.EnemyActionResponseDisposition.Owned;
            })
        }, victim);
        for (int frame = 0; frame < 48; frame++)
        {
            if (frame == (int)(moveAfter * 25)) healer.Proxy!.SetPos(healer.Proxy.Position + System.Numerics.Vector3.UnitX, healer.Proxy.Rotation);
            fake.Frame(.04f, game.Tick);
        }
        Assert.That(interruptions, Is.EqualTo(completes ? 0 : 1));
        Assert.That(deltas, Is.EqualTo(completes ? new long[] { action == 120 ? 500 : -500 } : Array.Empty<long>()));
    }

    [Test]
    public void NpcBlackMagePlacesLeyLinesAtItsDisplayedPosition()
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
        var arena = new Training { Admit = false };
        game.StartScenario(new(arena, parties.CreateEncounterParty(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var mage = (SimPartyNpc)game.World.Party.Get(PartyRole.CasterDps)!;
        mage.SetPosition(arena.Boss.Position);
        var proxy = mage.Proxy!;
        var anchor = game.World.Coordinates.ToGlobal(mage.Position) + System.Numerics.Vector3.UnitX;
        proxy.SetPos(anchor, proxy.Rotation);
        mage.PlannedDepartureAt = game.Events.Elapsed + .2f;
        Assert.That(mage.ReadyForLeyLines(game.Events.Elapsed), Is.False);
        mage.PlannedDepartureAt = null;
        for (int i = 0; i < 15; i++)
        {
            proxy.SetPos(anchor + .12f * i * System.Numerics.Vector3.UnitX, proxy.Rotation);
            fake.Frame(.04f, game.Tick);
            Assert.That(mage.ReadyForLeyLines(game.Events.Elapsed), Is.False);
            if (i > 0) Assert.That(mage.HasStationarySample(mage.ClientPosition!.Value), Is.False);
        }
        proxy.SetPos(anchor, proxy.Rotation);
        fake.Frame(.04f, game.Tick);
        Assert.That(mage.HasStationarySample(mage.ClientPosition!.Value), Is.False);
        for (int i = 0; i < 10; i++) fake.Frame(.04f, game.Tick);
        Assert.That(mage.HasStationarySample(mage.ClientPosition!.Value), Is.True);
        arena.Admit = true;
        for (int i = 0; i < 500 && mage.FindStatus(737, mage.GameObjectId) == null; i++) fake.Frame(.04f, game.Tick);
        Assert.That(mage.FindStatus(737, mage.GameObjectId), Is.Not.Null, string.Join("\n", log.Warnings));
        Assert.That(mage.FindStatus(738, mage.GameObjectId), Is.Not.Null);
        var center = fake.BattleCharas.ActionEffects.Single(e => e.Source == mage.EntityId && e.Effect.ActionId == 3573).Effect.Position;
        Assert.That(System.Numerics.Vector3.Distance(center, anchor), Is.LessThan(.01f));
        proxy.SetPos(center + 5 * System.Numerics.Vector3.UnitX, proxy.Rotation);
        for (int i = 0; i < 6; i++) fake.Frame(.04f, game.Tick);
        Assert.That(mage.FindStatus(738, mage.GameObjectId), Is.Null);
        Assert.That(mage.FindStatus(737, mage.GameObjectId), Is.Not.Null);
        proxy.SetPos(center, proxy.Rotation);
        for (int i = 0; i < 6; i++) fake.Frame(.04f, game.Tick);
        Assert.That(mage.FindStatus(738, mage.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void EquippedBlackMageCompletesItsFireCycleAndUsesItsOwnLeyLines()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 25;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1080));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.CasterDps));
        var gear = driver.PlayerGear!;
        Assert.That((gear.CriticalHit, gear.DirectHit, gear.Determination, gear.SpellSpeed), Is.EqualTo((3024, 2198, 1892, 803)));
        Assert.That(CombatGear100.Find(25), Is.SameAs(gear));
        var hits = new List<uint>();
        driver.ObserveSettlement = hit =>
        {
            if (hit.SourceEntityId == player.EntityId && hit.HealthBefore > hit.HealthAfter &&
                scenario.DamageTargets.Any(boss => boss.EntityId == hit.TargetEntityId)) hits.Add(hit.ActionId);
        };
        DriveRecordedPlayer(game, driver);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            bool field = false;
            for (int i = 0; i < 3000 && !(field && hits.Contains(36989u)); i++)
            {
                fake.Frame(.04f, game.Tick);
                field |= player.FindStatus(737, player.GameObjectId) != null && player.FindStatus(738, player.GameObjectId) != null;
            }
            if (!field || !hits.Contains(36989u))
                TestContext.Out.WriteLine(string.Join("\n", ((TraceLog)(object)log).Lines.Where(line => line.Contains("[FruParty]") || line.Contains("[EdenPlayer")).TakeLast(30)) + "\nOriginal hits: " + string.Join(",", hits));
            Assert.That(field, Is.True, "The owner's actual Ley Lines and Circle of Power must both apply.");
            Assert.That(hits.Count(id => id == 3577), Is.GreaterThanOrEqualTo(6), string.Join(",", hits));
            Assert.That(hits, Does.Contain(36989u), "Flare Star must damage the original boss after earning six Astral Soul.");
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void EquippedPictomancerSpendsItsOwnStarryMuseOnTheOriginalBoss()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 42;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1080));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.CasterDps));
        Assert.That(driver.PlayerGear!.MedicineItem, Is.EqualTo(49237));
        var input = new FruPartyProfile.Input(0, player.Role, 7560, (int)EdenActor.Fatebreaker, 0);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input, 42), Is.True);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input with { Action = 7527 }, 42), Is.False);
        var hits = new List<uint>();
        bool earlyDamage = false, healedAfterFog = false;
        driver.ObserveSettlement = hit =>
        {
            if (hit.ActionId == 16534 && hit.TargetEntityId == player.EntityId && hit.HealthAfter > hit.HealthBefore &&
                game.Events.Elapsed is > 66 and < 72) healedAfterFog = true;
            if (scenario.PartyPreparation && hit.SourceEntityId == player.EntityId && hit.HealthBefore > hit.HealthAfter) earlyDamage = true;
            if (hit.SourceEntityId == player.EntityId && hit.HealthBefore > hit.HealthAfter &&
                scenario.DamageTargets.Any(boss => boss.EntityId == hit.TargetEntityId)) hits.Add(hit.ActionId);
        };
        DriveRecordedPlayer(game, driver);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            for (int i = 0; i < 3400 && !(hits.Contains(34681u) && hits.Count(id => id == 34688u) >= 2 && hits.Contains(34652u)); i++)
                fake.Frame(.04f, game.Tick);
            Assert.That(earlyDamage, Is.False);
            Assert.That(hits.FirstOrDefault(id => id != 7), Is.EqualTo(34688u), "The countdown Rainbow Drip must land on the original after pull");
            Assert.That(hits.Count(id => id == 34688u), Is.GreaterThanOrEqualTo(2), "The second Rainbow Drip requires five earned Hyperphantasia spends. Hits: " + string.Join(",", hits));
            Assert.That(hits, Does.Contain(34681u), "Star Prism requires an accepted Starry Muse");
            Assert.That(healedAfterFog, Is.True, "The returning D4 must be in range of Rapture before the image's spread.");
            Assert.That(hits, Does.Contain(34652u), "Water in Blue requires both earlier colours. Hits: " + string.Join(",", hits) + "\n" +
                string.Join("\n", ((TraceLog)(object)Plugin.Log).Lines.Where(l => l.Contains("[FruParty]") || l.Contains("Kill:") || l.Contains("Fail:")).TakeLast(28)));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public unsafe void SamuraiContinuesPastTheOpenerWithOnlyPresentedSenAndEarnedFollowUps()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 34;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var saved = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            var player = game.World.Party.Player!;
            var sen = 0;
            var kenki = 0;
            var clearedSen = false;
            var seenThree = false;
            ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
            {
                Assert.That(model.SourceActor.EntityId, Is.EqualTo(player.EntityId));
                var gauge = new FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager();
                AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.Project(&gauge, 34, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
                sen = System.Numerics.BitOperations.PopCount((uint)gauge.Samurai.SenFlags);
                kenki = gauge.Samurai.Kenki;
                seenThree |= sen == 3;
                clearedSen |= seenThree && sen == 0;
            };
            DriveRecordedPlayer(game, driver);
            var submit = driver.RequestPlayerInput!;
            driver.RequestPlayerInput = (action, source, target, cast) =>
            {
                bool Has(ushort status) => source.FindStatus(status, source.GameObjectId) != null;
                bool legal = action switch
                {
                    36966 => sen == 3 && Has(3856),
                    7487 => sen == 3 && !Has(3856),
                    36968 => Has(4218),
                    16486 => Has(4216),
                    36964 => kenki >= 50 && Has(3855),
                    _ => true,
                };
                return legal && submit(action, source, target, cast);
            };
            var landed = new List<uint>();
            driver.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == player.EntityId && hit.HealthBefore > hit.HealthAfter &&
                    scenario.DamageTargets.Any(boss => boss.EntityId == hit.TargetEntityId)) landed.Add(hit.ActionId);
            };
            for (int i = 0; i < 900; i++) fake.Frame(.04f, game.Tick);
            Assert.That(player.FindStatus(1299, player.GameObjectId)?.Stacks, Is.EqualTo(0),
                "The earned Fuka is present with the stackless status parameter used in combat.");
            Assert.That(landed.First(action => action != 7), Is.EqualTo(7481u), "Open on Gekko after the countdown Meikyo");
            Assert.That(landed, Does.Contain(36966u), "Spend the opening three Sen before the first 21s of combat");
            for (int i = 900; i < 4000; i++) fake.Frame(.04f, game.Tick);
            Assert.That(seenThree && clearedSen, Is.True, "Present and then spend all three Sen");
            foreach (var id in new uint[] { 36966, 36968, 7487, 16486, 36964 })
                Assert.That(landed, Does.Contain(id), string.Join(",", landed));
            Assert.That(landed.Skip(landed.IndexOf(36968) + 1), Does.Contain(36963u));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void EquippedNinjaPresentsEachConfirmedSignAndLandsTheOpeningSuiton()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            var player = game.World.Party.Player!;
            var presentedNinki = new List<decimal>();
            ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
            {
                Assert.That(model.SourceActor.EntityId, Is.EqualTo(player.EntityId));
                Assert.That(model.LocalGaugeProfile, Is.EqualTo(CombatNinja90Rotation.Level100));
                presentedNinki.Add(model.Resource("NINKI"));
            };
            DriveRecordedPlayer(game, driver);
            var submit = driver.RequestPlayerInput!;
            var attempts = new List<(uint, ushort)>();
            driver.RequestPlayerInput = (action, source, recipient, cast) =>
            {
                ushort signs = source.FindStatus(496, source.GameObjectId)?.Stacks ?? 0;
                attempts.Add((action, signs));
                if (action == 18806 && signs != 1 || action == 18807 && signs != 9 || action == 2271 && signs != 57) return false;
                return submit(action, source, recipient, cast);
            };
            var hits = new List<uint>();
            driver.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == player.EntityId && hit.HealthBefore > hit.HealthAfter &&
                    scenario.DamageTargets.Any(boss => boss.EntityId == hit.TargetEntityId)) hits.Add(hit.ActionId);
            };
            for (int i = 0; i < 580; i++) fake.Frame(.04f, game.Tick);
            Assert.That(attempts, Does.Contain((18806u, (ushort)1)));
            Assert.That(attempts, Does.Contain((18807u, (ushort)9)));
            Assert.That(attempts, Does.Contain((2271u, (ushort)57)));
            Assert.That(hits, Does.Contain(2271u));
            Assert.That(presentedNinki, Does.Contain(0m));
            Assert.That(presentedNinki.Any(value => value > 0), Is.True);
            foreach (uint id in new uint[] { 18806, 18807 })
                Assert.That(fake.BattleCharas.ActionEffects.Count(hit => hit.Source == player.EntityId && hit.Effect.ActionId == id), Is.EqualTo(1));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public unsafe void EquippedDancerCompletesPresentedStepsAndHitsBothOriginals()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 38;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = FruEncounterScenario.FromStage(EdenPhase.Both);
            game.StartScenario(scenario.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            var player = game.World.Party.Player!;
            int completed = 0, required = 0;
            uint nextStep = 0;
            ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
            {
                Assert.That(model.SourceActor.EntityId, Is.EqualTo(player.EntityId));
                var gauge = new FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager();
                AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.Project(&gauge, 38, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
                required = 0;
                while (required < 4 && gauge.Dancer.DanceSteps[required] != 0) required++;
                completed = gauge.Dancer.StepIndex;
                nextStep = completed < required ? 15998u + gauge.Dancer.DanceSteps[completed] : 0;
            };
            DriveRecordedPlayer(game, driver);
            var submit = driver.RequestPlayerInput!;
            driver.RequestPlayerInput = (action, source, target, cast) =>
                (action switch
                {
                    16006 => game.Events.Elapsed >= 6 && ReferenceEquals(target, game.World.Party.Get(PartyRole.MeleeDpsA)),
                    >= 15999 and <= 16002 => action == nextStep,
                    16192 => required == 2 && completed == required,
                    16196 => required == 4 && completed == required,
                    25790 => ReferenceEquals(target, source),
                    16009 => source.FindStatus(1820, source.GameObjectId) is { IsActive: true },
                    25791 => source.FindStatus(2699, source.GameObjectId) is { IsActive: true },
                    _ => true
                }) && submit(action, source, target, cast);
            var finishes = new HashSet<(uint Action, uint Target)>();
            driver.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == player.EntityId && hit.ActionId is 16192 or 16196 or 25790 or 16009 or 25791 && hit.HealthAfter < hit.HealthBefore &&
                    scenario.DamageTargets.Any(boss => boss.EntityId == hit.TargetEntityId)) finishes.Add((hit.ActionId, hit.TargetEntityId));
            };
            FruTestPull.FinishCountdown(fake, game, scenario);
            for (int i = 0; i < 1100; i++) fake.Frame(.04f, game.Tick);
            Assert.That(player.FindStatus(1823, player.GameObjectId)?.IsActive, Is.True);
            Assert.That(game.World.Party.Get(PartyRole.MeleeDpsA)!.FindStatus(1824, player.GameObjectId)?.IsActive, Is.True);
            Assert.That(finishes.Count(hit => hit.Action == 16192), Is.EqualTo(1));
            Assert.That(finishes.Count(hit => hit.Action == 16196), Is.EqualTo(2));
            Assert.That(finishes.Any(hit => hit.Action == 25790), Is.True);
            Assert.That(finishes.Any(hit => hit.Action == 16009), Is.True);
            Assert.That(finishes.Any(hit => hit.Action == 25791), Is.True);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void EquippedMachinistCanLandBlazingShotsAfterHyperchargeAtOracleCheckpoint()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 31;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = FruEncounterScenario.FromStage(EdenPhase.Oracle);
            game.StartScenario(scenario.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            var player = game.World.Party.Player!;
            DriveRecordedPlayer(game, driver);
            var submit = driver.RequestPlayerInput!;
            var accepted = new List<uint>();
            driver.RequestPlayerInput = (action, source, target, cast) =>
            {
                if (action == 36978 && source.FindStatus(2688, source.GameObjectId) == null) return false;
                if (!submit(action, source, target, cast)) return false;
                accepted.Add(action);
                return true;
            };
            var shots = 0;
            driver.ObserveSettlement = hit =>
            {
                if (hit.ActionId == 36978 && hit.SourceEntityId == player.EntityId && hit.HealthAfter < hit.HealthBefore &&
                    scenario.DamageTargets.Any(b => b.EntityId == hit.TargetEntityId)) shots++;
            };
            for (int i = 0; i < 2400 && shots < 5; i++) fake.Frame(.04f, game.Tick);
            Assert.That(accepted, Does.Contain(17209u));
            Assert.That(accepted.IndexOf(36978u), Is.GreaterThan(accepted.IndexOf(17209u)));
            Assert.That(shots, Is.GreaterThanOrEqualTo(5));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase((byte)34, 36966u, 49234u)]
    [TestCase((byte)41, 34640u, 49235u)]
    public void AlternateMeleeUsesItsOwnLevel100ActionsAndD2Assignments(byte job, uint finisher, uint medicine)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var saved = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var player = game.World.Party.Player!;
            var driver = FruPartyCombat.Of(game)!;
            Assert.That(player.Role, Is.EqualTo(PartyRole.MeleeDpsB));
            Assert.That(driver.PlayerGear!.MedicineItem, Is.EqualTo(medicine));
            var feint = new FruPartyProfile.Input(0, player.Role, 7549, (int)EdenActor.Fatebreaker, 0);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(feint, job), Is.True);
            Assert.That(FruPartyCombat.AcceptsAlternateRecording(feint with { Action = 24373 }, job), Is.False);
            DriveRecordedPlayer(game, driver);
            var landed = new List<uint>();
            while (scenario.DamageTargets.Count == 0 && game.Events.Elapsed < 18) fake.Frame(.04f, game.Tick);
            var boss = scenario.DamageTargets.Single();
            driver.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == player.EntityId && hit.TargetEntityId == boss.EntityId && hit.HealthBefore > hit.HealthAfter)
                    landed.Add(hit.ActionId);
            };
            for (int i = 0; i < 1650 && (!landed.Contains(finisher) || job == 41 && !landed.Contains(34645u)); i++) fake.Frame(.04f, game.Tick);
            Assert.That(landed, Does.Contain(finisher), string.Join(",", landed));
            if (job == 41)
            {
                Assert.That(landed, Does.Contain(34645u));
                var chain = landed.Where(id => id is >= 34606 and <= 34633 or >= 34640 and <= 34645).ToList();
                for (int i = 0; i < chain.Count; i++)
                {
                    if (chain[i] is >= 34640 and <= 34643)
                        Assert.That(i > 0 && chain[i - 1] == chain[i] - 13, Is.True, $"Unearned Legacy {chain[i]} at {i}: {string.Join(",", chain)}");
                    if (chain[i] == 34645)
                        Assert.That(chain.Take(i).TakeLast(2), Is.EqualTo(new uint[] { 34633, 34644 }));
                }
            }
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    // These checks require the recorded dancer and red mage, independent of the lobby recommendation.
    private static void WithRecordedOpening(Action<FakeGame, Game, FruEncounterScenario, FruPartyCombat> check)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(35, out var stats), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var driver = FruPartyCombat.Of(game)!;
            DriveRecordedPlayer(game, driver);
            check(fake, game, scenario, driver);
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void CountdownFinishersAndManaficationComboHitTheOriginalFatebreaker()
    {
        WithRecordedOpening((fake, game, scenario, driver) =>
        {
            var receipts = new List<CombatResolutionResult>();
            driver.ObserveSettlement = row => receipts.Add(row);
            for (int i = 0; i < 370; i++) fake.Frame(.04f, game.Tick);
            Assert.That(scenario.DamageTargets, Is.Empty);
            Assert.That(receipts.Any(r => r.ActionId is 16192 or 2271 or 45960), Is.False);
            // Resolution lands at 35.40 s, after the final accepted input and its animation.
            for (int i = 0; i < 540; i++) fake.Frame(.04f, game.Tick);
            var boss = scenario.DamageTargets.Single().GameObjectId.Id;
            var hits = receipts.Where(r => r.TargetEntityId == boss && r.AppliedDelta > 0 && r.HealthBefore - r.HealthAfter == r.AppliedDelta).ToArray();
            foreach (uint action in new uint[] { 16192, 2271, 16492, 36983, 45960, 45961, 45962, 16530, 25858 })
                Assert.That(hits.Count(r => r.ActionId == action), Is.EqualTo(1), $"Original boss hits for {action}");
            Assert.That(hits.Where(r => r.ActionId is >= 45960 and <= 45962).Select(r => r.SourceEntityId).Distinct(),
                Is.EquivalentTo(new[] { game.World.Party.Player!.GameObjectId.Id }));
        });
    }

    [Test]
    public void StandardFinishRefreshKeepsTheSameNinjaEarningEspritPastTheFirstMinute()
    {
        WithRecordedOpening((fake, game, _, driver) =>
        {
            CombatJobModelBridge? dancer = null;
            driver.ObserveRecordedInput = (input, model, _) => { if (input.Seat == PartyRole.PhysRangedDps) dancer = model; };
            for (int i = 0; i < 76 * 25; i++) fake.Frame(.04f, game.Tick);
            Assert.That(dancer?.DancePartner?.EntityId, Is.EqualTo(game.World.Party.Get(PartyRole.MeleeDpsA)!.EntityId));
            var earlier = dancer!.ObservedPartyActions;
            for (int i = 0; i < 26 * 25; i++) fake.Frame(.04f, game.Tick);
            var grants = dancer.ConfirmedPartyResourceGrants();
            Assert.That(grants.Any(g => g.Resource == "ESPRIT_TECHNICAL" && g.End > 76 && g.Start < 102), Is.False);
            Assert.That(grants.Where(g => g.Resource == "ESPRIT_PARTNER" && g.End > 102)
                .Any(g => g.Recipients.Count == 1 && g.Recipients[0] == dancer.DancePartner), Is.True);
            Assert.That(dancer.ObservedPartyActions, Is.GreaterThan(earlier));
        });
    }

    [Test]
    public void CountdownHardcastsHitTheSameOriginalAfterEngagement()
    {
        using var pull = FruOfflineParty.Start(1079);
        List<CombatResolutionResult> hits = [];
        FruPartyCombat.Of(Plugin.Game)!.ObserveSettlement = hits.Add;
        pull.Advance(350 - pull.Frame);
        var scenario = (FruEncounterScenario)Plugin.Game.ActiveScenario!;
        var original = scenario.CountdownTarget!;
        Assert.That(scenario.DamageTargets, Is.Empty);
        Assert.That(original.Health, Is.EqualTo(original.MaxHealth));
        Assert.That(Plugin.Game.World.Party.Get(PartyRole.ShieldHealer)!.Casting.ActionId, Is.EqualTo(25865));
        Assert.That(Plugin.Game.World.Party.Get(PartyRole.RegenHealer)!.Casting.ActionId, Is.EqualTo(25859));
        pull.Advance(375 - pull.Frame - 1);
        Assert.That(hits.Any(r => r.TargetEntityId == original.EntityId && r.AppliedDelta > 0), Is.False);
        pull.Advance(27);
        Assert.That(scenario.DamageTargets.Single(), Is.SameAs(original));
        var spells = hits.Where(r => r.TargetEntityId == original.EntityId && r.AppliedDelta > 0 &&
            r.ActionId is 25865 or 25859 or 25856).Select(r => r.ActionId);
        Assert.That(spells, Is.EquivalentTo(new uint[] { 25865, 25859, 25856 }));
    }

    [Test]
    public void OrdinaryRedMageSwordsRecoverBetweenRecordedAttacks()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var caster = game.World.Party.Get(PartyRole.CasterDps)!;
        caster.SetPosition(scenario.Boss.Position);
        var times = new Dictionary<uint, float>();
        int seen = log.Lines.Count;
        for (int i = 0; i < 850 && times.Count < 3; i++)
        {
            fake.Frame(.04f, game.Tick);
            while (seen < log.Lines.Count)
            {
                var line = log.Lines[seen++];
                if (!line.Contains("[EnemyAction] Cast:")) continue;
                foreach (var sword in new uint[] { 45960, 45961, 45962 })
                    if (line.Contains($"({sword}) by CasterDps")) times.TryAdd(sword, game.Events.Elapsed);
            }
        }
        Assert.That(times.Keys, Is.EquivalentTo(new uint[] { 45960, 45961, 45962 }));
        TestContext.Out.WriteLine($"Sword starts {times[45960]:F3}, {times[45961]:F3}, {times[45962]:F3}");
        Assert.That(times[45961] - times[45960], Is.InRange(1.46f, 1.80f));
        Assert.That(times[45962] - times[45961], Is.InRange(1.46f, 1.80f));
    }

    [Test]
    public void OpeningEngagementStillHitsWhenTheRedMageMovesAfterRelease()
    {
        using var pull = FruOfflineParty.Start(1079);
        var hits = new List<CombatResolutionResult>();
        FruPartyCombat.Of(Plugin.Game)!.ObserveSettlement = hits.Add;
        pull.Advance(700 - pull.Frame);
        var scenario = (FruEncounterScenario)Plugin.Game.ActiveScenario!;
        var target = scenario.DamageTargets.Single();
        var player = Plugin.Game.World.Party.Player!;
        var hit = hits.Single(r => r.SourceEntityId == player.EntityId && r.TargetEntityId == target.EntityId && r.ActionId == 16527);
        Assert.That(hit.AppliedDelta, Is.GreaterThan(0));
    }

    [Test]
    public void RecordedDarkMissionaryReachesNearbyPartyMembersAndExpires()
    {
        using var pull = FruOfflineParty.Start(1079);
        var party = Plugin.Game.World.Party;
        var tank = party.Get(PartyRole.MainTank)!;
        bool Covered(SimCharacter member) => member.FindStatus(1894, tank.GameObjectId) is { IsActive: true };
        pull.Advance(1500);
        Assert.That(party.AllMembers().Any(Covered), Is.False);
        for (int i = 0; i < 75 && !party.AllMembers().Any(m => m != tank && Covered(m)); i++) pull.Advance(1);
        var radius = CombatJobNativeData.LoadEmbedded().Action(16471)!.EffectRange;
        var expected = party.AllMembers().Where(m => System.Numerics.Vector3.Distance(m.Position, tank.Position) <=
            radius + m.HitboxRadius + tank.HitboxRadius).ToArray();
        Assert.That(expected.Length, Is.InRange(2, 7));
        Assert.That(party.AllMembers().Where(Covered), Is.EquivalentTo(expected));
        pull.Advance(390);
        Assert.That(party.AllMembers().Any(Covered), Is.False);
    }

    [Test]
    public void FreshNinjaUsurperPartyUsesItsSecondBurstAndReachesOracle()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(30, out var ninja), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = ninja.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Usurper);
        game.StartScenario(scenario.CreateRun(1079));
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            DriveRecordedPlayer(game, FruPartyCombat.Of(game)!);
            var bursts = new List<(EdenPhase Phase, uint Action)>();
            FruPartyCombat.Of(game)!.ObserveRecordedInput = (input, _, accepted) =>
            {
                if (accepted && input.Action is 7521 or 7520 or 16011)
                    bursts.Add((scenario.CombatPhase, input.Action));
            };
            var dancer = game.World.Party.Get(PartyRole.PhysRangedDps)!;
            var starfallHits = new HashSet<EdenPhase>();
            FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == dancer.EntityId && hit.ActionId == 25792 && hit.HealthAfter < hit.HealthBefore &&
                    scenario.DamageTargets.Any(actor => actor.EntityId == hit.TargetEntityId)) starfallHits.Add(scenario.CombatPhase);
            };
            while (game.Events.Elapsed < 320 && !game.Paused && scenario.CombatPhase is EdenPhase.Usurper or EdenPhase.Ice)
                fake.Frame(.04f, game.Tick);
            foreach (uint action in new uint[] { 7521, 7520, 16011 })
                Assert.That(bursts.Where(row => row.Action == action).Select(row => row.Phase),
                    Is.EqualTo(new[] { EdenPhase.Usurper, EdenPhase.Ice }), $"Uses of {action} across thaw");
            Assert.That(starfallHits, Is.EquivalentTo(new[] { EdenPhase.Usurper, EdenPhase.Ice }));
            Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Oracle));
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void SamuraiJointCheckpointShieldsThePartyBeforeFirstMornAfah()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 34;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = CombatGear100.Find(34)!.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Both);
        game.StartScenario(scenario.CreateRun(1079));
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            DriveRecordedPlayer(game, FruPartyCombat.Of(game)!);
            var combatStart = FruTestPull.FinishCountdown(fake, game, scenario);
            var heals = new HashSet<uint>();
            FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
            {
                if (game.Events.Elapsed - combatStart >= 76.3f && hit.ActionId == 37013 && hit.State == "applied" && hit.HealthAfter > hit.HealthBefore)
                    heals.Add(hit.TargetEntityId);
            };
            var impacts = new List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += batch => impacts.AddRange(batch.Where(hit => hit.ActionId == 40250));
            while (game.Events.Elapsed - combatStart < 85 && impacts.Count == 0) fake.Frame(.04f, game.Tick);
            Assert.That(impacts.Count, Is.EqualTo(8));
            Assert.That(impacts.All(hit => !hit.Protected && hit.HealthAfter > 0), Is.True);
            var caster = game.World.Party.Get(PartyRole.CasterDps)!;
            Assert.That(caster.Proxy!.ClassJob, Is.EqualTo(35));
            Assert.That(heals, Does.Contain(caster.Proxy.EntityId));
            var crystal = new List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += batch => crystal.AddRange(batch.Where(hit => hit.ActionId == 40298));
            while (game.Events.Elapsed - combatStart < 94) fake.Frame(.04f, game.Tick);
            Assert.That(caster.ConfirmedShieldHp, Is.Positive, "RDM needs a fresh shield after the previous stack.");
            while (game.Events.Elapsed - combatStart < 101 && crystal.Count == 0) fake.Frame(.04f, game.Tick);
            Assert.That(crystal.Count, Is.EqualTo(8));
            Assert.That(crystal.All(hit => !hit.Protected && hit.HealthAfter > 0), Is.True);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(EdenPhase.Fatebreaker)]
    [TestCase(EdenPhase.Usurper)]
    [TestCase(EdenPhase.Oracle)]
    [TestCase(EdenPhase.Pandora)]
    public void FixedPartySurvivesItsRecordedStageMechanic(EdenPhase stage)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(35, out var redMage), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = redMage.Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = stage == EdenPhase.Fatebreaker ? new FruEncounterScenario() : FruEncounterScenario.FromStage(stage);
        game.StartScenario(scenario.CreateRun(1079));
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            DriveRecordedPlayer(game, FruPartyCombat.Of(game)!);
            var receipts = new List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += receipts.AddRange;
            // Both the second mirror cones and Pandora's Box land after 105 s of combat.
            int lead = stage is EdenPhase.Usurper or EdenPhase.Pandora ? PullCountdown.Seconds : 0;
            int frames = stage == EdenPhase.Fatebreaker ? 4410 : 3000 + lead * 25;
            for (int i = 0; i < frames && scenario.CombatPhase == stage; i++) fake.Frame(.04f, game.Tick);
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
            if (stage == EdenPhase.Fatebreaker)
            {
                if (scenario.CombatPhase == EdenPhase.Fatebreaker)
                    Assert.That(receipts.Any(r => r.ActionId == 40169 && r.WorldTime > 160), Is.True);
                Assert.That(receipts.Any(r => r.HealthBefore > 0 && r.HealthAfter == 0), Is.False);
            }
            else if (stage == EdenPhase.Usurper)
            {
                var cones = receipts.Where(r => r.ActionId == 40206 && r.WorldTime > 100).ToArray();
                Assert.That(cones.Length, Is.EqualTo(16));
                Assert.That(cones.Select(r => r.ExecutionId).Distinct().Count(), Is.EqualTo(16));
                Assert.That(cones.GroupBy(r => r.Target.EntityId).Select(g => g.Count()), Is.EquivalentTo(Enumerable.Repeat(2, 8)));
            }
            else if (stage == EdenPhase.Pandora)
            {
                var whiteMage = game.World.Party.Get(PartyRole.RegenHealer)!;
                var misery = fake.Timeline.Rows.First(r => r["kind"] == "ability" && r["id"] == "16535");
                var hit = double.Parse(misery["t"], System.Globalization.CultureInfo.InvariantCulture);
                foreach (var (status, seat) in new[] { ("1822", PartyRole.PhysRangedDps), ("2599", PartyRole.MeleeDpsB) })
                {
                    var owner = game.World.Party.Get(seat)!.GameObjectId.ObjectId.ToString("X8");
                    var changes = fake.Timeline.Rows.Where(r => r["actor"] == whiteMage.GameObjectId.ObjectId.ToString("X8") &&
                        r["id"] == status && r["kind"] is "status_gain" or "status_lose" &&
                        double.Parse(r["t"], System.Globalization.CultureInfo.InvariantCulture) <= hit).ToArray();
                    Assert.That(changes, Is.Not.Empty);
                    Assert.That(changes[^1]["kind"], Is.EqualTo("status_gain"));
                    Assert.That(changes[^1]["target"], Is.EqualTo(owner));
                }
                var box = receipts.Where(r => r.ActionId == 40326).ToArray();
                Assert.That(box.Select(r => r.Target.Actor), Is.EquivalentTo(game.World.Party.AllMembers()));
                Assert.That(box.All(r => (r.WorldTime - lead) is > 114 and < 115 && r.HealthAfter > 0), Is.True);
                Assert.That(game.World.Party.LimitBreak.FilledBars, Is.Zero);
            }
            else
            {
                var buster = receipts.Where(r => r.ActionId == 40290).ToArray();
                Assert.That(buster.Select(r => r.Target.Actor), Is.EquivalentTo(new[]
                    { game.World.Party.Get(PartyRole.MainTank), game.World.Party.Get(PartyRole.OffTank) }));
                Assert.That(buster.Select(r => r.GlobalSequence).Distinct().Count(), Is.EqualTo(1));
                Assert.That(receipts.Count(r => r.ActionId == 40266 && r.HealthAfter > 0), Is.EqualTo(8));
            }
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test, Explicit("Export a full local Eden pull and its actual failure or success.")]
    public void ExportRecordedPartyPull()
    {
        var fake = FakeGame.Install();
        var job = checked((byte)TestContext.Parameters.Get("PlayerJob", 35));
        var stats = CombatGear100.For(job);
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var stage = TestContext.Parameters.Get("Stage", "Full");
        var (scenario, expected) = stage switch
        {
            "Full" => (new FruEncounterScenario(), EdenPhase.Clear),
            "FullThroughIce" => (new FruEncounterScenario(), EdenPhase.Oracle),
            "FullThroughOracle" => (new FruEncounterScenario(), EdenPhase.Both),
            "P2" => (FruEncounterScenario.FromStage(EdenPhase.Usurper), EdenPhase.Oracle),
            "Ice" => (FruEncounterScenario.FromStage(EdenPhase.Ice), EdenPhase.Oracle),
            "P3" => (FruEncounterScenario.FromStage(EdenPhase.Oracle), EdenPhase.Both),
            "P4" => (FruEncounterScenario.FromStage(EdenPhase.Both), EdenPhase.Pandora),
            "P4ThroughPandora" => (FruEncounterScenario.FromStage(EdenPhase.Both), EdenPhase.StagePracticeComplete),
            "P5" => (FruEncounterScenario.FromStage(EdenPhase.Pandora), EdenPhase.StagePracticeComplete),
            _ => throw new ArgumentException($"Unknown Eden starting stage {stage}")
        };
        var outPath = TestContext.Parameters.Get("Out") ?? throw new ArgumentException("Missing timeline output");
        using var vitals = File.CreateText(Path.ChangeExtension(outPath, ".health.csv"));
        vitals.WriteLine("time,seat,health,shield,x,z");
        var previous = new Dictionary<PartyRole, (uint Health, uint Shield)>();
        var firstDeaths = new Dictionary<PartyRole, float>();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var partnerJob = TestContext.Parameters.Get("RangedPartner", 0);
        var presets = NpcControlService.For(game);
        if (partnerJob != 0)
        {
            fake.Frame(.04f, game.Tick);
            presets.Configure((int)PartyRole.PhysRangedDps, "", partnerJob);
        }
        var casterJob = TestContext.Parameters.Get("CasterPartner", 0);
        var seed = TestContext.Parameters.Get("Seed", 1079);
        if (casterJob != 0)
        {
            fake.Frame(.04f, game.Tick);
            var seats = presets.PartySetup();
            var jobs = seats.Select(seat => seat.job).ToArray();
            jobs[(int)PartyRole.CasterDps] = casterJob;
            presets.SetPartySetup(new() { dutyId = "fru", playerJob = job, role = Array.FindIndex(seats, seat => seat.player),
                partyJobs = jobs, dancePartnerSeat = TestContext.Parameters.Get("DancePartnerSeat", -1) });
            game.StartScenario(new(scenario, presets.CreateEncounterParty(), 0, 0, seed));
        }
        else game.StartScenario(scenario.CreateRun(seed, presets.EdenRangedPartner));
        var original = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            using var settlements = File.CreateText(Path.ChangeExtension(outPath, ".settlements.csv"));
            settlements.WriteLine("time,phase,action,source,emitter,target,state,formula,nominal,applied,hpBefore,hpAfter");
            var driver = FruPartyCombat.Of(game)!;
            var player = game.World.Party.Player!;
            Assert.That(player.Proxy.ClassJob, Is.EqualTo(job));
            if (partnerJob != 0) Assert.That(game.World.Party.Get(PartyRole.PhysRangedDps)?.Proxy?.ClassJob, Is.EqualTo(partnerJob));
            TestContext.Out.WriteLine($"Level 100 job {job}, seat {player.Role}, seed {TestContext.Parameters.Get("Seed", 1079)}");
            using var inputs = File.CreateText(Path.ChangeExtension(outPath, ".inputs.csv"));
            inputs.WriteLine("time,phase,plannedMs,seat,action,requested,modelFault,shroud,soul,executioner,enshrouded,whiteMana,blackMana,manaStack,mudra,lemure,esprit,feathers,partyReactions,lilies,bloodLilies,ninki");
            driver.ObserveRecordedInput = (input, model, requested) =>
            {
                decimal Value(string key) => model?.Resource(key) ?? 0;
                inputs.WriteLine(FormattableString.Invariant($"{game.Events.Elapsed:F3},{scenario.CombatPhase},{input.TimeMs},{input.Seat},{input.Action},{requested},{model?.Faulted},{Value("SHROUD")},{Value("SOUL")},{Value("EXECUTIONER")},{Value("ENSHROUDED")},{Value("WHITE_MANA")},{Value("BLACK_MANA")},{Value("MANA_STACKS")},{Value("MUDRA_TRACKER")},{Value("LEMURE_SHROUD")},{Value("ESPRIT_GAUGE")},{Value("FEATHER_GAUGE")},{model?.ObservedPartyActions},{Value("LILLIES")},{Value("BLOOD_LILY")},{Value("NINKI")}"));
            };
            using var snapshots = TestContext.Parameters.Get("HitSnapshots") is { Length: > 0 } snapshotFile ? File.CreateText(snapshotFile) : null;
            driver.ObserveSettlement = r =>
            {
                if (snapshots != null && r.CalculationSteps != null && r.AppliedDelta != 0)
                    snapshots.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { time = game.Events.Elapsed, phase = scenario.CombatPhase.ToString(),
                        r.SourceEntityId, r.TargetEntityId, r.ActionId, r.AppliedDelta, r.CalculationSteps }));
                settlements.WriteLine(FormattableString.Invariant(
                $"{game.Events.Elapsed:F3},{scenario.CombatPhase},{r.ActionId},{r.SourceEntityId:X8},{r.NativeEmitterEntityId:X8},{r.TargetEntityId:X8},{r.State},{r.FormulaRevision},{r.NominalAmount},{r.AppliedDelta},{r.HealthBefore},{r.HealthAfter}"));
            };
            DriveRecordedPlayer(game, driver);
            SimEnemy? originalPandora = null;
            Dictionary<int, long>? damageBeforePandora = null;
            for (var i = 0; i < 1400 * 25; i++)
            {
                fake.Frame(.04f, game.Tick);
                if (originalPandora == null && scenario.CombatPhase == EdenPhase.Pandora)
                {
                    // The damage meter is cumulative across the pull, including previous limit breaks.
                    damageBeforePandora ??= game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows
                        .ToDictionary(row => row.role, row => (long)row.damage);
                    originalPandora = scenario.DamageTargets.SingleOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Pandora);
                }
                if (i % 125 == 0) TestContext.Out.WriteLine($"{game.Events.Elapsed:F1} {scenario.CombatPhase} {game.World.Party.ActiveMembers().Count()} alive {string.Join(',', scenario.DamageTargets.Select(e => e.Health))}");
                foreach (var (seat, member) in game.World.Party.FilledSlots())
                {
                    if (member.Health == 0) firstDeaths.TryAdd(seat, game.Events.Elapsed);
                    var latest = (member.Health, member.ConfirmedShieldHp);
                    if (previous.TryGetValue(seat, out var last) && last == latest) continue;
                    previous[seat] = latest;
                    vitals.WriteLine(FormattableString.Invariant($"{game.Events.Elapsed:F3},{seat},{latest.Health},{latest.ConfirmedShieldHp},{member.Position.X:F2},{member.Position.Z:F2}"));
                }
                if (game.Paused || scenario.CombatPhase == expected || scenario.CombatPhase is EdenPhase.Wipe or EdenPhase.Clear or EdenPhase.StagePracticeComplete) break;
            }
            bool victory = scenario.CombatPhase == expected && expected is EdenPhase.Clear or EdenPhase.StagePracticeComplete;
            if (victory)
            {
                Assert.That(originalPandora?.Health, Is.EqualTo(0u));
                var meter = game.World.SimEvents.Meter.Capture(game.Events.Elapsed);
                long PandoraDamage(Moniqi.Control.Protocol.DamageMeterRow row) => row.damage - damageBeforePandora!.GetValueOrDefault(row.role);
                Assert.That(PandoraDamage(meter.rows.Single(row => row.player && row.job == job)), Is.Positive,
                    "The selected player must damage the original Pandora on its own job.");
                var partyDamage = meter.rows.Where(row => row.role != 8).Sum(PandoraDamage);
                var limitDamage = meter.rows.Where(row => row.role == 8).Sum(PandoraDamage);
                TestContext.Out.WriteLine(FormattableString.Invariant($"Pandora defeated at {game.Events.Elapsed:F3}. Party {partyDamage}, limit break {limitDamage}, meter {meter.seconds:F3} seconds."));
                Assert.That(meter.finished, Is.True);
                Assert.That(partyDamage + limitDamage, Is.EqualTo((long)FruEncounterRules.Maximum(EdenActor.Pandora)));
                driver.RequestPlayerInput = (action, _, _, _) => throw new AssertionException($"Action {action} requested after the victory receipt.");
                driver.RequestPlayerField = (action, _, _, _) => throw new AssertionException($"Ground action {action} requested after the victory receipt.");
                for (int frame = 0; frame < 1500; frame++)
                {
                    fake.Frame(.04f, game.Tick);
                    if (stage == "Full" ? game.LastRun?.Status == SessionStatus.Succeeded :
                        fake.Timeline.Rows.Any(row => row["kind"] == "bgm" && row["id"] == "18")) break;
                }
            }
            fake.Timeline.Write(outPath);
            foreach (var (seat, time) in firstDeaths) TestContext.Out.WriteLine($"First death for {seat} at world {time:F3}");
            foreach (var line in log.Lines.Where(line => line.Contains("[FruMedicine]") || line.Contains("[FruFragment]") || line.Contains("[FruPandoraEntry]"))) TestContext.Out.WriteLine(line);
            foreach (var issue in game.LastRun!.Issues) TestContext.Out.WriteLine(issue);
            foreach (var warning in log.Warnings.Distinct().Take(120)) TestContext.Out.WriteLine(warning);
            Assert.That(scenario.CombatPhase, Is.EqualTo(expected), $"{stage} started at {scenario.StartingPhase}");
            Assert.That(game.GodMode, Is.False);
            Assert.That(firstDeaths, Is.Empty, "Every fixed-party stage must reach its boundary with eight survivors throughout.");
            if (victory)
            {
                Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "bgm" && row["id"] == "18"), Is.EqualTo(1));
                Assert.That(AnoMech.Control.GameRuntimeControlAdapter.DutyComplete(scenario, game.LastRun?.Status),
                    Is.EqualTo(stage == "Full"), "The console must report the actual settled session outcome.");
            }
            if (stage is "FullThroughIce" or "FullThroughOracle")
            {
                Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
                if (stage == "FullThroughIce")
                    Assert.That(scenario.DamageTargets.Single().BNpcBaseId, Is.EqualTo((uint)EdenActor.Oracle));
                else
                {
                    Assert.That(scenario.DamageTargets.Select(enemy => enemy.BNpcBaseId), Does.Contain((uint)EdenActor.JointUsurper));
                    Assert.That(game.World.Children.OfType<SimEnemy>().Count(enemy => enemy.BNpcBaseId == (uint)EdenActor.JointOracle && enemy.IsAlive()), Is.EqualTo(1));
                }
            }
        }
        finally { DebugBotControl.Enabled = original; }
    }

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void LightRampantPartyClearsBothOrbWavesAndBanish(bool northFirst, bool pairs)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var block = new FruP2LightRampantScenario();
        var settings = (FruP2LightRampantStateOverrides)block.SettingsOverrides;
        settings.NorthOrbsFirst = northFirst;
        settings.Pairs = pairs;
        bool previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.StartScenario(new(block, FruRecordedParty.Create(), 0, 0, 1077));
            for (int frame = 0; frame < 1000; frame++) fake.Frame(.04f, game.Tick);
            var hits = fake.Timeline.Rows.Where(row => row["kind"] == "ability").ToArray();
            var orbs = hits.Where(row => row["id"] == "40219").ToArray();
            Assert.That(orbs, Has.Length.EqualTo(6));
            Assert.That(orbs.All(row => row["detail"].StartsWith("hits=0")), Is.True);
            var banish = hits.Where(row => row["id"] == (pairs ? "40222" : "40223")).ToArray();
            Assert.That(banish, Has.Length.EqualTo(pairs ? 4 : 8));
            Assert.That(banish.All(row => row["detail"].StartsWith(pairs ? "hits=2 " : "hits=1 ")), Is.True);
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SaltAndDarknessHitsOnlyInsideTheOriginalField(bool leaveField)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        var boss = scenario.Boss;
        var field = new System.Numerics.Vector3(-8, 0, 0);
        var away = new System.Numerics.Vector3(12, 0, 0);
        player.SetPosition(field);
        boss.SetPosition(field);
        void Advance(int frames) { for (int i = 0; i < frames; i++) fake.Frame(.04f, game.Tick); }
        void Press(uint id, ushort sequence)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                id, player.GameObjectId.Id, SourceSequence: sequence);
            FruPartyCombat.Of(game)!.AcceptPlayer(input);
            Assert.That(FruPartyCombat.Of(game)!.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        }
        Advance(1);
        Press(3639, 411);
        Advance(50);
        player.SetPosition(away);
        if (leaveField) boss.SetPosition(away);
        Advance(1);
        Press(25755, 412);
        Advance(35);
        var hits = scenario.Damage.Where(h => h.ActionId == 25756 && h.Source?.Actor == player && h.Target.Actor == boss && h.ActualDelta > 0);
        Assert.That(hits.Count(), Is.EqualTo(leaveField ? 0 : 1));
    }

    [Test]
    public void EquippedDragoonSnapshotsPartyAndEnemyBuffsOnceForDirectAndPeriodicDamage()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var encounter = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(encounter, FruRecordedParty.Create(38), null, 0, 1079));
        for (int i = 0; i < 250; i++) fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        var dancer = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        var ninja = game.World.Party.Get(PartyRole.MeleeDpsA)!;
        var driver = FruPartyCombat.Of(game)!;
        var direct = FruDragoonPlayer.AttackSnapshot(1, 400, 1, 1, .1, false);
        var periodic = FruDragoonPlayer.SpringSnapshot(1, 1, .1);
        Assert.That(player.Proxy!.ClassJob, Is.EqualTo(22));
        Assert.That(player.Proxy.Level, Is.EqualTo(100));
        player.RemoveStatus(1825, dancer.GameObjectId);
        encounter.Boss.RemoveStatus(3849, ninja.GameObjectId);
        var before = driver.SnapshotDragoonPartyEffects(direct, player, encounter.Boss);
        player.AddStatus(1825, 10, 1, true, dancer.GameObjectId);
        player.AddStatus(786, 10, 1, true, player.GameObjectId);
        encounter.Boss.AddStatus(3849, 10, 1, true, ninja.GameObjectId);
        var buffed = driver.SnapshotDragoonPartyEffects(direct, player, encounter.Boss);
        var dot = driver.SnapshotDragoonPartyEffects(periodic, player, encounter.Boss);
        Assert.That(buffed.CriticalRateBonus, Is.EqualTo(before.CriticalRateBonus + .2m));
        Assert.That(buffed.DirectRateBonus, Is.EqualTo(before.DirectRateBonus + .2m));
        Assert.That(buffed.Factors.Count, Is.EqualTo(before.Factors.Count + 1));
        Assert.That(dot.Factors, Is.EqualTo(buffed.Factors));
        var rolls = new CombatHitRolls(.99m, .99m, 1m);
        Assert.That(FruDragoonPlayer.DirectDamage(buffed, rolls).Amount, Is.GreaterThan(FruDragoonPlayer.DirectDamage(before, rolls).Amount));
        encounter.Boss.RemoveStatus(3849, ninja.GameObjectId);
        var after = driver.SnapshotDragoonPartyEffects(periodic, player, encounter.Boss);
        Assert.That(FruDragoonPlayer.SpringDamage(dot, rolls), Is.GreaterThan(FruDragoonPlayer.SpringDamage(after, rolls)));
    }

    [Test]
    public void AbsoluteZeroAllowsOnlyFullPartyHealingSlotsBeforeTheHpCheckIsMet()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var encounter = new Training { CombatPhase = EdenPhase.Usurper };
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(encounter, FruRecordedParty.Create(38), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var heal = new FruPartyProfile.Input(0, PartyRole.RegenHealer, 37010, 0, 0);
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal, out _), Is.False);
        encounter.Boss.Cast(40224);
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal, out var original), Is.True);
        Assert.That(original, Is.SameAs(encounter.Boss));
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal with { Action = 16534 }, out _), Is.True);
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal with { Action = 37011 }, out _), Is.False);
        var patient = game.World.Party.Get(PartyRole.CasterDps)!;
        patient.ApplyDamage(1000, 40176);
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal, out _), Is.False);
        patient.ApplyHealing(1000);
        encounter.Boss.ApplyDamage(encounter.Boss.Health - encounter.Boss.MaxHealth / 5, 25859);
        Assert.That(driver.MayUseAbsoluteZeroAttack(heal, out _), Is.False);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ManualDragoonSurvivesCrystalRays(bool takeFirstStorm, bool changeRayBait)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = FruDragoonPlayer.Gear.Hp;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        // Keep the south crystal alive through the third snapshot on the baseline damage clock.
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { AiDamageBonusPercent = 0 });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Ice);
        game.StartScenario(scenario.CreateRun(1079));
        float start = FruTestPull.FinishCountdown(fake, game, scenario);
        var player = game.World.Party.Player!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.MeleeDpsB));
        player.SetPosition(new System.Numerics.Vector3(0, 0, 2));
        var heals = new List<string>();
        float? rescuedAt = null;
        FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
        {
            if (hit.TargetEntityId == player.EntityId && hit.HealthAfter > hit.HealthBefore)
            {
                heals.Add($"{game.Events.Elapsed:F2} {hit.ActionId}: {hit.HealthBefore}->{hit.HealthAfter}");
                if (hit.ActionId == 140 && hit.HealthAfter == player.MaxHealth) rescuedAt ??= game.Events.Elapsed - start;
            }
        };
        var health = new List<string>();
        while (game.Events.Elapsed - start < (changeRayBait ? 61.9f : 48f))
        {
            float t = game.Events.Elapsed - start;
            if (t >= 20)
            {
                float leaveFirstBait = takeFirstStorm ? 35.2f : 32.4f;
                // D2 baits the southern light. Leave each ray pool after it snapshots.
                float x = t < leaveFirstBait && takeFirstStorm ? -2.1f :
                    t < leaveFirstBait || t >= 35.7f && t < 39.6f ? -3.6f : 3.6f;
                player.SetPosition(changeRayBait && t >= 42f ? System.Numerics.Vector3.Zero :
                    t >= 46.8f ? new(0, 0, 10) : t >= 44.7f ? new(-4, 0, 15) :
                    t >= 42.65f ? new(0, 0, 18.8f) : new(x, 0, 16));
            }
            uint before = player.Health;
            fake.Frame(.04f, game.Tick);
            if (t >= 34 && before != player.Health) health.Add($"{t:F2} {before}->{player.Health}");
        }
        var hits = log.Lines.Where(line => line.Contains("[EnemyAction] Resolve:") && line.Contains("target(s):") &&
            line.Split("target(s):")[1].Contains("MeleeDpsB")).ToArray();
        string evidence = string.Join("\n", heals.Concat(health).Concat(hits.Where(l => l.Contains("Ray") || l.Contains("Storm"))));
        TestContext.Out.WriteLine(evidence);
        Assert.That(hits.Count(line => line.Contains("Hiemal Storm")), Is.EqualTo(takeFirstStorm ? 1 : 0), evidence);
        Assert.That(hits.Count(line => line.Contains("Hiemal Ray")), Is.EqualTo(changeRayBait ? 0 : 3), evidence);
        if (changeRayBait)
        {
            var receiver = game.World.Party.Get(PartyRole.RegenHealer)!;
            Assert.That(log.Lines.Count(line => line.Contains("[EnemyAction] Resolve: Hiemal Ray") &&
                line.Contains("target(s): RegenHealer")), Is.EqualTo(3));
            Assert.That(receiver.IsAlive() && !receiver.HasStatus(2951), Is.True,
                "A transferred ray takes priority over the old ice return until the pools are clear.");
        }
        if (takeFirstStorm) Assert.That(rescuedAt, Is.InRange(38.66f, 42.39f), evidence);
        else Assert.That(rescuedAt, Is.Null, evidence);
        Assert.That(player.IsAlive(), Is.True, evidence);
    }

    [Test]
    public void AssignedAdloquiumGetsSwiftcastAndDeploysToTheDps()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = FruDragoonPlayer.Gear.Hp;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new FruEncounterScenario();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(scenario.CreateRun(1079, 38));
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            DriveRecordedPlayer(game, FruPartyCombat.Of(game)!);
            Assert.That(game.World.Party.Player!.Role, Is.EqualTo(PartyRole.MeleeDpsB));
            var caster = game.World.Party.Get(PartyRole.CasterDps)!;
            var dragoon = game.World.Party.Player!;
            for (int frame = 0; frame < 3100; frame++) fake.Frame(.04f, game.Tick);
            int start = log.Lines.Count;
            var scholar = game.World.Party.Get(PartyRole.ShieldHealer)!;
            bool bothShielded = false;
            for (int frame = 0; frame < 385; frame++)
            {
                int previous = log.Lines.Count;
                fake.Frame(.04f, game.Tick);
                for (int line = previous; line < log.Lines.Count; line++)
                {
                    if (!log.Lines[line].Contains("[EnemyAction] Resolve: Deployment Tactics")) continue;
                    bothShielded = caster.FindStatus(297, scholar.GameObjectId) != null &&
                        dragoon.FindStatus(297, scholar.GameObjectId) != null;
                }
            }
            var casts = log.Lines.Skip(start).Where(line => line.Contains("[EnemyAction] Cast:") && line.Contains("by ShieldHealer")).ToList();
            int swift = casts.FindIndex(line => line.Contains("(7561)"));
            int adlo = casts.FindIndex(line => line.Contains("(185)") && line.Contains("castSeconds=0.00"));
            int spread = casts.FindIndex(line => line.Contains("(3585)"));
            Assert.That(swift >= 0 && adlo > swift && spread > adlo, Is.True, string.Join("\n", casts.Concat(log.Lines.Where(l => l.Contains("Kill:") || l.Contains("[FruParty]") || l.Contains("Fail:")).TakeLast(28))));
            Assert.That(bothShielded && caster.IsAlive() && dragoon.IsAlive(), Is.True,
                $"both shielded={bothShielded}, RDM HP={caster.Health}, DRG HP={dragoon.Health}\n" +
                string.Join("\n", log.Lines.Where(l => l.Contains("Kill:") || l.Contains("gets status 297") || l.Contains("Resolve: Deployment")).TakeLast(28)));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [TestCase(19.9f, false)]
    [TestCase(20f, true)]
    [TestCase(22.02f, true)]
    public void EdenBoundaryChecksDancersClientContact(float radius, bool dies)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(new Training(), FruRecordedParty.Create(38), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var dancer = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        var inside = dancer.Position;
        dancer.Proxy!.SetPos(game.World.Coordinates.ToGlobal(new System.Numerics.Vector3(radius, 0, 0)), 0);
        game.World.Children.OfType<AnoMech.Core.Map.SimArenaBoundary>().Single().Tick(.04f);
        Assert.That(dancer.Position, Is.EqualTo(inside));
        Assert.That(dancer.Dead, Is.EqualTo(dies));
    }

    [Test]
    public void ScholarCoversBurnishedGloryWithADancerPartner()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var encounter = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(encounter, FruRecordedParty.Create(38), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var party = game.World.Party;
        var scholar = party.Get(PartyRole.ShieldHealer)!;
        var caster = party.Get(PartyRole.CasterDps)!;
        Assert.That(party.Get(PartyRole.PhysRangedDps)!.Proxy!.ClassJob, Is.EqualTo(38));
        caster.SetPosition(scholar.Position);
        Assert.That(caster.ConfirmedShieldHp, Is.Zero);
        encounter.Boss.Cast(40170);
        var packets = fake.BattleCharas.ActionEffects;
        int start = packets.Count;
        for (int i = 0; i < 175; i++) fake.Frame(.04f, game.Tick);
        Assert.That(packets.Skip(start).Any(p => p.Source == scholar.EntityId && p.Effect.ActionId == 37013 &&
            p.Effect.Targets!.Any(t => t.Id.Id == caster.GameObjectId.Id)), Is.True);
    }

    [TestCase(22f, true)]
    [TestCase(27f, false)]
    public void EdenDancerCascadeUsesItsWeaponRange(float gap, bool inRange)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 38;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        var target = scenario.Boss;
        target.SetPosition(new System.Numerics.Vector3(-14, 0, 0));
        player.SetPosition(target.Position + System.Numerics.Vector3.UnitX * (target.HitboxRadius + player.HitboxRadius + gap));
        fake.Frame(.04f, game.Tick);
        var action = new PlayerAction(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 15989, target.GameObjectId.Id, SourceSequence: 411);
        var driver = FruPartyCombat.Of(game)!;
        Assert.That(driver.OwnsPlayerAction(action), Is.True);
        Assert.That(driver.Metadata(player, action.ActionId)?.Range, Is.EqualTo(25f));
        driver.AcceptPlayer(action);
        var response = driver.ReleasePlayer(action);
        Assert.That(response, Is.EqualTo(inRange ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain),
            $"caster={player.Position} alive={player.IsAlive()} target={target.Position} alive={target.IsAlive()} warnings={string.Join(" / ", ((TraceLog)(object)Plugin.Log).Warnings)}");
        for (int i = 0; i < 50; ++i) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(hit => ReferenceEquals(hit.Source?.Actor, player) && ReferenceEquals(hit.Target.Actor, target) &&
            hit.ActionId == 15989 && hit.ActualDelta > 0), Is.EqualTo(inRange ? 1 : 0));
    }

    [Test]
    public void ManualSummonerDealsDamageThroughItsOwnSolarBahamut()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var arena = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var player = game.World.Party.Player!;
        player.SetPosition(arena.Boss.Position);
        var driver = FruPartyCombat.Of(game)!;
        var receipts = new List<CombatResolutionResult>();
        driver.ObserveSettlement = receipts.Add;
        ushort sequence = 600;
        void Frames(int count) { for (int i = 0; i < count; i++) fake.Frame(.04f, game.Tick); }
        void Cast(uint action, SimCharacter target, float duration)
        {
            var input = new PlayerAction(duration > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, duration, ++sequence);
            driver.AcceptPlayer(input);
            Frames((int)(duration * 25));
            Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{action} {string.Join("\n", log.Warnings)}");
        }
        Cast(25798, player, 1.5f);
        Frames(80);
        Cast(36992, arena.Boss, 0);
        Frames(24);
        Cast(36998, arena.Boss, 0);
        Frames(350);
        var damage = receipts.Where(hit => hit.SourceEntityId == player.EntityId && hit.TargetEntityId == arena.Boss.EntityId &&
            hit.NativeEmitterEntityId != 0 && hit.NativeEmitterEntityId != player.EntityId && hit.HealthAfter < hit.HealthBefore).ToArray();
        Assert.That(damage.Count(hit => hit.ActionId == 36993), Is.EqualTo(4), string.Join("\n", log.Warnings));
        Assert.That(damage.Count(hit => hit.ActionId == 36999), Is.EqualTo(1));
        Assert.That(damage.Select(hit => hit.NativeEmitterEntityId).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public unsafe void AutomaticPlayerSummonerWithoutInnCarbuncleExecutesFullDemiThreePrimalsBahamutAndPhoenixCycle()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previousBot = DebugBotControl.Enabled;
        var buddy = new FFXIVClientStructs.FFXIV.Client.Game.UI.Buddy.BuddyMember
        {
            EntityId = 0xE0000000,
            DataId = 0
        };
        byte order = 0;
        byte stance = 0;
        var gauge = new FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager();
        try
        {
            var arena = new Training();
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
            fake.Frame(.04f, game.Tick);
            var bossActor = fake.BattleCharas.ActorAt(arena.Boss.Proxy!.Slot)!;
            bossActor.MaxHealth = 200_000_000;
            bossActor.Health = 200_000_000;
            var player = game.World.Party.Player!;
            player.SetPosition(arena.Boss.Position);
            foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>())
                npc.AiEnabled = false;

            ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
            {
                if (model.SourceActor.EntityId != player.EntityId) return;
                var localGauge = new FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager();
                AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.Project(&localGauge, 27, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
                gauge = localGauge;
                var lookup = fake.BattleCharas.ReadOwnedPets(player.EntityId)?.FirstOrDefault();
                var hasOwned = model.Summons is [{ State: "pending" or "ready" }];
                var localBuddy = buddy;
                AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.SyncSummonerBuddyPetBuffer(&localBuddy, ref order, ref stance, player.EntityId, lookup,
                    149191, 149191, model.Snapshot, model.LocalGaugeProfile, hasOwned);
                buddy = localBuddy;
                fake.BattleCharas.PetContext = new(player.EntityId, lookup, true, buddy.EntityId, buddy.DataId, order, stance,
                    "test", AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.IsMirroredArenaBuddyPet(player.EntityId, buddy.EntityId));
            };

            var driver = FruPartyCombat.Of(game)!;
            DriveRecordedPlayer(game, driver);
            var submit = driver.RequestPlayerInput!;
            var pressed = new List<uint>();
            var rejected = new List<string>();
            float busyUntil = 0f;

            driver.RequestPlayerInput = (action, source, target, castSeconds) =>
            {
                if (!ReferenceEquals(source, player) || game.Events.Elapsed < busyUntil) return false;
                var flags = gauge.Summoner.AetherFlags;
                var demiBits = flags & (FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.PhoenixPrimed |
                                        FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.SolarBahamutFirstPrimed);
                bool legal = action switch
                {
                    36992 => (flags & FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.SolarBahamutFirstPrimed) != 0 && buddy.DataId == 23,
                    7427 => demiBits == 0 && buddy.DataId == 23,
                    25831 => demiBits == FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.PhoenixPrimed && buddy.DataId == 23,
                    25838 => (flags & FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.IfritReady) != 0 && buddy.DataId == 23,
                    25839 => (flags & FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.TitanReady) != 0 && buddy.DataId == 23,
                    25840 => (flags & FFXIVClientStructs.FFXIV.Client.Game.Gauge.AetherFlags.GarudaReady) != 0 && buddy.DataId == 23,
                    36994 or 36996 or 36998 => gauge.Summoner.SummonTimer > 0 && buddy.DataId == 46,
                    25820 or 3582 or 7429 => gauge.Summoner.SummonTimer > 0 && buddy.DataId == 10,
                    16514 or 16516 or 25830 => gauge.Summoner.SummonTimer > 0 && buddy.DataId == 14,
                    _ => true
                };
                if (!legal)
                {
                    rejected.Add($"{action}@data={buddy.DataId}/flags={(int)flags}/timer={gauge.Summoner.SummonTimer}");
                    return false;
                }
                if (!submit(action, source, target, castSeconds)) return false;
                pressed.Add(action);
                busyUntil = game.Events.Elapsed + (castSeconds > 0f ? castSeconds + 0.1f : 0.6f);
                return true;
            };

            DebugBotControl.Enabled = true;
            for (int i = 0; i < 5000; i++) fake.Frame(.04f, game.Tick);

            Assert.That(rejected, Is.Empty, $"Native Summoner resource/pet rejections: {string.Join(", ", rejected)}");
            Assert.That(pressed.Count(a => a == 25798), Is.EqualTo(1), "Summon Carbuncle must be cast once");
            Assert.That(pressed.Count(a => a == 36992), Is.GreaterThanOrEqualTo(2), $"Expected >=2 Summon Solar Bahamut in 200s: {string.Join(",", pressed)}");
            Assert.That(pressed, Does.Contain(36998u), "Enkindle Solar Bahamut");
            Assert.That(pressed, Does.Contain(36996u), "Sunflare");
            Assert.That(pressed.Count(a => a == 36994), Is.GreaterThanOrEqualTo(12), "Each 15s Solar Bahamut window must land 6 Umbral Impulses");
            Assert.That(pressed.Count(a => a == 25820), Is.EqualTo(6), "15s Bahamut window must land 6 Astral Impulses");
            Assert.That(pressed, Does.Contain(25839u), "Summon Titan II");
            Assert.That(pressed, Does.Contain(25836u), "Mountain Buster");
            Assert.That(pressed, Does.Contain(25838u), "Summon Ifrit II");
            Assert.That(pressed, Does.Contain(25835u), "Crimson Cyclone");
            Assert.That(pressed, Does.Contain(25885u), "Crimson Strike");
            Assert.That(pressed, Does.Contain(25840u), "Summon Garuda II");
            Assert.That(pressed, Does.Contain(25837u), "Slipstream");
            Assert.That(pressed, Does.Contain(7427u), "Summon Bahamut");
            Assert.That(pressed, Does.Contain(7429u), "Enkindle Bahamut");
            Assert.That(pressed, Does.Contain(3582u), "Deathflare");
            Assert.That(pressed, Does.Contain(25820u), "Astral Impulse");
            Assert.That(pressed, Does.Contain(25831u), "Summon Phoenix");
            Assert.That(pressed, Does.Contain(16516u), "Enkindle Phoenix");
            Assert.That(pressed, Does.Contain(16514u), "Fountain of Fire");

            var restored = buddy;
            AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&restored, ref order, ref stance, null);
            buddy = restored;
            Assert.That(buddy.EntityId, Is.EqualTo(0xE0000000u));
            Assert.That(buddy.DataId, Is.Zero);
        }
        finally
        {
            var restored = buddy;
            AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&restored, ref order, ref stance, null);
            buddy = restored;
            DebugBotControl.Enabled = previousBot;
        }
    }

    [Test]
    public void SolarBahamutInheritsTheOwnersSnapshottedMedicineBeforePetScaling()
    {
        var stats = CombatGear100.Find(27)!;
        var profile = CombatGear100.Numeric(stats);
        var owner = CombatGear100.SummonerOwner;
        var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
        var medicine = new CombatMedicineProfile(profile, attributes, 27, stats.MedicineItem);
        var input = new CombatHitInput(CombatHitSettlement.Level100, 1, "pet", 160, 0, 160, [], 1, 0, 0,
            false, false, true, true, true, false, false, 0, 1, 1.803, attributes, Pet: new("summoner", 36993));
        var rolls = new CombatHitRolls(.99m, .99m, 1);
        var plain = CombatSmnPetSettlement.RecordedDamage(profile, owner, input, rolls, 100, medicine);
        var dosed = input with { TinctureRequiresAttributeProfile = true };
        var boosted = CombatSmnPetSettlement.RecordedDamage(profile, owner, dosed, rolls, 100, medicine);
        var bonus = medicine.BoostedNumeric.MainStat - profile.MainStat;
        Assert.That(plain.Steps["petMainStatBeforeScalar"], Is.EqualTo(profile.BaseMain + owner.BaseAndGear - owner.OwnerBase));
        Assert.That(boosted.Steps["petMainStatBeforeScalar"], Is.EqualTo(plain.Steps["petMainStatBeforeScalar"] + bonus));
        Assert.That(boosted.Steps["medicineMainStatBonus"], Is.EqualTo(bonus));
        Assert.That(boosted.Amount, Is.GreaterThan(plain.Amount));
        Assert.Throws<InvalidOperationException>(() => CombatSmnPetSettlement.RecordedDamage(profile, owner, dosed, rolls, 100));
    }

    [Test]
    public void ManualSageRecoversOneAdderstingWhenAnAllyBarrierIsConfirmedBroken()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 40;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var model = driver.Model(player)!;
        var ally = game.World.Party.Get(PartyRole.MainTank)!;
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        player.SetPosition(scenario.Boss.Position);
        ally.SetPosition(player.Position);
        ushort sequence = 0;
        void Press(string key, SimCharacter target)
        {
            var action = model.ActionByKey(key)!;
            Assert.That(action.Ready, Is.True, key);
            var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                action.ActionId, target.GameObjectId.Id, 0, ++sequence);
            driver.AcceptPlayer(input);
            Assert.That(driver.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned), string.Join("\n", log.Warnings));
            for (int i = 0; i < 80; i++) fake.Frame(.04f, game.Tick);
        }
        Press("TOXIKON_II", scenario.Boss);
        Press("EUKRASIA", player);
        Press("EUKRASIAN_DIAGNOSIS", ally);
        Assert.That(ally.FindStatus(2607, player.GameObjectId), Is.Not.Null);
        Assert.That(ally.ConfirmedShieldHp, Is.GreaterThan(1));
        Assert.That(model.Resource("ADDERSTING"), Is.EqualTo(2));
        foreach (var damage in new[] { 1u, ally.ConfirmedShieldHp - 1 })
        {
            var hit = game.World.PrepareEnemyDamageAbsorption!(ally, damage)!;
            var id = Guid.NewGuid();
            Assert.That(hit.HealthDamage, Is.Zero);
            Assert.That(hit.Commit(id), Is.True);
            Assert.That(model.ShieldResourceCallbacks, Is.Zero);
            hit.Confirm(id);
            hit.Confirm(id);
            if (ally.ConfirmedShieldHp > 0) Assert.That(model.Resource("ADDERSTING"), Is.EqualTo(2));
        }
        Assert.That(ally.ConfirmedShieldHp, Is.Zero);
        Assert.That(model.ShieldResourceCallbacks, Is.EqualTo(1), model.ShieldFeedbackReason);
        Assert.That(model.Resource("ADDERSTING"), Is.EqualTo(3));
    }

    [TestCase(24, 120u)]
    [TestCase(28, 190u)]
    [TestCase(33, 3594u)]
    [TestCase(40, 24284u)]
    public void ManualHealerRestoresHealthToTheChosenPartyMember(byte job, uint action)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(new Training(), FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var ally = game.World.Party.Get(PartyRole.MainTank)!;
        player.SetPosition(ally.Position);
        ally.ApplyDamage(ally.Health / 2, 1);
        var receipts = new List<CombatResolutionResult>();
        driver.ObserveSettlement = receipts.Add;
        var duration = Natives.Data.Action(action)!.CastSeconds;
        var input = new PlayerAction(PlayerActionStep.CastStarted, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
            action, ally.GameObjectId.Id, duration, 510);
        driver.AcceptPlayer(input);
        for (int frame = 0; frame < (int)(25 * duration); frame++) fake.Frame(.04f, game.Tick);
        Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        for (int frame = 0; frame < 40; frame++) fake.Frame(.04f, game.Tick);
        Assert.That(receipts.Count(hit => hit.ActionId == action && hit.SourceEntityId == player.EntityId &&
            hit.TargetEntityId == ally.EntityId && hit.HealthAfter > hit.HealthBefore), Is.EqualTo(1), string.Join("\n", log.Warnings));
    }

    [TestCase(19, 9u)]
    [TestCase(21, 31u)]
    [TestCase(32, 3617u)]
    [TestCase(37, 16137u)]
    [TestCase(24, 25859u)]
    [TestCase(28, 25865u)]
    [TestCase(33, 25871u)]
    [TestCase(40, 24312u)]
    [TestCase(20, 36945u)]
    [TestCase(30, 2240u)]
    [TestCase(34, 36963u)]
    [TestCase(39, 24373u)]
    [TestCase(41, 34606u)]
    [TestCase(23, 16495u)]
    [TestCase(31, 7411u)]
    [TestCase(38, 15989u)]
    [TestCase(25, 142u)]
    [TestCase(27, 3579u)]
    [TestCase(35, 37004u)]
    [TestCase(42, 34650u)]
    public unsafe void ManualJobDamagesTheOriginalBoss(byte job, uint action)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        int presentations = 0;
        ((FakeUserActions)Natives.UserActions).GaugePresented = model =>
        {
            Assert.That(model.SourceActor.EntityId, Is.EqualTo(player.EntityId));
            var gauge = new FFXIVClientStructs.FFXIV.Client.Game.JobGaugeManager();
            AnoMech.Core.Native.Implementations.SourceJobGaugeMirror.Project(&gauge, job, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
            presentations++;
        };
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        player.SetPosition(scenario.Boss.Position);
        fake.Frame(.04f, game.Tick);
        var duration = Natives.Data.Action(action)!.CastSeconds;
        var input = new PlayerAction(duration > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, scenario.Boss.GameObjectId.Id, duration, 451);
        Assert.That(driver.OwnsPlayerAction(input), Is.True);
        if (duration > 0)
        {
            var missingBar = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0, SourceSequence = 450 };
            driver.AcceptPlayer(missingBar);
            Assert.That(driver.ReleasePlayer(missingBar), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        }
        driver.AcceptPlayer(input);
        for (var frame = 0; frame < (int)(duration * 25); frame++) fake.Frame(.04f, game.Tick);
        Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned),
            string.Join("\n", log.Warnings));
        for (var frame = 0; frame < 80; frame++) fake.Frame(.04f, game.Tick);
        Assert.That(presentations, Is.Positive, string.Join("\n", log.Warnings));
        Assert.That(scenario.Damage.Count(hit => ReferenceEquals(hit.Source?.Actor, player) && ReferenceEquals(hit.Target.Actor, scenario.Boss) &&
            hit.ActionId == action && hit.ActualDelta > 0), Is.EqualTo(1), string.Join("\n", log.Warnings));
    }

    [Test]
    public void PlayerPressRequiresItsAcceptedSequenceAndOriginalBossWindow()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 19;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var boss = scenario.Boss;
        player.SetPosition(boss.Position);
        fake.Frame(.04f, game.Tick);
        var hit = new PlayerAction(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 9, boss.GameObjectId.Id, SourceSequence: 451);
        Assert.That(driver.OwnsPlayerAction(hit with { SourceSequence = 0 }), Is.False);
        Assert.That(driver.OwnsPlayerAction(hit), Is.True);
        driver.AcceptPlayer(hit);
        driver.InterruptPlayer(hit with { Step = PlayerActionStep.Interrupted, TargetId = player.GameObjectId.Id });
        Assert.That(driver.ReleasePlayer(hit with { TargetId = player.GameObjectId.Id }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Assert.That(driver.ReleasePlayer(hit with { ActionId = 15 }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Assert.That(driver.ReleasePlayer(hit with { Step = PlayerActionStep.CastStarted }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Assert.That(driver.ReleasePlayer(hit), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{player.Position} => {boss.Position}\n{string.Join("\n", ((TraceLog)(object)Plugin.Log).Warnings)}");
        driver.AcceptPlayer(hit);
        Assert.That(driver.ReleasePlayer(hit), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        for (var i = 0; i < 90; i++) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(e => ReferenceEquals(e.Source?.Actor, player) && ReferenceEquals(e.Target.Actor, boss) && e.ActionId == 9 && e.ActualDelta > 0), Is.EqualTo(1));
        var stale = hit with { SourceSequence = 452 };
        driver.AcceptPlayer(stale);
        game.World.SetDamageContext("closed-eden-window");
        Assert.That(driver.ReleasePlayer(stale), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        for (var i = 0; i < 90; i++) fake.Frame(.04f, game.Tick);
        Assert.That(scenario.Damage.Count(e => ReferenceEquals(e.Source?.Actor, player) && e.ActionId == 9 && e.ActualDelta > 0), Is.EqualTo(1));
    }

    [TestCase(16469u, 16469u, .973f)]
    [TestCase(16469u, 16470u, .973f)]
    [TestCase(3617u, 3623u, 2.43f)]
    public void ManualRecastAtNativeBoundary(uint first, uint second, float interval)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        void Wait(float time)
        {
            while (time > .04f) { fake.Frame(.04f, game.Tick); time -= .04f; }
            fake.Frame(time, game.Tick);
        }
        Wait(.04f);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        player.SetPosition(scenario.Boss.Position);
        Wait(.04f);
        var model = driver.Model(player)!;
        PlayerAction Input(uint id, ushort seq) => new(PlayerActionStep.Resolved,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, id, scenario.Boss.GameObjectId.Id, SourceSequence: seq);
        var opener = Input(first, 23);
        driver.AcceptPlayer(opener);
        Assert.That(driver.ReleasePlayer(opener), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        if (first == 16469)
        {
            Assert.That(model.Resource("MANA"), Is.EqualTo(7000));
            Assert.That(player.Proxy!.Mana, Is.EqualTo(7000));
        }
        Wait(interval);
        var next = Input(second, 24);
        driver.AcceptPlayer(next);
        var result = driver.ReleasePlayer(next);
        Assert.That(result, Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Actions(second).First().Availability.ToString());
        driver.AcceptPlayer(next);
        // A repeated receipt is owned while queued, but cannot replace the committed target or spend twice.
        Assert.That(driver.ReleasePlayer(next), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(driver.ReleasePlayer(next with { TargetId = player.GameObjectId.Id }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        var duplicate = Input(second, 25);
        Assert.That(driver.ReleasePlayer(duplicate), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        driver.AcceptPlayer(duplicate);
        Assert.That(driver.ReleasePlayer(duplicate), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(driver.HasPlayerRequest(duplicate), Is.False);
        Assert.That(driver.HasPlayerRequest(next), Is.True);
        var beforeUnlock = model.Resource("MANA");
        if (first == 16469) Assert.That(beforeUnlock, Is.EqualTo(7000));
        Wait(.15f);
        Assert.That(driver.ReleasePlayer(next), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        if (first == 16469)
        {
            // The first 200 MP tick at one second falls between acceptance and the second debit.
            Assert.That(model.Resource("MANA"), Is.EqualTo(beforeUnlock + 200 - 3000));
            Assert.That(player.Proxy!.Mana, Is.EqualTo(model.Resource("MANA")));
        }
        Wait(.95f);
        var hits = scenario.Damage.Where(e => ReferenceEquals(e.Source?.Actor, player) && ReferenceEquals(e.Target.Actor, scenario.Boss) &&
            (e.ActionId == first || e.ActionId == second) && e.ActualDelta > 0);
        Assert.That(hits.Select(e => e.ActionId), Is.EqualTo(new[] { first, second }));
    }

    [Test]
    public void RecordedEdenDosesUseFedBaselineAndOnlyBoostSnapshottedHits()
    {
        var profile = FruPartyProfile.Instance;
        var doses = Enum.GetValues<EdenPhase>().SelectMany(profile.Inputs).Where(input => input.MedicineItem != 0).ToArray();
        Assert.That(doses, Has.Length.EqualTo(23));
        Assert.That(doses.Select(dose => dose.Seat).Distinct().Count(), Is.EqualTo(8));
        foreach (uint job in new uint[] { 32, 19, 24, 28, 30, 39, 38, 35 })
        {
            Assert.That(CombatGear100.TryStats(job, out var stats), Is.True);
            Assert.That(stats.FoodActiveAtCapture && stats.MedicineActiveAtCapture == false, Is.True);
            var numeric = CombatGear100.Numeric(stats);
            var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
            var medicine = new CombatMedicineProfile(numeric, attributes, job, stats.MedicineItem);
            var input = new CombatHitInput(CombatHitSettlement.Level100, 1, "direct", 400, 0, 400, [], 1, 0, 0,
                false, false, true, true, false, false, false, 0, 1, 1.6, attributes);
            var formula = job is 24 or 28 or 35 ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
            var rolls = new CombatHitRolls(.99m, .99m, 1);
            var plain = CombatHitSettlement.Direct(numeric, formula, input, rolls, medicine);
            var boosted = CombatHitSettlement.Direct(numeric, formula, input with { TinctureRequiresAttributeProfile = true }, rolls, medicine);
            Assert.That(plain.Steps["medicineMainStatBonus"], Is.Zero);
            Assert.That(boosted.Steps["medicineMainStatBonus"], Is.EqualTo(Math.Min(numeric.MainStat / 10, 541)));
            Assert.That(boosted.Amount, Is.GreaterThan(plain.Amount));
        }
    }

    [Test]
    public void OriginalNpcInputsReduceOnlyTheCurrentEncounterTargetsHealth()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        void Advance(float seconds)
        {
            for (int i = 0; i < seconds * 25; i++) fake.Frame(.04f, game.Tick);
        }
        Advance(12);
        Assert.That(log.Lines.Count(line => line.Contains("[FruMedicine] MainTank item=49234")), Is.EqualTo(1));
        foreach (var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(CombatGear100.TryStats(member.ClassJob, out var stats), Is.True);
            Assert.That(member.MaxHealth, Is.EqualTo(stats.Hp));
        }
        var landed = scenario.Damage.Where(hit => ReferenceEquals(hit.Target.Actor, scenario.Boss) && hit.ActualDelta > 0).ToArray();
        Assert.That(landed.Select(hit => hit.Source?.Actor).OfType<SimPartyNpc>().Distinct().Count(), Is.GreaterThanOrEqualTo(3),
            string.Join("\n", log.Warnings.Take(12)));
        Assert.That(landed.Sum(hit => (long)hit.ActualDelta), Is.EqualTo((long)scenario.Boss.MaxHealth - scenario.Boss.Health));
        var remaining = scenario.Boss.Health;
        scenario.Admit = false;
        game.World.SetDamageContext("closed-eden-window");
        Advance(6);
        Assert.That(scenario.Boss.Health, Is.EqualTo(remaining));
    }

    [TestCase("mid-flight")]
    [TestCase("mid-cast")]
    public void EquippedPictomancerPreservesSubtractivePaletteAndMultiStackStatusesAcrossLostTarget(string loss)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 42;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var scenario = new Training();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(scenario, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var boss = scenario.Boss;
        player.SetPosition(boss.Position);
        fake.Frame(.04f, game.Tick);
        var model = driver.Model(player)!;

        ushort? NativeStacks(ushort statusId) =>
            ((ICombatStatusReadback)player.Proxy!).ReadCombatStatuses()!
            .FirstOrDefault(s => s.StatusId == statusId && s.SourceEntityId == player.EntityId) is { StatusId: not 0 } row ? row.Param : null;
        bool NativePrerequisiteMet(uint action, float cast) => action switch
        {
            34650 => NativeStacks(3674) == null && NativeStacks(3675) == null && NativeStacks(3676) == null,
            34651 => NativeStacks(3674) == null && NativeStacks(3675) != null && NativeStacks(3676) == null,
            34652 => NativeStacks(3674) == null && NativeStacks(3675) == null && NativeStacks(3676) != null,
            34653 => NativeStacks(3674) is >= 1 && NativeStacks(3675) == null && NativeStacks(3676) == null,
            34654 => NativeStacks(3674) is >= 1 && NativeStacks(3675) != null && NativeStacks(3676) == null,
            34655 => NativeStacks(3674) is >= 1 && NativeStacks(3675) == null && NativeStacks(3676) != null,
            34662 => NativeStacks(3691) == null && model.Resource("PAINT") >= 1,
            34663 => NativeStacks(3691) != null && model.Resource("PAINT") >= 1,
            34678 => NativeStacks(3680) == 3,
            34679 => NativeStacks(3680) == 2,
            34680 => NativeStacks(3680) == 1,
            34681 => NativeStacks(3681) != null,
            34683 => NativeStacks(3674) == null && (NativeStacks(3690) != null || model.Resource("PALETTE_GAUGE") >= 50),
            34688 when cast == 0 => NativeStacks(3679) != null,
            _ => true,
        };

        void Step(float seconds)
        {
            var ticks = (int)Math.Ceiling(seconds / .04f);
            for (int i = 0; i < ticks; i++) fake.Frame(.04f, game.Tick);
        }

        ushort seq = 700;
        void ExecuteManual(uint actionId, bool self = false, System.Numerics.Vector3? ground = null)
        {
            CombatJobModelAction? skill = null;
            for (int i = 0; i < 80; i++)
            {
                skill = model.Actions(actionId).FirstOrDefault(a => a.ActionId == actionId && a.Ready);
                if (skill != null) break;
                Step(.04f);
            }
            Assert.That(skill, Is.Not.Null, $"Expected {actionId} ready in model");
            Assert.That(NativePrerequisiteMet(actionId, skill!.CastSeconds), Is.True, $"Native status missing before {actionId}");
            var targetId = ground.HasValue ? CombatPlannedNativeInput.GroundTarget : self ? player.GameObjectId.Id : boss.GameObjectId.Id;
            var currentSeq = ++seq;
            if (ground is { } pt && Natives.PlayerInput is FakeLocalPlayerInput local)
                local.AcceptedGroundAction = (currentSeq, actionId, pt);
            var input = new PlayerAction(skill.CastSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, actionId, targetId, skill.CastSeconds, currentSeq, ground);
            driver.AcceptPlayer(input);
            if (skill.CastSeconds > 0) Step(skill.CastSeconds + .04f);
            Assert.That(driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Step(.04f);
        }

        foreach (uint rgb in new uint[] { 34650, 34651, 34652 })
        {
            ExecuteManual(rgb);
            Step(.75f);
        }

        ExecuteManual(34674, self: true);
        Assert.That(NativeStacks(3680), Is.EqualTo(3));
        ExecuteManual(34678);
        Assert.That(NativeStacks(3680), Is.EqualTo(2), "Hammer Time must remain projected while Hammer Stamp is in flight.");
        ExecuteManual(34679);
        Assert.That(NativeStacks(3680), Is.EqualTo(1), "Hammer Time must remain projected while Hammer Brush is in flight.");
        ExecuteManual(34680);
        Assert.That(NativeStacks(3680), Is.Null);

        ExecuteManual(34675, ground: player.Proxy!.Position);
        Assert.That(NativeStacks(3688), Is.EqualTo(5));
        Assert.That(NativeStacks(3681), Is.EqualTo(1));
        Assert.That(NativeStacks(3690), Is.EqualTo(1));
        ExecuteManual(34681);
        Assert.That(NativeStacks(3688), Is.EqualTo(4), "Hyperphantasia must not drop while Star Prism is in flight.");

        ExecuteManual(34683, self: true);
        Assert.That(NativeStacks(3674), Is.EqualTo(3));
        Assert.That(NativeStacks(3691), Is.EqualTo(1));
        ExecuteManual(34663);
        Assert.That(NativeStacks(3691), Is.Null);
        Assert.That(NativeStacks(3674), Is.EqualTo(3), "Subtractive Palette must stay projected while Comet in Black is in flight.");
        Step(2.6f);

        var cyan = model.Actions(34653).Single(a => a.ActionId == 34653 && a.Ready);
        Assert.That(NativePrerequisiteMet(34653, cyan.CastSeconds), Is.True);
        var cyanInput = new PlayerAction(PlayerActionStep.CastStarted,
            FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 34653, boss.GameObjectId.Id, cyan.CastSeconds, ++seq);
        driver.AcceptPlayer(cyanInput);
        Step(cyan.CastSeconds + .04f);
        if (loss == "mid-cast")
        {
            scenario.Admit = false;
            game.World.SetDamageContext("oracle-departed-before-release");
            Assert.That(driver.ReleasePlayer(cyanInput with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            Step(.08f);
            Assert.That(NativeStacks(3674), Is.EqualTo(3), "Withdrawn Blizzard in Cyan must not consume Subtractive Palette.");
            Assert.That(NativeStacks(3675), Is.Null, "Withdrawn Blizzard in Cyan must not advance Aetherhues.");
        }
        else
        {
            Assert.That(driver.ReleasePlayer(cyanInput with { Step = PlayerActionStep.Resolved }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Step(.04f);
            Assert.That(NativeStacks(3674), Is.EqualTo(2), "Completed Blizzard in Cyan must preserve remaining Subtractive Palette stacks before projectile impact.");
            Assert.That(NativeStacks(3675), Is.EqualTo(1), "Completed Blizzard in Cyan must project Aetherhues immediately at cast completion.");
            Step(.2f);
            scenario.Admit = false;
            game.World.SetDamageContext("oracle-departed-mid-flight");
        }

        Step(35f);
        Assert.That(NativeStacks(3674), Is.EqualTo(loss == "mid-cast" ? (ushort)3 : (ushort)2),
            "Subtractive Palette must remain synchronized on the native actor across phase downtime.");
        Assert.That(NativeStacks(3675), Is.Null);

        var rejected572 = new List<uint>();
        var acceptedAi = new List<uint>();
        driver.RequestPlayerInput = (action, actor, target, cast) =>
        {
            if (!NativePrerequisiteMet(action, cast))
            {
                rejected572.Add(action);
                return false;
            }
            acceptedAi.Add(action);
            var aiInput = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++seq);
            driver.AcceptPlayer(aiInput);
            void Complete()
            {
                var resolved = aiInput with { Step = PlayerActionStep.Resolved };
                driver.ReleasePlayer(resolved);
                ((FakeUserActions)Natives.UserActions).Act(resolved);
            }
            if (cast > 0) game.Events.AddUnowned(cast, Complete); else Complete();
            return true;
        };
        driver.RequestPlayerField = (action, actor, point, cast) =>
        {
            acceptedAi.Add(action);
            var currentSeq = ++seq;
            if (Natives.PlayerInput is FakeLocalPlayerInput local) local.AcceptedGroundAction = (currentSeq, action, point);
            var aiInput = new PlayerAction(PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, CombatPlannedNativeInput.GroundTarget, cast, currentSeq, point);
            driver.AcceptPlayer(aiInput);
            driver.ReleasePlayer(aiInput);
            ((FakeUserActions)Natives.UserActions).Act(aiInput);
            return true;
        };

        var savedBot = DebugBotControl.Enabled;
        try
        {
            scenario.Admit = true;
            game.World.SetDamageContext("pandora-open");
            var hpBefore = boss.Health;
            DebugBotControl.Enabled = true;
            for (int i = 0; i < 1500 && NativeStacks(3674) != null && rejected572.Count == 0; i++) Step(.04f);
            Assert.That(rejected572, Is.Empty, "Native status=572 rejections: " + string.Join(",", rejected572));
            Assert.That(acceptedAi, Does.Contain(34653u), "AI must cast Blizzard in Cyan immediately on the new boss.");
            Assert.That(acceptedAi, Does.Contain(34654u), "AI must continue into Stone in Yellow.");
            if (loss == "mid-cast") Assert.That(acceptedAi, Does.Contain(34655u), "AI must finish Thunder in Magenta when 3 stacks remained.");
            Assert.That(NativeStacks(3674), Is.Null, "All remaining Subtractive Palette stacks must spend cleanly.");
            Assert.That(boss.Health, Is.LessThan(hpBefore));
        }
        finally { DebugBotControl.Enabled = savedBot; }
    }

    [TestCase((byte)27)]
    [TestCase((byte)42)]
    public void OpeningCountdownWithLiveGaugeReadbackCastsAcrossPartyAndDisposesCleanly(byte job)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        int gaugeCallbacks = 0;
        fake.UserActions.Enabled = true;
        fake.UserActions.GaugePresented = _ =>
        {
            gaugeCallbacks++;
            Assert.That(FruPartyCombat.Of(game)?.OwnsPlayerJobState, Is.True);
        };

        var savedBot = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            for (int i = 0; i < 60; i++) fake.Frame(.04f, game.Tick);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(42960674));
            fake.Frame(.04f, game.Tick);

            Assert.That(game.LastRun?.OpeningCountdownDue, Is.EqualTo(15f).Within(.05f));
            var driver = FruPartyCombat.Of(game)!;
            Assert.That(driver.OwnsPlayerJobState, Is.True);

            ushort seq = 500;
            var acceptedPlayerInputs = new List<uint>();
            var actingPartyMembers = new HashSet<uint>();
            driver.ObserveSettlement = r =>
            {
                if (r.State == "applied") actingPartyMembers.Add(r.SourceEntityId);
            };
            driver.RequestPlayerInput = (action, actor, target, cast) =>
            {
                acceptedPlayerInputs.Add(action);
                var aiInput = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                    FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++seq);
                driver.AcceptPlayer(aiInput);
                void Complete()
                {
                    var resolved = aiInput with { Step = PlayerActionStep.Resolved };
                    driver.ReleasePlayer(resolved);
                    ((FakeUserActions)Natives.UserActions).Act(resolved);
                }
                if (cast > 0) game.Events.AddUnowned(cast, Complete); else Complete();
                return true;
            };
            driver.RequestPlayerField = (action, actor, point, cast) =>
            {
                acceptedPlayerInputs.Add(action);
                var currentSeq = ++seq;
                if (Natives.PlayerInput is FakeLocalPlayerInput local) local.AcceptedGroundAction = (currentSeq, action, point);
                var aiInput = new PlayerAction(PlayerActionStep.Resolved,
                    FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, CombatPlannedNativeInput.GroundTarget, cast, currentSeq, point);
                driver.AcceptPlayer(aiInput);
                driver.ReleasePlayer(aiInput);
                ((FakeUserActions)Natives.UserActions).Act(aiInput);
                return true;
            };

            while (game.Events.Elapsed < 14.8f) fake.Frame(.04f, game.Tick);
            Assert.That(scenario.PartyPreparation, Is.True);
            Assert.That(scenario.DamageTargets, Is.Empty);
            Assert.That(scenario.CountdownTarget?.Health, Is.EqualTo(scenario.CountdownTarget?.MaxHealth));

            while (game.Events.Elapsed < 22f) fake.Frame(.04f, game.Tick);
            Assert.That(gaugeCallbacks, Is.Positive);
            Assert.That(scenario.PartyPreparation, Is.False);
            var boss = scenario.DamageTargets.Single(e => e.BNpcBaseId == (uint)EdenActor.Fatebreaker);
            Assert.That(boss.Health, Is.LessThan(boss.MaxHealth));
            Assert.That(acceptedPlayerInputs, Is.Not.Empty);
            Assert.That(actingPartyMembers, Does.Contain(game.Player!.EntityId));
            Assert.That(actingPartyMembers.Count, Is.GreaterThanOrEqualTo(7));

            game.Leave();
            fake.Frame(.04f, game.Tick);
        }
        finally { DebugBotControl.Enabled = savedBot; }
    }
}
