using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP5ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run;
        internal readonly List<string> Failures = [];

        internal Fixture(bool numbers = true, bool ai = false, bool opening = false, byte? job = null, PartyRole? fixedSeat = null)
        {
            Run = opening
                ? new([new DragonsongP5WrathOfTheHeavensScenario(), new DragonsongP5DeathOfTheHeavensScenario(), new DragonsongP6WyrmsbreathScenario()])
                : new([new DragonsongP5DeathOfTheHeavensScenario(), new DragonsongP6WyrmsbreathScenario()]);
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            if (job.HasValue) Fake.BattleCharas.Player.ClassJob = job.Value;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider { FixedDpsParty = fixedSeat.HasValue, RoleOverride = fixedSeat }, ai ? 0 : null, 0, 2026));
            Game.World.Failed += (reason, _) => Failures.Add(reason);
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void Until(float time)
        {
            for (var i = 0; i < 10000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame();
        }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordanP5);
        internal SimEnemy[] Meteors => Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.MeteorCircle).ToArray();
        internal DragonsongProgression Gate => DragonsongFight.Of(Game.World)!.Progression!;
        internal void LowerTo(SimEnemy actor, uint hp, SimCharacter? source) => actor.ApplyDamage(actor.Health - hp, 7, source: source);
        internal void KillMeteors(float at = 55)
        {
            Until(at);
            foreach (var meteor in Meteors) LowerTo(meteor, 0, Game.Player);
            Until(at + .25f);
        }
        internal int Releases(uint action) => Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == action);
        public void Dispose() => Game.Dispose();
    }

    [TestCase(true, 1920)] [TestCase(false, 12460)]
    public void MeteorCheckpointStartsWithCarriedGaugeOnlyOnDirectEntry(bool opening, int expected)
    {
        using var f = new Fixture(opening: opening);
        Assert.That(f.Game.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(expected));
    }

    [Test]
    public void ContinuousP5KeepsTheGaugeEarnedInRescue()
    {
        using var f = new Fixture();
        var tracker = new DragonsongLimitBreak(f.Game.World);
        tracker.Enter(DragonsongZone.Rescue);
        var gauge = f.Game.World.Party.LimitBreak;
        gauge.Set(.5f);
        tracker.Enter(DragonsongZone.ThordanReturns);
        tracker.Enter(DragonsongZone.ThordanReturns, atMeteors: true);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(5000));
    }

    [Test]
    public void MeteorDescentTracksEachOfTheEightOriginalLives()
    {
        using var f = new Fixture();
        SimEventObject[] Visible() => f.Game.World.Children.OfType<SimEventObject>()
            .Where(o => o.IsActive && o.SpawnConfig.EObjId == DragonsongConstants.EObjId.MeteorVisual).ToArray();
        f.Until(44.6f);
        Assert.That(Visible(), Is.Empty);
        f.Until(45.1f);
        var original = f.Meteors;
        var visuals = Visible();
        Assert.That(original, Has.Length.EqualTo(8));
        var actors = f.Fake.Timeline.Rows.Where(r => r["kind"] == "eobj_spawn" && r["id"] == DragonsongConstants.EObjId.MeteorVisual.ToString())
            .Select(r => r["actor"]).ToArray();
        var descents = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ac" && r["id"] == "0x19D" && r["p"] == SimTimeline.Params(1, 2) && actors.Contains(r["actor"]))
            .Select(r => r["actor"]);
        Assert.That(actors.Distinct().Count(), Is.EqualTo(8));
        Assert.That(descents, Is.EquivalentTo(actors));
        var matched = original.Select(target => visuals.Single(o => Vector3.Distance(o.Position, target.Position) < .001f)).ToArray();
        Assert.That(matched, Is.EquivalentTo(visuals));
        foreach (var prop in matched)
        {
            Assert.That(prop.SpawnConfig.TimelineState, Is.EqualTo(1));
            Assert.That(prop.SpawnConfig.TargetableStatus, Is.EqualTo(1));
        }
        foreach (var target in original.Take(3)) f.LowerTo(target, 0, f.Game.Player);
        f.Frame();
        Assert.That(Visible(), Is.EquivalentTo(matched.Skip(3)));
        f.Until(59.4f);
        Assert.That(Visible(), Has.Length.EqualTo(5));
        f.Game.GodMode = false;
        f.Until(61f);
        Assert.That(f.Releases(ActionId.MeteorImpact), Is.GreaterThan(0));
        Assert.That(f.Gate.Failed, Is.True);
        Assert.That(Visible(), Is.Empty);
    }

    [TestCase(61f)]
    [TestCase(86f)]
    public void BelowThreePercentSurrendersCancelsTheCastAndAnchorsTheJoin(float at)
    {
        using var f = new Fixture();
        f.KillMeteors();
        f.Until(at);
        var boss = f.Boss;
        Assert.That(boss.HealthFloor, Is.EqualTo(1));
        if (at > 85) Assert.That(boss.Casting.ActionId, Is.EqualTo(ActionId.AethericBurstP5));
        var above = (uint)(((ulong)boss.MaxHealth * 3 + 99) / 100);
        f.LowerTo(boss, above, f.Game.Player);
        f.Frame();
        Assert.That(f.Gate.Surrendered, Is.False);
        f.LowerTo(boss, above - 1, f.Game.Player);
        f.Frame();
        f.Frame();
        var surrenderedAt = f.Gate.SurrenderedAt;
        Assert.That(f.Gate.Surrendered, Is.True);
        Assert.That(f.Gate.Defeated, Is.False);
        Assert.That(boss.IsAlive(), Is.True);
        Assert.That(boss.Targetable, Is.True);
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.EqualTo(1));
        f.LowerTo(boss, 1, f.Game.Player);
        f.Until(surrenderedAt + 6.8f);
        Assert.That(boss.Targetable, Is.True);
        Assert.That(boss.Health, Is.EqualTo(1));
        f.Until(surrenderedAt + 7.2f);
        Assert.That(boss.Targetable, Is.False);
        f.Until(surrenderedAt + 14.7f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.ThordanReturns));
        f.Until(surrenderedAt + 15.1f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Dragons));
        Assert.That(f.Releases(ActionId.AethericBurstP5), Is.Zero);
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.EqualTo(1));
        Assert.That(f.Failures, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TheLateCleaveAfterThreeMightsRequiresThordanToStillBeFighting(bool surrender)
    {
        using var f = new Fixture();
        f.KillMeteors();
        f.Until(81f);
        Assert.That(f.Releases(DragonsongAutoAttack.Id.KingThordan), Is.EqualTo(1));
        if (surrender)
            f.LowerTo(f.Boss, 1, f.Game.Player);
        f.Until(84f);
        Assert.That(f.Gate.Surrendered, Is.EqualTo(surrender));
        Assert.That(f.Releases(DragonsongAutoAttack.Id.KingThordan), Is.EqualTo(surrender ? 1 : 2));
    }

    [Test]
    public void FullHealthDoesNotSurrenderAtTheOldTimeAndActualEnrageLatchesFailure()
    {
        using var f = new Fixture();
        f.KillMeteors();
        f.Until(88);
        Assert.That(f.Boss.Health, Is.EqualTo(f.Boss.MaxHealth));
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.Zero);
        Assert.That(f.Gate.Surrendered, Is.False);
        f.Game.GodMode = false;
        f.Until(93);
        Assert.That(f.Releases(ActionId.AethericBurstP5), Is.GreaterThan(0));
        Assert.That(f.Failures.Any(x => x.Contains("Aetheric Burst")), Is.True);
        Assert.That(f.Gate.Failed, Is.True);
        f.LowerTo(f.Boss, 1, f.Game.Player);
        f.Frame();
        Assert.That(f.Gate.Surrendered, Is.False);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.ThordanReturns));
    }

    [TestCase("environment")]
    [TestCase("helper")]
    [TestCase("old-context")]
    [TestCase("clone")]
    [TestCase("new-life")]
    public void UnattributedOrForeignDamageCannotAuthorizeSurrender(string kind)
    {
        using var f = new Fixture();
        f.Until(2);
        var target = f.Boss;
        SimCharacter? source = f.Game.Player;
        if (kind == "environment") source = null;
        if (kind == "helper") source = f.Game.World.SpawnEnemy(new(BNpcBaseId.Helper));
        if (kind == "clone") target = f.Game.World.SpawnEnemy(new(BNpcBaseId.KingThordanP5, Level: 90, Targetable: true))!;
        if (kind == "new-life")
        {
            target.Defeat();
            target.ClearRunState();
        }
        f.LowerTo(target, 1, source);
        if (kind == "old-context") f.Game.World.SetDamageContext("superseded P5 damage");
        f.Frame();
        f.Frame();
        Assert.That(f.Gate.Surrendered, Is.False);
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.Zero);
    }

    [TestCase(47f)]
    [TestCase(58f)]
    public void LastActualMeteorKillReturnsThordanAndOffsetsTheFinale(float at)
    {
        using var f = new Fixture();
        f.Until(45);
        var fight = DragonsongFight.Of(f.Game.World)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        Assert.That(fight.ThordanBurnRemaining(f.Game.World), Is.Null);
        var meteors = f.Meteors;
        Assert.That(meteors, Has.Length.EqualTo(8));
        Assert.That(meteors.All(m => m.HealthFloor == 0 && m.Health == m.MaxHealth), Is.True);
        foreach (var meteor in meteors.Take(7)) f.LowerTo(meteor, 0, f.Game.Player);
        f.Until(at);
        Assert.That(f.Boss.Targetable, Is.False);
        Assert.That(meteors[7].IsAlive(), Is.True);
        f.LowerTo(meteors[7], 0, f.Game.Player);
        f.Until(at + .25f);
        Assert.That(f.Boss.Targetable, Is.True);
        Assert.That(f.Boss.Position, Is.EqualTo(Vector3.Zero));
        f.Until(at + 3);
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.AncientQuaga));
        var cast = AnoMech.Core.Native.Interfaces.Natives.Data.Action(ActionId.AethericBurstP5)!;
        var expectedEnd = at + 85.62f - DragonsongP5DeathOfTheHeavensState.ReturnAt + cast.CastSeconds;
        Assert.That(fight.ThordanEnrageReleaseAt, Is.EqualTo(expectedEnd).Within(.15f));
        f.Until(at + 25);
        Assert.That(fight.OutputDowntimeIn(f.Game.World, f.Game.Player!),
            Is.EqualTo(expectedEnd - f.Game.Events.Elapsed).Within(.15f));
        f.Until(at + 31);
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.AethericBurstP5));
        Assert.That(f.Releases(ActionId.MeteorImpact), Is.Zero);
    }

    [Test]
    public void ARemainingMeteorDoesNotDisappearAndItsActualImpactFails()
    {
        using var f = new Fixture();
        f.Until(45);
        var meteors = f.Meteors;
        foreach (var meteor in meteors.Take(7)) f.LowerTo(meteor, 0, f.Game.Player);
        f.Until(56.5f);
        Assert.That(meteors[7].IsAlive(), Is.True);
        Assert.That(meteors[7].Health, Is.EqualTo(meteors[7].MaxHealth));
        Assert.That(f.Boss.Targetable, Is.False);
        f.Game.GodMode = false;
        f.Until(61);
        Assert.That(f.Releases(ActionId.MeteorImpact), Is.GreaterThan(0));
        Assert.That(f.Failures.Any(x => x.Contains("Meteor Impact")), Is.True);
        Assert.That(f.Gate.Failed, Is.True);
        Assert.That(f.Boss.Targetable, Is.False);
    }

    [TestCase("script")]
    [TestCase("environment")]
    [TestCase("old-context")]
    [TestCase("clone")]
    [TestCase("new-life")]
    public void AllEightOriginalMeteorLivesNeedAttributableKills(string kind)
    {
        using var f = new Fixture();
        f.Until(45);
        var meteors = f.Meteors;
        foreach (var meteor in meteors.Take(7)) f.LowerTo(meteor, 0, f.Game.Player);
        f.Frame();
        var last = meteors[7];
        if (kind == "script") last.Defeat();
        else if (kind == "environment") f.LowerTo(last, 0, null);
        else if (kind == "clone")
        {
            var clone = f.Game.World.SpawnEnemy(new(BNpcBaseId.MeteorCircle, Level: 90, Targetable: true))!;
            clone.HealthFloor = 0;
            f.LowerTo(clone, 0, f.Game.Player);
        }
        else
        {
            if (kind == "new-life") { last.Defeat(); last.ClearRunState(); }
            f.LowerTo(last, 0, f.Game.Player);
            if (kind == "old-context") f.Game.World.SetDamageContext("superseded meteor damage");
        }
        f.Until(57);
        Assert.That(f.Boss.Targetable, Is.False);
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.Zero);
    }

    [Test]
    public void MeteorMovementAndTargetingReconsiderTheLivingNearbyTarget()
    {
        using var f = new Fixture(ai: true);
        f.Until(47);
        var npc = f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().First(m => m.Role == PartyRole.MeleeDpsA);
        var target = DragonsongPartyCombat.Target(f.Game.World, npc)!;
        Assert.That(target.BNpcBaseId, Is.EqualTo(BNpcBaseId.MeteorCircle));
        Assert.That(Vector3.Distance(npc.Position, target.Position), Is.LessThan(5));
        var start = npc.Position;
        f.LowerTo(target, 0, f.Game.Player);
        f.Until(49.5f);
        var next = DragonsongPartyCombat.Target(f.Game.World, npc)!;
        Assert.That(next, Is.Not.SameAs(target));
        Assert.That(next.BNpcBaseId, Is.EqualTo(BNpcBaseId.MeteorCircle));
        Assert.That(next.IsAlive(), Is.True);
        Assert.That(Vector3.Distance(start, next.Position), Is.GreaterThan(4f));
        Assert.That(Vector3.Distance(npc.Position, next.Position), Is.LessThanOrEqualTo(4f));
    }

    [Test]
    public void RangedMeteorTargetAccountsForWhoCanAlreadyStrikeIt()
    {
        using var f = new Fixture(ai: true);
        f.Until(46);
        var world = f.Game.World;
        var meteors = f.Meteors;
        var near = meteors[0];
        var far = meteors.MaxBy(m => Vector3.DistanceSquared(near.Position, m.Position))!;
        var mage = world.Party.Get(PartyRole.RegenHealer)!;
        mage.SetPosition(Vector3.Zero);
        var melee = world.Party.ActiveMembers().Where(DragonsongPartyCombat.MeleeOrTank).ToArray();
        Assert.That(melee.Length, Is.GreaterThan(0));
        foreach (var member in melee) member.SetPosition(near.Position);
        f.LowerTo(far, far.Health * 3 / 4, f.Game.Player);
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        Assert.That(strategy.Target(world, mage, [near, far], false), Is.SameAs(far));
        Assert.That(strategy.Target(world, melee[0], [near, far], true), Is.SameAs(near));
        foreach (var member in melee) member.SetPosition(far.Position);
        Assert.That(strategy.Target(world, mage, [near, far], false), Is.SameAs(near));

        foreach (var member in melee) member.SetPosition(near.Position);
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        if (world.Party.Get(PartyRole.PhysRangedDps) is SimPartyNpc bard) bard.AiEnabled = false;
        strategy.BeginMeteorWindow(world, 2.5f);
        Assert.That(strategy.Target(world, mage, [near, far], false), Is.SameAs(near));
        Assert.That(strategy.Target(world, melee[0], [near, far], true), Is.SameAs(near));
    }

    [Test]
    public void BardFinishesItsOwnMeteorFlankWhileCastersCoverTheOtherSide()
    {
        using var f = new Fixture(ai: true);
        f.Until(46);
        var world = f.Game.World;
        var near = f.Meteors[0];
        var far = f.Meteors.MaxBy(m => Vector3.DistanceSquared(near.Position, m.Position))!;
        var bard = world.Party.Get(PartyRole.PhysRangedDps)!;
        var healer = world.Party.Get(PartyRole.RegenHealer)!;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        strategy.BeginMeteorWindow(world, 2.5f);
        bard.SetPosition(near.Position);
        healer.SetPosition(Vector3.Zero);
        f.LowerTo(near, near.Health / 3, f.Game.Player);
        Assert.That(strategy.RoomPlan(world).Acquiring, Is.False);
        Assert.That(strategy.AssignedLimitBreak(world, world.Party.Get(PartyRole.CasterDps)!), Is.Null);
        Assert.That(strategy.Target(world, bard, [near, far], false), Is.SameAs(near));
        Assert.That(strategy.Target(world, healer, [near, far], false), Is.SameAs(far));
        // A stale room observation of a cast that never released must not
        // reserve the near target beyond the last possible cast start.
        Assert.That(DragonsongP5DeathOfTheHeavensAi.SelectMeteor(world, bard, [near, far], false,
            e => e == near, near.MaxHealth, pending: false, remaining: 2.5f), Is.SameAs(near));
    }

    [TestCase(4.9f)]
    [TestCase(2.5f)]
    public void MeteorCastersLeaveTheBardsFlankToCoverTheIsolatedMeteor(float remaining)
    {
        using var f = new Fixture(ai: true);
        f.Until(46);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        world.Party.LimitBreak.Set(0);
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        strategy.BeginMeteorWindow(world, remaining);
        var targets = f.Meteors;
        var north = targets[0];
        var west = targets[6];
        var isolated = targets[7];
        f.LowerTo(north, 26579, f.Game.Player);
        f.LowerTo(west, 38007, f.Game.Player);
        f.LowerTo(isolated, 24341, f.Game.Player);
        var southwest = targets[5];
        f.LowerTo(southwest, 37440, f.Game.Player);
        foreach (var member in world.Party.ActiveMembers().Where(DragonsongPartyCombat.MeleeOrTank))
            member.SetPosition(ReferenceEquals(member, world.Party.Get(PartyRole.OffTank)) ? west.Position : southwest.Position);
        var bard = world.Party.Get(PartyRole.PhysRangedDps)!;
        bard.SetPosition(new Vector3(9.48f, 0, -7.33f));
        SimEnemy[] live = [north, southwest, west, isolated];
        var shield = world.Party.Get(PartyRole.ShieldHealer)!;
        shield.SetPosition(Vector3.Zero);
        Assert.That(strategy.Target(world, shield, [north, isolated], false), Is.SameAs(north));
        Assert.That(strategy.Target(world, bard, live, false), Is.SameAs(north));
        foreach (var role in new[] { PartyRole.RegenHealer, PartyRole.CasterDps })
        {
            var caster = world.Party.Get(role)!;
            caster.SetPosition(Vector3.Zero);
            Assert.That(strategy.Target(world, caster, live, false), Is.SameAs(isolated));
        }
    }

    [Test]
    public void MeteorOpeningWaitsForEnoughTargetsToPlaceTheCasterCircle()
    {
        using var f = new Fixture(ai: true, job: 22);
        f.Until(46);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        world.Party.LimitBreak.Set(2);
        var targets = f.Meteors;
        var mage = world.Party.Get(PartyRole.CasterDps)!;
        foreach (var meteor in targets.Skip(1)) meteor.SetTargetable(false);
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        strategy.BeginMeteorWindow(world, 14.8f);
        Assert.That(strategy.Target(world, mage, targets.Take(1), false), Is.Null);
        foreach (var meteor in targets.Skip(1)) meteor.SetTargetable(true);
        strategy.Meteors(world, .26f);
        var covered = targets.Where(m => strategy.Target(world, mage, [m], false) == null).ToArray();
        Assert.That(covered.Length, Is.InRange(3, 4));
        Assert.That(targets.Except(covered), Does.Contain(strategy.Target(world, mage, targets, false)));
    }

    [Test]
    public void PartySkipsLethalCasterCoverageOnlyWhileD4IsAvailable()
    {
        using var f = new Fixture(ai: true, job: 22);
        f.Until(46);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var bard = world.Party.Get(PartyRole.PhysRangedDps)!;
        var caster = (SimPartyNpc)world.Party.Get(PartyRole.CasterDps)!;
        world.Party.LimitBreak.Set(2);
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        strategy.BeginMeteorWindow(world, 14.8f);
        var covered = f.Meteors.Where(m => strategy.Target(world, bard, [m], false) == null).ToArray();
        Assert.That(covered.Length, Is.InRange(3, 4));
        var uncovered = f.Meteors.Except(covered).First();
        Assert.That(strategy.Target(world, bard, covered.Append(uncovered), false), Is.SameAs(uncovered));
        caster.AiEnabled = false;
        Assert.That(strategy.Target(world, bard, covered, false), Is.Not.Null);
        Assert.That(strategy.AssignedLimitBreak(world, bard), Is.Null);
    }

    private sealed class MeteorResolver : IPartyCombatResolver
    {
        public bool OwnsRequiredActions => true;
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out PartyCastPlan? plan)
        { plan = null; return false; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => false;
    }

    [TestCase(1, 3, false)]
    [TestCase(2, 4, false)]
    [TestCase(3, 4, false)]
    [TestCase(2, 4, true)]
    public void D4UsesOneGroundLimitBreakAndOnlyDamagesItsCoveredMeteors(int bars, int count, bool crossSeat)
    {
        using var f = new Fixture(ai: true, job: 22, fixedSeat: crossSeat ? PartyRole.CasterDps : null);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(44.7f);
        world.Party.LimitBreak.Set(bars);
        f.Until(45.3f);
        var mage = (SimPartyNpc)world.Party.GetByJobSeat(PartyRole.CasterDps)!;
        var bard = world.Party.GetByJobSeat(PartyRole.PhysRangedDps)!;
        var action = LimitBreakHandler.ActionId(mage.ClassJob, bars);
        var strategy = fight.MeteorStrategy!;
        var plan = fight.RoomPlan(world).Meteors!;
        Assert.That(plan.Covered, Has.Length.EqualTo(count));
        Assert.That(plan.Bars, Is.EqualTo(bars));
        Assert.That(strategy.AssignedLimitBreak(world, bard), Is.Null);
        var ground = plan.Ground!.Value.Position();
        var meteors = f.Meteors;
        var covered = meteors.Where(m => plan.Covered.Contains(m.EntityId)).ToArray();
        var combat = new DragonsongPartyCombat(new MeteorResolver());
        combat.Update(world);
        Assert.That(world.Party.IsUsingLimitBreak(mage), Is.True);
        Assert.That(mage.Casting.TargetLocation, Is.EqualTo(ground));
        Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(bars));
        for (var i = 0; i < 100 && world.Party.IsUsingLimitBreak(mage); ++i) f.Frame();
        var releasedAt = world.Events.Elapsed;
        Assert.That(world.Party.LimitBreak.FilledBars, Is.Zero);
        Assert.That(strategy.RoomPlan(world).Pending, Is.True);
        var packet = f.Fake.BattleCharas.ActionEffects.Single(p => p.Effect.ActionId == action);
        Assert.That(packet.Source, Is.EqualTo(mage.EntityId));
        Assert.That(packet.Effect.Position, Is.EqualTo(world.Coordinates.ToGlobal(ground)));
        Assert.That(packet.Effect.Targets!.Select(t => t.Id), Is.EquivalentTo(covered.Select(m => m.GameObjectId)));
        var delay = bars == 2 ? 3.736f : SimParty.CasterLimitBreakDelay;
        f.Until(releasedAt + delay - .15f);
        Assert.That(meteors.All(m => m.Health == m.MaxHealth), Is.True);
        f.Until(releasedAt + delay + .15f);
        foreach (var meteor in meteors)
            Assert.That(meteor.Health, Is.EqualTo(covered.Contains(meteor)
                ? meteor.MaxHealth - Math.Min(meteor.MaxHealth, DragonsongLimitBreak.Damage(action)) : meteor.MaxHealth));
        Assert.That(strategy.RoomPlan(world).Pending, Is.False);
        Assert.That(f.Releases(action), Is.EqualTo(1));
        Assert.That(f.Releases(LimitBreakHandler.ActionId(bard.Proxy!.ClassJob, bars)), Is.Zero);
    }

    [TestCase("cancel")]
    [TestCase("zero-receipt")]
    [TestCase("disable")]
    [TestCase("late")]
    public void UnavailableCasterBreakLeavesGaugeAndTargetsIntact(string reason)
    {
        using var f = new Fixture(ai: true, job: 22);
        var world = f.Game.World;
        var party = world.Party;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(46);
        party.LimitBreak.Set(2);
        var strategy = new DragonsongP5DeathOfTheHeavensAi();
        strategy.BeginMeteorWindow(world, reason == "late" ? 6.6f : 13.6f);
        var mage = (SimPartyNpc)party.GetByJobSeat(PartyRole.CasterDps)!;
        if (reason == "disable") party.LimitBreak.SetBotUsageDisabled(true);
        if (reason == "zero-receipt")
            ((FakeBattleChara)mage.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == 204 ? 0u : null;
        new DragonsongPartyCombat(new MeteorResolver()).Update(world);
        Assert.That(party.IsUsingLimitBreak(mage), Is.EqualTo(reason is "cancel" or "zero-receipt"));
        if (reason == "cancel") party.CancelAction(mage, CastCancelReason.Interrupted);
        f.Until(53.5f);
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(2));
        Assert.That(f.Meteors.All(m => m.Health == m.MaxHealth), Is.True);
        Assert.That(strategy.RoomPlan(world).Pending, Is.False);
        Assert.That(strategy.Target(world, mage, f.Meteors, false), Is.Not.Null);
    }

    [Test]
    public void D4ReplansForThreeSurvivorsAndTheRoomKeepsTheSameGround()
    {
        using var f = new Fixture(ai: true, job: 22);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(46);
        world.Party.LimitBreak.Set(2);
        var strategy = fight.MeteorStrategy!;
        strategy.Meteors(world, .26f);
        var mage = world.Party.GetByJobSeat(PartyRole.CasterDps)!;
        var bard = world.Party.GetByJobSeat(PartyRole.PhysRangedDps)!;
        var first = strategy.RoomPlan(world);
        var meteors = f.Meteors;
        var survivors = meteors.Where(m => first.Covered.Contains(m.EntityId)).OrderBy(m => Array.IndexOf(meteors, m)).Take(3).ToArray();
        foreach (var meteor in meteors.Except(survivors)) f.LowerTo(meteor, 0, f.Game.Player);
        Assert.That(strategy.AssignedLimitBreak(world, mage), Is.Null);
        strategy.Meteors(world, .26f);
        var next = strategy.AssignedLimitBreak(world, mage);
        Assert.That(next?.Ground, Is.Not.Null);
        var host = fight.RoomPlan(world);
        Assert.That(host.Meteors!.Covered, Is.EquivalentTo(survivors.Select(m => m.EntityId)));
        var wire = System.Text.Json.JsonSerializer.Deserialize<DragonsongRoomPlan>(
            System.Text.Json.JsonSerializer.Serialize(host))!;
        Assert.That(host.SameAs(wire), Is.True);
        world.Numbers = null;
        world.Party.LimitBreak.Set(0); // A guest receives HUD packets separately.
        DragonsongFight.FollowRoomPlan(world, wire, id => meteors.FirstOrDefault(m => m.EntityId == id));
        var peer = DragonsongFight.Of(world)!;
        Assert.That(peer.RoomMeteorLimitBreak(world, mage), Is.EqualTo(next));
        Assert.That(peer.RoomMeteorLimitBreak(world, bard), Is.Null);
        Assert.That(peer.SelectRoomMeteor(world, bard, survivors, false), Is.Null);
        survivors[0].SetTargetable(false);
        Assert.That(peer.RoomMeteorLimitBreak(world, mage), Is.Null);
    }

    [Test]
    public void PeerGroundReleaseUsesTheChosenPointAndCannotSpendTwice()
    {
        using var f = new Fixture(ai: true, job: 22);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(46);
        var party = world.Party;
        party.LimitBreak.Set(2);
        party.LimitBreak.SetBotUsageDisabled(true);
        var mage = party.GetByJobSeat(PartyRole.CasterDps)!;
        mage.SetPosition(Vector3.Zero);
        var meteors = f.Meteors;
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 204, 0xE0000000,
            SourceSequence: 51, GroundPosition: world.Coordinates.ToGlobal(meteors[4].Position));
        Assert.That(party.ReleasePeerGroundLimitBreak(mage, input with { GroundPosition = null }), Is.False);
        Assert.That(party.ReleasePeerGroundLimitBreak(mage, input), Is.True);
        Assert.That(party.ReleasePeerGroundLimitBreak(mage, input), Is.False);
        Assert.That(f.Releases(204), Is.EqualTo(1));
        Assert.That(meteors.All(m => m.Health == m.MaxHealth), Is.True);
        f.Until(50);
        Assert.That(meteors.Where(m => m.Dead), Is.EquivalentTo(meteors.Skip(3).Take(3)));
    }

    [Test]
    public void RoomD4ConfirmsOnlyTheOriginalMeteorCastOnTheHost() =>
        WithGuestAtMeteors(PartyRole.CasterDps, 25, (h, p, meteors, advance) =>
        {
            var world = h.Game.World;
            var fight = DragonsongFight.Of(world)!;
            var point = world.Coordinates.ToGlobal(meteors[4].Position);
            var cast = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 204, 0xE0000000, 3, 19, point);
            var release = cast with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            p.Do(() => p.Fake.UserActions.Act(cast));
            advance(3);
            p.Do(() => p.Fake.UserActions.Act(release with { GroundPosition = point + Vector3.UnitX }));
            advance(.15);
            Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(2));
            p.Do(() => { p.Fake.UserActions.Act(release); p.Fake.UserActions.Act(release); });
            advance(.25);
            Assert.That(world.Party.LimitBreak.FilledBars, Is.Zero);
            var effect = h.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 204);
            Assert.That(effect.Source, Is.EqualTo(world.Party.Get(PartyRole.CasterDps)!.EntityId));
            Assert.That(effect.Effect.Position, Is.EqualTo(point));
            Assert.That(meteors.All(m => m.Health == m.MaxHealth), Is.True);
            Assert.That(fight.MeteorStrategy!.RoomPlan(world).Covered,
                Is.EquivalentTo(meteors.Skip(3).Take(3).Select(m => m.EntityId)));
            advance(3.8);
            Assert.That(meteors.Where(m => m.Dead), Is.EquivalentTo(meteors.Skip(3).Take(3)));
        });

    [TestCase(PartyRole.MeleeDpsA, 22, 201u, false)]
    [TestCase(PartyRole.PhysRangedDps, 23, 4239u, false)]
    [TestCase(PartyRole.MeleeDpsA, 22, 201u, true)]
    [TestCase(PartyRole.PhysRangedDps, 23, 4239u, true)]
    public void RoomGuestDamageBreakRequiresTheOriginalMeteorWindow(PartyRole role, byte job, uint action, bool closeWindow) =>
        WithGuestAtMeteors(role, job, (h, p, meteors, advance) =>
        {
            var party = h.Game.World.Party;
            var target = meteors[4];
            var mirrored = p.Multiplayer.RoomEnemy(target.EntityId)!;
            Assert.That(mirrored, Is.Not.Null);
            p.Do(() => p.Game.Player!.SetPosition(target.Position - Vector3.UnitX * 2));
            advance(.25);
            var cast = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, action, mirrored.GameObjectId.Id, 3, 19);
            p.Do(() => p.Fake.UserActions.Act(cast));
            advance(3);
            if (closeWindow) h.Do(() => { target.SetTargetable(false); target.SetTargetable(true); });
            var release = cast with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            p.Do(() => { p.Fake.UserActions.Act(release); p.Fake.UserActions.Act(release); });
            advance(.25);
            Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(closeWindow ? 2 : 0));
            Assert.That(h.Fake.BattleCharas.ActionEffects.Count(e => e.Source == party.Get(role)!.EntityId &&
                e.Effect.ActionId == action), Is.EqualTo(closeWindow ? 0 : 1));
            Assert.That(target.Health, Is.EqualTo(target.MaxHealth));
            advance(3.8);
            Assert.That(target.Health, Is.EqualTo(closeWindow ? target.MaxHealth :
                target.MaxHealth - Math.Min(target.MaxHealth, DragonsongLimitBreak.Damage(action))));
        });

    private static void WithGuestAtMeteors(PartyRole role, byte job, Action<TestClient, TestClient, SimEnemy[], Action<double>> check)
    {
        using var scope = new TestClient.RoomScope();
        var host = new PlayerSeat(PartyRole.MainTank, false);
        var guest = new PlayerSeat(role, false);
        var room = new MultiplayerRun(2026, host, [guest], TestRelay.Perfect, TestRelay.Perfect);
        var h = room.Host;
        var p = room.Peers.Single();
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == "dragonsong.p5");
        h.Game.GodMode = true;
        foreach (var c in new[] { h, p })
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        void Advance(double seconds)
        {
            var until = room.Relay.Now + seconds;
            room.RunUntil(() => room.Relay.Now >= until, seconds + 1, "meteor frames");
        }
        try
        {
            room.Lobby(host, [guest]);
            room.ProtectPeers();
            room.AdvertiseDuty(duty);
            h.Do(() => h.Multiplayer.SelectRoomJob(21));
            p.Do(() => p.Multiplayer.SelectRoomJob(job));
            room.WaitForLobbyChanges();
            h.Do(() => h.Multiplayer.StartScenario(new(h.Multiplayer.RoomChoice(duty), 0, 0, 2026, null)));
            room.RunUntil(() => h.Game.ActiveScenario is RoomDragonsongCombatRun { Current: DragonsongP5DeathOfTheHeavensScenario },
                140, "Death of the Heavens");
            var world = h.Game.World;
            var fight = DragonsongFight.Of(world)!;
            h.Do(() => fight.SourceOwnsActions = fight.SourceOwnsP1Support = true);
            room.RunUntil(() => fight.MeteorStrategy != null, 55, "Holy Meteor");
            h.Do(() => world.Party.LimitBreak.Set(2));
            p.Do(() => p.Game.Player!.SetPosition(Vector3.Zero));
            Advance(.5);
            var meteors = world.Party.LimitBreakEncounter!.LimitBreakTargets(world.Party.Player!).ToArray();
            Assert.That(meteors, Has.Length.EqualTo(8));
            var caster = world.Party.Get(role)!;
            Assert.That(caster.IsAlive(), Is.True);
            Assert.That(caster.Proxy!.ClassJob, Is.EqualTo(job));
            check(h, p, meteors, Advance);
            Assert.That(room.Relay.Rejected, Is.Empty);
        }
        finally
        {
            h.Do(() => h.Game.Reset());
            p.Do(p.Multiplayer.LeaveSession);
            h.Do(h.Multiplayer.LeaveSession);
        }
    }

    [Test]
    public void MeteorCastFinishingAfterTheLastKillCannotHitThordan()
    {
        using var f = new Fixture(ai: true, job: 25);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(46);
        world.Party.LimitBreak.Set(2);
        var handler = new LimitBreakHandler();
        var cast = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 204, 0xE0000000,
            3, 19, world.Coordinates.ToGlobal(f.Meteors[0].Position));
        handler.OnEncounterCastStart(cast);
        f.KillMeteors(47);
        f.Until(49);
        Assert.That(world.Party.LimitBreakEncounter, Is.Null);
        Assert.That(f.Boss.Targetable, Is.True);
        var hp = f.Boss.Health;
        handler.OnAction(cast with { Step = PlayerActionStep.Resolved });
        Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(2));
        Assert.That(f.Boss.Health, Is.EqualTo(hp));
        Assert.That(f.Releases(204), Is.Zero);
    }

    [Test]
    public void ManualCasterChoosesTheGroundAndKeepsTheGaugeUntilRelease()
    {
        using var f = new Fixture(ai: true, job: 25);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(46);
        world.Party.LimitBreak.Set(2);
        var meteors = f.Meteors;
        var caster = world.Party.Player!;
        caster.SetPosition(Vector3.Zero);
        Assert.That(fight.MeteorStrategy!.AssignedLimitBreak(world, caster), Is.Null);
        Assert.That(fight.RoomPlan(world).Meteors!.Covered, Is.Empty);
        var handler = new LimitBreakHandler();
        var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 204, 0xE0000000,
            3, 19, world.Coordinates.ToGlobal(meteors[6].Position));
        handler.OnEncounterCastStart(input);
        f.Until(49);
        Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(2));
        handler.OnAction(input with { Step = PlayerActionStep.Resolved });
        f.Frame();
        Assert.That(fight.RoomPlan(world).Meteors!.Covered, Is.EquivalentTo(meteors.Skip(5).Take(3).Select(m => m.EntityId)));
        var bard = world.Party.GetByJobSeat(PartyRole.PhysRangedDps)!;
        Assert.That(fight.MeteorStrategy.Target(world, bard, [meteors[6]], false), Is.Null);
        Assert.That(fight.MeteorStrategy.Target(world, bard, [meteors[0]], false), Is.SameAs(meteors[0]));
        f.Until(53);
        Assert.That(meteors.Where(m => m.Dead), Is.EquivalentTo(meteors.Skip(5).Take(3)));
        Assert.That(world.Party.LimitBreak.FilledBars, Is.Zero);
    }

    [Test]
    public void MeteorMovementAndTargetingUsesTheActualAssizeRadius()
    {
        using var f = new Fixture(ai: true);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        f.Until(49);
        var whiteMage = world.Party.Get(PartyRole.RegenHealer)!;
        var all = f.Meteors;
        Assert.That(all, Has.Length.EqualTo(8));
        Assert.That(whiteMage.Position.Length(), Is.LessThan(1f), "Assize must reach the ring from the actual formation");
        var assize = new AnoMech.Core.Combat.CombatJobActionMetadata(3571, 0, 5, CanTargetSelf: true, CastType: 2, EffectRange: 15);
        var recipients = AnoMech.Control.ClientCombatRuntime.SelectEncounterAreaTargets(world, whiteMage, all[0], assize, 0);
        Assert.That(recipients, Is.EquivalentTo(all));
        whiteMage.SetPosition(all[0].Position);
        var nearby = all.Where(e => Vector3.Distance(e.Position, whiteMage.Position) <= 15 + e.HitboxRadius).ToArray();
        Assert.That(nearby.Length, Is.InRange(1, 7));
        Assert.That(AnoMech.Control.ClientCombatRuntime.SelectEncounterAreaTargets(world, whiteMage, all[0], assize, 0), Is.EquivalentTo(nearby));
        fight.MeteorStrategy = null;
        var unavailable = nearby[0];
        unavailable.SetTargetable(false);
        Assert.That(AnoMech.Control.ClientCombatRuntime.SelectEncounterAreaTargets(world, whiteMage, all[0], assize, 0),
            Is.EquivalentTo(nearby.Except([unavailable])), "An ordinary Assize can still hit each targetable meteor in reach.");
        whiteMage.SetPosition(new Vector3(50, 0, 0));
        Assert.That(AnoMech.Control.ClientCombatRuntime.SelectEncounterAreaTargets(world, whiteMage, all[0], assize, 0), Is.Empty);
    }

    [Test]
    public void JoinKeepsPartyResourcesAndIndependentEvents()
    {
        using var f = new Fixture();
        var player = f.Game.Player!;
        player.AddStatus(1211, 100);
        Assert.That(player.TrySpendMana(1234), Is.True);
        var mana = player.Proxy!.Mana;
        var ran = false;
        f.Game.Events.Add(8, () => ran = true);
        f.LowerTo(f.Boss, 1, player);
        f.Until(16);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Dragons));
        Assert.That(f.Game.Player, Is.SameAs(player));
        Assert.That(player.Proxy!.Mana, Is.EqualTo(mana));
        Assert.That(player.HasStatus(1211), Is.True);
        Assert.That(ran, Is.True);
    }

    [Test]
    public void ResetDuringSurrenderCancelsTheJoin()
    {
        using var f = new Fixture();
        f.LowerTo(f.Boss, 1, f.Game.Player);
        f.Frame();
        f.Frame();
        f.Game.Reset();
        for (var i = 0; i < 400; i++) f.Frame();
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
    }

    [Test]
    public void WrathAndDeathShareTheOriginalBossAndSurrenderGate()
    {
        using var f = new Fixture(opening: true);
        f.Until(10);
        var boss = f.Boss;
        var gate = f.Gate;
        f.LowerTo(boss, boss.MaxHealth / 2, f.Game.Player);
        var hp = boss.Health;
        for (var i = 0; i < 2400 && f.Run.BlockIndex == 0; i++) f.Frame();
        f.Frame();
        Assert.That(f.Run.BlockIndex, Is.EqualTo(1));
        Assert.That(f.Boss, Is.SameAs(boss));
        Assert.That(f.Boss.Health, Is.EqualTo(hp));
        Assert.That(f.Gate, Is.SameAs(gate));
        f.LowerTo(boss, 1, f.Game.Player);
        f.Frame();
        f.Until(f.Game.Events.Elapsed + 15.2f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Dragons));
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.EqualTo(1));
    }

    [Test]
    public void ARevivedEarlierMeteorCannotReuseItsOldKill()
    {
        using var f = new Fixture();
        f.Until(45);
        var meteors = f.Meteors;
        foreach (var meteor in meteors.Take(7)) f.LowerTo(meteor, 0, f.Game.Player);
        f.Frame();
        meteors[0].ClearRunState();
        f.LowerTo(meteors[0], 0, f.Game.Player);
        f.LowerTo(meteors[7], 0, f.Game.Player);
        f.Until(57);
        Assert.That(f.Boss.Targetable, Is.False);
    }

    [Test]
    public void NonNumericalDrillRetainsTheOriginalTimedFinale()
    {
        using var f = new Fixture(numbers: false);
        f.Until(104);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Dragons));
        Assert.That(f.Releases(ActionId.ThordanDefeated), Is.EqualTo(1));
        Assert.That(f.Releases(ActionId.AethericBurstP5), Is.Zero);
    }
}
