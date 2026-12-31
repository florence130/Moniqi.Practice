using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrChainNavigationTests
{
    [TestCase(false)] [TestCase(true)]
    public void AReachableDestinationBehindPersistentCirclesUsesNormalSafeWaypoints(bool square)
    {
        var e = new Rules.DsrEncounter(2026); e.SelectPhase(square ? Rules.Phase.P1Knights : Rules.Phase.P5Thordan);
        var hazard = new Rules.Hazard { Shape = Rules.Shape.Circle, ActionId=25304, Origin=new(0,0), Radius=5, Resolved=true, PersistentUntil=90 };
        var position = new Rules.Vec2(-12, 0); var target = new Rules.Vec2(12, 0);
        var walked=0f;
        for (var frame=0; frame<200 && Rules.Vec2.Distance(position,target) > .1f; frame++)
        {
            var routes = new DsrHazardRoutes(e, [hazard], position);
            Assert.That(routes.Active, Is.True);
            Assert.That(routes.TryGet(target, out var route), Is.True);
            var offset = route.Waypoint-position;
            var next=position+offset.Normalized*MathF.Min(.3f,offset.Length);
            Assert.That(hazard.Contains(next), Is.False);
            Assert.That(next.Length, Is.LessThan(20));
            walked+=Rules.Vec2.Distance(next,position); position=next;
        }
        Assert.That(Rules.Vec2.Distance(position,target), Is.LessThan(.1f));
        Assert.That(walked, Is.GreaterThan(24));
        Assert.That(hazard.Radius, Is.EqualTo(5)); Assert.That(hazard.PersistentUntil, Is.EqualTo(90));
    }

    [Test]
    public void RoutingDoesNotPretendAnInsideHazardDestinationIsReachableOrChangeEscapeBehavior()
    {
        var e = new Rules.DsrEncounter(2026); e.SelectPhase(Rules.Phase.P1Knights);
        var h = new Rules.Hazard { Shape=Rules.Shape.Circle, Origin=new(0,0), Radius=5, Resolved=true, PersistentUntil=90 };
        Assert.That(new DsrHazardRoutes(e,[h],new(-12,0)).TryGet(new(0,0),out _), Is.False);
        Assert.That(new DsrHazardRoutes(e,[h],new(0,0)).Active, Is.False);
        h.PersistentUntil=0;
        Assert.That(new DsrHazardRoutes(e,[h],new(-12,0)).Active, Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void JobProtectionCoversSquareAndCircularBoundsUntilItEnds(bool square)
    {
        var active = true;
        var encounter = new Rules.DsrEncounter(2026) { TrainingAssist = false, JobProtection = slot => slot == 0 && active };
        encounter.SelectPhase(square ? Rules.Phase.P1Knights : Rules.Phase.P5Thordan);
        encounter.SetPaused(false);
        encounter.ObservePlayerPosition(0, new(encounter.ArenaRadius + 1, 0));
        Assert.That(encounter.Failed, Is.False);
        active = false;
        encounter.ObservePlayerPosition(0, new(encounter.ArenaRadius + 1, 0));
        Assert.That(encounter.Failed, Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void KnockbackPlanningUsesTheActualProtectedOrNormalLandingWithoutChangingTheHazard(bool protectedPractice)
    {
        var e=new Rules.DsrEncounter(2026){ProtectedPractice=protectedPractice};e.SelectPhase(Rules.Phase.P1Knights);
        e.Party[0].Pair=1;e.Party[1].Pair=0;e.Party[0].ChainBearing=e.Party[1].ChainBearing=0;
        e.Party[0].Position=new(0,1);e.Party[1].Position=new(0,-1);
        var knockback=new Rules.Hazard{Shape=Rules.Shape.Knockback,ActionId=25308,Origin=new(0,0),Resolve=1,KnockbackDistance=16};
        e.Hazards.Add(knockback);
        var goals=DsrMechanicAi.Plan(e);
        foreach(var slot in new[]{0,1})
        {
            var landing = goals[slot] + goals[slot].Normalized * 16;
            Assert.That(MathF.Max(MathF.Abs(landing.X), MathF.Abs(landing.Y)), Is.LessThanOrEqualTo(e.ArenaRadius - 1));
        }
        Assert.That(knockback.KnockbackDistance,Is.EqualTo(16));Assert.That(knockback.Resolved,Is.False);
        Assert.That(e.Party.Take(2).All(p=>p.KnockbackImmuneUntil==0),Is.True);
    }

    [TestCase(2026)] [TestCase(19)] [TestCase(73)]
    public void ContinuousFullMechanicAiMeasuresActualNonPlayerPairsWithoutMovingTheControlledHealer(int seed)
    {
        var fake=FakeGame.Install(); using var game=new Game{GodMode=true};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration()); DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=28;
        void Frame()=>fake.Frame(.05f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local); Frame();
        var scenario=new DsrScenario(DsrStart.P1Knights,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),0,0,seed)); Frame();
        while (scenario.Encounter.Time < 80.1f) Frame();
        // Reset the earlier Shining Blade push before chains are assigned.
        game.World.Party.Player!.SetPosition(Vector3.Zero);
        while (scenario.Encounter.Time < 80.4f) Frame();
        var e=scenario.Encounter;
        var pairs=e.Party.Where(p=>p.Pair>p.Slot).Select(p=>(First:p.Slot,Second:p.Pair)).ToArray();
        Assert.That(pairs, Has.Length.EqualTo(4));
        var humanPair = pairs.Single(p => p.First == 3 || p.Second == 3);
        var partner = humanPair.First == 3 ? humanPair.Second : humanPair.First;
        // Stand on the partner's side so this one chain must remain intact.
        var side = DsrRoleGoals.Plan(e, 3).Goals[partner].Position.Normalized;
        var boss = e.Actors.Single(a => a.Key == "SerGrinnaux").Position;
        var start = new Vector3(boss.X + side.X, 0, boss.Y + side.Y);
        game.World.Party.Player!.SetPosition(start);
        var broken=new HashSet<int>();
        var pushes = new Dictionary<uint, (Vector3 Start, Vector3 Offset, int Frames)>();
        var hit = e.Timeline.Single(t => t.ActionId == 25308 && t.Kind == "CastEnd" && t.Group == "Heavensflame").At;
        while(e.Time<87.7f)
        {
            var previous=game.World.Party.AllMembers().ToDictionary(actor=>actor.EntityId,actor=>actor.Position);
            Frame();
            foreach(var actor in game.World.Party.AllMembers())
            {
                var before = previous[actor.EntityId];
                var step = Vector3.Distance(before, actor.Position);
                if (!pushes.TryGetValue(actor.EntityId, out var push) && step > .3001f)
                {
                    Assert.That(e.Time, Is.InRange(hit - .001f, hit + .11f));
                    var hazard = e.Hazards.Single(h => h.Resolved && h.ActionId == 25308);
                    var origin = new Vector3(hazard.Origin.X, before.Y, hazard.Origin.Y);
                    push = (before, Vector3.Normalize(before - origin) * hazard.KnockbackDistance, 0);
                }
                if (push.Offset != Vector3.Zero && push.Frames < 10)
                {
                    var t = ++push.Frames / 10f;
                    var expected = push.Start + push.Offset * (1 - (1 - t) * (1 - t));
                    Assert.That(Vector3.Distance(expected, actor.Position), Is.LessThan(.003f), $"{actor.EntityId} push at {e.Time}");
                    pushes[actor.EntityId] = push;
                }
                else Assert.That(step, Is.LessThanOrEqualTo(actor == game.World.Party.Player ? .0001f : .3001f));
            }
            foreach(var member in e.Party.Where(p=>p.Slot!=3))
                Assert.That(e.Hazards.Where(h=>h.Resolved&&h.ActionId==25304&&h.PersistentUntil>e.Time).Any(h=>h.Contains(member.Position)),Is.False,$"slot{member.Slot} entered an unchanged portal at{e.Time}, position={member.Position.X},{member.Position.Y}, portals={string.Join("|", e.Hazards.Where(h=>h.ActionId==25304).Select(h=>$"{h.Origin.X},{h.Origin.Y} r{h.Radius}"))}");
            foreach(var pair in pairs.Where(p=>p.First!=3&&p.Second!=3))
                if(e.Party[pair.First].Pair<0)broken.Add(pair.First);
        }
        if(seed==2026)Assert.That(e.Seed,Is.EqualTo(343446667));
        Assert.That(game.World.Party.PlayerRole,Is.EqualTo(PartyRole.ShieldHealer));
        Assert.That(pushes, Has.Count.EqualTo(8));
        Assert.That(pushes.Values.All(push => push.Frames == 10), Is.True);
        Assert.That(Vector3.Distance(game.World.Party.Player!.Position, start), Is.EqualTo(16f).Within(.003f));
        Assert.That(broken.Count,Is.EqualTo(3),string.Join(";",pairs.Select(p=>$"{p.First}-{p.Second}: {Rules.Vec2.Distance(e.Party[p.First].Position,e.Party[p.Second].Position):F2}")));
        Assert.That(game.World.Children.OfType<SimTether>().Count(t=>t.IsActive&&t.TetherId==9),Is.EqualTo(1));
        Assert.That(e.Cues.Any(c=>c.Kind=="Resolve"&&c.ActionId==25311),Is.False);
        while(e.Time<88.1f)Frame();

        Assert.That(e.Failures.Where(f=>f.Reason.Contains("天火连线未拉断")).Select(f=>f.Slot),Is.EqualTo(new[]{humanPair.First}));
    }
}
