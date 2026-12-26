using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [Test]
    public void EquippedLanceUsesItsMainHandRangeForBothTheSwingAndTheWeaponskill()
    {
        using var session = new Session(22, TopRun.BeetleHealth, TopControlDuty.StackChasesFire);
        var player = session.Game.Player!;
        var boss = session.Run.Boss!;
        var model = session.Runtime.RoomPlayerModel!;
        void StandAt(float edge) => player.SetPosition(boss.Position +
            System.Numerics.Vector3.UnitZ * (boss.HitboxRadius + player.HitboxRadius + edge));
        StandAt(3.1f);
        session.Fake.PlayerInput.AutoAttackTargetId = boss.GameObjectId.Id;
        session.Frames(80);
        Assert.That(model.SettledAutoHits, Is.Zero);
        StandAt(2.9f);
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 1);
        session.Runtime.ObserveAccepted(input);
        Assert.That(session.Runtime.Prepare(input)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(80);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.SettledDirectHits, Is.EqualTo(1));
        Assert.That(model.SettledAutoHits, Is.Positive);
    }

    private static IEnumerable<TestCaseData> ManualOpeners()
    {
        foreach (var job in CombatJobCatalog.Jobs)
        {
            // The original single-target buttons at 90. In particular, use
            // Hakaze, Bootshine and Jolt III, independent of the AI selection.
            uint button = job.Key switch
            {
                "PLD" => 9, "WAR" => 31, "DRK" => 3617, "GNB" => 16137,
                "WHM" => 25859, "SCH" => 25865, "AST" => 25871, "SGE" => 24312,
                "MNK" => 53, "DRG" => 75, "NIN" => 2240, "SAM" => 7477, "RPR" => 24373, "VPR" => 34606,
                "BRD" => 16495, "MCH" => 7411, "DNC" => 15989,
                "BLM" => 141, "SMN" => 3579, "RDM" => 37004, "PCT" => 34650,
                _ => throw new AssertionException($"Missing level-90 input for {job.Key}.")
            };
            yield return new TestCaseData((byte)job.JobId, button, job.Role is "healer" or "caster")
                .SetName($"TopManualOpener_{job.Key}");
        }
    }

    [TestCaseSource(nameof(ManualOpeners))]
    public void SelectedJobReleasesOnceAndResetsAtTheNextPull(byte job, uint button, bool casts)
    {
        using var session = new Session(job, TopRun.BeetleHealth, TopControlDuty.StackChasesFire);
        var (game, runtime) = (session.Game, session.Runtime);
        var source = game.Player!;
        var target = session.Run.Boss!;
        var model = runtime.RoomPlayerModel!;
        var gear = session.Duty.PracticeEquipment(job)!;
        Assert.That(gear.Sync, Is.EqualTo(CombatJobSync.Level90Item635V1));
        Assert.That(model.BaseNumericProfile, Is.EqualTo(gear.Attributes.Numeric));
        Assert.That(source.MaxHealth, Is.EqualTo(gear.Practice.MaxHealth));
        Assert.That(game.World.Party.IsBotDriven(source), Is.False);
        var skill = model.SelectManualAction(button, allowQueue: false)!;
        Assert.That(skill, Is.Not.Null, model.Failure);
        Assert.That(skill.ActionId, Is.EqualTo(button));
        Assert.That(skill.CastSeconds > 0, Is.EqualTo(casts));
        var press = new PlayerAction(casts ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, button, target.GameObjectId.Id, skill.CastSeconds, 1);
        var before = session.Fake.BattleCharas.ActionEffects.Count;
        int Packets() => session.Fake.BattleCharas.ActionEffects.Skip(before)
            .Count(e => e.Source == source.EntityId && e.Effect.ActionId == button);
        CombatResolutionResult[] Hits() => runtime.Results.Where(h => h.SourceEntityId == source.EntityId &&
            h.TargetEntityId == target.EntityId && h.ActionId == button && h.AppliedDelta > 0).ToArray();
        Assert.That(runtime.OwnsAction(press), Is.True);
        runtime.ObserveAccepted(press);
        Assert.That(model.SelectManualAction(button, allowQueue: false), Is.Null);
        if (casts)
        {
            var frames = (int)Math.Ceiling(skill.CastSeconds / .05);
            session.Frames(frames / 2);
            Assert.That(model.SourceCanAct, Is.False);
            Assert.That(Packets(), Is.Zero);
            Assert.That(Hits(), Is.Empty);
            session.Frames(frames - frames / 2);
        }
        var release = runtime.Prepare(press with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })!;
        Assert.That(release.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(release.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(33);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(Packets(), Is.EqualTo(1));
        Assert.That(Hits(), Has.Length.EqualTo(1));
        var receipt = Hits()[0];
        Assert.That(receipt.HealthBefore - receipt.HealthAfter, Is.EqualTo(receipt.AppliedDelta));
        var meter = game.World.SimEvents.Meter.Capture(game.Events.Elapsed);
        var row = meter.rows.Single(r => r.player);
        Assert.That((row.role, row.job), Is.EqualTo(((int)source.Role, (int)job)));
        Assert.That(row.damage, Is.GreaterThanOrEqualTo(receipt.AppliedDelta));

        session.Start(TopControlDuty.StackChasesFire);
        Assert.That(session.Run.Boss, Is.Not.SameAs(target));
        Assert.That(runtime.RoomPlayerModel, Is.Not.SameAs(model));
        Assert.That(runtime.RoomPlayerModel!.SettledDirectHits, Is.Zero);
        Assert.That(game.World.SimEvents.Meter.Capture(game.Events.Elapsed).rows.Any(r => r.player), Is.False);
        game.Leave();
        session.Frames(3);
        Assert.That(runtime.OwnsJobState, Is.False);
        Assert.That(session.Fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(session.Fake.BattleCharas.Player.ClassJob, Is.EqualTo(job));
    }

    [TestCase(27, true, 23u, 25798u)]
    [TestCase(28, true, 6u, 17215u)]
    [TestCase(27, false, 23u, 25798u)]
    [TestCase(28, false, 6u, 17215u)]
    public void DelegatedPetOwnersCanSummonBeforeTheFirstTarget(byte job, bool local, uint petRow, uint spell)
    {
        void SelectPetOwner(Game game)
        {
            if (local || job == 28) return;
            var npcs = NpcControlService.For(game);
            var seats = npcs.PartySetup();
            var jobs = seats.Select(s => s.job).ToArray();
            jobs[(int)PartyRole.CasterDps] = job;
            npcs.SetPartySetup(new() { dutyId = "top", playerJob = 22, role = Array.FindIndex(seats, s => s.player),
                partyJobs = jobs, dancePartnerSeat = 4 });
        }
        using var session = new Session(local ? job : (byte)22, TopRun.BeetleHealth, TopControlDuty.Intermission,
            countdown: true, configureParty: SelectPetOwner);
        var world = session.Game.World;
        var source = world.Party.AllMembers().Single(m => m.Proxy!.ClassJob == job);
        Assert.That(source == session.Game.Player, Is.EqualTo(local));
        Assert.That(world.Party.IsBotDriven(source), Is.True);
        session.Frames(115);
        Assert.That(((ICombatEncounter90)session.Run).TargetsFor(source), Is.Empty);
        Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
        Assert.That(session.Fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId &&
            e.Effect.ActionId == spell), Is.EqualTo(1), session.Runtime.PlayerAiStatus);
        var pet = world.Children.OfType<SimEnemy>().Single(e => e.IsActive &&
            e.SpawnConfig.PetOwnership?.OwnerEntityId == source.EntityId);
        Assert.That(pet.SpawnConfig.PetOwnership!.PetRowId, Is.EqualTo(petRow));
        Assert.That(pet.Targetable, Is.False);
        session.Game.Leave();
        session.Frames(3);
        Assert.That(pet.IsActive, Is.False);
    }

    [TestCase(27, 25798u)]
    [TestCase(28, 17215u)]
    public void ManualOwnerKeepsControlOfTheFirstSummon(byte job, uint spell)
    {
        using var session = new Session(job, TopRun.BeetleHealth, TopControlDuty.Intermission,
            countdown: true, delegatePlayer: false);
        var owner = session.Game.Player!;
        session.Frames(115);
        Assert.That(session.Game.World.Party.IsBotDriven(owner), Is.False);
        Assert.That(session.Fake.BattleCharas.ActionEffects.Any(e => e.Source == owner.EntityId &&
            e.Effect.ActionId == spell), Is.False);
        Assert.That(session.Game.World.Children.OfType<SimEnemy>().Any(e => e.IsActive &&
            e.SpawnConfig.PetOwnership?.OwnerEntityId == owner.EntityId), Is.False);
        Assert.That(session.Runtime.RoomPlayerModel!.MissingPersistentPetSpell()?.ActionId, Is.EqualTo(spell));
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void EncounterFairyUsesItsOwnEmitterAndRetiresDelayedHealing(bool local, bool leaveAfterRelease)
    {
        using var session = new Session(local ? (byte)28 : (byte)22, TopRun.BeetleHealth, TopControlDuty.Intermission,
            countdown: true);
        var world = session.Game.World;
        session.Frames(115);
        var scholar = world.Party.AllMembers().Single(m => m.Proxy!.ClassJob == 28);
        var pet = world.Children.OfType<SimEnemy>().Single(e => e.IsActive &&
            e.SpawnConfig.PetOwnership?.OwnerEntityId == scholar.EntityId);
        var recipient = world.Party.Get(PartyRole.MainTank)!;
        var id = recipient.EntityId;
        var source = scholar.EntityId;
        var emitter = pet.EntityId;
        const uint action = OwnedWorldCombatTransport.EmbraceActionId;
        int Embraces() => session.Fake.BattleCharas.ActionEffects.Count(e =>
            e.Source == emitter && e.Effect.ActionId == action);
        Assert.That(Embraces(), Is.Zero);
        recipient.ApplyDamage(23_000, 7);
        var before = recipient.Health;
        var prior = session.Runtime.Results.Select(r => r.ExecutionId).ToHashSet();
        session.Frames(5);
        Assert.That(Embraces(), Is.EqualTo(1));
        Assert.That(recipient.Health, Is.EqualTo(before));
        if (leaveAfterRelease) session.Game.Leave();
        session.Frames(14);
        var heals = session.Runtime.Results.Where(r => r.ActionId == action && r.State == "applied").ToArray();
        if (leaveAfterRelease)
        {
            Assert.That(pet.IsActive, Is.False);
            Assert.That(heals, Is.Empty);
            return;
        }
        var heal = heals.Single();
        Assert.That(heal.SourceEntityId, Is.EqualTo(source));
        Assert.That(heal.NativeEmitterEntityId, Is.EqualTo(emitter));
        Assert.That(heal.TargetEntityId, Is.EqualTo(id));
        AssertFairyPotency(session, heal, Plugin.Config.AiHealingBonusPercent);
        Assert.That(heal.HealthAfter - heal.HealthBefore, Is.EqualTo(heal.AppliedDelta));
        var recovery = session.Runtime.Results.Where(r => !prior.Contains(r.ExecutionId) &&
            r.TargetEntityId == id && r.State == "applied" && r.HealthAfter > r.HealthBefore).ToArray();
        Assert.That(recovery.Count(r => r.NativeEmitterEntityId == emitter), Is.EqualTo(1));
        Assert.That(recipient.Health - before, Is.EqualTo(recovery.Sum(r => (long)r.AppliedDelta)),
            string.Join(", ", recovery.Select(r => $"{r.ActionId} {r.HealthBefore}->{r.HealthAfter}")));
        session.Frames(30);
        Assert.That(Embraces(), Is.EqualTo(1));
    }

    private static void AssertFairyPotency(Session session, CombatResolutionResult heal, int aiBonus)
    {
        var party = session.Game.World.Party.FilledSlots().Select(slot => (uint)slot.member.Proxy!.ClassJob).ToArray();
        var gear = CombatGear635.For(28, party).Attributes;
        var input = new CombatHitInput(CombatHitSettlement.Level90, 1, "direct", 180, 0, 180, [new("SchPet", .9m)],
            1, 0, 0, false, false, true, false, false, false, false, 0, 0, 0, gear.HitAttributes);
        uint Expected(decimal critical, decimal variance) => CombatHealingSettlement.Direct(
            CombatHealingSettlement.Level90, gear.Numeric, input, new(critical, variance)).Amount;
        var rolled = heal.NominalAmount;
        if (aiBonus > 0)
        {
            Assert.That(heal.CalculationSteps!["aiHealingBonusPercent"], Is.EqualTo(aiBonus));
            rolled = checked((uint)heal.CalculationSteps["beforeAiBonus"]);
            Assert.That(heal.NominalAmount, Is.EqualTo(rolled * (100 + aiBonus) / 100));
        }
        else Assert.That(heal.CalculationSteps?.ContainsKey("aiHealingBonusPercent") == true, Is.False);
        Assert.That(rolled, Is.InRange(Expected(.999m, .97m), Expected(.999m, 1.03m))
            .Or.InRange(Expected(0, .97m), Expected(0, 1.03m)));
        Assert.That(heal.AppliedDelta, Is.EqualTo(heal.NominalAmount));
    }

    [Test]
    public void ManualScholarCanSummonSeraphAndSpendItsVeilBeforeTheSingleHealLands()
    {
        using var session = new Session(28, TopRun.BeetleHealth, TopControlDuty.Intermission,
            countdown: true, delegatePlayer: false, enablePartyAi: false);
        var world = session.Game.World;
        var owner = session.Game.Player!;
        var tank = world.Party.Get(PartyRole.MainTank)!;
        var transport = (OwnedWorldCombatTransport)world.PrepareEnemyDamageAbsorption!.Target!;
        void Cast(uint spell, ushort sequence)
        {
            var action = session.Runtime.RoomPlayerModel!.SelectManualAction(spell, allowQueue: false);
            Assert.That(action, Is.Not.Null, $"Spell {spell} unavailable");
            var cast = action!.CastSeconds;
            var press = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, spell, owner.GameObjectId.Id, cast, sequence);
            session.Runtime.ObserveAccepted(press);
            if (cast > 0) session.Frames((int)Math.Ceiling(cast / .05));
            var release = session.Runtime.Prepare(press with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })!;
            Assert.That(release.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"Spell {spell}");
        }
        SimEnemy Pet(uint row) => world.Children.OfType<SimEnemy>().Single(p => p.IsActive &&
            p.SpawnConfig.PetOwnership is { } pet && pet.OwnerEntityId == owner.EntityId && pet.PetRowId == row);
        Cast(17215, 1);
        session.Frames(80);
        var eos = Pet(6);
        Cast(16545, 2);
        session.Frames(18);
        var seraph = Pet(15);
        Assert.That(seraph.EntityId, Is.Not.EqualTo(eos.EntityId));
        Assert.That(eos.IsActive, Is.False);
        Assert.That(world.Party.IsBotDriven(owner), Is.False);
        tank.ApplyDamage(23_000, 7);
        var hp = tank.Health;
        session.Frames(5);
        var shield = tank.ConfirmedShieldHp;
        Assert.That(shield, Is.GreaterThan(3_000u));
        Assert.That(tank.FindStatus(1917, owner.GameObjectId), Is.Not.Null);
        Assert.That(tank.HasStatusFromAnySource(1917), Is.True);
        Assert.That(tank.Health, Is.EqualTo(hp));
        var absorption = transport.PrepareEncounterShieldAbsorption(tank, 3_000)!;
        var execution = Guid.NewGuid();
        Assert.That(absorption.Commit(execution), Is.True);
        absorption.Confirm(execution);
        Assert.That(absorption.HealthDamage, Is.Zero);
        Assert.That(tank.ConfirmedShieldHp, Is.EqualTo(shield - 3_000));
        session.Frames(27);
        var heal = session.Runtime.Results.Single(r => r.ActionId == OwnedWorldCombatTransport.SeraphicVeilActionId &&
            r.State == "applied");
        Assert.That(heal.SourceEntityId, Is.EqualTo(owner.EntityId));
        Assert.That(heal.NativeEmitterEntityId, Is.EqualTo(seraph.EntityId));
        Assert.That(heal.TargetEntityId, Is.EqualTo(tank.EntityId));
        AssertFairyPotency(session, heal, 0);
        Assert.That(heal.NominalAmount, Is.EqualTo(shield));
        Assert.That(tank.Health - hp, Is.EqualTo(shield));
        Assert.That(tank.ConfirmedShieldHp, Is.EqualTo(shield - 3_000));
        session.Game.Leave();
        session.Frames(4);
        Assert.That(seraph.IsActive, Is.False);
        Assert.That(world.PrepareEnemyDamageAbsorption, Is.Null);
    }

    [Test]
    public void BahamutEmitsItsOwnAttacksButDamageBelongsToTheSummoner()
    {
        using var session = new Session(27, TopRun.BeetleHealth, TopControlDuty.StackChasesFire, countdown: true);
        var player = session.Game.Player!;
        var model = session.Runtime.RoomPlayerModel!;
        var boss = session.Run.Boss!;
        var receipts = new Dictionary<Guid, CombatResolutionResult>();
        var emitters = new HashSet<uint>();
        for (var i = 0; i < 96; ++i)
        {
            session.Frames(5);
            foreach (var pet in session.Game.World.Children.OfType<SimEnemy>().Where(p => p.IsActive &&
                p.SpawnConfig.PetOwnership is { PetRowId: 10 } owner && owner.OwnerEntityId == player.EntityId))
                emitters.Add(pet.EntityId);
            // The runtime keeps only recent results. Collect each confirmed hit
            // once while all eight seats are fighting the same enemy.
            foreach (var hit in session.Runtime.Results.Where(h => h.TargetEntityId == boss.EntityId && h.AppliedDelta > 0))
                receipts.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(emitters, Has.Count.EqualTo(1), $"{model.SummonReason} {session.Runtime.PlayerAiStatus}");
        var hits = receipts.Values.Where(h => h.FormulaRevision == CombatSmnPetSettlement.Revision &&
            h.ActionId is 7428 or 7449).ToArray();
        Assert.That(hits.Select(h => h.ActionId), Is.EquivalentTo(new uint[] { 7428, 7428, 7428, 7428, 7449 }),
            $"{model.SummonReason} {model.PetCommandReason}");
        Assert.That(hits.All(h => h.SourceEntityId == player.EntityId && emitters.Contains(h.NativeEmitterEntityId)), Is.True);
        var rows = session.Game.World.SimEvents.Meter.Capture(session.Game.Events.Elapsed).rows;
        Assert.That(rows, Has.Length.EqualTo(8));
        Assert.That(rows.Single(r => r.player).damage, Is.EqualTo(receipts.Values
            .Where(h => h.SourceEntityId == player.EntityId).Sum(h => (long)h.AppliedDelta)));
        Assert.That(rows.Sum(r => r.damage), Is.EqualTo(boss.MaxHealth - boss.Health));
    }

    [TestCase(24, true)]
    [TestCase(24, false)]
    [TestCase(23, false)]
    public void DelegatedPlayerPreparesDuringPartySynergyAndResumesOnTheEligibleTwin(byte job, bool protectedPractice)
    {
        using var session = new Session(job, TopRun.BeetleHealth, TopControlDuty.Twins, countdown: true);
        session.Game.GodMode = protectedPractice;
        var player = session.Game.Player!;
        var runtime = session.Runtime;
        var model = runtime.RoomPlayerModel!;
        var encounter = (ICombatEncounter90)session.Run;
        var effects = session.Fake.BattleCharas.ActionEffects;
        session.Frames(680);
        for (var frame = 0; frame < 50 && !encounter.TargetReturnsIn.HasValue; ++frame)
            session.Frames(1);
        Assert.That(encounter.TargetsFor(player), Is.Empty);
        Assert.That(encounter.TargetReturnsIn, Is.InRange(26f, 29f));
        Assert.That(model.SettledDirectHits, Is.Positive);
        var previousHits = model.SettledDirectHits;
        var blood = model.Resource("BLOOD_LILY");
        var lilies = model.Resource("LILLIES");
        var first = effects.Count;
        var beforeReturn = first;
        var storedBlood = blood;
        var recovered = false;
        var earlierHeals = runtime.Results.Select(r => r.ExecutionId).ToHashSet();
        var expectedReturn = session.Game.Events.Elapsed + encounter.TargetReturnsIn!.Value;
        for (var frame = 0; frame < 600 && encounter.TargetsFor(player).Count == 0; ++frame)
        {
            Assert.That(encounter.TargetReturnsIn, Is.Positive, $"Missing target forecast at {session.Game.Events.Elapsed:F3}");
            // The first targetable frame may already spend the stored Blood Lily.
            beforeReturn = effects.Count;
            storedBlood = model.Resource("BLOOD_LILY");
            session.Frames(1);
            recovered |= runtime.Results.Any(h => !earlierHeals.Contains(h.ExecutionId) &&
                h.SourceEntityId == player.EntityId && h.ActionId is 16531 or 16534 &&
                h.HealthAfter > h.HealthBefore && h.AppliedDelta == h.HealthAfter - h.HealthBefore);
        }
        Assert.That(session.Game.Events.Elapsed, Is.InRange(expectedReturn - .001f, expectedReturn + .051f));
        var releases = effects.Skip(first).Take(beforeReturn - first).Where(e => e.Source == player.EntityId)
            .Select(e => e.Effect.ActionId).ToArray();
        Assert.That(runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(model.SettledDirectHits, Is.EqualTo(previousHits));
        Assert.That(encounter.TargetReturnsIn, Is.Null);
        Assert.That(encounter.TargetsFor(player), Has.Count.EqualTo(1));
        var target = encounter.TargetsFor(player)[0];
        if (job == 24)
        {
            var raptures = releases.Count(id => id == 16534);
            var spent = raptures + releases.Count(id => id == 16531);
            // An injured tank can need Solace during the gap. With no damage
            // the discretionary Blood Lily builder must still be Rapture.
            Assert.That(protectedPractice ? raptures : spent, Is.Positive, () =>
                $"Blood {blood} -> {model.Resource("BLOOD_LILY")}, lilies {lilies} -> {model.Resource("LILLIES")}. " +
                $"Actions {string.Join(',', effects.Where(e => e.Source == player.EntityId).Select(e => e.Effect.ActionId))}");
            Assert.That(storedBlood, Is.EqualTo(Math.Min(3, blood + spent)));
            if (protectedPractice) Assert.That(storedBlood, Is.EqualTo(3), () =>
                $"Blood {blood} -> {storedBlood}, lilies {lilies} -> {model.Resource("LILLIES")}. " +
                $"Before {string.Join(',', effects.Take(first).Where(e => e.Source == player.EntityId).Select(e => e.Effect.ActionId))}, " +
                $"during {string.Join(',', releases)}");
            else Assert.That(recovered, Is.True);
            Assert.That(releases, Does.Not.Contain(16535u));
        }
        else
        {
            Assert.That(releases.Count(id => id is 3559 or 114 or 116), Is.EqualTo(1), runtime.PlayerAiStatus);
            Assert.That(model.Resource("MAGES_BALLAD"), Is.Positive);
        }
        var previous = runtime.Results.Select(h => h.ExecutionId).ToHashSet();
        var hits = new Dictionary<Guid, CombatResolutionResult>();
        for (var i = 0; i < 32; ++i)
        {
            session.Frames(5);
            foreach (var hit in runtime.Results.Where(h => !previous.Contains(h.ExecutionId) &&
                h.SourceEntityId == player.EntityId && h.TargetEntityId == target.EntityId &&
                h.ActionId is not (7 or 8) && h.AppliedDelta > 0))
                hits.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.SettledDirectHits, Is.GreaterThan(previousHits), runtime.PlayerAiStatus);
        Assert.That(hits, Is.Not.Empty);
        if (job == 24 && storedBlood == 3)
        {
            // The first eight seconds still require positive damage on the
            // eligible twin. Misery can wait for Firewall to lift at 84.1 s.
            var twins = session.Run.Twins!;
            var paired = new HashSet<(uint Source, uint Action, uint Sequence)>();
            for (var i = 0; i < 20 * 22 && twins.Elapsed < 89.1f && !session.Game.Paused; ++i)
            {
                session.Frames(1);
                foreach (var hit in runtime.Results.Where(h => !previous.Contains(h.ExecutionId) &&
                    h.SourceEntityId == player.EntityId && h.TargetEntityId == target.EntityId &&
                    h.ActionId == 16535 && h.AppliedDelta > 0))
                    hits.TryAdd(hit.ExecutionId, hit);
                if (twins.Elapsed >= 84.1f) paired.UnionWith(TwinHits(session, twins));
            }
            Assert.That(session.Game.Paused, Is.False);
            Assert.That(effects.Skip(beforeReturn).Count(e => e.Source == player.EntityId &&
                e.Effect.ActionId == 16535), Is.EqualTo(1));
            Assert.That(hits.Values.Count(h => h.ActionId == 16535), Is.EqualTo(1),
                () => string.Join(',', hits.Values.Select(h => $"{h.ActionId}/{h.AppliedDelta}")));
            Assert.That(paired.Count(h => h.Source == player.EntityId && h.Action == 16535), Is.EqualTo(1));
        }
    }

    [TestCase(635, 0)]
    [TestCase(635, 4)]
    [TestCase(29328793, 4)]
    [Explicit("Keep the delegated Reaper and the other seven job models from intermission through Blue Screen.")]
    public void ReaperPartyCanCrossRebootWithoutInjectedDamage(int seed, int bonus)
    {
        using var session = new Session(39, TopRun.BeetleHealth, TopControlDuty.Intermission, seed, countdown: true,
            configureParty: _ => Plugin.Config.SaveAiBonuses(new() { damagePercent = bonus, healingPercent = 15 }));
        var game = session.Game;
        var run = session.Run;
        var issues = new List<string>();
        game.PartyMemberKilled += (seat, cause, _, _) => issues.Add($"{session.CombatTime:F2} {seat} {cause}");
        game.MechanicFailed += issues.Add;
        uint? blueHp = null;
        int? reboot = null;
        var effects = session.Fake.BattleCharas.ActionEffects;
        for (var frame = 0; frame < 260 * 20 && !game.Paused && issues.Count == 0 && run.P5 == null; ++frame)
        {
            session.Frames(1);
            if (run.Phase != TopZone.P4) continue;
            reboot ??= effects.Count;
            if (run.P4?.Passed == true) blueHp ??= run.Boss!.Health;
        }
        Assert.That(issues, Is.Empty);
        Assert.That(run.Phase, Is.SameAs(TopZone.P5));
        Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        Assert.That(blueHp, Is.LessThan(TopRun.P4Health * .2));
        var player = game.Player!;
        var attacks = effects.Where(e => e.Source == player.EntityId).Select(e => e.Effect.ActionId);
        Assert.That(attacks.First(id => id is 24378 or 24380 or 24388), Is.EqualTo(24378u));
        Assert.That(effects.Skip(reboot!.Value).Count(e => e.Source == player.EntityId && e.Effect.ActionId == 24387),
            Is.EqualTo(1));
        TestContext.Progress.WriteLine($"Reaper +{bonus}% seed {seed} reached P5 with Blue Screen at {blueHp} HP.");
    }

    private static IEnumerable<TestCaseData> DelegatedOpeners() => CombatJobCatalog.Jobs.Select(job =>
        new TestCaseData((byte)job.JobId).SetName($"TopDelegatedOpener_{job.Key}"));

    [TestCaseSource(nameof(DelegatedOpeners))]
    public void DelegatedJobCanReachAndDamageTheFirstTarget(byte job)
    {
        using var session = new Session(job, TopRun.BeetleHealth, TopControlDuty.StackChasesFire, countdown: true);
        var owner = session.Game.Player!;
        var boss = session.Run.Boss!;
        var model = session.Runtime.RoomPlayerModel!;
        Assert.That(session.Game.World.Party.IsBotDriven(owner), Is.True);
        var hit = false;
        for (var i = 0; i < 60 && !hit; ++i)
        {
            session.Frames(5);
            hit = session.Runtime.Results.Any(h => h.SourceEntityId == owner.EntityId && h.TargetEntityId == boss.EntityId &&
                h.AppliedDelta > 0 && h.ActionId is not (7 or 8));
        }
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(hit, Is.True, session.Runtime.PlayerAiStatus);
        var row = session.Game.World.SimEvents.Meter.Capture(session.Game.Events.Elapsed).rows.Single(r => r.player);
        Assert.That(row.job, Is.EqualTo(job));
        Assert.That(row.damage, Is.Positive);
    }
}
