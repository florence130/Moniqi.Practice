using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;

namespace AnoMech.Tests;

public sealed class FruEncounterMechanicsTests
{
    private sealed class Probe : IScenario
    {
        public string Name => "Eden mechanic probe";
        public IPhase Phase => FruZone.P5;
        public bool CanComplete => false;
        public bool FreezeOnPartyDeath => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal readonly List<ActionResolved> Resolved = [];
        internal readonly List<DamageApplied> Damage = [];
        internal readonly List<ActionReleased> Released = [];
        internal FruPandoraSequence? Pandora;
        internal FruOracleSequence? Oracle;
        internal IWorldEventListener? Mechanic;
        public void Run(SimWorld world, int? ai) { }
        public void OnActionResolved(ActionResolved e) { Resolved.Add(e); Mechanic?.OnActionResolved(e); Pandora?.OnActionResolved(e); }
        public void OnActionReleased(ActionReleased e) { Released.Add(e); Mechanic?.OnActionReleased(e); Oracle?.OnActionReleased(e); Pandora?.OnActionReleased(e); }
        public void OnDamageApplied(DamageApplied e) { Damage.Add(e); Mechanic?.OnDamageApplied(e); Oracle?.OnDamageApplied(e); Pandora?.OnDamageApplied(e); }
        public void OnStatusAdded(StatusAdded e) => Mechanic?.OnStatusAdded(e);
        public void OnStatusLost(StatusLost e) => Mechanic?.OnStatusLost(e);
        public void OnTetherEnded(TetherEnded e) => Mechanic?.OnTetherEnded(e);
        public void Tick(float delta, float elapsed)
        {
            if (Mechanic is FruUsurperSequence usurper) usurper.Tick(delta);
            if (Mechanic is FruJointSequence joint) joint.Tick(delta);
            if (Mechanic is FruOracleSequence oracle) oracle.AfterDamageDispatch();
            if (Mechanic is FruEncounterScenario encounter) encounter.Tick(delta, elapsed);
            Pandora?.Tick(delta, elapsed);
        }
        public void OnRunEnd(SimWorld world) { Oracle?.Dispose(); Pandora?.Dispose(); }
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly Probe Probe = new();
        internal SimWorld World => Game.World;
        internal Fixture(bool protect = false, int seed = 1079)
        {
            Fake.Timeline.Clock = () => World.Events.Elapsed;
            Game.GodMode = protect;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.StartScenario(new(Probe, new LocalPartyProvider(), null, 0, seed));
            Step(.1f);
            World.SetDamageContext("eden-probe");
        }
        internal SimEnemy Spawn(EdenActor actor) => World.SpawnEnemy(new((uint)actor, Level: 100,
            Targetable: true, MaxHealth: FruEncounterRules.Maximum(actor)))!;
        internal void Step(float seconds)
        {
            for (float left = seconds; left > .0001f; left -= .04f) Fake.Frame(MathF.Min(.04f, left), Game.Tick);
        }
        public void Dispose() { Probe.Oracle?.Dispose(); Probe.Pandora?.Dispose(); Game.Dispose(); }
    }

    [Test]
    public void CyclonicBriefNamesTheSeatSharingEachGapAndTheActualSpreadLane([Values] bool image, [Values] bool pairs)
    {
        using var f = new Fixture(protect: true);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var boss = f.Spawn(EdenActor.Fatebreaker);
            using var opening = new FruFatebreakerOpening(f.World, boss, () => f.World.Party.Player, new FruPositioning(f.World));
            opening.Cyclonic(boss, image, pairs);
            var instructions = new Dictionary<PartyRole, string>();
            f.World.Teaching.DrainBriefings((_, _, title, text) =>
            {
                Assert.That(title, Is.EqualTo("气旋破 · 连续扇形"));
                foreach (var seat in Enum.GetValues<PartyRole>()) instructions.Add(seat, text(seat));
            });
            Assert.That(instructions, Has.Count.EqualTo(8));
            Vector3 At(PartyRole role) => f.World.Party.Get(role)!.Position;
            f.Step((image ? 7f : 6.5f) + .62f);
            int[] clocks = [0, 2, 6, 4, 5, 3, 7, 1];
            int[] partners = [6, 7, 4, 5, 2, 3, 0, 1];
            foreach (var role in instructions.Keys)
            {
                int i = (int)role;
                float r = pairs ? 6.75f : i is 0 or 1 or 4 or 5 ? 6 : 13.5f;
                Assert.That(Vector3.Distance(At(role), FruPositioning.Clock(clocks[i], r)), Is.LessThan(.15f), $"{role}, first cone");
            }
            f.Step(1.99f);
            foreach (var (role, text) in instructions)
            {
                var partner = instructions.Keys.Single(other => other != role &&
                    Vector3.Dot(Vector3.Normalize(At(role)), Vector3.Normalize(At(other))) > .995f);
                Assert.That((int)partner, Is.EqualTo(partners[(int)role]));
                Assert.That(text, Does.Contain(FruConstants.SeatName(partner)));
                if (pairs) Assert.That(Vector3.Distance(At(role), At(partner)), Is.LessThan(.25f));
                else Assert.That(text, Does.Contain(At(role).Length() < 10 ? "内圈" : "外圈"));
            }
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void FruP1CyclonicStillCastsEightConesWhenOneBaitIsDead()
    {
        using var f = new Fixture();
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var opening = new FruFatebreakerOpening(f.World, boss, () => f.World.Party.Player);
        var dead = f.World.Party.ActiveMembers().OfType<SimPartyNpc>().First();
        dead.ApplyDamage(dead.Health, 40171);
        f.Game.GodMode = true;
        Assert.That(f.World.Party.ActiveMembers().Count(), Is.EqualTo(7));
        opening.Cyclonic(boss, false, true);
        f.Step(13.7f);
        Assert.That(f.Probe.Resolved.Count(e => e.Action.ActionId == 40145), Is.EqualTo(8));
        Assert.That(f.Probe.Resolved.Count(e => e.Action.ActionId == 40146), Is.EqualTo(24));
    }

    [Test]
    public void FruP1FogKeepsMtOnNorthAndWestArcsAndStOpposite()
    {
        int[] mt = [0, 5, 6, 7];
        for (int axis = 0; axis < 4; axis++)
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            bool groupOne = (int)role is 0 or 2 or 4 or 6;
            Assert.That(FruPositioning.FogExit(axis, role), Is.EqualTo((mt[axis] + (groupOne ? 0 : 4)) % 8));
        }
    }

    [Test]
    public void FruP1BoundLinesSortBySeatAndOnlyMtOrD1FillsTheOtherGroup()
    {
        var seats = Enum.GetValues<PartyRole>();
        foreach (var first in seats)
        foreach (var second in seats.Where(s => s != first))
        {
            var north = seats.Where(s => FruFatebreakerSequence.BoundNorth(s, first, second)).ToArray();
            var priority = new[] { first, second }.OrderBy(s => s).ToArray();
            Assert.That(north, Has.Length.EqualTo(4));
            Assert.That(north, Does.Contain(priority[0]).And.Not.Contain(priority[1]));
            var flex = seats.Except(priority).Where(s => north.Contains(s) == s.IsDps());
            PartyRole[] expected = first.IsDps() != second.IsDps() ? [] :
                first.IsDps() ? [PartyRole.MainTank] : [PartyRole.MeleeDpsA];
            Assert.That(flex, Is.EquivalentTo(expected));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FruP1BoundStackMarksOnlyAShortGroupAndKillsOnASecondShortStack(bool leave)
    {
        using var f = new Fixture();
        var numbers = new FruEncounterNumbers(f.World);
        f.World.Numbers = numbers;
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var actors = new FruMechanicActors(f.World);
        var party = f.World.Party.ActiveMembers().OrderBy(m => m is SimPlayer).ToArray();
        foreach (var member in party)
        {
            var native = f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth = 1_000_000;
            member.StopMoving();
        }
        void Stack(params int[] seats)
        {
            for (int i = 0; i < party.Length; ++i)
                party[i].SetPosition(seats.Contains(i) ? Vector3.Zero : new Vector3(12, 0, 0));
            var source = actors.Helper(new(Vector3.Zero, 0), 9708);
            source.Cast(FruFatebreakerSequence.BoundStack, party[seats[0]]);
            f.Step(2.2f);
            Assert.That(f.Probe.Resolved.Last(e => e.Action.ActionId == 40167).Hits,
                Is.EquivalentTo(seats.Select(i => party[i])));
        }
        Stack(0, 1, 2);
        Assert.That(party.All(m => m.IsAlive()), Is.True);
        foreach (var member in party.Take(3))
        {
            Assert.That(member.FindStatus(4372)?.Stacks, Is.EqualTo(1));
            Assert.That(member.FindStatus(4372)?.RemainingTime, Is.InRange(177f, 179f));
            Assert.That(numbers.PartyDamageDivisor(member, boss, 9), Is.EqualTo(10));
            var fourShare = member is ISimPartyMember seat && seat.Role.IsTank() ? 74_050 : 117_019;
            Assert.That(1_000_000 - member.Health, Is.InRange(fourShare * 1.25, fourShare * 1.41));
        }
        Assert.That(party.Skip(3).Any(m => m.HasStatus(4372)), Is.False);
        Stack(0, 1, 2, 3);
        Assert.That(party.All(m => m.IsAlive()), Is.True);
        Assert.That(party[3].HasStatus(4372), Is.False);
        Assert.That(numbers.PartyDamageDivisor(party[3], boss, 9), Is.EqualTo(1));
        Assert.That(party[0].FindStatus(4372)?.RemainingTime, Is.LessThan(177));
        Stack(0, 1, 3);
        Assert.That(party.Where(m => m.Dead), Is.EquivalentTo(party.Take(2)));
        Assert.That(party.Take(2).Any(m => m.HasStatus(4372)), Is.False);
        Assert.That(numbers.PartyDamageDivisor(party[0], boss, 9), Is.EqualTo(1));
        Assert.That(party.Where(m => m.HasStatus(4372)), Is.EquivalentTo(party.Skip(2).Take(2)));
        if (leave) f.Game.Leave();
        else f.Game.Reset();
        f.Step(.1f);
        Assert.That(party.Any(m => m.HasStatus(4372)), Is.False);
    }

    [TestCase(1077)]
    [TestCase(1079)]
    public void FruP1ActualFireSwordPushesProtectedBotsBetweenTheHalosBeforeTwoStacks(int seed)
    {
        using var f = new Fixture(protect: true, seed);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => f.World.Party.Player, moveParty: true);
            f.Probe.Mechanic = sequence;
            f.Step(72.6f);
            var bots = f.World.Party.ActiveMembers().OfType<SimPartyNpc>().ToDictionary(p => p, p => p.Position);
            Assert.That(bots, Has.Count.EqualTo(7));
            f.Step(2f);
            var blast = f.Probe.Resolved.Single(e => e.Action.ActionId == 40162);
            Assert.That(blast.Hits, Has.Count.EqualTo(8));
            foreach (var (npc, before) in bots)
            {
                Assert.That(MathF.Abs(before.X), Is.EqualTo(2).Within(.12f));
                Assert.That(npc.Position.X - before.X, Is.EqualTo(MathF.Sign(before.X) * 15).Within(.12f));
                Assert.That(npc.Position.Z, Is.EqualTo(before.Z).Within(.12f));
            }
            f.Step(5f);
            var hazards = f.Probe.Resolved.Where(e => e.Action.ActionId is 40152 or 40153 or 40161 or 40163 or 40164).ToArray();
            Assert.That(hazards, Has.Length.EqualTo(11));
            foreach (var hazard in hazards)
                Assert.That(hazard.Hits.OfType<SimPartyNpc>(), Is.Empty, $"sword or halo {hazard.Action.ActionId}");
            var stacks = f.Probe.Resolved.Where(e => e.Action.ActionId == 40167).ToArray();
            Assert.That(stacks, Has.Length.EqualTo(2));
            Assert.That(stacks.SelectMany(s => s.Hits).OfType<SimPartyNpc>(), Is.EquivalentTo(bots.Keys));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [TestCase(1079)]
    [TestCase(10)]
    [TestCase(57)]
    [TestCase(70)]
    public void FallOfFaithExchangesEachColumnAfterItsOwnFirstHit(int seed)
    {
        using var f = new Fixture(protect: true, seed);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => f.World.Party.Player, moveParty: true);
            PartyRole[] order = [PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.MainTank, PartyRole.OffTank,
                PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
            var party = order.Select(r => f.World.Party.Get(r)!).ToArray();
            f.Step(66f);
            var bound = new Dictionary<PartyRole, string>();
            f.World.Teaching.DrainBriefings((_, _, title, text) =>
            {
                if (title == "束缚之囚")
                    foreach (var role in order) bound.Add(role, text(role));
            });
            Assert.That(bound, Has.Count.EqualTo(8));
            Assert.That(bound.Values.Count(text => text.Contains("分身")), Is.EqualTo(2));
            Assert.That(bound.Values.Count(text => text.Contains("留在原组") || text.Contains("换组补位")), Is.EqualTo(6));
            Assert.That(bound.Values.Count(text => text.Contains("去北组")), Is.EqualTo(4));
            f.Step(8.5f);
            foreach (var (role, text) in bound)
                Assert.That(text, Does.Contain(f.World.Party.Get(role)!.Position.Z < 0 ? "去北组" : "去南组"));
            f.Step(18.8f);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(party[i].Position.X, Is.EqualTo(i < 4 ? -6 : 6).Within(.15f));
                Assert.That(party[i].Position.Z, Is.EqualTo((i % 4 - 1.5f) * 3).Within(.15f));
            }
            f.Step(8.8f);
            var lines = f.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId is 249 or 287)
                .OrderBy(t => t.A == boss ? -30 : t.A!.Position.X).ToArray();
            Assert.That(lines, Has.Length.EqualTo(4));
            var marked = lines.Select(t => t.B!).ToArray();
            var free = party.Except(marked).ToArray();
            void CheckBait(int i)
            {
                int half = i % 2;
                float sign = half == 0 ? -1 : 1;
                Assert.That(marked[i].Position.Z * sign, Is.EqualTo(4.5f).Within(.1f));
                Assert.That(marked[i ^ 2].Position.Z * sign, Is.EqualTo(7).Within(.1f));
                for (int j = 0; j < 2; j++)
                {
                    var at = free[half * 2 + j].Position;
                    Assert.That(at.Z * sign, Is.EqualTo(lines[i].TetherId == 249 ? 7 : 4.5f).Within(.1f));
                    Assert.That(at.X, Is.EqualTo(lines[i].TetherId == 249 ? 0 : j == half ? 2.5f : -2.5f).Within(.1f));
                }
            }
            f.Step(4.25f);
            CheckBait(0);
            f.Step(3.1f);
            CheckBait(1);
            f.Step(2.5f);
            CheckBait(2);
            f.Step(2.5f);
            CheckBait(3);
            f.Step(1.7f);
            var hits = f.Probe.Resolved.Where(e => e.Action.ActionId is 40156 or 40142 or 40143).ToArray();
            int next = 0;
            for (int i = 0; i < 4; i++)
            {
                var group = new[] { marked[i], marked[i ^ 2], free[i % 2 * 2], free[i % 2 * 2 + 1] };
                if (lines[i].TetherId == 249)
                {
                    Assert.That(hits[next].Action.ActionId, Is.EqualTo(40156));
                    Assert.That(hits[next++].Hits, Is.EquivalentTo(group));
                }
                else
                {
                    Assert.That(hits[next].Action.ActionId, Is.EqualTo(40142));
                    Assert.That(hits[next++].Hits, Is.EqualTo(new[] { marked[i] }));
                    var cones = hits.Skip(next).Take(3).ToArray();
                    Assert.That(cones.All(e => e.Action.ActionId == 40143 && e.Hits.Count == 1), Is.True);
                    Assert.That(cones.SelectMany(e => e.Hits), Is.EquivalentTo(group.Skip(1)));
                    next += 3;
                }
            }
            Assert.That(next, Is.EqualTo(hits.Length));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void FallOfFaithTeachingOnlyShowsRevealedLinesAndKeepsTheHoldersPoint()
    {
        using var f = new Fixture();
        var party = f.World.Party;
        var player = party.Player!;
        var others = party.ActiveMembers().Where(m => m != player).Take(3).ToArray();
        SimCharacter[] marks = [others[0], player, others[1], others[2]];
        bool[] fire = [true, false, true, false];
        f.World.Teaching.Enabled = true;
        var movement = new FruPositioning(f.World);
        movement.LineUpForFall();
        var row = f.World.Teaching.Read()!;
        movement.RevealFallLine(marks, fire, 0);
        var waiting = f.World.Teaching.Read()!;
        Assert.That(waiting.instruction, Does.Contain("暂未连线"));
        Assert.That(waiting.hasPoint, Is.True);
        Assert.That((waiting.x, waiting.z), Is.EqualTo((row.x, row.z)));
        for (int i = 1; i <= 2; i++)
        {
            f.Step(2.6f);
            movement.RevealFallLine(marks, fire, i);
            var frame = f.World.Teaching.Read()!;
            Assert.That(frame.instruction, Does.Contain("第 2 根雷线").And.Contain("南组内侧"));
            Assert.That(frame.hasPoint, Is.True);
            Assert.That((frame.x, frame.z), Is.EqualTo((0f, 4.5f)));
        }
    }

    [TestCase(0)]
    [TestCase(4)]
    public void FallOfFaithShowsAllFourTethersOnTheirOwnActorsUntilFetters(int spawnFrames)
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => f.World.Party.Player);
        f.Step(93f);
        f.Fake.BattleCharas.PacketSpawnFrames = (spawnFrames, spawnFrames);
        f.Step(9f);
        var lines = f.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId is 249 or 287).ToArray();
        Assert.That(lines, Has.Length.EqualTo(4));
        Assert.That(lines.Select(t => t.A).Distinct().Count(), Is.EqualTo(4));
        Assert.That(lines.Select(t => t.B).Distinct().Count(), Is.EqualTo(4));
        foreach (var line in lines)
        {
            var actor = (SimEnemy)line.A!;
            Assert.That(actor.Proxy!.GetTetherId(0), Is.EqualTo(line.TetherId));
            Assert.That(actor.CastActionId, Is.EqualTo(line.TetherId == 249 ? 40137u : 40140u));
            var rows = f.Fake.Timeline.Rows.Where(r => r["actor"] == actor.EntityId.ToString("X8")).ToList();
            var sets = rows.Where(r => r["id"] == "0x23" && double.Parse(r["t"], CultureInfo.InvariantCulture) > 93).ToArray();
            Assert.That(sets.Select(r => r["p"]), Is.EqualTo(new[] { SimTimeline.Params(0, line.TetherId, line.B!.GameObjectId.ObjectId, 15) }));
            var spawn = rows.FindIndex(r => r["kind"] == "spawn");
            var cast = rows.FindIndex(r => r["kind"] == "cast" && r["id"] == actor.CastActionId.ToString());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Assert.That(cast, Is.GreaterThan(spawn));
            Assert.That(rows.IndexOf(sets[0]), Is.GreaterThan(cast));
        }
        f.Step(1.45f);
        Assert.That(lines.Single(t => t.A == boss).IsActive, Is.False);
        Assert.That(lines.Count(t => t.IsActive), Is.EqualTo(3));
        f.Step(8f);
        Assert.That(lines.All(t => !t.IsActive && t.A!.Proxy!.GetTetherId(0) == 0), Is.True);
    }

    [Test]
    public void PendingTethersDoNotReappearAfterExpiryReplacementOrDespawn()
    {
        using var f = new Fixture();
        var source = f.Spawn(EdenActor.Fatebreaker);
        f.Fake.BattleCharas.PacketSpawnFrames = (6, 6);
        var pending = f.Spawn(EdenActor.Oracle);
        var cancelled = f.World.Tether(pending, f.World.Party.Player, 249);
        cancelled.Despawn();
        var expired = f.World.Tether(pending, f.World.Party.Player, 287, .08f);
        var replaced = f.World.Tether(source, pending, 249, .4f);
        var live = f.World.Tether(source, f.World.Party.Player, 249);
        f.Step(.6f);
        Assert.That(expired.IsActive || replaced.IsActive, Is.False);
        Assert.That(live.IsActive, Is.True);
        Assert.That(source.Proxy!.GetTetherId(0), Is.EqualTo(249));
        Assert.That(pending.Proxy!.GetTetherId(0), Is.Zero);
        Assert.That(f.Fake.Timeline.Rows.Where(r => r["id"] == "0x23").Select(r => r["p"]),
            Is.EqualTo(new[] { SimTimeline.Params(0, 249, f.World.Party.Player!.GameObjectId.ObjectId, 15) }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PendingTetherTargetMustMaterializeBeforeTheSourceCanPointAtIt(bool timeout)
    {
        using var f = new Fixture();
        var source = f.Spawn(EdenActor.Fatebreaker);
        f.Fake.BattleCharas.PacketSpawnFrames = timeout ? (30, 30) : (4, 4);
        var target = f.Spawn(EdenActor.Oracle);
        var line = f.World.Tether(source, target, 249, 1.6f);
        Assert.That(source.Proxy!.GetTetherId(0), Is.Zero);
        f.Step(1.1f);
        var sets = f.Fake.Timeline.Rows.Where(r => r["id"] == "0x23").Select(r => r["p"]).ToArray();
        if (timeout)
        {
            Assert.That(target.PacketSpawnFailed, Is.True);
            Assert.That(line.IsActive, Is.False);
            Assert.That(sets, Is.Empty);
        }
        else
        {
            Assert.That(line.IsActive, Is.True);
            Assert.That(sets, Is.EqualTo(new[] { SimTimeline.Params(0, 249, target.GameObjectId.ObjectId, 15) }));
            f.Step(.55f);
            Assert.That(line.IsActive, Is.False);
        }
        Assert.That(source.Proxy.GetTetherId(0), Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FallOfFaithMarksItsOwnTargetsAndReleasesInOrder(bool reviveFirst)
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => f.World.Party.Player);
        f.Step(94f);
        var first = f.World.Party.ActiveMembers().Single(m => m.HasStatus(1051));
        if (reviveFirst)
        {
            f.Game.GodMode = false;
            first.ApplyDamage(first.Health, 40171);
            if (first is SimPartyNpc npc) npc.AcceptOwnedResurrection(npc.LifeRevision, npc.MaxHealth, 0);
            f.Game.GodMode = true;
        }
        f.Step(8.4f);
        var party = f.World.Party.ActiveMembers().Where(m => m.HasStatus(1051)).ToArray();
        Assert.That(party, Has.Length.EqualTo(reviveFirst ? 3 : 4));
        var clones = f.World.Children.OfType<SimEnemy>().Where(m => m.BNpcBaseId == 17820 && m.CastActionId is 40137 or 40140).ToArray();
        Assert.That(clones, Has.Length.EqualTo(3));
        var expected = new[] { new Vector3(-14.142f, 0, -14.142f), new Vector3(0, 0, -20), new Vector3(14.142f, 0, -14.142f) };
        for (int i = 0; i < clones.Length; i++) Assert.That(Vector3.Distance(clones[i].Position, expected[i]), Is.LessThan(.01f));
        f.Step(13f);
        var rows = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && double.Parse(r["t"], CultureInfo.InvariantCulture) > 100).ToArray();
        var pulls = rows.Where(r => r["id"] == "40172").ToArray();
        var binds = rows.Where(r => r["id"] == "40171").ToArray();
        Assert.That(pulls.Select(r => r["target"]), Is.EquivalentTo(party.Select(m => m.EntityId.ToString("X8"))));
        Assert.That(binds.Select(r => r["target"]), Is.EqualTo(pulls.Select(r => r["target"])));
        for (int i = 0; i < binds.Length; i++)
        {
            double delay = double.Parse(binds[i]["t"], CultureInfo.InvariantCulture) - double.Parse(pulls[i]["t"], CultureInfo.InvariantCulture);
            Assert.That(delay, Is.EqualTo(.09).Within(.05));
        }
        if (!reviveFirst)
        {
            double[] retail = [103.142, 106.175, 108.673, 111.209];
            double firstBind = double.Parse(binds[0]["t"], CultureInfo.InvariantCulture);
            for (int i = 0; i < binds.Length; i++)
                Assert.That(double.Parse(binds[i]["t"], CultureInfo.InvariantCulture) - firstBind,
                    Is.EqualTo(retail[i] - retail[0]).Within(.06));
        }
        Assert.That(party.Any(m => m.HasStatus(1051)), Is.False);
    }

    [TestCase(40162u, false)]
    [TestCase(40130u, false)]
    [TestCase(40162u, true)]
    [TestCase(40130u, true)]
    public void BlastburnEndsTheApproachWhenItDisplacesThePlayer(uint action, bool protect)
    {
        using var f = new Fixture(protect);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        var player = f.World.Party.Player!;
        using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => player);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var approach = new Vector3(-2, 0, 5.4f);
            player.SetPosition(new Placement(approach + new Vector3(-.2f, 0, 0), 0));
            player.MovePreciselyTo(approach);
            sequence.OnActionResolved(new(new(action), boss, new(Vector3.Zero, 0), [player], [], [], .1f));
            Assert.That(player.MoveDestination, Is.EqualTo(approach));
            f.Step(.14f);
            Assert.That(player.IsForcedMoving, Is.True);
            Assert.That(player.MoveDestination, Is.Null);
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void FallOfFaithWithThreeSurvivorsFinishesItsLastTether()
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var sequence = new FruFatebreakerSequence(f.World, boss, new(), () => f.World.Party.Player, moveParty: true);
        f.Step(93f);
        f.Game.GodMode = false;
        foreach (var member in f.World.Party.ActiveMembers().OfType<SimPartyNpc>().Take(5).ToArray())
            member.ApplyDamage(member.Health, 40171);
        f.Game.GodMode = true;
        f.Step(23f);
        Assert.That(f.World.Party.ActiveMembers().Count(), Is.EqualTo(3));
        Assert.That(f.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == "40172"), Is.EqualTo(3));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CrystallizeTimeEndsClocksAtReturnAndKeepsSavedPositionsOnTheOriginalLife(bool protectedRewind)
    {
        using var f = new Fixture(protect: true);
        var block = new FruP4CrystallizeTimeScenario();
        block.Run(f.World, null);
        f.Step(44.5f);
        var party = f.World.Party.ActiveMembers().ToArray();
        var npcs = party.OfType<SimPartyNpc>().Take(3).ToArray();
        Assert.That(party, Has.Length.EqualTo(8));
        Assert.That(party.All(m => m.HasStatus(FruConstants.StatusId.RelativityClock)), Is.True);
        void Revive(SimPartyNpc npc)
        {
            f.Game.GodMode = false;
            npc.ApplyDamage(npc.Health, 40171);
            npc.AcceptOwnedResurrection(npc.LifeRevision, npc.MaxHealth, 0);
            f.Game.GodMode = true;
        }
        // With no route AI, the earlier Aero can leave the fixture at the arena edge.
        // Use an interior save and rewind position for the death/raise boundary checks.
        foreach (var member in party) member.SetPosition(Vector3.Zero);
        Revive(npcs[0]);
        f.Step(.6f);
        Assert.That(party.Any(m => m.HasStatus(FruConstants.StatusId.RelativityClock)), Is.False);
        Assert.That(party.Where(m => m.HasStatus(FruConstants.StatusId.Return)), Is.EquivalentTo(party.Where(m => m != npcs[0])));
        var saved = npcs[2].Position;
        Revive(npcs[1]);
        var away = saved + new Vector3(8, 0, 0);
        f.Step(7.5f);
        foreach (var member in party) member.SetPosition(away);
        f.Game.GodMode = protectedRewind;
        f.Step(.45f);
        var rewinds = f.Fake.Timeline.Rows.Where(r => r["kind"] is ("ac" or "ac_self") && r["id"] == "0xF1").ToArray();
        Assert.That(rewinds.Select(r => r["actor"]), Is.EquivalentTo(party.Except(npcs.Take(2)).Select(m => m.EntityId.ToString("X8"))));
        var args = rewinds.Single(r => r["actor"] == npcs[2].EntityId.ToString("X8"))["p"].Split(',');
        var destination = f.World.Coordinates.ToGlobal(saved);
        Assert.That(Convert.ToUInt32(args[0], 16) >> 16, Is.EqualTo(AnoMech.Core.MathUtil.QuantizePosition(destination.X)));
        Assert.That(Convert.ToUInt32(args[1], 16) >> 16, Is.EqualTo(AnoMech.Core.MathUtil.QuantizePosition(destination.Z)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WingFollowUpKeepsTheCleaveBaitOnlyWhileAlive(bool baitDies)
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Pandora);
        var block = new FruP5ParadiseRegainedScenario();
        block.Start(f.World, null, boss, second: false, darkFirst: true);
        var party = f.World.Party.ActiveMembers().ToArray();
        for (int i = 0; i < party.Length; i++) party[i].SetPosition(new Vector3(2 + i, 0, 0));
        f.Step(15.7f);
        var original = party[0];
        original.SetPosition(new Vector3(16, 0, 0));
        if (baitDies)
        {
            f.Game.GodMode = false;
            original.ApplyDamage(original.Health, 40315);
            Assert.That(original.IsAlive(), Is.False);
        }
        f.Step(.95f);
        var hits = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "39880").Select(r => r["target"]);
        Assert.That(hits, Is.EqualTo(baitDies ? Array.Empty<string>() : new[] { original.EntityId.ToString("X8") }));
        block.EndEncounterBlock();
    }

    [Test]
    public void PolarizingEchoRequiresAnAimedPairInThatRound()
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Pandora);
        var block = new FruP5ParadiseRegainedScenario();
        block.Start(f.World, null, boss, second: true, darkFirst: true);
        f.Step(35f); // The first echo is out. The second round has not aimed yet.
        var live = f.World.Party.ActiveMembers().ToArray();
        f.Game.GodMode = false;
        foreach (var member in live.Where(member => member != f.World.Party.Player))
            member.ApplyDamage(member.Health, 40119);
        Assert.That(f.World.Party.ActiveMembers().Count(), Is.EqualTo(1));
        f.Step(6f);
        var echoes = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] is "40119" or "40120");
        Assert.That(echoes.Select(r => r["id"]), Is.EquivalentTo(new[] { "40119", "40120" }));
        block.EndEncounterBlock();
    }

    [TestCase(3, 6, 4)] [TestCase(1, 7, 5)] [TestCase(0, 3, 1)]
    [TestCase(5, 4, 2)] [TestCase(3, 5, 7)] [TestCase(1, 5, 3)]
    public void MirrorRollCanRepresentObservedOctants(int blue, int redA, int redB)
    {
        var possibilities = from distance in new[] { 1, 2 } from direction in new[] { -1, 1 }
            select FruMirrorLayout.Relative(blue, distance, direction);
        Assert.That(possibilities.Any(p => new HashSet<int> { p.RedA, p.RedB }.SetEquals([redA, redB])), Is.True);
        foreach (int octant in new[] { blue, redA, redB }) Assert.That(FruMirrorLayout.Position(octant).Length(), Is.EqualTo(20f).Within(.001));
    }

    [Test]
    public void EachMirrorBaitsFourPositionsAgainAtTheSecondSnapshot()
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Usurper);
        using var mirror = new FruMirrorMirror(f.World, boss);
        f.Step(3.3f);
        var mirrors = f.World.Children.OfType<SimEnemy>().Where(m => m.BNpcBaseId == 17825).ToArray();
        Assert.That(mirrors, Has.Length.EqualTo(3));
        Assert.That(mirrors.All(m => m.SpawnConfig.NameId == 9317), Is.True);
        boss.SetPosition(-mirrors[0].Position * .5f);
        var party = f.World.Party.ActiveMembers().ToArray();
        Assert.That(party, Has.Length.EqualTo(8));
        void Arrange(Vector3 first, Vector3 second)
        {
            for (int i = 0; i < party.Length; ++i)
            {
                var origin = i < 4 ? first : second;
                var inward = Vector3.Normalize(-origin);
                var tangent = new Vector3(-inward.Z, 0, inward.X);
                party[i].SetPosition(origin + 2 * inward + (i % 4 - 1.5f) * tangent);
            }
        }
        void Check(Vector3 origin)
        {
            var casts = f.Probe.Resolved.Where(e => e.Action.ActionId == 40206 && Vector3.Distance(e.Origin.Position, origin) < .1f).ToArray();
            Assert.That(casts, Has.Length.EqualTo(4));
            var nearest = party.OrderBy(p => Vector3.DistanceSquared(origin, p.Position)).Take(4);
            foreach (var bait in nearest)
            {
                float facing = new Placement(origin, 0).Face(bait.Position).Rotation;
                Assert.That(casts.Any(c => MathF.Cos(c.Origin.Rotation - facing) > .9999f), Is.True);
            }
        }
        Arrange(boss.Position, mirrors[0].Position);
        f.Step(15.2f);
        Check(boss.Position); Check(mirrors[0].Position);
        Arrange(mirrors[1].Position, mirrors[2].Position);
        f.Step(10f);
        Check(mirrors[1].Position); Check(mirrors[2].Position);
        mirror.Dispose();
        f.Step(8f);
        Assert.That(mirrors.All(m => !m.IsActive), Is.True);
        Assert.That(boss.IsActive, Is.True);
        Assert.That(f.Probe.Resolved.Any(e => e.Action.ActionId is 40222 or 40223), Is.False);
    }

    [Test]
    public void ReceiptRequiresBoundTargetPartySourceCurrentContextAndAnUnbrokenHpChain()
    {
        using var f = new Fixture();
        var rules = new FruEncounterRules();
        var receipts = new FruDamageReceipts(f.World, rules);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        var decoy = f.Spawn(EdenActor.Fatebreaker);
        var player = f.World.Party.Player!;
        receipts.Bind(new(EdenActor.Fatebreaker), boss);
        decoy.ApplyDamage(13, 7, source: player);
        boss.ApplyDamage(17, 7, source: player);
        boss.ApplyDamage(21, 7, source: player);
        f.Step(.1f);
        var hits = f.Probe.Damage;
        Assert.That(hits, Has.Count.EqualTo(3));
        Assert.That(receipts.Accept(hits[0]), Is.False);
        Assert.That(receipts.Accept(hits[2]), Is.False);
        Assert.That(receipts.Accept(hits[1] with { Source = hits[0].Target }), Is.False);
        Assert.That(receipts.Accept(hits[1]), Is.True);
        Assert.That(receipts.Accept(hits[1]), Is.False);
        Assert.That(receipts.Accept(hits[2]), Is.True);
        Assert.That(rules.Health(new(EdenActor.Fatebreaker)), Is.EqualTo(boss.Health));
        boss.ApplyDamage(boss.Health, 4243, source: player);
        f.Step(.1f);
        f.World.SetDamageContext("another-stage");
        Assert.That(receipts.Accept(hits[^1]), Is.False);
        Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Fatebreaker));
    }

    [TestCase(40142u)]
    [TestCase(40274u)]
    [TestCase(40282u)]
    [TestCase(40320u)]
    public void SurvivingAnOrdinaryMechanicChangesHealthAtImpact(uint id)
    {
        using var f = new Fixture();
        f.World.Numbers = new FruEncounterNumbers(f.World);
        var target = f.World.Party.Player!;
        var native = f.Fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;
        native.Health = native.MaxHealth = 500_000;
        var boss = f.Spawn(EdenActor.Oracle);
        var action = new EnemyAction(id)
        {
            Area = new() { AdjustTargets = (_, _) => [target] },
            Effects = [EnemyActionEffects.Damage()], Timing = new() { DamageDelay = .6f }
        };
        boss.Cast(action, target);
        f.Step(12f);
        var hit = f.Probe.Damage.Single(h => h.ActionId == id && ReferenceEquals(h.Target.Actor, target));
        Assert.That(hit.ActualDelta, Is.EqualTo(500_000u - native.Health));
        Assert.That(hit.ActualDelta, Is.GreaterThan(0u));
        Assert.That(target.IsAlive(), Is.True);
    }

    [TestCase(40248u, 1, 4f)]
    [TestCase(40303u, 7, 4f / 7f)]
    [TestCase(40277u, 6, 5f / 6f)]
    [TestCase(40274u, 6, 1f)]
    public void CalibratedHitsUseTheActualRecipientCount(uint action, int count, float scale)
    {
        using var f = new Fixture();
        var hit = new FruEncounterNumbers().Hit(new(action), f.Spawn(EdenActor.Oracle));
        Assert.That(hit!.Value.ShareScale(count), Is.EqualTo(scale));
    }

    [Test]
    public void BurnishedGloryRetainsApplicationMitigationAndTheOwnedLevel100SambaTrait()
    {
        using var f = new Fixture();
        var member = f.World.Party.Get(PartyRole.ShieldHealer)!;
        var numbers = new FruEncounterNumbers(f.World);
        f.World.PrepareEnemyDamageAbsorption = (_, _) => null;
        var hit = new IncomingHit(80_000, 80_000, 80_000, 80_000);
        uint Roll(ushort[] snapshot, IDutyNumbers? selected) => IncomingDamage.Taken(member, hit, DamageKind.Magic,
            new Rng(1079), true, includeShields: false, numbers: selected, snapshot: snapshot);
        var bare = Roll([], numbers);
        member.AddStatus(1873, 5f);
        Assert.That(Roll([], numbers), Is.EqualTo(bare));
        Assert.That(Roll([1826, 1193], numbers), Is.EqualTo(bare * .85 * .9).Within(1));
        Assert.That(Roll([1826], null), Is.EqualTo(bare * .90).Within(1));
    }

    [Test]
    public void CyclonicHelpersReadTheCurrentFatebreakersFeintAndReprisal()
    {
        using var f = new Fixture();
        var numbers = new FruEncounterNumbers(f.World);
        var boss = f.Spawn(EdenActor.Fatebreaker);
        using var actors = new FruMechanicActors(f.World);
        var helper = actors.Helper(new(Vector3.Zero, 0), 9707);
        numbers.BindFatebreaker(boss);
        boss.AddStatus(1195, 15f);
        boss.AddStatus(1193, 15f);
        Assert.That(numbers.EnemyDebuffs(helper), Is.EquivalentTo(new ushort[] { 1193, 1195 }));
        boss.RemoveStatus(1195);
        Assert.That(numbers.EnemyDebuffs(helper), Is.EquivalentTo(new ushort[] { 1193 }));
        f.World.SetDamageContext("next-phase");
        Assert.That(numbers.EnemyDebuffs(helper), Is.Empty);
    }

    [TestCase(true, 2, 40123u, 40132u)]
    [TestCase(false, 2, 40126u, 40136u)]
    [TestCase(true, 4, 40123u, 0u)]
    [TestCase(false, 4, 40126u, 0u)]
    public void TowerPenaltyFollowsOnlyAnUnderfilledOriginalTower(bool fire, int people, uint action, uint penalty)
    {
        using var f = new Fixture();
        f.World.Numbers = new FruEncounterNumbers();
        using var actors = new FruMechanicActors(f.World);
        var tower = actors.Helper(new(Vector3.Zero, 0), 9707);
        var party = f.World.Party.ActiveMembers().ToArray();
        for (int i = 0; i < party.Length; i++)
        {
            var native = f.Fake.BattleCharas.ActorAt(party[i].Proxy!.Slot)!;
            native.Health = native.MaxHealth = 250_000;
            party[i].SetPosition(i < people ? Vector3.Zero : new Vector3(12, 0, 0));
        }
        FruFatebreakerSequence.CastTower(actors, tower, 3, fire);
        f.Step(12.4f);
        var releases = f.Fake.BattleCharas.ActionEffects;
        var soak = releases.Single(r => r.Effect.ActionId == action);
        Assert.That(soak.Source, Is.EqualTo(tower.EntityId));
        Assert.That(soak.Effect.Targets, Has.Count.EqualTo(people));
        Assert.That(f.Probe.Damage.Count(h => h.ActionId == action), Is.EqualTo(people));
        Assert.That(releases.Any(r => r.Effect.ActionId is 40132 or 40136), Is.False);
        f.Step(1.2f);
        var penalties = releases.Where(r => r.Effect.ActionId is 40132 or 40136).ToArray();
        Assert.That(penalties.Select(r => r.Effect.ActionId), Is.EqualTo(penalty == 0 ? Array.Empty<uint>() : new[] { penalty }));
        if (penalty != 0)
        {
            Assert.That(penalties.Single().Source, Is.EqualTo(tower.EntityId));
            var damage = f.Probe.Damage.Where(h => h.ActionId == penalty).ToArray();
            Assert.That(damage.Select(h => h.Target.Actor), Is.EquivalentTo(party));
            Assert.That(damage.All(h => h.ActualDelta > 0 && h.HealthAfter > 0), Is.True);
        }
    }

    private static FruEncounterRules EnterOracle()
    {
        var run = new FruEncounterRules();
        run.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        run.PartyHit(new(EdenActor.Usurper), uint.MaxValue);
        run.ConfirmAbsoluteZero(run.SnapshotAbsoluteZero());
        for (int i = 0; i < 4; i++) run.PartyHit(new(EdenActor.Light, i), uint.MaxValue);
        run.PartyHit(new(EdenActor.Veil), uint.MaxValue);
        return run;
    }

    [TestCase(EdenPhase.Usurper, true, 40333u, EdenPhase.Ice)]
    [TestCase(EdenPhase.Usurper, false, 40334u, EdenPhase.Wipe)]
    [TestCase(EdenPhase.Oracle, true, 40335u, EdenPhase.Both)]
    [TestCase(EdenPhase.Oracle, false, 40336u, EdenPhase.Wipe)]
    public void StageEndsOnItsOwnHelpersChosenRelease(EdenPhase phase, bool meetCheck, uint expected, EdenPhase result)
    {
        // Isolate the HP window. Party protection lets the fixture reach the real closing cast.
        using var f = new Fixture(protect: true);
        var rules = phase == EdenPhase.Oracle ? EnterOracle() : new FruEncounterRules();
        if (phase == EdenPhase.Usurper) rules.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        var boss = f.Spawn(phase == EdenPhase.Oracle ? EdenActor.Oracle : EdenActor.Usurper);
        SimCharacter? Tank() => f.World.Party.Get(PartyRole.MainTank);
        using IDisposable sequence = phase == EdenPhase.Usurper ? new FruUsurperSequence(f.World, boss, rules, Tank, null) :
            new FruOracleSequence(f.World, boss, rules, Tank, null);
        f.Probe.Mechanic = (IWorldEventListener)sequence;
        float bar = phase == EdenPhase.Usurper ? 175.08f : 147.72f;
        f.Step(bar + 8);
        Assert.That(boss.CastActionId, Is.EqualTo(phase == EdenPhase.Usurper ? 40224u : 40300u));
        uint lastPassingHp = (boss.MaxHealth - 1) / 5;
        boss.ApplyDamage(boss.Health - lastPassingHp - (meetCheck ? 0u : 1u), 4243, source: f.World.Party.Player);
        f.Step(1);
        Assert.That(rules.Phase, Is.EqualTo(phase));
        if (sequence is FruOracleSequence oracle)
        {
            oracle.OnActionReleased(new(new EnemyAction(40300), boss, Guid.NewGuid(), 1, f.World.Events.Elapsed));
            for (int i = 0; i < 45 && f.Probe.Released.All(r => r.Action.ActionId != 40300); i++) f.Step(.04f);
            var release = f.Probe.Released.Single(r => r.Action.ActionId == 40300);
            Assert.That(f.Probe.Released.Any(r => r.Action.ActionId is 40335 or 40336), Is.False);
            Assert.That(oracle.Receipts.CanApplyPartyDamage(f.World, f.World.Party.Player!, boss, 15, f.World.DamageContext), Is.EqualTo(meetCheck));
            if (!meetCheck)
            {
                // Even a lower HP value after the failed snapshot cannot rescue the pull.
                rules.PartyHit(new(EdenActor.Oracle), 1);
                Assert.That(rules.SnapshotMemorysEnd(), Is.EqualTo(40336u));
            }
            f.Step(.5f);
            if (meetCheck)
            {
                Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Oracle));
                Assert.That(boss.ApplyDamage(23_021, 15, source: f.World.Party.Player), Is.EqualTo(23_021u));
                f.Step(.04f);
                Assert.That(rules.Health(new(EdenActor.Oracle)), Is.EqualTo(boss.Health));
                Assert.That(rules.SnapshotMemorysEnd(), Is.EqualTo(40335u));
            }
            oracle.OnActionReleased(release);
            f.Step(3.15f);
        }
        else f.Step(2.5f);
        var effect = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == expected);
        Assert.That(boss.Targetable, Is.False);
        Assert.That(effect.Source, Is.Not.EqualTo(boss.EntityId));
        Assert.That(rules.Phase, Is.EqualTo(result));
    }

    [Test]
    public void MemorysEndOriginalTakesLateHitsUntilUntargetableAndJointEntryKeepsItsClock()
    {
        using var f = new Fixture(protect: true);
        var encounter = FruEncounterScenario.FromStage(EdenPhase.Oracle);
        f.Probe.Mechanic = encounter;
        float jointAt = -1;
        encounter.PhaseEntered += phase => { if (phase == EdenPhase.Both) jointAt = f.World.Events.Elapsed; };
        encounter.Run(f.World, null);
        try
        {
            f.Step(FruPartyProfile.OraclePreparationMs / 1000f + 156f);
            var original = encounter.DamageTargets.Single();
            var player = f.World.Party.Player!;
            var context = f.World.DamageContext;
            bool Admits(SimEnemy boss, DamageEventContext accepted) => encounter.CanApplyPartyDamage(f.World, player, boss, 15, accepted);
            Assert.That(original.CastActionId, Is.EqualTo(40300u));
            Assert.That(encounter.RoomPlan().PreparingJoint, Is.False);
            Assert.That(Admits(original, context), Is.True);
            var toSnapshotHp = original.Health - 5_957_591u;
            Assert.That(original.ApplyDamage(toSnapshotHp, 3617, source: player), Is.EqualTo(toSnapshotHp));
            f.Step(2.5f);
            var snapshot = f.Probe.Released.Single(r => r.Action.ActionId == 40300 && r.Caster == original);
            var helper = f.Probe.Released.Single(r => r.Action.ActionId == 40335);
            Assert.That(helper.Caster, Is.Not.SameAs(original));
            Assert.That(helper.WorldTime - snapshot.WorldTime, Is.EqualTo(.103f).Within(.05f));
            var decoy = f.Spawn(EdenActor.Oracle);
            void ToOffset(float offset) => f.Step(snapshot.WorldTime + offset - f.World.Events.Elapsed);
            ToOffset(3.402f);
            Assert.That(encounter.RoomPlan().PreparingJoint, Is.True, "Reserve Soulsow as soon as the P3 damage check passes.");
            Assert.That(encounter.DamageTargets, Is.EqualTo(new[] { original }));
            Assert.That(Admits(decoy, context), Is.False);
            Assert.That(Admits(original, context), Is.True);
            Assert.That(original.ApplyDamage(23_021, 15, source: player), Is.EqualTo(23_021u));
            ToOffset(3.55f);
            Assert.That(f.Probe.Damage.Single(h => h.ActionId == 15 && h.Target.Actor == original).ActualDelta, Is.EqualTo(23_021u));
            uint beforeClose = original.Health;
            uint appliedBefore = 0, appliedAfter = 0;
            uint TryHit() => Admits(original, context) ? original.ApplyDamage(101, 7, source: player) : 0;
            // Both deliveries fall in the next frame, on opposite sides of the targetability change.
            f.World.Events.Add(.01f, () => appliedBefore = TryHit());
            f.World.Events.Add(.035f, () => appliedAfter = TryHit());
            f.Step(.04f);
            Assert.That(appliedBefore, Is.EqualTo(101u));
            Assert.That(appliedAfter, Is.Zero);
            Assert.That(original.Health, Is.EqualTo(beforeClose - 101));
            Assert.That(original.Targetable, Is.False);
            Assert.That(encounter.DamageTargets, Is.Empty);
            encounter.OnActionReleased(snapshot);
            encounter.OnActionReleased(helper);
            ToOffset(8.94f);
            Assert.That(encounter.RoomPlan().PreparingJoint, Is.True);
            Assert.That(encounter.CombatPhase, Is.EqualTo(EdenPhase.Oracle));
            Assert.That(Admits(original, context), Is.False);
            ToOffset(9.03f);
            Assert.That(encounter.RoomPlan().PreparingJoint, Is.False);
            var usurper = encounter.DamageTargets.Single();
            Assert.That(usurper.BNpcBaseId, Is.EqualTo((uint)EdenActor.JointUsurper));
            Assert.That(jointAt - snapshot.WorldTime, Is.EqualTo(8.969f).Within(.045f));
            Assert.That(Admits(usurper, context), Is.False);
            Assert.That(Admits(usurper, f.World.DamageContext), Is.True);
            Assert.That(Admits(original, f.World.DamageContext), Is.False);
            ToOffset(14.3f);
            var firstBar = f.Fake.Timeline.Rows.Single(r => r["kind"] == "cast" && r["actor"] == usurper.EntityId.ToString("X8") && r["id"] == "40246");
            Assert.That(float.Parse(firstBar["t"], CultureInfo.InvariantCulture) - snapshot.WorldTime, Is.EqualTo(14.188f).Within(.085f));
            Assert.That(f.Probe.Released.Count(r => r.Action.ActionId == 40335), Is.EqualTo(1));
            Assert.That(f.Probe.Released.Any(r => r.Action.ActionId == 40336), Is.False);
        }
        finally { encounter.OnRunEnd(f.World); }
    }

    [Test]
    public void IceClosesTheDarkCrystalsBeforeGaiaHitsTheExposedVeil()
    {
        using var f = new Fixture(protect: true);
        var rules = new FruEncounterRules();
        rules.PartyHit(new(EdenActor.Fatebreaker), uint.MaxValue);
        rules.PartyHit(new(EdenActor.Usurper), uint.MaxValue);
        rules.ConfirmAbsoluteZero(rules.SnapshotAbsoluteZero());
        using var ice = new FruIceSequence(f.World, rules);
        f.Probe.Mechanic = ice;
        f.Step(19.3f);
        Assert.That(ice.Receipts.DamageTargets.Count, Is.EqualTo(8));
        Assert.That(ice.Receipts.DamageTargets.Any(a => a.BNpcBaseId == (uint)EdenActor.Veil), Is.False);
        foreach (var light in ice.Receipts.DamageTargets.Where(a => a.BNpcBaseId == (uint)EdenActor.Light).ToArray())
            light.ApplyDamage(light.Health, 4243, source: f.World.Party.Player);
        f.Step(.2f);
        var veil = ice.Receipts.DamageTargets.Single(a => a.BNpcBaseId == (uint)EdenActor.Veil);
        f.Step(42.8f);
        Assert.That(ice.Receipts.DamageTargets, Is.EqualTo(new[] { veil }));
        Assert.That(veil.Health, Is.EqualTo(veil.MaxHealth));
        f.Step(2.2f);
        var hammer = f.Probe.Damage.Single(d => d.ActionId == 40121);
        Assert.That(hammer.Source?.Actor, Is.TypeOf<SimEnemy>());
        Assert.That(((SimEnemy)hammer.Source!.Actor).BNpcBaseId, Is.EqualTo(17830u));
        Assert.That(hammer.Target.Actor, Is.SameAs(veil));
        Assert.That(hammer.ActualDelta, Is.EqualTo(1_256_902u));
        Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Ice));
        veil.ApplyDamage(veil.Health, 4243, source: f.World.Party.Player);
        f.Step(.1f);
        Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Oracle));
    }

    [Test]
    public void OnlyDestroyedDarkCrystalsLeaveAnIceFragmentUntilTheStageEnds()
    {
        using var f = new Fixture(protect: true);
        var rules = new FruEncounterRules(EdenPhase.Ice);
        using var ice = new FruIceSequence(f.World, rules);
        f.Probe.Mechanic = ice;
        f.Step(19.3f);
        var light = ice.Receipts.DamageTargets.First(a => a.BNpcBaseId == (uint)EdenActor.Light);
        var dark = ice.Receipts.DamageTargets.First(a => a.BNpcBaseId == (uint)EdenActor.Dark);
        var position = dark.Position;
        light.ApplyDamage(light.Health, 4243, source: f.World.Party.Player);
        dark.ApplyDamage(1, 4243, source: f.World.Party.Player);
        f.Step(.1f);
        IEnumerable<SimEventObject> Fragments() => f.World.Children.OfType<SimEventObject>()
            .Where(obj => obj.IsActive && obj.EObjRowId == FruConstants.EObjId.EternalIceFragment);
        Assert.That(Fragments(), Is.Empty);
        dark.ApplyDamage(dark.Health, 4243, source: f.World.Party.Player);
        f.Step(.1f);
        Assert.That(Vector3.Distance(Fragments().Single().Position, position), Is.LessThan(.0001f));
        Assert.That(rules.DarkCrystalsDestroyed, Is.EqualTo(1));
        ice.Dispose();
        Assert.That(Fragments(), Is.Empty);
    }

    private static FruEncounterRules EnterBoth()
    {
        var run = EnterOracle();
        run.PartyHit(new(EdenActor.Oracle), uint.MaxValue);
        run.ConfirmMemorysEnd(run.SnapshotMemorysEnd());
        return run;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MornAfahSamplesCurrentBossHpAndHitsOnlyItsFourYalmStack(bool balanceBeforeHelper)
    {
        using var f = new Fixture();
        f.World.Numbers = new FruEncounterNumbers();
        var usurper = f.Spawn(EdenActor.JointUsurper);
        var oracle = f.Spawn(EdenActor.JointOracle);
        using var actors = new FruMechanicActors(f.World);
        var helper = actors.Helper(new(Vector3.Zero, 0), FruConstants.BNpcNameId.Usurper);
        var tank = f.World.Party.Get(PartyRole.MainTank)!;
        var player = f.World.Party.Player!;
        var party = f.World.Party.ActiveMembers().ToArray();
        foreach (var member in party)
        {
            var native = f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth = 230_000;
            member.SetPosition(member == tank ? Vector3.Zero : new Vector3(8, 0, 0));
        }
        usurper.ApplyDamage(usurper.Health - 2_563_231, 4243, source: player);
        oracle.ApplyDamage(oracle.Health - 1_922_389, 4243, source: player);
        usurper.Cast(40249);
        oracle.Cast(40304);
        f.Step(6.1f);
        if (balanceBeforeHelper)
        {
            // The second helper in pull 364 sees 570,280 HP difference after the bars release.
            usurper.ApplyDamage(usurper.Health - 2_443_989, 4243, source: player);
            oracle.ApplyDamage(oracle.Health - 1_873_709, 4243, source: player);
            foreach (var member in party) member.SetPosition(Vector3.Zero);
        }
        helper.Cast(FruJointSequence.MornAfahAction(usurper, oracle), tank);
        f.Step(.4f);
        Assert.That(party.All(m => m.Health == 230_000), Is.True);
        f.Step(.5f);
        var hits = f.Probe.Damage.Where(h => h.ActionId == 40250).ToArray();
        Assert.That(hits.Select(h => h.Target.Actor), Is.EquivalentTo(balanceBeforeHelper ? party : new[] { tank }));
        Assert.That(hits.All(h => h.ExecutionId != null && ReferenceEquals(h.Source?.Actor, helper)), Is.True);
        Assert.That(party.Count(m => m.IsAlive()), Is.EqualTo(balanceBeforeHelper ? 8 : 7));
    }

    [TestCase(true, -2.92f)]
    [TestCase(false, -.22f)]
    public void HallowedWingsHitsOnlyItsHalfAfterTheTankDrag(bool east, float previousHeading)
    {
        using var f = new Fixture();
        var boss = f.Spawn(EdenActor.JointUsurper);
        boss.SetRotation(previousHeading);
        var party = f.World.Party.ActiveMembers().ToArray();
        for (int i = 0; i < party.Length; i++)
            party[i].SetPosition(new Vector3(i % 2 == 0 ? 7 : -7, 0, i < 4 ? 8 : -8));
        AnoMech.Scenarios.Fru.P4DarklitDragonsong.FruP4DarklitDragonsongScenario.HallowedWings(boss, east);
        f.Step(5.5f);
        var release = f.Probe.Resolved.Single(e => e.Action.ActionId == (east ? 40228u : 40227u));
        var unsafeSide = party.Where(m => (m.Position.X > 0) == east).ToArray();
        Assert.That(release.Hits.Where(party.Contains), Is.EquivalentTo(unsafeSide));
        f.Step(2f);
        Assert.That(party.Where(m => !m.IsAlive()), Is.EquivalentTo(unsafeSide));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StandaloneCrystallizeWingsRejectANonTankLeadOrRepeatedFrontSeat(bool repeatedFront)
    {
        using var f = new Fixture();
        Assert.That(f.World.Numbers, Is.Null);
        var boss = f.Spawn(EdenActor.JointUsurper);
        boss.SetPosition(new Placement(new Vector3(0, 0, -20), 0));
        var party = f.World.Party.FilledSlots().OrderBy(s => s.role).Select(s => s.member).ToArray();
        var misplaced = party[2];
        if (repeatedFront) misplaced.AddStatus(FruConstants.StatusId.MagicVulnerabilityUp, 6f);
        else (party[0], party[2]) = (party[2], party[0]);
        for (int i = 0; i < party.Length; i++) party[i].SetPosition(new Vector3(0, 0, -14f + .5f * i));
        boss.Cast(FruActions.HallowedWingsKnockback);
        f.Step(2.5f);
        Assert.That(f.Probe.Resolved.Single(e => e.Action.ActionId == 40332).Hits, Is.EqualTo(party));
        Assert.That(party.Where(m => !m.IsAlive()), Is.EqualTo(new[] { misplaced }));
    }

    [Test]
    public void BothCrystallizeWingsConsumeBarriersAndHealthAtImpact()
    {
        using var f = new Fixture();
        var boss = f.Spawn(EdenActor.JointUsurper);
        var transport = new OwnedWorldCombatTransport(f.World, Guid.NewGuid(), () => 1, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        f.World.Numbers = new FruEncounterNumbers(f.World);
        f.World.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        var party = f.World.Party.FilledSlots().OrderBy(s => s.role).Select(s => s.member).ToArray();
        var order = new[] { party[0], party[2], party[4], party[6], party[7], party[5], party[3], party[1] };
        foreach (var member in party)
        {
            var native = f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth = 500_000;
        }
        Assert.That(transport.TryBind(party[2], out var healer), Is.True);
        Assert.That(transport.BeginDivineCaress(healer!, 100, 30, 20_000, (_, _) => { }), Is.True);
        for (int wave = 0; wave < 2; wave++)
        {
            if (wave == 1) Array.Reverse(order);
            boss.SetPosition(new Placement(new Vector3(0, 0, -20), 0));
            for (int i = 0; i < order.Length; i++) order[i].SetPosition(new Vector3(0, 0, -14f + .5f * i));
            var before = order.Select(m => m.Health).ToArray();
            boss.Cast(FruActions.HallowedWingsKnockback);
            f.Step(.85f);
            var snapshot = f.Probe.Resolved.Last(e => e.Action.ActionId == 40332);
            Assert.That(snapshot.Hits, Is.EqualTo(order));
            Assert.That(order.Select(m => m.Health), Is.EqualTo(before));
            f.Step(1.6f);
            Assert.That(order.Where(m => !m.IsAlive()).Select(m => ((ISimPartyMember)m).Role), Is.Empty, $"wave {wave + 1}");
            Assert.That(order.Take(4).All(m => m.HasStatus(FruConstants.StatusId.MagicVulnerabilityUp)), Is.True);
            Assert.That(order.Take(4).All(m => m.ConfirmedShieldHp == 0), Is.True);
            Assert.That(order[0].Health, Is.LessThan(before[0] - 75_000));
            Assert.That(order.Skip(1).Take(3).Select((m,i) => before[i+1] - m.Health), Is.All.GreaterThan(25_000));
            Assert.That(order.Skip(4).All(m => m.Health < before[Array.IndexOf(order, m)] || m.ConfirmedShieldHp < 20_000), Is.True);
        }
        transport.ClearExactShields();
    }

    [Test]
    public void BalancedMornAfahSnapshotsOnlyTheUsurpersDefensiveDebuffs()
    {
        uint Resolve(bool iceReprisal, bool oracleAddle)
        {
            using var f = new Fixture();
            f.World.Numbers = new FruEncounterNumbers();
            var ice = f.Spawn(EdenActor.JointUsurper);
            var dark = f.Spawn(EdenActor.JointOracle);
            using var actors = new FruMechanicActors(f.World);
            var helper = actors.Helper(new(Vector3.Zero, 0), FruConstants.BNpcNameId.Usurper);
            foreach (var member in f.World.Party.ActiveMembers())
            {
                var native = f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
                native.Health = native.MaxHealth = 250_000;
                member.SetPosition(Vector3.Zero);
            }
            if (iceReprisal) ice.AddStatus(1193, 15f);
            if (oracleAddle) dark.AddStatus(1203, 15f);
            var target = f.World.Party.Get(PartyRole.ShieldHealer)!;
            helper.Cast(FruJointSequence.MornAfahAction(ice, dark), target);
            f.Step(.12f);
            ice.RemoveStatus(1193);
            f.Step(.8f);
            return 250_000u - target.Health;
        }
        var unmitigated = Resolve(false, false);
        Assert.That(unmitigated, Is.GreaterThan(0u));
        Assert.That(Resolve(false, true), Is.EqualTo(unmitigated));
        Assert.That(Resolve(true, true), Is.EqualTo(unmitigated * .90).Within(1));
    }

    // Latest observed boss HP before the first helper in the primary kill and the seed-1079 stage export.
    [TestCase(3_227_009u, 3_036_193u, true)]
    [TestCase(7_082_408u, 9_754_138u, false)]
    public void FirstMornAfahKeepsItsEightPlayerResultAfterHelperRelease(uint iceHp, uint darkHp, bool survive)
    {
        using var f = new Fixture();
        f.World.Numbers = new FruEncounterNumbers();
        var ice = f.Spawn(EdenActor.JointUsurper);
        var dark = f.Spawn(EdenActor.JointOracle);
        using var actors = new FruMechanicActors(f.World);
        var helper = actors.Helper(new(Vector3.Zero, 0), FruConstants.BNpcNameId.Usurper);
        var tank = f.World.Party.Get(PartyRole.MainTank)!;
        var party = f.World.Party.ActiveMembers().ToArray();
        Assert.That(party, Has.Length.EqualTo(8));
        foreach (var member in party)
        {
            var native = f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth = 230_000;
            member.SetPosition(Vector3.Zero);
        }
        ice.ApplyDamage(ice.Health - iceHp, 4243, source: tank);
        dark.ApplyDamage(dark.Health - darkHp, 4243, source: tank);
        Assert.That((ice.Health, dark.Health), Is.EqualTo((iceHp, darkHp)));
        helper.Cast(FruJointSequence.MornAfahAction(ice, dark), tank);
        f.Step(.12f);
        Assert.That(f.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == "40250"), Is.EqualTo(1));
        Assert.That(party.All(member => member.Health == 230_000), Is.True);

        // Cross the boundary in the opposite direction during the delay to damage delivery.
        if (survive) ice.ApplyDamage(2_000_000, 4243, source: tank);
        else dark.ApplyDamage(dark.Health - ice.Health, 4243, source: tank);
        Assert.That(FruEncounterRules.MornAfahOverLimit(ice.Health, dark.Health), Is.EqualTo(survive));
        f.Step(.8f);
        var hits = f.Probe.Damage.Where(hit => hit.ActionId == 40250).ToArray();
        Assert.That(hits.Select(hit => hit.Target.Actor), Is.EquivalentTo(party));
        Assert.That(hits.All(hit => hit.ActualDelta > 0 && (hit.HealthAfter > 0) == survive), Is.True);
    }

    private sealed class FragmentListener(FruFragmentHits hits, FruDamageReceipts receipts, SimEnemy glass) : IWorldEventListener
    {
        public void OnActionResolved(ActionResolved e) => hits.Snapshot(e, ReferenceEquals(e.Caster, glass));
        public void OnActionReleased(ActionReleased e) => hits.Release(e);
        public void OnDamageApplied(DamageApplied e) => receipts.Accept(e);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FragmentTakesOnlyAnOwnedReleasedHourglassHitInTheCurrentPhase(bool closeWindow)
    {
        using var f = new Fixture();
        var rules = EnterBoth();
        using var actors = new FruMechanicActors(f.World);
        var fragment = actors.Spawn(new((uint)EdenActor.Fragment, IsHostile: false, MaxHealth: FruEncounterRules.Maximum(EdenActor.Fragment),
            Placement: new(new(0, 0, -16), 0)));
        var glass = actors.Spawn(new(17837, Placement: new(new(0, 0, -13), 0)));
        var other = actors.Spawn(new(17837, Placement: glass.Placement()));
        var receipts = new FruDamageReceipts(f.World, rules);
        receipts.Bind(new(EdenActor.Fragment), fragment);
        f.Probe.Mechanic = new FragmentListener(new(f.World, fragment, actors, receipts), receipts, glass);
        other.Cast(FruActions.Maelstrom);
        f.Step(2.5f);
        Assert.That(fragment.Health, Is.EqualTo(fragment.MaxHealth));
        glass.SetPosition(new Vector3(0, 0, 16));
        glass.Cast(FruActions.Maelstrom);
        f.Step(2.5f);
        Assert.That(fragment.Health, Is.EqualTo(fragment.MaxHealth));
        glass.SetPosition(new Vector3(0, 0, -13));
        glass.Cast(FruActions.Maelstrom);
        f.Step(1.7f);
        Assert.That(fragment.Health, Is.EqualTo(fragment.MaxHealth));
        if (closeWindow) f.World.SetDamageContext("next-phase");
        f.Step(1);
        uint expected = fragment.MaxHealth - (closeWindow ? 0u : 16118u);
        Assert.That(fragment.Health, Is.EqualTo(expected));
        Assert.That(rules.Health(new(EdenActor.Fragment)), Is.EqualTo(expected));
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void MornAfahRequiresBothOriginalBarReleases(bool interruptOracle, bool killDuringBars)
    {
        using var f = new Fixture(protect: true);
        using var joint = new FruJointSequence(f.World, EnterBoth(), null);
        f.Probe.Mechanic = joint;
        var usurper = joint.Receipts.DamageTargets.Single();
        var oracle = f.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)EdenActor.JointOracle);
        f.Step(75f);
        Assert.That(usurper.Casting.ActionId, Is.EqualTo(40249u));
        Assert.That(oracle.Casting.ActionId, Is.EqualTo(40304u));
        if (interruptOracle) oracle.CancelCast(CastCancelReason.Cancelled);
        if (killDuringBars)
        {
            usurper.ApplyDamage(usurper.Health, 4243, source: f.World.Party.Player);
            oracle.ApplyDamage(oracle.Health, 4243, source: f.World.Party.Player);
        }
        f.Step(5.5f);
        var packets = f.Fake.BattleCharas.ActionEffects;
        Assert.That(packets.Count(p => p.Source == usurper.EntityId && p.Effect.ActionId == 40249), Is.EqualTo(1));
        Assert.That(packets.Count(p => p.Source == oracle.EntityId && p.Effect.ActionId == 40304), Is.EqualTo(interruptOracle ? 0 : 1));
        Assert.That(packets.Any(p => p.Effect.ActionId == 40250), Is.False);
        f.Step(1f);
        Assert.That(packets.Count(p => p.Effect.ActionId == 40250), Is.EqualTo(interruptOracle ? 0 : 1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void JointExitNeedsTheDefeatedOriginalUsurpersRelease(bool removeOriginal)
    {
        using var f = new Fixture();
        var rules = EnterBoth();
        using var joint = new FruJointSequence(f.World, rules, null);
        f.Probe.Mechanic = joint;
        var usurper = joint.Receipts.DamageTargets.Single();
        var oracle = f.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)EdenActor.JointOracle);
        uint originalId = usurper.EntityId;
        ulong originalTarget = usurper.GameObjectId.Id;
        usurper.ApplyDamage(usurper.Health, 4243, source: f.World.Party.Player);
        oracle.ApplyDamage(oracle.Health, 4243, source: f.World.Party.Player);
        f.Step(.12f);
        Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Both));
        Assert.That(rules.BothDefeated, Is.True);
        if (removeOriginal)
        {
            usurper.Despawn();
            f.Spawn(EdenActor.JointUsurper);
        }
        f.Step(8f);
        var visuals = f.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId == 40231).ToArray();
        Assert.That(visuals, Has.Length.EqualTo(removeOriginal ? 0 : 1));
        Assert.That(rules.Phase, Is.EqualTo(EdenPhase.Both));
        if (!removeOriginal)
        {
            Assert.That(visuals[0].Source, Is.EqualTo(originalId));
            Assert.That(visuals[0].Effect.AnimationTarget?.Id, Is.EqualTo(originalTarget));
        }
        f.Step(1.3f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 40232), Is.EqualTo(removeOriginal ? 0 : 1));
        Assert.That(rules.Phase, Is.EqualTo(removeOriginal ? EdenPhase.Both : EdenPhase.Pandora));
    }

    private static FruEncounterRules EnterPandora()
    {
        var run = EnterBoth();
        run.PartyHit(new(EdenActor.JointUsurper), uint.MaxValue);
        run.PartyHit(new(EdenActor.JointOracle), uint.MaxValue);
        run.Resolve(40231);
        run.Resolve(40232);
        return run;
    }

    [Test]
    public void HellsJudgmentLandsOnTheOriginalEightAfterRelease()
    {
        using var f = new Fixture();
        var oracle = f.Spawn(EdenActor.Oracle);
        f.Probe.Oracle = new(f.World, oracle, EnterOracle(), () => f.World.Party.Get(PartyRole.MainTank), null);
        var party = f.World.Party.ActiveMembers().ToArray();
        Assert.That(party, Has.Length.EqualTo(8));
        f.Step(4.4f);
        Assert.That(party.All(p => p.Health > 1), Is.True);
        f.Step(1.1f);
        var hits = f.Probe.Damage.Where(h => h.ActionId == 40265).ToArray();
        Assert.That(hits.Select(h => h.Target.Actor), Is.EquivalentTo(party));
        Assert.That(hits.All(h => h.ExecutionId != null && h.HealthAfter == 1 && ReferenceEquals(h.Source?.Actor, oracle)), Is.True);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void BlackHaloReleasesFromTheCastingOracleAndReplacesOnlyADeadTank(bool originalDies, bool interrupted)
    {
        using var f = new Fixture(protect: true);
        var boss = f.Spawn(EdenActor.Oracle);
        var first = f.World.Party.Get(PartyRole.MainTank)!;
        var other = f.World.Party.Get(PartyRole.OffTank)!;
        SimCharacter aggro = first;
        f.Probe.Oracle = new(f.World, boss, EnterOracle(), () => aggro, null);
        f.Step(78.5f);
        Assert.That(boss.Casting.ActionId, Is.EqualTo(40290u));
        Assert.That(boss.Casting.TargetId?.Id, Is.EqualTo(first.GameObjectId.Id));
        aggro = other;
        if (originalDies)
        {
            f.Game.GodMode = false;
            first.ApplyDamage(first.Health, 4243, source: boss);
            Assert.That(first.Dead, Is.True);
            f.Game.GodMode = true;
        }
        if (interrupted) boss.CancelCast(CastCancelReason.Cancelled);
        f.Step(4.8f);
        if (interrupted)
        {
            Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId == 40290), Is.False);
            Assert.That(f.Probe.Resolved.Any(e => e.Action.ActionId == 40290), Is.False);
            return;
        }
        var release = f.Fake.BattleCharas.ActionEffects.Single(p => p.Effect.ActionId == 40290);
        Assert.That(release.Source, Is.EqualTo(boss.EntityId));
        Assert.That(release.Effect.AnimationTarget?.Id, Is.EqualTo((originalDies ? other : first).GameObjectId.Id));
        Assert.That(f.Probe.Resolved.Count(e => e.Action.ActionId == 40290), Is.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void PandoraKeepsBothWingRoundsAndAcceptsDamageThroughTheLastCast(bool killDuringEnrage)
    {
        using var f = new Fixture(protect: true);
        var run = EnterPandora();
        var boss = f.Spawn(EdenActor.Pandora);
        f.Probe.Pandora = new(f.World, boss, run, null);
        // The eight-player enrage comes from a helper whose spawn packet arrives later in the client.
        f.Step(250f);
        f.Fake.BattleCharas.PacketSpawnFrames = (2, 2);
        f.Step(13f);
        var rows = f.Fake.Timeline.Rows.Where(r => r["actor"] == boss.EntityId.ToString("X8") && r["kind"] == "cast" &&
            r["id"] is "40319" or "40233" or "40313" or "40316" or "40234").ToArray();
        Assert.That(rows, Has.Length.EqualTo(12));
        for (int round = 0; round < 2; round++)
        {
            var part = rows.Skip(round * 6).Take(6).ToArray();
            Assert.That(part.Select(r => r["id"]), Is.EqualTo(new[] { "40319", part[1]["id"], "40316", "40234", "40234", "40234" }));
            Assert.That(part[1]["id"], Is.AnyOf("40233", "40313"));
            var expected = round == 0 ? new[] { 0, 7.13, 28.92, 37.52, 42.15, 46.79 } : new[] { 0, 7.12, 23.73, 32.33, 36.96, 41.60 };
            double start = double.Parse(part[0]["t"], CultureInfo.InvariantCulture);
            for (int i = 0; i < part.Length; i++)
                Assert.That(double.Parse(part[i]["t"], CultureInfo.InvariantCulture) - start, Is.EqualTo(expected[i]).Within(.30));
        }
        Assert.That(rows[1]["id"], Is.Not.EqualTo(rows[7]["id"]));
        var swings = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "40114").ToArray();
        var strikes = f.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "40115").ToArray();
        Assert.That(swings, Has.Length.EqualTo(26));
        Assert.That(strikes, Has.Length.EqualTo(52));
        for (int swing = 0; swing < swings.Length; swing++)
        {
            var pair = strikes.Skip(2 * swing).Take(2).ToArray();
            var at = double.Parse(swings[swing]["t"], CultureInfo.InvariantCulture);
            Assert.That(pair.Select(r => r["target"]).Distinct().Count(), Is.EqualTo(2));
            Assert.That(pair.All(r => Math.Abs(double.Parse(r["t"], CultureInfo.InvariantCulture) - at - .713) < .1), Is.True);
        }
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Pandora));
        f.Game.GodMode = false;
        if (killDuringEnrage) boss.ApplyDamage(boss.Health, 4243, source: f.World.Party.Player);
        f.Step(12f);
        Assert.That(run.Phase, Is.EqualTo(killDuringEnrage ? EdenPhase.Clear : EdenPhase.Wipe));
        Assert.That(f.World.Party.ActiveMembers().Count(), Is.EqualTo(killDuringEnrage ? 8 : 0));
        Assert.That(f.Fake.Timeline.Rows.Count(r => r["kind"] == "ability" && r["id"] == "40328"), Is.EqualTo(killDuringEnrage ? 0 : 1));
    }

    [Test]
    public void KillingPandoraDuringFulgentBladeStopsPendingHitsAndPreservesTheKillingReceipt()
    {
        using var f = new Fixture();
        var run = EnterPandora();
        var boss = f.Spawn(EdenActor.Pandora);
        var originalNumbers = f.World.Numbers;
        f.Probe.Pandora = new(f.World, boss, run, null);
        f.Step(6f);
        Assert.That(boss.CastActionId, Is.EqualTo(40306));
        Assert.That(f.World.Children.OfType<SimEnemy>().Count(a => a.BNpcBaseId == 17839 && a.IsActive), Is.EqualTo(1));
        boss.ApplyDamage(boss.Health, 4243, source: f.World.Party.Player);
        f.Step(35f);
        Assert.That(run.Phase, Is.EqualTo(EdenPhase.Clear));
        Assert.That(f.Probe.Damage.Single(h => ReferenceEquals(h.Target.Actor, boss)).ActionId, Is.EqualTo(4243));
        Assert.That(f.World.Numbers, Is.SameAs(originalNumbers));
        Assert.That(f.Probe.Resolved.Any(e => e.Action.ActionId is 40306 or 40307 or 40310 or 40328), Is.False);
    }
}
