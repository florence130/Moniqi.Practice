using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ManualAstrologianTests
{
    [TestCase(90, true, false, 1)]
    [TestCase(100, true, false, 1)]
    [TestCase(90, true, true, 0)]
    [TestCase(100, true, true, 0)]
    [TestCase(90, false, false, 0)]
    [TestCase(100, false, false, 0)]
    public void CollectiveUsesItsSheetTimelineOnlyWhenProvenMissing(int level, bool readable, bool present, int expected)
    {
        using var p = new ManualJobPractice(level, 33);
        var proxy = (FakeBattleChara)p.Player.Proxy!;
        proxy.TimelineReadbackAvailable = readable;
        if (present) proxy.PlayingTimelines[5298] = 0;
        var center = p.Player.Position;
        p.Press(3613, p.Player, 1);
        p.Status(2283, 1);
        Assert.That(((FakeActionTimelinePreload)Natives.TimelinePreload!).Requested
            .Count(t => t == (5298, "ability/2gl_astro/abl032")), Is.EqualTo(1));
        var views = new List<RoomGroundView>();
        p.Model.CollectRoomFields(views);
        var field = views.Single(v => v.Action == 3613);
        Assert.That(CombatJobModelBridge.RoomGroundRule("AST", field.Action, (byte)level)?.Kind, Is.EqualTo("collective"));
        Assert.That(CombatJobModelBridge.RoomGroundRule("SCH", field.Action, (byte)level), Is.Null);
        views.Clear();
        p.Model.CollectRoomFields(views);
        Assert.That(views.Single(v => v.Action == 3613), Is.EqualTo(field));
        p.Player.SetPosition(p.Player.Position + Vector3.UnitZ);
        var barrier = ((FakeGroundVfx)Natives.GroundVfx).Instances.Single(e => e.Row == 379);
        Assert.That(barrier.Position, Is.EqualTo(center));
        Assert.That(barrier.Releases, Is.Zero);
        proxy.TimelineReadbackAvailable = true;
        proxy.PlayingTimelines.Clear();
        p.Wait(.3);
        p.Status(2283, null);
        Assert.That(barrier.Releases, Is.EqualTo(1));
        views.Clear();
        p.Model.CollectRoomFields(views);
        Assert.That(views.Any(v => v.Action == 3613), Is.False);
        Assert.That(p.Fake.Timeline.Rows.Count(r => r["actor"] == p.Player.EntityId.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(5298)), Is.EqualTo(expected));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void StartingAnAcceptedCastStopsCollectiveBeforeThatCastCompletes(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Press(3613, p.Player, 1);
        var cast = p.Model.SelectManualAction(3594, allowQueue: false)!.CastSeconds;
        Assert.That(cast, Is.GreaterThan(.2));
        var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 3594, p.Player.GameObjectId.Id, cast, 2);
        if (level == 90) Assert.That(p.Runtime.BeginPlayerModelInput(input, false, () => { }), Is.True);
        else p.Runtime.ObserveAccepted(input);
        p.Wait(.2);
        p.Status(2283, null);
        p.Status(849, 1);
        p.Status(956, 1);
        Assert.That(p.Model.Resource("COLLECTIVE_UNCONSCIOUS"), Is.Zero);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void CollectiveRefreshesOnlyInRangeAndStopsOnTheNextAction(int level)
    {
        using var p = new ManualJobPractice(level, 33, solo: false);
        foreach (var bot in p.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var ally = p.Game.World.Party.Get(PartyRole.MainTank)!;
        var far = p.Game.World.Party.AllMembers().First(m => m != p.Player && m != ally);
        ally.SetPosition(p.Player.Position + Vector3.UnitX * 16);
        far.SetPosition(p.Player.Position + Vector3.UnitX * 40);
        ally.ApplyDamage(60000, 7);
        far.ApplyDamage(60000, 7);
        p.Wait(.1);
        p.Press(3613, p.Player, 1);
        Assert.That(ally.FindStatus(849, p.Player.GameObjectId), Is.Not.Null);
        Assert.That(ally.FindStatus(956, p.Player.GameObjectId), Is.Null);
        Assert.That(far.FindStatus(849, p.Player.GameObjectId), Is.Null);
        ally.SetPosition(p.Player.Position);
        p.Wait(2.5);
        Assert.That(p.Model.Faulted, Is.False, p.Model.Failure);
        p.Status(2283, 1);
        Assert.That(ally.FindStatus(956, p.Player.GameObjectId), Is.Not.Null,
            $"wheel at {p.Player.Position}, target at {ally.Position}, target alive={!ally.Dead}");
        var before = ally.Health;
        ally.SetPosition(p.Player.Position + Vector3.UnitX * 40);
        p.Press(3594, p.Player, 1);
        p.Status(2283, null);
        p.Wait(3.2);
        Assert.That(ally.FindStatus(849, p.Player.GameObjectId), Is.Null);
        Assert.That(ally.FindStatus(956, p.Player.GameObjectId), Is.Not.Null);
        Assert.That(ally.Health, Is.GreaterThan(before));
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 3613 && r.TargetEntityId == far.EntityId), Is.False);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void InterruptedCollectiveDoesNotRestoreDispelledOrPreviousLifeGrants(int level)
    {
        using var p = new ManualJobPractice(level, 33, solo: false);
        foreach (var bot in p.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var ally = p.Game.World.Party.Get(PartyRole.MainTank)!;
        ally.SetPosition(p.Player.Position);
        p.Wait(.1);
        p.Press(3613, p.Player, 1);
        Assert.That(ally.FindStatus(956, p.Player.GameObjectId), Is.Not.Null);
        p.Player.FindStatus(849, p.Player.GameObjectId)!.Despawn();
        p.Player.SetPosition(p.Player.Position + Vector3.UnitX);
        p.Wait(.2);
        p.Status(2283, null);
        p.Status(849, null);
        Assert.That(ally.Die(0, "Collective recipient life test"), Is.True);
        ally.ReviveFromLimitBreak();
        ally.ApplyDamage(30000, 7);
        p.Wait(4);
        Assert.That(ally.FindStatus(956, p.Player.GameObjectId), Is.Null);
        Assert.That(ally.FindStatus(849, p.Player.GameObjectId), Is.Null);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 3613 && r.TargetEntityId == ally.EntityId &&
            r.AppliedDelta > 0), Is.False);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void CollectiveIgnoresInitialFacingAndPositionNoise(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Press(3613, p.Player, 0);
        p.Player.SetRotation(p.Player.Rotation + 1);
        p.Player.SetPosition(p.Player.Position + Vector3.UnitX * .001f);
        p.Wait(.7);
        p.Status(2283, 1);
        p.Player.SetPosition(p.Player.Position + Vector3.UnitX);
        p.Wait(.2);
        p.Status(2283, null);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void TurningLateInCollectiveStopsChannelButRetainsRefreshedEffects(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Player.ApplyDamage(100000, 7);
        p.Press(3613, p.Player, 16);
        p.Status(2283, 1);
        p.Status(849, 1);
        p.Status(956, 1);
        var ticks = p.Runtime.Results.Count(r => r.ActionId == 3613 && r.AppliedDelta > 0);
        // AI navigation commands are ignored for a human player. Simulate the client's turn.
        var facing = p.Player.Rotation;
        p.Player.SetRotation(facing + 1);
        Assert.That(p.Player.Rotation, Is.Not.EqualTo(facing));
        p.Wait(.2);
        p.Status(2283, null);
        p.Status(849, 1);
        p.Wait(3.2);
        p.Status(849, null);
        p.Status(956, 1);
        Assert.That(p.Runtime.Results.Count(r => r.ActionId == 3613 && r.AppliedDelta > 0), Is.GreaterThan(ticks));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ReleasedDetonationSurvivesImmediatePhaseChange(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Player.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, 2, ground: true);
        p.Press(7439, p.Player, 0, replacement: 8324);
        p.Game.World.SetDamageContext("after-release");
        p.Wait(3);
        var hits = p.Runtime.Results.Where(r => r.ActionId == 8324 && r.AppliedDelta != 0).ToArray();
        Assert.That(hits.Count(r => r.TargetEntityId == p.Player.EntityId), Is.EqualTo(1));
        Assert.That(hits.Count(r => r.TargetEntityId == p.Dummy.EntityId), Is.EqualTo(1));
        Assert.That(p.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7440), Is.EqualTo(1));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void SourceDeathRetiresStarBeforeAutomaticDetonation(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Press(7439, p.Player, 2, ground: true);
        Assert.That(p.Player.Die(0, "Earthly Star life test"), Is.True);
        p.Wait(20);
        Assert.That(p.Model.CanDetonateStar, Is.False);
        Assert.That(p.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId is 7440 or 7441), Is.False);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void MovingEndsCollectiveButLeavesMitigationTailAndIndependentRegen(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Player.ApplyDamage(50000, 7);
        uint Taken() => IncomingDamage.Taken(p.Player, new(20000, 20000, 20000, 20000), DamageKind.Magic, new(278), false);
        var baseline = Taken();
        p.Press(3613, p.Player, .7);
        Assert.That(Taken(), Is.EqualTo(baseline * .9).Within(1), p.Model.AuraHealingReason);
        p.Status(2283, 1);
        p.Status(849, 1);
        p.Status(956, 1);
        p.Player.SetPosition(p.Player.Position + Vector3.UnitX);
        p.Wait(.15);
        p.Status(2283, null);
        p.Status(849, 1);
        p.Wait(3.2);
        p.Status(849, null);
        Assert.That(Taken(), Is.EqualTo(baseline));
        p.Status(956, 1);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 3613 && r.AppliedDelta > 0), Is.True);
        p.Wait(13);
        p.Status(956, null);
    }

    [TestCase(90, false)]
    [TestCase(90, true)]
    [TestCase(100, false)]
    [TestCase(100, true)]
    public void MatureStarUsesItsOriginalCenterWithOrWithoutASecondPress(int level, bool automatic)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Player.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, 10.5, ground: true);
        p.Status(1224, null);
        p.Status(1248, 1);
        Assert.That(p.Model.CanDetonateStar, Is.True);
        p.Game.World.SetDamageContext("next-phase");
        if (automatic) p.Wait(11);
        else p.Press(7439, p.Dummy, 11, replacement: 8324);
        p.Status(1248, null);
        Assert.That(p.Model.CanDetonateStar, Is.False);
        var hits = p.Runtime.Results.Where(r => r.ActionId == 8324 && r.AppliedDelta != 0).ToArray();
        Assert.That(hits.Count(r => r.TargetEntityId == p.Player.EntityId), Is.EqualTo(1));
        Assert.That(hits.Count(r => r.TargetEntityId == p.Dummy.EntityId), Is.EqualTo(1));
        Assert.That(p.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7441), Is.EqualTo(1));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void OriginalButtonDetonatesUnripeStarExactlyOnce(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Player.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, 2, ground: true);
        Assert.That(p.Model.CanDetonateStar, Is.True);
        Assert.That(p.Model.Resource("EARTHLY_DOMINANCE"), Is.EqualTo(1));
        p.Status(1224, 1);
        p.Press(7439, p.Player, 2, replacement: 8324);
        p.Status(1224, null);
        p.Status(1248, null);
        Assert.That(p.Model.CanDetonateStar, Is.False);
        Assert.That(p.Runtime.Results.Count(r => r.ActionId == 8324 && r.TargetEntityId == p.Player.EntityId &&
            r.AppliedDelta > 0), Is.EqualTo(1));
        p.Wait(19);
        var explosions = p.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId is 7440 or 7441);
        Assert.That(explosions.Select(e => e.Effect.ActionId), Is.EqualTo(new[] { 7440u }));
    }

    [Test, Combinatorial]
    public void CosmosConsumesOnceAndReturnsHalfOfEachRecipientsDamage([Values(90, 100)] int level,
        [Values(false, true)] bool automatic)
    {
        using var p = new ManualJobPractice(level, 33, solo: false);
        foreach (var bot in p.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var ally = p.Game.World.Party.Get(PartyRole.MainTank)!;
        var far = p.Game.World.Party.AllMembers().First(m => m != p.Player && m != ally);
        ally.SetPosition(p.Player.Position);
        far.SetPosition(p.Player.Position + Vector3.UnitX * 50);
        p.Wait(.1);
        p.Press(25874, p.Dummy, 3);
        Assert.That(p.Model.Resource("MACROCOSMOS"), Is.EqualTo(1));
        p.Status(2718, 1);
        Assert.That(p.Model.SelectManualAction(25874, allowQueue: false)?.ActionId, Is.EqualTo(25875));
        var hit = p.Hit(ally, 20000);
        Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(20000));
        p.Deliver(hit);
        p.Player.ApplyDamage(30000, 7);
        p.Wait(.3);
        if (automatic) p.Wait(13);
        else p.Press(25874, p.Player, 1, replacement: 25875);
        p.Status(2718, null);
        Assert.That(p.Model.Resource("MACROCOSMOS"), Is.Zero);
        var heals = p.Runtime.Results.Where(r => r.ActionId == 25875 && r.SourceEntityId == p.Player.EntityId).ToArray();
        Assert.That(heals.Any(h => h.TargetEntityId == far.EntityId), Is.False);
        var own = heals.Single(h => h.TargetEntityId == p.Player.EntityId);
        var other = heals.Single(h => h.TargetEntityId == ally.EntityId);
        Assert.That(own.AppliedDelta, Is.Positive);
        Assert.That(other.NominalAmount, Is.EqualTo(own.NominalAmount + (hit.HealthBefore - hit.HealthAfter) / 2));
        Assert.That(other.AppliedDelta, Is.Positive);
        if (!automatic) p.Wait(13);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 25875 && r.SourceEntityId == p.Player.EntityId &&
            !heals.Contains(r)), Is.False);
    }
}
