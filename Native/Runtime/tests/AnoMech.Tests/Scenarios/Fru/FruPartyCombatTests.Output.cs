using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed partial class FruPartyCombatTests
{
    private static (Training Arena, SimCharacter Dragoon) StartDragoonPartner(FakeGame fake, Game game)
    {
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var control = NpcControlService.For(game);
        var jobs = control.PartySetup().Select(s => s.job).ToArray();
        jobs[(int)PartyRole.MeleeDpsB] = 22;
        control.SetPartySetup(new() { dutyId = "fru", playerJob = 30, role = (int)PartyRole.MeleeDpsA, partyJobs = jobs });
        var arena = new Training { Admit = false };
        game.StartScenario(new(arena, control.CreateEncounterParty(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        return (arena, game.World.Party.Get(PartyRole.MeleeDpsB)!);
    }

    [Test]
    public void DragoonPartnerFillsDisengagementAndResumesMeleeOnReturn()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var (arena, dragoon) = StartDragoonPartner(fake, game);
        var hits = new List<uint>();
        FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
        {
            if (hit.SourceEntityId == dragoon.EntityId && hit.TargetEntityId == arena.Boss.EntityId &&
                hit.HealthAfter < hit.HealthBefore && hit.ActionId is 90 or 75 or 36955 or 36954)
                hits.Add(hit.ActionId);
        };
        void StepAt(float distance, int expectedHits)
        {
            dragoon.SetPosition(arena.Boss.Position + Vector3.UnitX * (arena.Boss.HitboxRadius + dragoon.HitboxRadius + distance));
            for (int i = 0; i < 120 && hits.Count < expectedHits; i++) fake.Frame(.04f, game.Tick);
        }
        arena.Admit = true;
        StepAt(2, 1);
        StepAt(12, 2);
        StepAt(2, 3);
        Assert.That(hits, Is.EqualTo(new uint[] { 75, 90, 36955 }));
    }

    [Test]
    public void DragoonPartnerWeavesLifeSurgeForMeleeFinishers()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var (arena, dragoon) = StartDragoonPartner(fake, game);
        dragoon.SetPosition(arena.Boss.Position);
        arena.Admit = true;
        var finishers = new List<CombatResolutionResult>();
        var boosted = new List<CombatResolutionResult>();
        string id = dragoon.EntityId.ToString("X8");
        int SurgeCount() => fake.Timeline.Rows.Count(r => r["actor"] == id && r["kind"] == "ability" && r["id"] == "83");
        FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
        {
            if (hit.SourceEntityId == dragoon.EntityId && hit.TargetEntityId == arena.Boss.EntityId &&
                hit.ActionId is 25771 or 36952 && hit.HealthAfter < hit.HealthBefore)
            {
                finishers.Add(hit);
                if (SurgeCount() > boosted.Count) boosted.Add(hit);
            }
        };
        // A ready Starcross or Rise can occupy the first weave. Both initial
        // charges must still land on the two branches before a recharge is possible.
        for (int i = 0; i < 800 && finishers.Count < 3; ++i) fake.Frame(.04f, game.Tick);
        Assert.That(SurgeCount(), Is.EqualTo(2), string.Join(" ", fake.Timeline.Rows
            .Where(r => r["actor"] == id && r["kind"] == "ability").Select(r => r["id"])));
        Assert.That(boosted.Select(hit => hit.ActionId), Is.EquivalentTo(new uint[] { 36952, 25771 }));
        foreach (var hit in boosted)
            Assert.That(hit.CalculationSteps!["critical"], Is.EqualTo(1), hit.ActionId.ToString());
    }

    private static void WithAutomaticStage(EdenPhase stage, byte job,
        Action<FakeGame, Game, FruEncounterScenario, FruPartyCombat> check, int[]? jobs = null, int? damageBonus = null)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = CombatGear100.For(job).Hp;
        using var game = new Game();
        var config = new Configuration();
        if (damageBonus.HasValue) config.AiDamageBonusPercent = damageBonus.Value;
        DalamudServices.Install(nameof(Plugin.Config), config);
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(stage);
        if (jobs == null) game.StartScenario(scenario.CreateRun(1079));
        else
        {
            fake.Frame(.04f, game.Tick);
            var control = NpcControlService.For(game);
            control.SetPartySetup(new()
            {
                dutyId = "fru", playerJob = job, role = Array.IndexOf(jobs, (int)job),
                partyJobs = jobs, dancePartnerSeat = -1
            });
            game.StartScenario(new(scenario, control.CreateEncounterParty(), 0, 0, 1079));
        }
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var party = FruPartyCombat.Of(game)!;
            DriveRecordedPlayer(game, party);
            check(fake, game, scenario, party);
            Assert.That(game.GodMode, Is.False);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void BlackHaloWeaveConsidersBothTanksAndConfirmedShields()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        StartDragoonPartner(fake, game);
        var party = game.World.Party;
        var main = party.Get(PartyRole.MainTank)!;
        var off = party.Get(PartyRole.OffTank)!;
        var healer = party.Get(PartyRole.RegenHealer)!;
        main.SetPosition(healer.Position);
        off.SetPosition(healer.Position);
        SimCharacter? Patient() => FruPartyCombat.BlackHaloPatient(party, healer, 30);
        Assert.That(Patient(), Is.Null);
        main.ApplyDamage(main.Health - 15211, 40290);
        off.ApplyDamage(off.Health - 161144, 40290);
        Assert.That(Patient(), Is.SameAs(main));
        main.SetExactShieldDisplay(this, () => 160000);
        Assert.That(Patient(), Is.SameAs(off));
        main.ClearExactShieldDisplay(this);
        main.SetPosition(healer.Position + Vector3.UnitX * 40);
        Assert.That(Patient(), Is.SameAs(off));
    }

    [Test]
    public void UsurperBurstHoldFinishesPaidEnshroudAndKeepsFeint()
    {
        // At baseline damage the hit crossing 20% lands just after Enshroud starts.
        WithAutomaticStage(EdenPhase.Usurper, 39, (fake, game, scenario, party) =>
        {
            var reaper = game.World.Party.Player!;
            var hits = new List<uint>();
            bool started = false, feint = false;
            party.ObserveRecordedInput = (input, model, accepted) =>
            {
                if (!accepted || input.Seat != reaper.Role || scenario.CombatPhase != EdenPhase.Usurper) return;
                if (input.Action == 24394)
                {
                    Assert.That(party.HoldUsurperBurst, Is.False, "Do not start a new Enshroud after passing the check.");
                    started = true;
                }
                if (input.Action == 7549 && party.HoldUsurperBurst) feint = true;
            };
            party.ObserveSettlement = hit =>
            {
                if (scenario.CombatPhase == EdenPhase.Usurper && hit.SourceEntityId == reaper.EntityId &&
                    hit.HealthAfter < hit.HealthBefore && party.HoldUsurperBurst &&
                    hit.ActionId is 24395 or 24396 or 24398 or 24399 or 36969) hits.Add(hit.ActionId);
            };
            while (!game.Paused && game.Events.Elapsed < 210 && scenario.CombatPhase == EdenPhase.Usurper)
                fake.Frame(.04f, game.Tick);
            Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Ice));
            Assert.That(started, Is.True);
            Assert.That(hits.Count(a => a is 24395 or 24396), Is.EqualTo(4), string.Join(" ", hits));
            Assert.That(hits, Does.Contain(24399u));
            Assert.That(feint, Is.True);
        }, [32, 19, 24, 28, 30, 39, 31, 25], damageBonus: 0);
    }

    [Test]
    public void DancerCrystalSwingsStayOnLightsAfterAreaFinishers()
    {
        WithAutomaticStage(EdenPhase.Ice, 35, (fake, game, scenario, party) =>
        {
            var dancer = game.World.Party.Get(PartyRole.PhysRangedDps)!;
            Assert.That(dancer.Proxy!.ClassJob, Is.EqualTo(38));
            var hits = new List<(uint Action, EdenActor Target)>();
            party.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == dancer.EntityId && hit.HealthAfter < hit.HealthBefore &&
                    scenario.DamageTargets.FirstOrDefault(t => t.EntityId == hit.TargetEntityId) is { } target)
                    hits.Add((hit.ActionId, (EdenActor)target.BNpcBaseId));
            };
            float start = FruTestPull.FinishCountdown(fake, game, scenario);
            while (game.Events.Elapsed - start < FruIceSequence.RayAimAt && !game.Paused)
                fake.Frame(.04f, game.Tick);
            Assert.That(hits, Does.Contain((7u, EdenActor.Light)));
            Assert.That(hits, Does.Not.Contain((7u, EdenActor.Dark)));
            int splash = hits.FindIndex(h => h.Target == EdenActor.Dark && h.Action is 16196 or 36984);
            Assert.That(splash, Is.Not.Negative, "Area finishers must still hit nearby dark crystals.");
            Assert.That(hits.Skip(splash + 1), Does.Contain((7u, EdenActor.Light)));
        });
    }

    [Test]
    public void JointHarvestMoonKeepsItsTwoTargetsAfterAnOccupiedGcd()
    {
        WithAutomaticStage(EdenPhase.Both, 35, (fake, game, scenario, party) =>
        {
            var reaper = (SimPartyNpc)game.World.Party.Get(PartyRole.MeleeDpsB)!;
            float start = FruTestPull.FinishCountdown(fake, game, scenario);
            var moon = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Single(i => i.Action == 24388);
            float slot = start + moon.TimeMs / 1000f;
            while (game.Events.Elapsed < slot - .2f && !game.Paused) fake.Frame(.04f, game.Tick);
            var model = party.Model(reaper)!;
            Assert.That(model.Resource("SOULSOW"), Is.Positive);
            var originals = scenario.DamageTargets.Select(e => e.EntityId).ToArray();
            Assert.That(originals, Has.Length.EqualTo(2));
            // Keep the normal movement and job clocks running while the manual seat owns this slot.
            reaper.ManualActionUntil = slot + 3.4f;
            var hits = new List<CombatResolutionResult>();
            party.ObserveSettlement = hit =>
            {
                if (hit.SourceEntityId == reaper.EntityId && hit.ActionId == 24388 && hit.HealthAfter < hit.HealthBefore)
                {
                    Assert.That(game.Events.Elapsed, Is.GreaterThan(reaper.ManualActionUntil));
                    hits.Add(hit);
                }
            };
            while (game.Events.Elapsed < slot + 6 && !game.Paused) fake.Frame(.04f, game.Tick);
            Assert.That(hits.Select(hit => hit.TargetEntityId), Is.EquivalentTo(originals));
            Assert.That(model.Resource("SOULSOW"), Is.Zero);
        });
    }

    [Test]
    public void LastRaitonLandsOnOracleAfterUsurperHides()
    {
        WithAutomaticStage(EdenPhase.Both, 35, (fake, game, scenario, party) =>
        {
            var ninja = game.World.Party.Get(PartyRole.MeleeDpsA)!;
            float start = FruTestPull.FinishCountdown(fake, game, scenario);
            var usurper = scenario.DamageTargets.Single();
            bool landed = false;
            var cancelled = new List<uint>();
            party.ObserveSettlement = hit =>
            {
                if (hit.State == "cancelled" && hit.ActionId is 16005 or 36985 or 24380 or 24389 or 24390 or 24391 or 24393)
                    cancelled.Add(hit.ActionId);
                if (hit.SourceEntityId != ninja.EntityId || hit.ActionId != 2267 || usurper.Targetable ||
                    hit.HealthAfter >= hit.HealthBefore) return;
                var oracle = scenario.DamageTargets.Single(e => e.BNpcBaseId == (uint)EdenActor.JointOracle);
                Assert.That(hit.TargetEntityId, Is.EqualTo(oracle.EntityId));
                landed = true;
            };
            while (game.Events.Elapsed - start < 101 && !game.Paused)
                fake.Frame(.04f, game.Tick);
            Assert.That(landed, Is.True, "The last Raiton must deal damage before the Oracle hides.");
            Assert.That(cancelled, Is.Empty, "A late spender must keep its resource for the return.");
        });
    }

    [Test]
    public void JointNinjaUsesDaggerOnlyWhenNeitherOriginalIsInMelee()
    {
        WithAutomaticStage(EdenPhase.Both, 30, (fake, game, scenario, party) =>
        {
            var submit = party.RequestPlayerInput!;
            int ranged = 0, singleReach = 0;
            party.RequestPlayerInput = (action, source, target, cast) =>
            {
                if (scenario.DamageTargets is { Count: 2 } enemies &&
                    action is 2247 or 2240 or 2242 or 2255 or 3563 or 25778)
                {
                    var reachable = enemies.Where(e => CombatAttackTarget.Available(e) &&
                        CombatAttackTarget.InRange(source, e, 3)).ToArray();
                    if (action == 2247)
                    {
                        Assert.That(reachable, Is.Empty, $"Avoidable dagger at {game.Events.Elapsed:F2}s");
                        ranged++;
                    }
                    else if (reachable.Length == 1)
                    {
                        Assert.That(target, Is.SameAs(reachable[0]));
                        singleReach++;
                    }
                }
                return submit(action, source, target, cast);
            };
            float start = FruTestPull.FinishCountdown(fake, game, scenario);
            while (game.Events.Elapsed - start < 73 && !game.Paused)
                fake.Frame(.04f, game.Tick);
            Assert.That(ranged, Is.Positive, "The spread still takes the ninja out of melee.");
            Assert.That(singleReach, Is.Positive, "Use the original still in reach during Somber Dance.");
        });
    }

    [TestCase(EdenPhase.Usurper)]
    [TestCase(EdenPhase.Fatebreaker)]
    public void UsurperPartyWithDragoonMachinistAndBlackMageSurvivesIceAge(EdenPhase start)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 30;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = CombatGear100.For(30).Hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var control = NpcControlService.For(game);
        control.SetPartySetup(new()
        {
            dutyId = "fru", playerJob = 30, role = (int)PartyRole.MeleeDpsA,
            partyJobs = [32, 19, 24, 28, 30, 22, 31, 25], dancePartnerSeat = -1
        });
        var scenario = start == EdenPhase.Usurper ? FruEncounterScenario.FromStage(start) : new FruEncounterScenario();
        game.StartScenario(new(scenario, control.CreateEncounterParty(), 0, 0, 1079));
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            var party = FruPartyCombat.Of(game)!;
            DriveRecordedPlayer(game, party);
            var boosted = new HashSet<uint>();
            var ninja = game.World.Party.Get(PartyRole.MeleeDpsA)!;
            var dragoon = game.World.Party.Get(PartyRole.MeleeDpsB)!;
            var bunshins = new List<float>();
            var phantoms = new List<float>();
            var raitons = new List<float>();
            var dives = new List<uint>();
            float? meisui = null, bhavacakra = null;
            party.ObserveRecordedInput = (input, model, accepted) =>
            {
                if (scenario.CombatPhase != EdenPhase.Usurper || !accepted || input.Seat != PartyRole.MeleeDpsA) return;
                if (input.Action == 16493) bunshins.Add(game.Events.Elapsed);
                if (input.Action == 16489 && model?.Resource("NINKI") >= 95) meisui = game.Events.Elapsed;
            };
            party.ObserveSettlement = hit =>
            {
                if (hit.HealthAfter >= hit.HealthBefore) return;
                if (scenario.CombatPhase == EdenPhase.Usurper && hit.SourceEntityId == ninja.EntityId)
                {
                    if (hit.ActionId == 25774) phantoms.Add(game.Events.Elapsed);
                    if (hit.ActionId == 2267) raitons.Add(game.Events.Elapsed);
                    if (hit.ActionId == 7402 && meisui != null) bhavacakra ??= game.Events.Elapsed;
                }
                if (scenario.CombatPhase == EdenPhase.Ice && hit.SourceEntityId == dragoon.EntityId &&
                    hit.ActionId is 16480 or 36956)
                {
                    Assert.That(scenario.DamageTargets.Single(enemy => enemy.EntityId == hit.TargetEntityId).BNpcBaseId,
                        Is.EqualTo((uint)EdenActor.Veil));
                    dives.Add(hit.ActionId);
                }
                if (scenario.CombatPhase == EdenPhase.Ice &&
                    hit.CalculationSteps?.GetValueOrDefault("medicineMainStatBonus") > 0 &&
                    scenario.DamageTargets.Any(enemy => enemy.EntityId == hit.TargetEntityId && enemy.BNpcBaseId == (uint)EdenActor.Light))
                    boosted.Add(hit.SourceEntityId);
            };
            while (game.Events.Elapsed < 480 && !game.Paused && scenario.CombatPhase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Ice)
            {
                fake.Frame(.04f, game.Tick);
                if (game.World.Party.ActiveMembers().Count() != 8) Assert.Fail($"Party death at {game.Events.Elapsed:F2}s");
            }
            Assert.That(game.GodMode, Is.False);
            Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Oracle));
            Assert.That(bunshins, Has.Count.EqualTo(2));
            Assert.That(bunshins[1] - bunshins[0], Is.GreaterThanOrEqualTo(89.99f));
            Assert.That(phantoms, Has.Count.EqualTo(2), "Both Bunshin windows must produce a damaging Phantom Kamaitachi.");
            Assert.That(phantoms[0], Is.InRange(bunshins[0], bunshins[1]));
            Assert.That(phantoms[1], Is.GreaterThan(bunshins[1]));
            Assert.That(raitons, Has.Some.InRange(phantoms[0], phantoms[0] + 10f),
                "The first Raiton must land before the original disappears for Diamond Dust.");
            Assert.That(meisui, Is.Not.Null);
            Assert.That(bhavacakra - meisui, Is.InRange(0, 6f), "Spend Ninki in the first free weave following Meisui.");
            Assert.That(dives, Is.EqualTo(new uint[] { 16480, 36956 }));
            foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps })
                Assert.That(boosted, Does.Contain(game.World.Party.Get(role)!.EntityId), role.ToString());
        }
        finally { DebugBotControl.Enabled = previous; }
    }
}
