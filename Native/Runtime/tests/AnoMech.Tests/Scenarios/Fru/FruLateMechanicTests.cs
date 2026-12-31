using System.Numerics;
using System.Reflection;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public sealed class FruLateMechanicTests
{
    private sealed class Pull : IScenario, IDisposable, IFruPandoraWingEnmity
    {
        public string Name => "Eden movement and failure probe";
        public IPhase Phase => FruZone.P3;
        public bool CanComplete => false;
        public bool FreezeOnPartyDeath => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal SimWorld World => Game.World;
        internal PartyRole Tank = PartyRole.MainTank;
        public SimCharacter? CurrentEnmityTarget => World.Party.Get(Tank);
        internal readonly List<ActionResolved> Snapshots = [];
        internal Pull()
        {
            Fake.BattleCharas.Player.Level = 100;
            Fake.BattleCharas.Player.ClassJob = 35;
            Fake.Timeline.Clock = () => World.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => World.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.StartScenario(new(this, FruRecordedParty.Create(), null, 0, 1079));
            Step(.1f);
        }

        public void Run(SimWorld world, int? selectedAi) { }
        public void OnActionResolved(ActionResolved action) => Snapshots.Add(action);
        public void OnStatusAdded(StatusAdded added) => Lightsteeped.ExplodeFifthStack(added);
        internal void Step(float seconds)
        {
            for (var remaining = seconds; remaining > .0001f; remaining -= .04f)
                Fake.Frame(Math.Min(.04f, remaining), Game.Tick);
        }
        internal void Raise(SimPartyNpc member)
        {
            Game.GodMode = false;
            member.ApplyDamage(member.Health, 40171);
            member.AcceptOwnedResurrection(member.LifeRevision, member.MaxHealth, 0);
            Game.GodMode = true;
            Assert.That(member.IsAlive(), Is.True);
        }
        public void Dispose() => Game.Dispose();
    }

    [TestCase(5, 0)]
    [TestCase(4, 0)]
    [TestCase(5, 10)]
    [TestCase(4, 10)]
    public void OracleStacksShareDamageAndOnlyMarkShortGroups(int required, int reduction)
    {
        using var pull = new Pull();
        Plugin.Config.AiTankReductionPercent = reduction;
        pull.Game.GodMode = false;
        var numbers = new FruEncounterNumbers(pull.World);
        pull.World.Numbers = numbers;
        var boss = pull.World.SpawnEnemy(new(BNpcBaseId.OracleP3, Level: 100))!;
        using var actors = new FruMechanicActors(pull.World);
        var action = required == 5 ? FruActions.UnholyDarkness : FruActions.DarkWater;
        var party = pull.World.Party.ActiveMembers().OrderBy(m => m is SimPlayer).ToArray();
        foreach (var member in party)
        {
            var native = pull.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth = 1_000_000;
            member.StopMoving();
        }
        void Stack(int count, bool checkDamage = true)
        {
            for (var i = 0; i < party.Length; ++i)
                party[i].SetPosition(i < count ? Vector3.Zero : new Vector3(12, 0, 0));
            var before = party.ToDictionary(m => m, m => m.Health);
            var helper = actors.Helper(new(Vector3.Zero, 0), BNpcNameId.Oracle);
            helper.Cast(action, party[0]);
            pull.Step(2.2f);
            Assert.That(pull.Snapshots.Last(s => s.Action.ActionId == action.ActionId).Hits, Is.EquivalentTo(party.Take(count)));
            if (!checkDamage) return;
            var reference = numbers.Hit(action, helper)!.Value;
            foreach (var member in party.Take(count))
            {
                var scaled = reference.For(member) * required / (float)count;
                scaled *= 1 - reduction / 100f;
                Assert.That(before[member] - member.Health, Is.InRange(.949f * scaled, 1.051f * scaled));
            }
            Assert.That(party.Skip(count).All(m => m.Health == before[m]), Is.True);
        }
        Stack(required);
        Assert.That(party.Any(m => m.HasStatus(4372)), Is.False);
        Stack(required - 1);
        Assert.That(party.Where(m => m.HasStatus(4372)), Is.EquivalentTo(party.Take(required - 1)));
        var wrapped = new FruParadiseRegainedNumbers(numbers, pull.World, ActionActorSnapshot.Capture(boss)!, null, []);
        Assert.That(wrapped.PartyDamageDivisor(party[0], boss, 9), Is.EqualTo(10));
        Assert.That(wrapped.PartyDamageDivisor(party[required - 1], boss, 9), Is.EqualTo(1));
        Stack(required);
        Assert.That(party.All(m => m.IsAlive()), Is.True);
        Assert.That(party[0].FindStatus(4372)?.RemainingTime, Is.InRange(174f, 177f));
        Stack(required - 1, checkDamage: false);
        Assert.That(party.Where(m => m.Dead), Is.EquivalentTo(party.Take(required - 1)));
    }

    [Test]
    public void FulgentBladeKeepsBothStacksForAManualFullParty()
    {
        using var pull = new Pull();
        var block = new FruP5FulgentBladeScenario();
        block.Run(pull.World, null);
        pull.Step(35f);
        var stacks = pull.Snapshots.Select(s => s.Action.ActionId).Where(id => id is ActionId.AkhMornPandoraLeft or ActionId.AkhMornPandoraRight);
        Assert.That(stacks, Is.EquivalentTo(new[] { ActionId.AkhMornPandoraLeft, ActionId.AkhMornPandoraRight }));
    }

    [Test]
    public void FulgentBladeFacesTheCurrentTankAndReleasesTrackingAtBlockEnd()
    {
        using var pull = new Pull { Tank = PartyRole.OffTank };
        var boss = pull.World.SpawnEnemy(new(BNpcBaseId.Pandora, Level: 100))!;
        var block = new FruP5FulgentBladeScenario();
        block.Start(pull.World, null, boss);
        pull.World.Party.Get(PartyRole.OffTank)!.SetPosition(new Vector3(0, 0, 8));
        pull.World.Party.Get(PartyRole.MainTank)!.SetPosition(new Vector3(0, 0, -8));
        pull.Step(2f);
        boss.CancelCast(CastCancelReason.Cancelled);
        boss.SetRotation(MathF.PI);
        pull.Step(3f);
        Assert.That(MathF.Cos(boss.Rotation), Is.GreaterThan(.95f));
        pull.Tank = PartyRole.MainTank;
        block.TrackTankFacing();
        pull.Step(2f);
        Assert.That(MathF.Cos(boss.Rotation), Is.LessThan(-.95f));
        block.EndEncounterBlock();
        boss.SetRotation(0);
        block.TrackTankFacing();
        pull.Step(1f);
        Assert.That(MathF.Cos(boss.Rotation), Is.GreaterThan(.95f));
    }

    [Test]
    public void CoincidentReturnsExcludeEachShadoweyesActualHolder()
    {
        using var pull = new Pull();
        new FruP3UltimateRelativityScenario().Run(pull.World, null);
        pull.Step(12f);
        var members = pull.World.Party.ActiveMembers().ToArray();
        var holders = members.Where(m => m.HasStatus(StatusId.ShadoweyeWaiting)).ToArray();
        Assert.That(holders, Has.Length.EqualTo(3));
        foreach (var member in members) member.SetPosition(new Vector3(3, 0, 1));
        pull.Step(43f);
        var eyes = pull.Snapshots.Where(s => s.Action.ActionId == ActionId.Shadoweye).ToArray();
        Assert.That(eyes.Select(eye => members.Except(eye.Hits).Single()), Is.EquivalentTo(holders));
    }

    [TestCase(false)] [TestCase(true)]
    public void OracleRoomCarriesOnlyTheCurrentReturnWithItsRewindTimeline(bool protectedPeer)
    {
        const PartyRole role = PartyRole.PhysRangedDps;
        var destination = new Vector3(8, 0, -4);
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "fru.p3");
        var run = MultiplayerRun.Play(typeof(FruEncounterScenario), 0, 1079, new PlayerSeat(PartyRole.MainTank, false),
            [new PlayerSeat(role, false)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Fake.BattleCharas.Player.Level = 100;
                c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : (byte)31;
                if (!c.IsHost) c.Game.GodMode = protectedPeer;
            }, inputs:
            [
                (2.05, 1, c =>
                {
                    var receive = typeof(MultiplayerManager).GetMethod("OnCarryReceived", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var ordinary = new CarryMessage(role, -9, 0, 9);
                    receive.Invoke(c.Multiplayer, [ordinary with { EdenRewindPull = Guid.NewGuid() }]);
                    if (protectedPeer) receive.Invoke(c.Multiplayer, [ordinary]);
                }),
                (3.05, 0, c => c.Game.World.Party.Get(role)!.RewindTo(destination, TimelineId.Rewind)),
                (4.5, 1, c =>
                {
                    var player = c.Game.Player!;
                    var carry = c.StreamTaken.Select(entry => entry.Message).OfType<CarryMessage>().Single(m => m.Role == role);
                    Assert.That(carry.EdenRewindPull, Is.Not.EqualTo(Guid.Empty));
                    Assert.That(carry.EdenRewindPull, Is.EqualTo(c.Multiplayer.Session.PullId));
                    Assert.That(Vector3.Distance(player.Position, destination), Is.LessThan(.1f));
                    var warps = c.Fake.Timeline.Rows.Where(r => r["kind"] is ("ac" or "ac_self") && r["id"] == "0xF1"
                        && r["actor"] == player.EntityId.ToString("X8"))
                        .Select(r => Convert.ToUInt32(r["p"].Split(',')[2], 16)).ToArray();
                    // The stale pull contributes no warp. The protected peer also received an ordinary carry.
                    const uint ordinaryWarp = 0x10000u | 6192u;
                    uint rewind = 0x10000u | TimelineId.Rewind;
                    Assert.That(warps, Is.EqualTo(protectedPeer ? new[] { ordinaryWarp, rewind } : new[] { rewind }));
                }),
                (4.8, 0, c => c.Game.Reset())
            ]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(false)] [TestCase(true)]
    public void OracleRewindsBothGroupsBeforeTheFourEruptions(bool protectedRun)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = CombatGear100.For(35).Hp;
        using var game = new Game { GodMode = protectedRun };
        var world = game.World;
        fake.Timeline.Clock = () => world.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var encounter = FruEncounterScenario.FromStage(EdenPhase.Oracle);
            game.StartScenario(encounter.CreateRun(1079));
            DebugBotControl.Enabled = true;
            fake.Frame(.04f, game.Tick);
            FruPartyCombatTests.DriveRecordedPlayer(game, FruPartyCombat.Of(game)!);
            void Until(float t)
            {
                float deadline = FruPartyProfile.OraclePreparationMs / 1000f + 7.36f + t;
                for (int i = 0; i < 3000 && world.Events.Elapsed < deadline; i++) fake.Frame(.04f, game.Tick);
                Assert.That(world.Events.Elapsed, Is.GreaterThanOrEqualTo(deadline));
            }
            Until(12.2f);
            var party = world.Party.ActiveMembers().ToArray();
            var spreads = party.Where(m => m.HasStatus(StatusId.DarkEruptionWaiting)).ToArray();
            var water = party.Single(m => m.HasStatus(StatusId.DarkWaterWaiting));
            var eyes = party.Where(m => m.HasStatus(StatusId.ShadoweyeWaiting)).ToArray();
            Assert.That(spreads, Has.Length.EqualTo(4));
            Assert.That(eyes, Has.Length.EqualTo(3));
            Until(28.1f);
            var saved = party.Where(m => m.HasStatus(StatusId.Return)).ToDictionary(m => m, m => m.Position);
            Assert.That(saved.Keys, Is.EquivalentTo(spreads.Append(water)));
            Until(38.2f);
            foreach (var holder in eyes)
            {
                Assert.That(holder.HasStatus(StatusId.Return), Is.True);
                saved.Add(holder, holder.Position);
            }
            Until(51.6f);
            Assert.That(party.All(m => m.Position.Length() < 3), Is.True);
            world.Teaching.Enabled = true;
            Assert.That(world.Teaching.Read()?.title, Is.EqualTo("时间压缩 · 回中背对"));
            var fires = fake.BattleCharas.ActionEffects.Where(p => p.Effect.ActionId == ActionId.DarkFire).ToArray();
            Assert.That(fires, Has.Length.EqualTo(7));
            foreach (var (_, fire) in fires)
            {
                Assert.That(world.Coordinates.ToLocal(fire.Position).Length(), Is.GreaterThan(10));
                Assert.That(fire.Targets, Has.Count.EqualTo(1));
            }
            Until(55.65f);
            Assert.That(world.Teaching.Read()?.title, Is.EqualTo("时间压缩 · 回返判定"));
            Assert.That(world.Teaching.Read()?.hasPoint, Is.False);
            Assert.That(party.All(m => m.IsAlive()), Is.True);
            foreach (var (member, position) in saved)
                Assert.That(Vector3.Distance(member.Position, position), Is.LessThan(.15f), ((ISimPartyMember)member).Role.ToString());
            var final = fake.BattleCharas.ActionEffects.Select(p => p.Effect).ToArray();
            var eruptions = final.Where(e => e.ActionId == ActionId.DarkEruption).ToArray();
            Assert.That(eruptions, Has.Length.EqualTo(4));
            foreach (var holder in spreads)
            {
                var packet = eruptions.Single(e => e.AnimationTarget?.Id == holder.GameObjectId.Id);
                Assert.That(packet.Targets, Has.Count.EqualTo(1));
                Assert.That(saved[holder].Length(), Is.GreaterThan(8));
                Assert.That(Vector3.Distance(world.Coordinates.ToLocal(packet.Position), saved[holder]), Is.LessThan(.15f));
            }
            var stack = final.Single(e => e.ActionId == ActionId.DarkWater);
            Assert.That(stack.Targets!.Select(t => t.Id.Id), Is.EquivalentTo(eyes.Append(water).Select(m => m.GameObjectId.Id)));
            Assert.That(final.Count(e => e.ActionId == ActionId.Shadoweye), Is.EqualTo(3));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(false)] [TestCase(true)]
    public void OverlappingEruptionReturnsKillBothHoldersAtTheirRecordedPoint(bool protectedRun)
    {
        using var pull = new Pull();
        new FruP3UltimateRelativityScenario().Run(pull.World, null);
        pull.Step(27f);
        var party = pull.World.Party.ActiveMembers().ToArray();
        var pair = party.OfType<SimPartyNpc>().Where(m => m.HasStatus(StatusId.DarkEruptionWaiting)).Take(2).ToArray();
        var together = new Vector3(12, 0, 0);
        foreach (var member in party) member.SetPosition(pair.Contains(member) ? together : new Vector3(-6, 0, 0));
        pull.Step(11.5f);
        foreach (var member in party) member.SetPosition(Vector3.Zero);
        // Protect the deliberately stacked setup until the rewind has finished.
        pull.Step(16f);
        pull.Game.GodMode = protectedRun;
        pull.Step(.5f);
        var spread = pull.Snapshots.Where(e => e.Action.ActionId == ActionId.DarkEruption && e.Origin.Position == together).ToArray();
        Assert.That(spread, Has.Length.EqualTo(2));
        Assert.That(spread[0].Hits, Is.EquivalentTo(pair));
        Assert.That(spread[0].Killed, Is.Empty);
        Assert.That(spread[1].Hits, Is.EquivalentTo(pair));
        if (protectedRun) Assert.That(spread[1].Killed, Is.Empty);
        else Assert.That(spread[1].Killed, Is.EquivalentTo(pair));
        pull.Step(.75f);
        Assert.That(pair.All(m => m.IsAlive() == protectedRun), Is.True);
    }

    [Test, Combinatorial]
    public void ASecondPathOrWindInTheSameWaveChecksTheFirstMagicVulnerability([Values] bool wind, [Values] bool protectedRun)
    {
        using var pull = new Pull();
        pull.Game.GodMode = protectedRun;
        var action = wind ? FruActions.DarkAero : FruActions.PathOfLight;
        var target = pull.World.Party.ActiveMembers().OfType<SimPartyNpc>().First();
        target.SetPosition(new Vector3(0, 0, 5));
        if (!wind) target.AddStatus(StatusId.Lightsteeped, 12f, 3, overrideStacks: true);
        for (var i = 0; i < 2; i++)
        {
            var helper = pull.World.SpawnEnemy(new(BNpcBaseId.Helper, Level: 1, Placement: new Placement(Vector3.Zero, 0f)))!;
            if (wind) helper.Cast(action, target);
            else helper.Cast(action);
        }
        pull.Step(.1f);
        var hits = pull.Snapshots.Where(s => s.Action.ActionId == action.ActionId && s.Hits.Contains(target)).ToArray();
        Assert.That(hits, Has.Length.EqualTo(2));
        Assert.That(hits[0].Killed, Does.Not.Contain(target));
        Assert.That(target.HasStatus(StatusId.MagicVulnerabilityUp), Is.True);
        if (protectedRun) Assert.That(hits[1].Killed, Does.Not.Contain(target));
        else Assert.That(hits[1].Killed, Does.Contain(target));
        if (!wind) Assert.That(pull.Snapshots.Count(s => s.Action.ActionId == ActionId.Lightsteep), Is.EqualTo(1));
        pull.Step(.75f);
        Assert.That(target.IsAlive(), Is.EqualTo(protectedRun));
    }

    [Test]
    public void PolarizingStrikesAimAtBothHalvesEvenWhenTheTwoNearestShareOneSide()
    {
        using var pull = new Pull();
        var block = new FruP5ParadiseRegainedScenario();
        block.Run(pull.World, null);
        pull.Step(32f);
        var party = pull.World.Party.ActiveMembers().ToArray();
        for (int i = 0; i < party.Length; ++i)
        {
            var distance = 4f + i;
            party[i].StopMoving();
            party[i].SetPosition(new Vector3(i < 4 ? -distance : distance, 0f, distance));
        }
        pull.Step(6.5f);
        var light = pull.Snapshots.Single(s => s.Action.ActionId == ActionId.CruelPathOfLight);
        var dark = pull.Snapshots.Single(s => s.Action.ActionId == ActionId.CruelPathOfDarkness);
        Assert.That(light.Hits, Is.EquivalentTo(party.Take(4)));
        Assert.That(dark.Hits, Is.EquivalentTo(party.Skip(4)));
        Assert.That(party.Where(m => m.HasStatus(StatusId.LightResistanceDown)), Is.EqualTo(new[] { party[0] }));
        Assert.That(party.Where(m => m.HasStatus(StatusId.DarkResistanceDown)), Is.EqualTo(new[] { party[4] }));
        foreach (var member in party) member.SetPosition(new Vector3(0, 0, -8));
        pull.Step(1.7f);
        foreach (var (line, echoId) in new[] { (light, ActionId.CruelPathOfLightEcho), (dark, ActionId.CruelPathOfDarknessEcho) })
        {
            var echo = pull.Snapshots.Single(s => s.Action.ActionId == echoId);
            Assert.That(echo.Origin.Rotation, Is.EqualTo(line.Origin.Rotation).Within(.01f));
            Assert.That(echo.Hits, Is.Empty);
        }
        block.EndEncounterBlock();
    }

    [TestCase(false)] [TestCase(true)]
    public void WingsSampleDistanceOnTheCleaveFrameThenKeepTheChosenBait(bool dark)
    {
        using var pull = new Pull();
        var boss = pull.World.SpawnEnemy(new(BNpcBaseId.Pandora, Level: 100, Placement: new Placement(Vector3.Zero, 0f)))!;
        var party = pull.World.Party.ActiveMembers().ToArray();
        foreach (var member in party) member.SetPosition(new Vector3(8, 0, 0));
        var pair = party.OfType<SimPartyNpc>().Take(2).ToArray();
        var bait = new Vector3(dark ? 1 : 16, 0, 0);
        pair[0].SetPosition(bait);
        // Change distance just before the cleave callback, inside the same scheduler tick.
        pull.World.Events.Add(15.52f, () =>
        {
            pair[0].SetPosition(new Vector3(8, 0, 0));
            pair[1].SetPosition(bait);
        });
        var block = new FruP5ParadiseRegainedScenario();
        block.Start(pull.World, null, boss, second: false, darkFirst: dark);
        pull.Step(15.7f);
        pair[0].SetPosition(bait);
        pair[1].SetPosition(new Vector3(-8, 0, 0));
        pull.Step(.8f);
        var id = dark ? ActionId.WingsBusterDark : ActionId.WingsBusterLight;
        Assert.That(pull.Snapshots.Single(s => s.Action.ActionId == id).Hits, Is.EqualTo(new[] { pair[1] }));
        block.EndEncounterBlock();
    }

    [Test]
    public void RelativityRewindsProtectedSurvivorsAndDropsBothKindsOfStaleReturn()
    {
        using var pull = new Pull();
        new FruP3UltimateRelativityScenario().Run(pull.World, null);
        pull.Step(25f);
        var members = pull.World.Party.ActiveMembers().ToArray();
        var bots = members.OfType<SimPartyNpc>().Take(2).ToArray();
        pull.Raise(bots[0]);
        foreach (var member in members) member.SetPosition(new Vector3(4, 0, 2));
        pull.Step(14f);
        Assert.That(members.Where(m => m.HasStatus(StatusId.Return)), Is.EquivalentTo(members.Except(bots.Take(1))));
        pull.Raise(bots[1]);
        foreach (var member in members) member.SetPosition(new Vector3(-3, 0, 1));
        pull.Step(15f);
        var rewinds = pull.Fake.Timeline.Rows.Where(r => r["kind"] is "ac" or "ac_self" && r["id"] == "0xF1");
        Assert.That(rewinds.Select(r => r["actor"]), Is.EquivalentTo(members.Except(bots).Select(m => m.EntityId.ToString("X8"))));
        Assert.That(Vector3.Distance(pull.World.Party.Player!.Position, new(4, 0, 2)), Is.LessThan(.1f));
        foreach (var member in members.OfType<SimPartyNpc>())
            Assert.That(member.Position.X, Is.EqualTo(bots.Contains(member) ? -3 : 4).Within(.1f));
    }

    [TestCase(false)] [TestCase(true)]
    public void ResurrectionDropsOnlyTheMarkedDarkWater(bool joint)
    {
        using var pull = new Pull();
        IScenario block = joint ? new FruP4DarklitDragonsongScenario() : new FruP3ApocalypseScenario();
        block.Run(pull.World, null);
        pull.Step(joint ? 21.3f : 13f);
        var water = pull.World.Party.ActiveMembers().Where(m => m.HasStatus(StatusId.DarkWaterWaiting)).ToArray();
        Assert.That(water, Has.Length.EqualTo(joint ? 2 : 6));
        pull.Raise(water.OfType<SimPartyNpc>().First());
        pull.Step(joint ? 19.3f : 38.1f);
        Assert.That(pull.Snapshots.Count(s => s.Action.ActionId == ActionId.DarkWater), Is.EqualTo(water.Length - 1));
    }

    [Test]
    public void ResurrectionDropsTheOriginalCrystallizeSpellsAndReturn()
    {
        using var pull = new Pull();
        new FruP4CrystallizeTimeScenario().Run(pull.World, null);
        pull.Step(12.2f);
        var party = pull.World.Party.ActiveMembers().ToArray();
        var wind = party.OfType<SimPartyNpc>().First(m => m.HasStatus(StatusId.DarkAeroWaiting));
        var quietus = party.OfType<SimPartyNpc>().First(m => m.HasStatus(StatusId.QuietusWaiting));
        var raised = new[] { wind, quietus }.Distinct().ToArray();
        int winds = 2 - raised.Count(m => m.HasStatus(StatusId.DarkAeroWaiting));
        int pulses = 3 - raised.Count(m => m.HasStatus(StatusId.QuietusWaiting));
        foreach (var member in raised) pull.Raise(member);
        pull.Step(33f);
        Assert.That(pull.Snapshots.Count(s => s.Action.ActionId == ActionId.DarkAero), Is.EqualTo(winds));
        Assert.That(pull.Snapshots.Count(s => s.Action.ActionId == ActionId.Quietus), Is.EqualTo(pulses));
        Assert.That(party.Where(m => m.HasStatus(StatusId.Return)), Is.EquivalentTo(party.Except(raised)));
    }

    [TestCase(false)] [TestCase(true)]
    public void SpiritTakerPushesOnlyTheClippedNeighbourInPractice(bool joint)
    {
        using var pull = new Pull();
        var boss = pull.World.SpawnEnemy(new(joint ? BNpcBaseId.OracleP4 : BNpcBaseId.OracleP3, Level: 100))!;
        var party = pull.World.Party.ActiveMembers().OfType<SimPartyNpc>().ToArray();
        foreach (var member in party) member.SetPosition(new Vector3(-7, 0, 0));
        party[0].SetPosition(new Vector3(4, 0, 0));
        party[1].SetPosition(new Vector3(5, 0, 0));
        boss.Cast(FruActions.SpiritTaker, party[0]);
        pull.Step(1f);
        Assert.That(pull.Snapshots.Single(s => s.Action.ActionId == ActionId.SpiritTaker).Hits.OfType<SimPartyNpc>(),
            Is.EquivalentTo(party.Take(2)));
        Assert.That(party[0].IsForcedMoving, Is.False);
        Assert.That(party[1].IsForcedMoving, Is.True);
        Assert.That(party[1].Position.X, Is.GreaterThan(5));
        Assert.That(party.Skip(2).All(m => !m.IsForcedMoving), Is.True);
    }

    [Test]
    public void ApocalypseInPracticeUsesTheJumpLandingAsOriginForBothGroups()
    {
        var before = new Dictionary<SimPartyNpc, Vector3>();
        int moved = 0;
        var run = ScenarioRun.Execute(typeof(FruP3ApocalypseScenario), 0, 1079, new()
        {
            StopAt = 48.32f,
            Probe = p =>
            {
                if (p.Crossed(45.3f)) p.Game.GodMode = true;
                if (p.Crossed(46.78f))
                    foreach (var m in p.World.Party.ActiveMembers().OfType<SimPartyNpc>()) before.Add(m, m.Position);
                if (!p.Crossed(48.25f)) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(n => n.BNpcBaseId == BNpcBaseId.OracleP3);
                foreach (var (member, at) in before)
                {
                    var expected = at + 21 * Vector3.Normalize(at - boss.Position);
                    Assert.That(Vector3.Distance(member.Position, expected), Is.LessThan(.3f));
                    moved++;
                }
            }
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(moved, Is.EqualTo(7));
    }

    [Test]
    public void ACollapsedDarklitChainTriggersTheActualFailureAction()
    {
        var run = ScenarioRun.Execute(typeof(FruP4DarklitDragonsongScenario), 0, 1079, new()
        {
            StopAt = 31f, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (!p.Crossed(29.5f)) return;
                var link = p.World.Children.OfType<SimTether>().First(t => t.IsActive && t.TetherId == TetherId.CurseOfEverlastingLight);
                link.A!.SetPosition(link.B!.Position);
            }
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.RefulgentFate), Is.True, run.ToString);
    }

    [Test]
    public void ParadisePunishesAFirstTowerMissingOneMelee([Range(0, 2)] int rotation)
    {
        var state = new FruP5ParadiseRegainedState(new Rng(1079), new() { Rotation = rotation });
        var run = ScenarioRun.Execute(typeof(FruP5ParadiseRegainedScenario), 0, 1079, new()
        {
            // 15.7s soak + 2.1s tower lock + the punishment's 1s impact delay.
            PlayerRole = PartyRole.MeleeDpsA, StopAt = 19.1f, WriteArtifactsOnFailure = false,
            Overrides = o => ((FruP5ParadiseRegainedStateOverrides)o).Rotation = rotation,
            Probe = p =>
            {
                if (p.Crossed(8.7f))
                {
                    var cue = p.World.Teaching.ReadCues().items.Single(c => c.title == "乐园再生 · 双翼与踩塔");
                    Assert.That(cue.instruction, Does.Contain(rotation switch { 1 => "西北", 2 => "东北", _ => "正南" }).And.Contain("12 点"));
                }
                if (!p.Crossed(15.55f)) return;
                var player = p.Member(PartyRole.MeleeDpsA)!;
                player.StopMoving();
                player.SetPosition(state.Rotate(new Vector3(-4, 0, 6.8f)));
            }
        });
        Assert.That(run.Failure, Is.Null);
        Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.ParadiseTowerFailure), Is.True, run.ToString);
    }
}
