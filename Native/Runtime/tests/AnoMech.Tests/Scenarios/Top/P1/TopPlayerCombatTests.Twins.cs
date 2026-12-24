using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P2PartySynergy;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    private sealed class ReopenerChecks
    {
        private readonly List<(float At, uint Source, uint Action)> releases = [];
        private int observed;
        private float? twinsAt, finalAt;
        private int previousGauge;
        private bool rescued;
        private bool checkedStacks;

        internal void Observe(Session session)
        {
            var run = session.Run;
            var now = session.CombatTime;
            if (run.Twins != null) twinsAt ??= now;
            if (run.HelloWorld is { } hello)
            {
                finalAt ??= now - hello.Elapsed;
                if (!checkedStacks && hello.Elapsed >= 86)
                {
                    var encounter = (ICombatEncounter90)run;
                    foreach (var (role, member) in session.Game.World.Party.FilledSlots())
                    {
                        var shares = !role.IsTank() && (member.HasStatus(StatusId.CriticalSynchronization) ||
                            member.HasStatus(StatusId.HWPrepRemoteTether));
                        Assert.That(encounter.AssignedHit(member)?.Action == ActionId.CriticalSynchronizationBug,
                            Is.EqualTo(shares), role.ToString());
                    }
                    checkedStacks = true;
                }
            }
            var effects = session.Fake.BattleCharas.ActionEffects;
            while (observed < effects.Count)
            {
                var item = effects[observed++];
                if (item.Effect.ActionId is 3557 or 7436 or 118 or 25785 or 846)
                    releases.Add((now, item.Source, item.Effect.ActionId));
            }
            if (!twinsAt.HasValue) return;
            var gauge = session.Game.World.Party.LimitBreak.CurrentUnits;
            if (gauge < previousGauge)
            {
                Assert.That(rescued, Is.False, $"Second limit break at {now:F2}s");
                Assert.That(run.Twins, Is.Not.Null, $"Limit break outside P2 at {now:F2}s");
                var twins = run.Twins!;
                Assert.That(twins.Limitless?.MemoryResolved, Is.True);
                Assert.That(twins.FirstF!.Targetable, Is.False);
                Assert.That(twins.EnrageIn, Is.InRange(2.23f, 11.5f));
                var release = effects.Single(e => LimitBreakHandler.IsMeleeDamage(e.Effect.ActionId));
                Assert.That(release.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(twins.FirstM!.EntityId));
                Assert.That(gauge, Is.LessThan(10_000));
                rescued = true;
            }
            previousGauge = gauge;
        }

        internal void Verify(Session session)
        {
            Assert.That(checkedStacks && twinsAt.HasValue && finalAt.HasValue, Is.True);
            var start = finalAt!.Value;
            foreach (var buff in new uint[] { 3557, 7436, 118, 25785 })
            {
                var times = releases.Where(a => a.Action == buff && a.At >= twinsAt!.Value)
                    .Select(a => a.At - start).ToArray();
                Assert.That(times, Has.Length.EqualTo(3), $"Action {buff}");
                Assert.That(times[0] + start - twinsAt!.Value, Is.InRange(0f, 20f));
                Assert.That(times[1], Is.InRange(0f, 12f));
                Assert.That(times[2], Is.InRange(110f, 135f));
            }
            var potions = releases.Where(r => r.Action == 846 && r.At > twinsAt!.Value).ToArray();
            Assert.That(potions.Select(p => p.Source), Is.EquivalentTo(session.Game.World.Party.AllMembers().Select(m => m.EntityId)));
            Assert.That(potions.Select(p => p.At - start), Is.All.InRange(-3f, 0f));
            Assert.That(session.Game.World.Party.LimitBreak.FilledBars, Is.EqualTo(rescued ? 1 : 3));
        }
    }

    [Test]
    public void OneManualCircleReportsImmunityOnTheFilteredTwinWithoutDamagingIt()
    {
        using var session = new Session(19, TopRun.BeetleHealth, TopControlDuty.Twins, countdown: true,
            delegatePlayer: false);
        var player = session.Game.Player!;
        var twins = session.Run.Twins!;
        player.SetPosition(new System.Numerics.Vector3(-3, 0, 0));
        session.Frames(173);
        Assert.That(player.HasStatus(StatusId.PacketFilterF), Is.True);
        var male = twins.FirstM!;
        var female = twins.FirstF!;
        // The immune target is nearer, but must not consume the primary hit.
        player.SetPosition(new System.Numerics.Vector3(1, 0, 0));
        var press = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 7381, player.GameObjectId.Id, SourceSequence: 1);
        session.Runtime.ObserveAccepted(press);
        Assert.That(session.Runtime.Prepare(press)!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        session.Frames(30);
        var release = session.Fake.BattleCharas.ActionEffects.Single(r => r.Source == player.EntityId && r.Effect.ActionId == 7381);
        Assert.That(release.Effect.Targets, Has.Count.EqualTo(2));
        Assert.That(release.Effect.Targets!.Single(t => t.Id.ObjectId == female.EntityId).Effects!.Any(e => e.Type == 7), Is.True);
        var damage = session.Runtime.Results.Where(hit => hit.SourceEntityId == player.EntityId &&
            hit.ActionId == 7381 && hit.AppliedDelta > 0);
        Assert.That(damage.Select(hit => hit.TargetEntityId), Is.EqualTo(new[] { male.EntityId }));
    }

    private static void CheckTwinEffects(Session session)
    {
        var releases = session.Fake.BattleCharas.ActionEffects;
        Assert.That(releases.Count(e => LimitBreakHandler.IsMeleeDamage(e.Effect.ActionId)), Is.AtMost(1),
            "The delegated party can spend in P2 or P4 only once before Blind Faith.");
        foreach (var id in new[] { ActionId.BladedanceM, ActionId.BladedanceF, ActionId.CosmoMemoryM, ActionId.CosmoMemoryF })
        {
            var cast = releases.Single(r => r.Effect.ActionId == id);
            Assert.That(cast.Effect.Targets?.Single().Id.ObjectId, Is.EqualTo(cast.Source), $"Self release {id}");
        }
        foreach (var id in new[] { ActionId.BladedanceSwingM, ActionId.BladedanceSwingF })
            Assert.That(releases.Single(r => r.Effect.ActionId == id).Effect.Targets?.Count ?? 0, Is.Zero);
        var blades = releases.Where(r => r.Effect.ActionId == ActionId.BladedanceHit).ToArray();
        Assert.That(blades, Has.Length.EqualTo(2));
        Assert.That(blades.Select(r => r.Effect.Targets!.Single().Id).Distinct().Count(), Is.EqualTo(2));
        var rays = releases.Where(r => r.Effect.ActionId is ActionId.SolarRay_7E6A or ActionId.SolarRay_7E6B).ToArray();
        Assert.That(rays, Has.Length.EqualTo(2));
        Assert.That(rays.Select(r => r.Effect.Targets!.Single().Id).Distinct().Count(), Is.EqualTo(2));
        foreach (var ray in rays)
            Assert.That(ray.Effect.AnimationTarget, Is.EqualTo(ray.Effect.Targets!.Single().Id));
        Assert.That(releases.Single(r => r.Effect.ActionId == ActionId.CosmoMemoryP2).Effect.Targets, Has.Count.EqualTo(8));
    }

    [Test, Explicit("Check client effect targets through Cosmo Memory before the enrage check.")]
    public void TwinEffectsCarryTheAttackerAndVictimsThroughCosmoMemory()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.Twins, countdown: true);
        var encounter = (ICombatEncounter90)session.Run;
        var twins = session.Run.Twins!;
        var actor = session.Game.Player!;
        var paired = new HashSet<(uint Source, uint Action, uint Sequence)>();
        for (var i = 0; i < 126 * 20 && !session.Game.Paused; i++)
        {
            session.Frames(1);
            if (twins.Elapsed is >= 84.1f and < 89.1f) paired.UnionWith(TwinHits(session, twins));
            if (twins.Elapsed is >= 77 and < 78)
                Assert.That(encounter.SecondTargetIn(actor), Is.EqualTo(84.1f - twins.Elapsed).Within(.05f));
            if (twins.Elapsed is >= 85 and < 87) Assert.That(encounter.SecondTargetIn(actor), Is.Zero);
            if (twins.Elapsed is >= 91 and < 92) Assert.That(encounter.SecondTargetIn(actor), Is.Null);
            if (twins.Limitless?.MemoryResolved == true && twins.Elapsed > 123) break;
        }
        Assert.That(twins.Limitless?.MemoryResolved, Is.True);
        TestContext.Progress.WriteLine($"Second double hits {string.Join(' ', paired.Select(h => h.Action))}");
        Assert.That(paired.Any(h => h.Action == 7422), Is.True);
        Assert.That(paired.Any(h => h.Action is 117 or 16494 or 25783), Is.True);
        CheckTwinEffects(session);
    }

    private static IEnumerable<(uint Source, uint Action, uint Sequence)> TwinHits(Session session, TopP2Twins twins) =>
        session.Runtime.Results.Where(h => h.AppliedDelta > 0 && h.GlobalSequence != 0 &&
                (h.TargetEntityId == twins.FirstM!.EntityId || h.TargetEntityId == twins.FirstF!.EntityId))
            .GroupBy(h => (h.SourceEntityId, h.ActionId, h.ParentGlobalSequence == 0 ? h.GlobalSequence : h.ParentGlobalSequence))
            .Where(g => g.Select(h => h.TargetEntityId).Distinct().Count() == 2)
            .Select(g => g.Key);

    [TestCase(19)]
    [TestCase(22)]
    [TestCase(24)]
    [TestCase(34)]
    public void OpenTwinsAcceptBothVictimsOfOneAreaReleaseUntilFiltersApply(byte job)
    {
        using var session = new Session(job, TopRun.BeetleHealth, TopControlDuty.Twins, countdown: true, spawnDelay: 3);
        var encounter = (ICombatEncounter90)session.Run;
        var twins = session.Run.Twins!;
        var early = new Dictionary<Guid, CombatResolutionResult>();
        var late = new Dictionary<Guid, CombatResolutionResult>();
        while (session.Game.Events.Elapsed < 13 && !session.Game.Paused)
        {
            session.Frames(1);
            if (twins.FirstM == null || twins.FirstF == null) continue;
            foreach (var hit in session.Runtime.Results)
            {
                if (hit.AppliedDelta == 0 || hit.GlobalSequence == 0 ||
                    hit.TargetEntityId != twins.FirstM.EntityId && hit.TargetEntityId != twins.FirstF.EntityId) continue;
                if (twins.Elapsed < TopP2Twins.FirewallActiveAt) early.TryAdd(hit.ExecutionId, hit);
                if (twins.Elapsed > TopP2Twins.FirewallActiveAt + 1 && !early.ContainsKey(hit.ExecutionId))
                    late.TryAdd(hit.ExecutionId, hit);
            }
        }
        var pairs = early.Values.GroupBy(h => (h.SourceEntityId, h.ActionId,
            Sequence: h.ParentGlobalSequence == 0 ? h.GlobalSequence : h.ParentGlobalSequence))
            .Where(g => g.Select(h => h.TargetEntityId).Distinct().Count() == 2).ToArray();
        TestContext.Progress.WriteLine($"Double hits {string.Join(' ', pairs.Select(p => p.Key.ActionId))}");
        Assert.That(pairs, Is.Not.Empty, () => string.Join(' ', early.Values.Select(h =>
            $"{h.ActionId}/{h.GlobalSequence}/{h.ParentGlobalSequence}/{h.AppliedDelta}")));
        Assert.That(pairs.All(p => p.Count() == 2), Is.True);
        if (job == 19)
            Assert.That(pairs.Any(p => p.Key.SourceEntityId == session.Game.Player!.EntityId && p.Key.ActionId == 16459), Is.True);
        if (job == 24)
            Assert.That(pairs.Any(p => p.Key.SourceEntityId == session.Game.Player!.EntityId && p.Key.ActionId == 3571), Is.True);
        if (job == 34)
            Assert.That(pairs.Any(p => p.Key.SourceEntityId == session.Game.Player!.EntityId && p.Key.ActionId == 25781), Is.True);
        Assert.That(late, Is.Not.Empty);
        foreach (var member in session.Game.World.Party.AllMembers())
        {
            var legal = encounter.TargetsFor(member).Single();
            Assert.That(late.Values.Where(h => h.SourceEntityId == member.EntityId).All(h => h.TargetEntityId == legal.EntityId),
                Is.True, $"Filtered job {member.Proxy?.ClassJob}");
        }
    }
}
