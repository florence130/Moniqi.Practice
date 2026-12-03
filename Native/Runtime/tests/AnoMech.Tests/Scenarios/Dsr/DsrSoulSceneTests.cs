using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSoulSceneTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void ContinuousNpcMovementCollectsBothRealSourceBuffsWithoutMovingThePlayer(int seed)
    {
        using var f = new Fixture(seed, ai: true);
        var originalPlayerPosition = f.Game.World.Party.Player!.Position;
        f.Advance(5.9f);
        Assert.That(f.Allies(), Is.Empty);
        f.Advance(6.4f);
        var alphinaud = f.Ally(0x35C9);
        Assert.That(alphinaud.Position, Is.EqualTo(new Vector3(0, 0, 10)));
        Assert.That(alphinaud.Rotation, Is.EqualTo(MathF.PI).Within(.001f));
        f.Advance(12.6f);
        var h = f.Ally(0x333D); var y = f.Ally(0x333E);
        Assert.That(f.Allies().All(actor => !actor.Targetable && !actor.SpawnConfig.IsHostile && !actor.InEnemyList), Is.True);
        Assert.That(f.Scenario.FriendlyCombatActors, Is.Empty);
        var chains = f.Game.World.Children.OfType<SimTether>().Where(chain => chain.TetherId == 12).ToArray();
        Assert.That(chains, Has.Length.EqualTo(2));
        Assert.That(chains.Single(chain => ReferenceEquals(chain.A, h)).B,
            Is.SameAs(f.Game.World.Party.Get(f.Scenario.Encounter.SoulMarkedSlot)));
        Assert.That(chains.Single(chain => ReferenceEquals(chain.A, y)).B, Is.SameAs(alphinaud));
        foreach (var chain in chains)
        {
            var packet = f.Fake.Timeline.Rows.Single(row => row["kind"] == "ac" && row["id"] == "0x23" && row["actor"] == Id(chain.A!));
            Assert.That(packet["p"], Is.EqualTo(SimTimeline.Params(0, 12, chain.B!.GameObjectId.ObjectId, 15)));
        }
        f.Advance(18);
        Assert.That(f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().All(member => member.HasStatus(2748) && member.HasStatus(2749)), Is.True,
            string.Join(";", f.Game.World.Party.AllMembers().Select(member => $"{Id(member)} {member.Position} f={member.HasStatus(2748)} d={member.HasStatus(2749)}")));
        Assert.That(f.Game.World.Party.Player.Position, Is.EqualTo(originalPlayerPosition));
        Assert.That(f.Scenario.Encounter.Failures, Is.Empty);
        Assert.That(f.Scenario.Encounter.Party.Where(member => member.Slot != (int)f.Game.World.Party.PlayerRole)
            .All(member => member.StatusStacks.ContainsKey(2748) && member.StatusStacks.ContainsKey(2749)), Is.True);
        Assert.That(f.Game.World.Party.Player.HasStatus(2749), Is.False, "The controlled player at18remains responsible for entering the real5m circle.");
        Assert.That(f.Releases(26821).Single()["actor"], Is.EqualTo(Id(h)));
        Assert.That(f.Releases(26822).Single()["actor"], Is.EqualTo(Id(y)));
        Assert.That(f.Releases(26822).Single()["target"], Is.EqualTo(Id(alphinaud)));
        Assert.That(alphinaud.HasStatus(2749), Is.True);
        f.Advance(21);
        Assert.That(h.IsActive || y.IsActive, Is.False);
        Assert.That(alphinaud.IsActive, Is.True);
        Assert.That(chains.Any(chain => chain.IsActive), Is.False);
        Assert.That(f.Releases(26821).Length + f.Releases(26822).Length, Is.EqualTo(2));
    }

    [TestCase(false)] [TestCase(true)]
    public void ExactlyFiveMetresReceivesTheMatchingBuffAndMissingBuffDoesNotKill(bool protectedPractice)
    {
        using var f = new Fixture(7, protectedPractice: protectedPractice);
        f.Advance(17.1f);
        var marked = f.Scenario.Encounter.SoulMarkedSlot;
        var others = Enumerable.Range(1, 7).Where(slot => slot != marked).Take(4).ToArray();
        foreach (var member in f.Game.World.Party.AllMembers()) member.SetPosition(new Vector3(18, 0, 18));
        f.Game.World.Party.Get(marked)!.SetPosition(new Vector3(10, 0, 10));
        f.Game.World.Party.Get(others[0])!.SetPosition(new Vector3(15, 0, 10));
        f.Game.World.Party.Get(others[1])!.SetPosition(new Vector3(15.05f, 0, 10));
        f.Game.World.Party.Get(others[2])!.SetPosition(new Vector3(0, 0, 15));
        var dead = (SimPartyNpc)f.Game.World.Party.Get(others[3])!;
        dead.SetPosition(new Vector3(0, 0, 10)); dead.OnKilled(false);
        f.Advance(18);
        Assert.That(f.Game.World.Party.Get(marked)!.HasStatus(2748), Is.True);
        Assert.That(f.Game.World.Party.Get(others[0])!.HasStatus(2748), Is.True);
        Assert.That(f.Game.World.Party.Get(others[1])!.HasStatus(2748), Is.False);
        Assert.That(f.Game.World.Party.Get(others[2])!.HasStatus(2749), Is.True);
        Assert.That(dead.HasStatus(2748) || dead.HasStatus(2749), Is.False);
        Assert.That(f.Game.World.Party.AllMembers().Where(member => !ReferenceEquals(member, dead)).All(member => !member.Dead), Is.True);
        Assert.That(f.Scenario.Encounter.Failures, Is.Empty);
        var friendship = f.Releases(26821).Single(); var devotion = f.Releases(26822).Single();
        Assert.That(friendship["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Is.EquivalentTo(new[] { Id(f.Game.World.Party.Get(marked)!), Id(f.Game.World.Party.Get(others[0])!) }));
        Assert.That(devotion["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Is.EquivalentTo(new[] { Id(f.Game.World.Party.Get(others[2])!), Id(f.Ally(0x35C9)) }));
        Assert.That(f.Scenario.Encounter.CoverageGaps.Any(gap => gap.Contains("周期攻击权限的快照或每跳判定尚未校准")), Is.True);
        var gained = f.Game.World.Party.Get(others[0])!;
        gained.RemoveStatus(2748); f.Frames(2);
        Assert.That(gained.HasStatus(2748) || f.Scenario.Encounter.Party[others[0]].StatusStacks.ContainsKey(2748), Is.False,
            "A real loss must not be recreated by the rule/status presentation mirror.");
    }

    [TestCase(false)] [TestCase(true)]
    public void ControlledMarkedPlayerOutsideTheSecondCircleDoesNotDragOrGiftBuffsToNpcParty(bool protectedPractice)
    {
        var seed = Enumerable.Range(1, 100).First(value =>
            new AnoMech.Scenarios.Rng(new AnoMech.Scenarios.Rng(value).Next(int.MaxValue)).Fork("DSR.P4.SoulMarked").Next(8) == 2);
        using var f = new Fixture(seed, ai: true, protectedPractice: protectedPractice);
        var original = f.Game.World.Party.Player!.Position;
        f.Advance(18);
        Assert.That(f.Scenario.Encounter.SoulMarkedSlot, Is.EqualTo((int)f.Game.World.Party.PlayerRole));
        Assert.That(f.Game.World.Party.Player.Position, Is.EqualTo(original));
        Assert.That(f.Game.World.Party.Player.HasStatus(2748), Is.True);
        Assert.That(f.Game.World.Party.Player.HasStatus(2749), Is.False);
        Assert.That(f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().All(member => !member.HasStatus(2748) && member.HasStatus(2749)), Is.True);
        Assert.That(f.Scenario.Encounter.Failures, Is.Empty);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void EightRolePlannerReachesBothOriginalFiveMetreAreasAtNormalSpeed(int seed)
    {
        var e = new Rules.DsrEncounter(seed) { TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase(Rules.Phase.P4Eyes); e.SetPaused(false);
        while (e.Time < 18)
        {
            var before = e.Party.Select(member => member.Position).ToArray();
            var goals = DsrMechanicAi.Plan(e);
            for (var slot = 0; slot < 8; slot++) e.Party[slot].Goal = goals[slot];
            e.MoveTowardsGoals(.05f); e.Advance(.05f);
            for (var slot = 0; slot < 8; slot++) Assert.That(Rules.Vec2.Distance(before[slot], e.Party[slot].Position), Is.LessThanOrEqualTo(.301f));
        }
        Assert.That(e.Cues.Where(cue => cue.ActionId is 26821 or 26822).All(cue => cue.ResolvedHitSlots.Length == 8), Is.True);
        Assert.That(e.Failures, Is.Empty);
        Assert.That(e.MoveSpeed, Is.EqualTo(6));
    }

    [TestCase(0x333Du, 26821)] [TestCase(0x333Eu, 26822)] [TestCase(0x35C9u, 26822)]
    public void DeadNativeSourceOrAnimationTargetDoesNotProduceAReplacementOrBuff(uint deadOid, int cancelledAction)
    {
        using var f = new Fixture(19);
        f.Advance(16);
        var actor = f.Ally(deadOid);
        actor.ApplyDamage(actor.Health, 7, "original ally lifetime");
        f.Advance(18);
        Assert.That(f.Releases(cancelledAction), Is.Empty);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Count(candidate => candidate.BNpcBaseId == deadOid && !candidate.Dead), Is.Zero);
        var status = cancelledAction == 26821 ? 2748 : 2749;
        Assert.That(f.Game.World.Party.AllMembers().Any(member => member.HasStatus((ushort)status)), Is.False);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("transition")]
    public void OwnedAlliesTethersAndBuffsDoNotLeakAcrossRunOrPhaseLifetimes(string operation)
    {
        using var f = new Fixture(7, ai: true);
        f.Advance(operation == "transition" ? 18 : 16);
        var old = f.Allies();
        var chains = f.Game.World.Children.OfType<SimTether>().Where(chain => chain.TetherId == 12).ToArray();
        if (operation == "leave") f.Game.Leave();
        else if (operation == "transition")
            foreach (var eye in f.Game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId is 0x3141 or 0x3142).ToArray())
                eye.ApplyDamage(eye.Health, 7, "both-eye completion");
        else f.Game.StartScenario(new(new DsrScenario(operation == "jump" ? DsrStart.P3Nidhogg : DsrStart.P4Eyes, () => true), new LocalPartyProvider(), null, 0, 37));
        f.Frames(3);
        Assert.That(old.Any(actor => actor.IsActive) || chains.Any(chain => chain.IsActive), Is.False);
        Assert.That(f.Game.World.Party.AllMembers().Any(member => member.HasStatus(2748) || member.HasStatus(2749)), Is.False);
        if (operation == "transition")
        {
            Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P4Rescue)));
            Assert.That(f.Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333D), Is.Not.SameAs(old.Single(actor => actor.BNpcBaseId == 0x333D)));
        }
        else if (operation != "leave")
        {
            f.Frames(160);
            Assert.That(f.Releases(26821).Length + f.Releases(26822).Length, Is.Zero);
        }
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void NewSoulTargetUsesAnIndependentStreamAndPreservesExistingColourAndOrbSequence(int seed)
    {
        var updated = Encounter(); var oldSequence = Encounter();
        oldSequence.Timeline.RemoveAll(e => e.Component == "P4Souls");
        while (updated.Time < 50) { updated.Advance(.05f); oldSequence.Advance(.05f); }
        Assert.That(updated.SoulMarkedSlot, Is.InRange(0, 7));
        Assert.That(updated.Party.Select(member => member.EyeColor), Is.EqualTo(oldSequence.Party.Select(member => member.EyeColor)));
        Assert.That(updated.Hazards.Where(h => h.ContactOrb).Select(h => (h.ActionId, h.Origin.X, h.Origin.Y, h.Resolve)),
            Is.EqualTo(oldSequence.Hazards.Where(h => h.ContactOrb).Select(h => (h.ActionId, h.Origin.X, h.Origin.Y, h.Resolve))));
        Rules.DsrEncounter Encounter()
        {
            var e = new Rules.DsrEncounter(seed) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false, EnableContactEyeOrbs = true };
            e.SelectPhase(Rules.Phase.P4Eyes); e.SetPaused(false); return e;
        }
    }

    private static string Id(SimCharacter actor) => actor.EntityId.ToString("X8");
    private sealed class Fixture : IDisposable
    {
        internal FakeGame Fake { get; } = FakeGame.Install();
        internal Game Game { get; } = new() { GodMode = true };
        internal DsrScenario Scenario { get; }
        internal Fixture(int seed, bool ai = false, bool protectedPractice = true)
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frames(1);
            Scenario = new DsrScenario(DsrStart.P4Eyes, () => protectedPractice);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), ai ? 0 : null, 0, seed)); Frames(1);
        }
        internal void Frames(int count) { for (var frame = 0; frame < count; frame++) Fake.Frame(.025f, Game.Tick); }
        internal void Advance(float at) { for (var frame = 0; frame < 3000 && Scenario.Encounter.Time < at; frame++) Frames(1); }
        internal SimEnemy Ally(uint oid) => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == oid);
        internal SimEnemy[] Allies() => Game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId is 0x333D or 0x333E or 0x35C9).ToArray();
        internal Dictionary<string, string>[] Releases(int id) => Fake.Timeline.Rows.Where(row => row["kind"] == "ability" && row["id"] == id.ToString()).ToArray();
        public void Dispose() => Game.Dispose();
    }
}
