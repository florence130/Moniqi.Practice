using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void StartOriginalP1Preparation(string job = "SCH")
    {
        StartP1Source(job, job == "SGE" ? AnoMech.Core.Game.Party.PartyRole.ShieldHealer : AnoMech.Core.Game.Party.PartyRole.MainTank);
        P6Fight.P1Preparing = true;
        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        foreach (var enemy in game.World.Children.OfType<SimEnemy>()) enemy.SetTargetable(false);
        foreach (var member in game.World.Party.AllMembers()) { member.StopMoving(); member.SetPosition(Vector3.Zero); }
    }

    [TestCase("P1")]
    [TestCase("P2")]
    public void OpeningPrecastProtectsThePullUntilTheCasterFinishes(string phase)
    {
        StartOriginalP1Preparation();
        game.World.Numbers = AnoMech.Scenarios.Dragonsong.DragonsongNumbers.For(phase);
        var fight = P6Fight;
        var pulled = 0;
        var caster = game.World.Party.Get(AnoMech.Core.Game.Party.PartyRole.CasterDps)!;
        var opening = AnoMech.Scenarios.Dragonsong.DragonsongFight.OpeningSpell(caster.Proxy!.ClassJob);
        Assert.That(opening, Is.Positive);
        fight.WaitForOpeningCast(game.World, () => pulled++);
        fight.OpeningCastStarted(game.World, source, 25865, 1.4f);
        game.World.Events.Tick(.2f);
        Assert.That(pulled, Is.Zero);
        fight.OpeningCastStarted(game.World, caster, opening, 3f);
        game.World.Events.Tick(2.9f);
        Assert.That(AnoMech.Scenarios.Dragonsong.DragonsongFight.QuoteOutgoingDamage(game.World, source, boss,
            CombatDamageCategory.AutoAttack, 7).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
        Assert.That(pulled, Is.Zero);
        game.World.Events.Tick(.15f);
        Assert.That(pulled, Is.EqualTo(1));
        Assert.That(fight.OpeningPrecast, Is.False);
    }

    private DsrNpcSupportPlan? OriginalP1Preparation()
    {
        object?[] args = [source, bridge, null];
        var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareP1Preparation", Private)!.Invoke(runtime, args)!;
        return accepted ? (DsrNpcSupportPlan)args[2]! : null;
    }

    private void ReleaseOriginalP1Preparation(DsrNpcSupportPlan plan)
    {
        Assert.That(BeginP6Support(plan), Is.True);
        AdvanceP6Pet(plan.Cast.CastSeconds + .01);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(2.6);
    }

    private void FinishOriginalP1Preparation()
    {
        var eos = OriginalP1Preparation();
        Assert.That(eos?.Cast.ActionId, Is.EqualTo(17215));
        Assert.That(eos!.Cast.ManaCost, Is.EqualTo(200));
        Assert.That(eos.Cast.CastSeconds, Is.Positive);
        ReleaseOriginalP1Preparation(eos);
        Assert.That(bridge.Summons.Any(s => s.PetRow == 6 && s.State == "ready"), Is.True);
        var recitation = OriginalP1Preparation()!;
        Assert.That(recitation.Cast.ActionId, Is.EqualTo(16542));
        ReleaseOriginalP1Preparation(recitation);
        var adlo = OriginalP1Preparation()!;
        Assert.That(adlo.Cast.ActionId, Is.EqualTo(185));
        Assert.That(adlo.Cast.ManaCost, Is.Zero);
        ReleaseOriginalP1Preparation(adlo);
        var deploy = OriginalP1Preparation()!;
        Assert.That(deploy.Cast.ActionId, Is.EqualTo(3585));
        ReleaseOriginalP1Preparation(deploy);
        Assert.That(OriginalP1Preparation(), Is.Null);
        var rows = JsonSerializer.SerializeToElement(owned.CaptureExactShields()).EnumerateArray().ToArray();
        var spread = rows.Where(r => r.GetProperty("StatusId").GetUInt32() == 297).ToArray();
        Assert.That(spread.Length, Is.EqualTo(8));
        Assert.That(spread.Select(r => r.GetProperty("RemainingHp").GetInt64()).Distinct().Count(), Is.EqualTo(1));
        Assert.That(spread.Select(r => r.GetProperty("Expiry").GetDouble()).Distinct().Count(), Is.EqualTo(1));
        Assert.That(rows.Single(r => r.GetProperty("StatusId").GetUInt32() == 1918).GetProperty("TargetEntityId").GetUInt32(), Is.EqualTo(source.EntityId));
    }

    [Test]
    public void ThordanInterludeShieldRequiresTimeAndSpreadsOnlyTheOriginalGalvanize()
    {
        StartOriginalP1Preparation();
        P6Fight.P1Preparing = false;
        DsrNpcSupportPlan? Next(float left)
        {
            object?[] args = [source, bridge, left, null];
            var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareCriticalDeployment", Private)!.Invoke(runtime, args)!;
            return accepted ? (DsrNpcSupportPlan)args[3]! : null;
        }
        Assert.That(Next(3.8f), Is.Null);
        var recitation = Next(6.8f);
        Assert.That(recitation?.Cast.ActionId, Is.EqualTo(16542));
        ReleaseOriginalP1Preparation(recitation!);
        var adlo = Next(5.8f);
        Assert.That(adlo?.Cast.ActionId, Is.EqualTo(185));
        ReleaseOriginalP1Preparation(adlo!);
        var spread = Next(2.1f);
        Assert.That(spread?.Cast.ActionId, Is.EqualTo(3585));
        ReleaseOriginalP1Preparation(spread!);
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.True);
        Assert.That(Next(1f), Is.Null);
    }

    [Test]
    public void ThordanInterludeShieldSurvivesTheCompetingGroupHealUntilAdloIsReady()
    {
        StartOriginalP1Preparation();
        P6Fight.P1Preparing = false;
        P6Fight.EnterPhase("P2", [], []);
        P6Fight.SourceOwnsP1Support = true;
        boss.SetTargetable(true);
        P1OriginalInput("BIOLYSIS", "last-thordan-gcd", .75);
        boss.SetTargetable(false);
        var progression = new DragonsongProgression(game.World, P6Fight, new DragonsongPhaseActors(game.World, P6Fight));
        P6Fight.Progression = progression;
        typeof(DragonsongProgression).GetProperty(nameof(progression.Defeated), Private)!.SetValue(progression, true);
        typeof(DragonsongProgression).GetProperty(nameof(progression.DefeatedAt), Private)!.SetValue(progression, game.World.Events.Elapsed);
        var wounded = game.World.Party.AllMembers().OfType<SimPartyNpc>().Where(member => member != source).Take(3).ToArray();
        foreach (var member in wounded) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth * 63 / 100;
        fake.Frame(.01f, game.Tick);
        var recitation = PrepareP6Support();
        Assert.That(recitation?.Cast.ActionId, Is.EqualTo(16542));
        Assert.That(BeginP6Support(recitation!) && ReleaseP6Support(recitation!), Is.True);
        AdvanceP6Pet(.75);
        Assert.That(bridge.Resource("RECITATION"), Is.Positive);
        Assert.That(PrepareP6Support(), Is.Null, "The previous GCD is still recovering.");
        var low = wounded[0];
        var native = fake.BattleCharas.ActorAt(low.Proxy!.Slot)!;
        native.Health = low.MaxHealth / 4;
        fake.Frame(.01f, game.Tick);
        object?[] urgent = [source, bridge, 5.9f, null];
        Assert.That(typeof(ClientCombatRuntime).GetMethod("TryPrepareCriticalDeployment", Private)!.Invoke(runtime, urgent), Is.False);
        native.Health = low.MaxHealth * 63 / 100;
        fake.Frame(.01f, game.Tick);
        AdvanceP6Pet(1.1);
        var adlo = PrepareP6Support();
        Assert.That(adlo?.Cast.ActionId, Is.EqualTo(185));
        Assert.That(BeginP6Support(adlo!), Is.True);
        AdvanceP6Pet(adlo!.Cast.CastSeconds + .01);
        Assert.That(ReleaseP6Support(adlo), Is.True);
        AdvanceP6Pet(.8);
        var deploy = PrepareP6Support();
        Assert.That(deploy?.Cast.ActionId, Is.EqualTo(3585));
        Assert.That(BeginP6Support(deploy!) && ReleaseP6Support(deploy!), Is.True);
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.True);
    }

    [Test]
    public void SecondGigaflarePreparesCriticalDeploymentFromTheActivePartyPlan()
    {
        StartOriginalP1Preparation();
        P6Fight.P1Preparing = false;
        P6Fight.EnterPhase("P7", [], []);
        SetP6Clock(128f);
        P6Fight.SetFinalOutputDeadline(220f);
        P6Fight.InitializeFinalRaidPlan(game.World, Enumerable.Repeat(bridge, 7));
        P6Fight.SecondGigaflareAt = 138.8f;
        var recitation = PrepareP6Support();
        Assert.That(recitation?.Cast.ActionId, Is.EqualTo(16542));
        Assert.That(BeginP6Support(recitation!) && ReleaseP6Support(recitation!), Is.True);
        AdvanceP6Pet(.85);
        var adlo = PrepareP6Support();
        Assert.That(adlo?.Cast.ActionId, Is.EqualTo(185));
        Assert.That(BeginP6Support(adlo!), Is.True);
        AdvanceP6Pet(adlo!.Cast.CastSeconds + .02);
        Assert.That(ReleaseP6Support(adlo), Is.True);
        AdvanceP6Pet(.85);
        var spread = PrepareP6Support();
        Assert.That(spread?.Cast.ActionId, Is.EqualTo(3585));
        Assert.That(BeginP6Support(spread!) && ReleaseP6Support(spread!), Is.True);
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.True);
    }

    [Test]
    public void OpeningFormationWaitsBeforeAdmittingTheOriginalSummon()
    {
        StartOriginalP1Preparation();
        P6Fight.WaitingForOpeningFormation = true;
        Assert.That(OriginalP1Preparation(), Is.Null);
        P6Fight.WaitingForOpeningFormation = false;
        FinishOriginalP1Preparation();
    }

    [TestCase("P1")]
    [TestCase("P2")]
    public void P1PreparationUsesOriginalEosThenCriticalDeploymentAndEightExactShieldsWithoutCombatResources(string phase)
    {
        StartOriginalP1Preparation();
        if (phase == "P2")
        {
            game.World.Numbers = AnoMech.Scenarios.Dragonsong.DragonsongNumbers.For(phase, P6Fight);
            P6Fight.P1Preparing = false;
            P6Fight.P2Preparing = true;
        }
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.False);
        FinishOriginalP1Preparation();
        Assert.Multiple(() =>
        {
            Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.True);
            Assert.That(runtime.P1PreparationInputsConfirmed, Is.True, "Actual preparation gate must observe the same original native sequences, not just shield presence");
            Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
            Assert.That(bridge.Resource("IN_COMBAT"), Is.Zero);
            Assert.That(bridge.Resource("RECITATION"), Is.Zero);
            Assert.That(OriginalP1Preparation(), Is.Null, "A confirmed preparation is not submitted repeatedly while the gate observes effects");
            Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        });
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Preparation = runtime.P1PreparationSnapshot,
            Shields = owned.CaptureExactShields(), Source = bridge.Snapshot, Pet = bridge.Summons }));
    }

    [Test]
    public void P1PreparationCastEndWaitsForOriginalDelayedAdloquiumReceiptWithoutMarkingFailure()
    {
        StartOriginalP1Preparation();
        ReleaseOriginalP1Preparation(OriginalP1Preparation()!);
        ReleaseOriginalP1Preparation(OriginalP1Preparation()!);
        var succor = OriginalP1Preparation()!;
        Assert.That(BeginP6Support(succor), Is.True);
        AdvanceP6Pet(succor.Cast.CastSeconds + .01);
        Assert.That(ReleaseP6Support(succor), Is.True);
        var pending = JsonSerializer.SerializeToElement(runtime.P1PreparationSnapshot).GetProperty("Actors").EnumerateArray()
            .Single().GetProperty("Inputs").EnumerateArray().Single(input => input.GetProperty("Action").GetUInt32() == 185);
        Assert.Multiple(() =>
        {
            Assert.That(pending.GetProperty("Released").GetBoolean(), Is.True);
            Assert.That(pending.GetProperty("Failed").GetBoolean(), Is.False);
            Assert.That(pending.GetProperty("CommandConfirmed").GetBoolean(), Is.False);
            Assert.That(runtime.P1PreparationInputsConfirmed, Is.False);
            Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.False);
            Assert.That(OriginalP1Preparation(), Is.Null);
        });
        AdvanceP6Pet(1.3);
        Assert.Multiple(() =>
        {
            Assert.That(runtime.P1PreparationInputsConfirmed, Is.True);
            Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.False);
            Assert.That(OriginalP1Preparation()?.Cast.ActionId, Is.EqualTo(3585));
        });
    }

    [TestCase("missing")]
    [TestCase("short-duration")]
    [TestCase("wrong-source")]
    public void P1PreparationReadinessRejectsIncompleteExpiredOrForeignShieldReceipts(string cause)
    {
        StartOriginalP1Preparation();
        FinishOriginalP1Preparation();
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.True);
        var provider = actor;
        if (cause == "missing") recipient.FindStatus(297, source.GameObjectId)!.Despawn();
        if (cause == "short-duration") AdvanceP6Pet(20);
        if (cause == "wrong-source") { Assert.That(owned.TryBind(recipient, out var wrong), Is.True); provider = wrong!; }
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, provider), Is.False);
        Assert.That(OriginalP1Preparation(), Is.Null, "Missing effects must fail the one-shot gate, not fabricate/replay Succor");
    }

    [Test]
    public void P1PreparationSageShieldsEightBeforePullWhenReplacingScholar()
    {
        StartOriginalP1Preparation("SGE");
        var eukrasia = OriginalP1Preparation();
        Assert.That(eukrasia?.Cast.ActionId, Is.EqualTo(24290));
        ReleaseOriginalP1Preparation(eukrasia!);
        var groupShield = OriginalP1Preparation();
        Assert.That(groupShield?.Cast.ActionId, Is.EqualTo(24292));
        ReleaseOriginalP1Preparation(groupShield!);
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor, 2609), Is.True);
        Assert.That(OriginalP1Preparation(), Is.Null);
    }

    [Test]
    public void P1PreparationSummonerCallsCarbuncleOnceBeforePull()
    {
        StartOriginalP1Preparation("SMN");
        var summon = OriginalP1Preparation();
        Assert.That(summon?.Cast.ActionId, Is.EqualTo(25798));
        Assert.That(summon!.Cast.ManaCost, Is.EqualTo(400));
        ReleaseOriginalP1Preparation(summon);
        Assert.That(bridge.Summons.Single().PetRow, Is.EqualTo(23));
        Assert.That(bridge.Summons.Single().State, Is.EqualTo("ready"));
        Assert.That(OriginalP1Preparation(), Is.Null);
    }

    [TestCase("not-preparing")]
    [TestCase("unselected")]
    [TestCase("hostile-target")]
    public void P1PreparationCannotTakeAnOffensiveGcdOutsideTheSelectedPrepullGate(string cause)
    {
        StartOriginalP1Preparation();
        if (cause == "not-preparing") P6Fight.P1Preparing = false;
        if (cause == "unselected") P6Fight.SourceOwnsP1Support = false;
        if (cause == "hostile-target") boss.SetTargetable(true);
        Assert.That(OriginalP1Preparation(), Is.Null);
        Assert.That(bridge.Resource("MONIQI_PERSISTENT_EOS"), Is.Zero);
        Assert.That(bridge.Resource("AETHERFLOW"), Is.Zero);
    }

    [Test]
    public void P1PreparationWaitsForActualDeploymentRangeAndCannotReplayACancelledOriginalCast()
    {
        StartOriginalP1Preparation();
        ReleaseOriginalP1Preparation(OriginalP1Preparation()!);
        ReleaseOriginalP1Preparation(OriginalP1Preparation()!);
        ReleaseOriginalP1Preparation(OriginalP1Preparation()!);
        recipient.SetPosition(new Vector3(100, 0, 0));
        Assert.That(OriginalP1Preparation(), Is.Null);
        recipient.SetPosition(Vector3.Zero);
        var succor = OriginalP1Preparation()!;
        Assert.That(BeginP6Support(succor), Is.True);
        runtime.CancelPrepared(source, succor.Cast);
        AdvanceP6Pet(4);
        Assert.That(ClientCombatRuntime.P1PreparationShieldSetReady(game.World, owned, actor), Is.False);
        Assert.That(OriginalP1Preparation(), Is.Null);
    }

    [Test]
    public void P1PreparationPlayerAdmissionAcceptsOriginalCriticalShieldPreparation()
    {
        StartOriginalP1Preparation();
        Assert.That(ClientCombatRuntime.OriginalP1PreparationSpell(bridge.Actions(17215).Single(a => a.Key == "SUMMON_EOS")), Is.True);
        Assert.That(ClientCombatRuntime.OriginalP1PreparationSpell(bridge.Actions(185).Single(a => a.Key == "ADLOQUIUM")), Is.True);
        Assert.That(ClientCombatRuntime.OriginalP1PreparationSpell(bridge.Actions(190).Single(a => a.Key == "PHYSICK")), Is.False);
        Assert.That(ClientCombatRuntime.OriginalP1PreparationSpell(bridge.Actions(16540).Single(a => a.Key == "BIOLYSIS")), Is.False);
    }
}
