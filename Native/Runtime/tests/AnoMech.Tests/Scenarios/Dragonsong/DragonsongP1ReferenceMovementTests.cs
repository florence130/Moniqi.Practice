using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP1ReferenceMovementTests
{
    [TestCase(true, 43.1f, true)]
    [TestCase(true, 65.4f, true)]
    [TestCase(false, 43.1f, false)]
    [TestCase(false, 65.4f, false)]
    [TestCase(true, 70f, false)]
    public void AssignedP1PositionsHoldOnlyActionsThatMoveTheUser(bool movesUser, float clock, bool held)
        => Assert.That(ClientCombatRuntime.HoldsP1Displacement(movesUser, clock), Is.EqualTo(held));

    [TestCase(PartyRole.RegenHealer)] [TestCase(PartyRole.ShieldHealer)]
    [TestCase(PartyRole.MeleeDpsA)] [TestCase(PartyRole.MeleeDpsB)]
    [TestCase(PartyRole.PhysRangedDps)] [TestCase(PartyRole.CasterDps)]
    public void P1OpeningTanksPullBothKnightsForMeleeAndKeepTheBashOffTheStack(PartyRole firstHolder)
    {
        using var f = new Fixture(firstHolder: firstHolder);
        f.AdvanceTo(10);
        var knights = f.Game.World.Children.OfType<SimEnemy>()
            .Where(e => e.BNpcBaseId is BNpcBaseId.SerAdelphel or BNpcBaseId.SerGrinnaux).ToArray();
        Assert.That(knights, Has.Length.EqualTo(2));
        Assert.That(Vector3.Distance(knights[0].Position, knights[1].Position), Is.LessThan(4));
        var encounter = (DragonsongP1KnightsScenario)f.Run.Current;
        Assert.That(encounter.Holder(knights.Single(e => e.BNpcBaseId == BNpcBaseId.SerGrinnaux)), Is.SameAs(f.Member(PartyRole.MainTank)));
        Assert.That(encounter.Holder(knights.Single(e => e.BNpcBaseId == BNpcBaseId.SerAdelphel)), Is.SameAs(f.Member(PartyRole.OffTank)));
        f.AdvanceTo(22.9f);
        var line = f.Game.World.Children.OfType<SimTether>().Single(t => t.IsActive && t.TetherId == TetherId.HolyShieldBash);
        Assert.That(line.B, Is.SameAs(f.Member(PartyRole.MainTank)));
        Assert.That(f.Member(PartyRole.MainTank).Position.Z, Is.LessThan(0));
        Assert.That(f.Member(PartyRole.OffTank).Position.Z, Is.GreaterThan(0));
        f.AdvanceTo(30);
        var tank = f.Member(PartyRole.MainTank);
        var bash = f.Recorder.Resolved.Single(e => e.Action.ActionId == ActionId.HolyShieldBash);
        Assert.That(bash.Hits, Is.EqualTo(new[] { tank }));
        var cones = f.Recorder.Resolved.Where(e => e.Action.ActionId == ActionId.HolyBladedanceAoe).ToArray();
        Assert.That(cones, Is.Not.Empty);
        Assert.That(cones.All(e => e.Hits.SequenceEqual(new[] { tank })), Is.True);
        Assert.That(f.Recorder.Resolved.Single(e => e.Action.ActionId == ActionId.Heavensblaze).Hits,
            Is.EquivalentTo(f.Game.World.Party.AllMembers().Where(member => member != tank)));
    }

    [Test]
    public void UnselectedKnightsKeepOriginalTankAssignment()
    {
        using var f = new Fixture(support: false);
        Assert.That(DragonsongFight.P1BashTank(f.Game.World), Is.EqualTo(PartyRole.MainTank));
        Assert.That(DragonsongFight.P1ExecutionTank(f.Game.World), Is.EqualTo(PartyRole.OffTank));
    }

    [TestCase(PartyRole.ShieldHealer, 186u, 59.53f, 60.85f)]
    [TestCase(PartyRole.RegenHealer, 124u, 59.53f, 60.85f)]
    [TestCase(PartyRole.RegenHealer, 124u, 60.77f, 62.25f)]
    public void SecondHolyHealerFinishesTheCastBeforeLeavingTheSafeSpot(PartyRole role, uint action, float release, float arrival)
    {
        using var f = new Fixture();
        f.Inputs("confirmed", role);
        f.AdvanceTo(57.6f);
        var member = f.Member(role);
        f.Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.HoldCastUntilResponse = true;
        var start = member.Position;
        member.Casting.NativeCast(action, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 1.92f, false);
        f.AdvanceTo(release);
        Assert.That(Vector3.Distance(start, member.Position), Is.LessThan(.1f));
        Assert.That(member.Casting.NativeActionEffect(action, 0, (ushort)action, 0, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0), Is.Not.Zero);
        f.AdvanceTo(arrival);
        Assert.That(Vector3.Distance(member.Position, f.Wait), Is.LessThan(.35f));
    }

    [TestCase(0, false)] [TestCase(0, true)] [TestCase(1, false)] [TestCase(1, true)]
    [TestCase(2, false)] [TestCase(2, true)] [TestCase(3, false)] [TestCase(3, true)]
    public void FirstChargeSideDoesNotLeakIntoTheRegroupOrTheKnockback(int cardinal, bool clockwise)
    {
        using var f = new Fixture(cardinal, clockwise);
        var world = f.Game.World;
        world.Teaching.Enabled = true;
        f.AdvanceTo(54.65f);
        Assert.That(f.Fight.P1HolyTwoGround(world), Is.Null);
        Assert.That(world.Party.AllMembers().All(member => member.Position.Length() < .1f), Is.True);
        var center = world.Teaching.Read()!;
        Assert.That(center.hasPoint && center.x == 0 && center.z == 0, Is.True);
        f.AdvanceTo(57.85f);
        Assert.That(f.Fight.P1HolyTwoGround(world), Is.EqualTo(f.Wait));
        foreach (var member in world.Party.AllMembers())
            Assert.That(Vector3.Distance(Vector3.Normalize(member.Position), Bearing(cardinal * 90 + 135, 1)), Is.LessThan(.05f));
        f.ActualFaith();
        foreach (var member in world.Party.AllMembers())
            Assert.That(member.Position.Length(), Is.InRange(16.9f, 18.1f));
        f.AdvanceTo(63.05f);
        var wait = world.Teaching.Read()!;
        Assert.That(new Vector3(wait.x, 0, wait.z), Is.EqualTo(f.Wait));
        f.AdvanceTo(66.1f);
        foreach (var member in world.Party.AllMembers())
            Assert.That(Vector3.Distance(member.Position, f.Party), Is.LessThan(.1f));
        f.AdvanceTo(70.6f);
        Assert.That(f.MinimumTearDistance, Is.GreaterThanOrEqualTo(9f));
        var hazards = f.Recorder.Resolved.Where(hit => hit.Action.ActionId is ActionId.ShiningBlade or ActionId.BrightFlare).ToArray();
        Assert.That(hazards, Has.Length.EqualTo(15));
        Assert.That(hazards.All(hit => hit.Hits.Count == 0), Is.True);
        Assert.That(f.Recorder.Resolved.Single(hit => hit.Action.ActionId == ActionId.Execution).Hits,
            Is.EqualTo(new[] { f.Member(PartyRole.OffTank) }));
    }

    [TestCase(0, false)] [TestCase(0, true)] [TestCase(1, false)] [TestCase(1, true)]
    [TestCase(2, false)] [TestCase(2, true)] [TestCase(3, false)] [TestCase(3, true)]
    public void SteeredExecutionTankClearsTheStackAfterTheLastCharge(int cardinal, bool clockwise)
    {
        using var f = new Fixture(cardinal, clockwise, playerRole: PartyRole.OffTank);
        f.Inputs("confirmed");
        f.AdvanceTo(66.7f);
        var tank = f.Member(PartyRole.OffTank);
        Assert.That(tank.MoveDestination, Is.EqualTo(f.Execution));
        f.AdvanceTo(70.6f);
        var hazards = f.Recorder.Resolved.Where(hit => hit.Action.ActionId is ActionId.ShiningBlade or ActionId.BrightFlare).ToArray();
        Assert.That(hazards, Has.Length.EqualTo(15));
        Assert.That(hazards.All(hit => hit.Hits.Count == 0), Is.True);
        Assert.That(f.Recorder.Resolved.Single(hit => hit.Action.ActionId == ActionId.Execution).Hits, Is.EqualTo(new[] {tank}));
    }

    [TestCase(61.5f, PartyRole.MeleeDpsB)] [TestCase(87.5f, PartyRole.MeleeDpsB)]
    [TestCase(61.5f, PartyRole.PhysRangedDps)] [TestCase(87.5f, PartyRole.MainTank)]
    [TestCase(61.5f, PartyRole.ShieldHealer)]
    public void KnockbackLandingCancelsOnlyTheOldCentralLean(float impact, PartyRole role)
    {
        using var f = new Fixture(playerRole: role);
        f.AdvanceTo(impact);
        var player = f.Member(role);
        var landing = new Vector3(-12.5f,0,-11.2f);
        player.SetPosition(landing);
        player.MovePreciselyTo(new(-1.41f,0,-1.41f), 6f);
        f.AdvanceTo(impact + .22f);
        Assert.That(player.MoveDestination, Is.Null);
        Assert.That(player.Position.Length(), Is.GreaterThan(14f));
    }

    [TestCase(true)] [TestCase(false)]
    public void LocalDimensionMoveTakesTheNearSideBeforeTheActualSnapshot(bool full)
    {
        using var f = new Fixture(playerRole: PartyRole.MeleeDpsB, full: full);
        f.AdvanceTo(98.5f);
        var player = f.Member(PartyRole.MeleeDpsB);
        var recorded = new Vector3(6.06f, 0, -8.68f);
        player.SetPosition(recorded);
        f.AdvanceTo(99.15f);
        Assert.That(player.MoveDestination, Is.Null, "Wait until Grinnaux shows the cast.");
        f.AdvanceTo(99.4f);
        var point = DragonsongP1KnightsMoguAi.LocalDimensionSpot(recorded, PartyRole.MeleeDpsB, full);
        Assert.That(Vector3.Distance(player.MoveDestination ?? player.Position, point), Is.LessThan(.3f));
        f.AdvanceTo(104.2f);
        var snapshot = f.Recorder.Resolved.Last(e => e.Action.ActionId == (full ? ActionId.FullDimension : ActionId.EmptyDimension));
        Assert.That(snapshot.Hits, Does.Not.Contain(player));
    }

    [Test]
    public void MeleeContactClosesOnlyTheMissingDistance()
    {
        var contact=DragonsongP1KnightsMoguAi.MeleeContact(new(5,0,0),Vector3.Zero,4);
        Assert.That(contact,Is.EqualTo(new Vector3(4,0,0)));
        Assert.That(DragonsongP1KnightsMoguAi.MeleeContact(new(3,0,0),Vector3.Zero,4),Is.EqualTo(new Vector3(3,0,0)));
    }

    [Test]
    public void MeleeDeadlineIncludesApproachReturnAndFrameMargin()
    {
        Assert.That(DragonsongP1KnightsMoguAi.CanKeepMeleeUntil(new(5,0,0),new(4,0,0),new(10,0,0),5),Is.True);
        Assert.That(DragonsongP1KnightsMoguAi.CanKeepMeleeUntil(new(5,0,0),new(4,0,0),new(10,0,0),1.9f),Is.False);
        Assert.That(DragonsongP1KnightsMoguAi.CanKeepMeleeUntil(Vector3.Zero,Vector3.Zero,Vector3.Zero,float.NaN),Is.False);
    }

    [Test]
    public void MeleeWaitsInContactThenReachesBothSlashSnapshots()
    {
        using var f=new Fixture();
        f.AdvanceTo(41f);
        var member=f.Member(PartyRole.MeleeDpsA);
        var target=DragonsongPartyCombat.Target(f.Game.World,member)!;
        Assert.That(Vector3.Distance(member.Position,target.Position),Is.LessThanOrEqualTo(3+member.HitboxRadius+target.HitboxRadius));
        f.AdvanceTo(44.3f);
        Assert.That(new Vector2(member.Position.X,member.Position.Z).Length(),Is.EqualTo(8).Within(.15f).Or.EqualTo(6).Within(.15f));
        f.AdvanceTo(48f);
        target=DragonsongPartyCombat.Target(f.Game.World,member)!;
        Assert.That(Vector3.Distance(member.Position,target.Position),Is.LessThanOrEqualTo(3+member.HitboxRadius+target.HitboxRadius));
        f.AdvanceTo(51.5f);
        Assert.That(new Vector2(member.Position.X,member.Position.Z).Length(),Is.EqualTo(8).Within(.15f).Or.EqualTo(6).Within(.15f));
    }

    [Test]
    public void MeleeKeepsContactBeforeFirstKnockbackPreparationThenArrivesBeforeResistance()
    {
        using var f=new Fixture();
        f.AdvanceTo(54.5f);
        var member=f.Member(PartyRole.MeleeDpsA);
        var target=DragonsongPartyCombat.Target(f.Game.World,member)!;
        Assert.That(Vector3.Distance(member.Position,target.Position),Is.LessThanOrEqualTo(3+member.HitboxRadius+target.HitboxRadius));
        f.AdvanceTo(57.2f);
        Assert.That(new Vector2(member.Position.X,member.Position.Z).Length(),Is.EqualTo(1).Within(.15f));
    }

    [TestCase(0,false)] [TestCase(3,true)]
    public void HeavensflameMeleeArrivesBeforeThePrecisionMarginAndSeparatesAtSnapshot(int cardinal,bool clockwise)
    {
        using var f=new Fixture(cardinal,clockwise);
        f.AdvanceTo(85f);
        foreach(var role in new[]{PartyRole.MeleeDpsA,PartyRole.MeleeDpsB})
        {
            var member=f.Member(role);
            Assert.That(new Vector2(member.Position.X,member.Position.Z).Length(),Is.EqualTo(1).Within(.15f));
            Assert.That(member.MoveDestination,Is.Null);
        }
        f.Game.GodMode=false;
        f.AdvanceTo(88.8f);
        var hits=f.Recorder.Resolved.Where(e=>e.Action.ActionId==25311).ToArray();
        Assert.That(hits,Has.Length.EqualTo(8));
        Assert.That(hits.All(e=>e.Hits.Count==1),Is.True,"Original hit roles: "+string.Join("; ",hits.Select(e=>string.Join(",",e.Hits.Select(h=>(h as ISimPartyMember)?.Role))))+"; positions: "+string.Join("; ",f.Game.World.Party.AllMembers().Select(m=>$"{(m as ISimPartyMember)?.Role}={m.Position}")));
    }

    [Test]
    public void HeavensflamePlayerArrivalToleranceKeepsOriginalKnockbackSeparated()
    {
        var intended = new Vector2(0, DragonsongP1KnightsMoguAi.PlayerKnockbackLean);
        var neighbor = new Vector2(MathF.Sqrt(.5f), MathF.Sqrt(.5f)) * 17f;
        for (var angle = 0; angle < 360; angle++)
        {
            var radians = angle * MathF.PI / 180;
            var position = intended + new Vector2(MathF.Sin(radians), MathF.Cos(radians)) *
                DragonsongP1KnightsMoguAi.PlayerKnockbackTolerance;
            var landing = position + Vector2.Normalize(position) * 16f;
            Assert.That(landing.Length(), Is.LessThan(19.5f), "Keep the original16y push inside the arena");
            Assert.That(Vector2.Distance(landing, neighbor), Is.GreaterThan(10.5f),
                "Keep beyond the original10y Heavensflame radius with an additional half-yard margin");
        }
    }

    [Test]
    public void HeavensflameLocalMeleeFinishesItsMoveBeforeTheOriginalKnockback()
    {
        using var f = new Fixture(playerRole: PartyRole.MeleeDpsB);
        f.AdvanceTo(85f);
        var member = f.Member(PartyRole.MeleeDpsB);
        Assert.That(member, Is.TypeOf<SimPlayer>());
        Assert.That(new Vector2(member.Position.X, member.Position.Z).Length(),
            Is.EqualTo(2).Within(.3f));
        Assert.That(member.MoveDestination, Is.Null, "No old walk order may resume after knockback");
        f.Game.GodMode = false;
        f.AdvanceTo(88.8f);
        var hits = f.Recorder.Resolved.Where(e => e.Action.ActionId == 25311).ToArray();
        Assert.That(hits, Has.Length.EqualTo(8));
        Assert.That(hits.All(e => e.Hits.Count == 1), Is.True);
    }

    [TestCase(true)] [TestCase(false)]
    public void LateMeleeSmallRangeCorrectionRequiresSelectedOwnership(bool selected)
    {
        using var f=new Fixture(support:selected);
        f.AdvanceTo(105);
        var member=f.Member(PartyRole.MeleeDpsA);
        var target=DragonsongPartyCombat.Target(f.Game.World,member)!;
        var reach=3+member.HitboxRadius+target.HitboxRadius;
        member.StopMoving();member.SetPosition(target.Position+new Vector3(0,0,reach+.5f));
        f.AdvanceTo(105.6f);
        var distance=Vector3.Distance(member.Position,target.Position);
        if(selected)Assert.That(distance,Is.LessThanOrEqualTo(reach));
        else Assert.That(distance,Is.GreaterThan(reach));
    }

    private sealed class Recorder(IWorldEventListener? inner) : IWorldEventListener
    {
        internal readonly List<ActionResolved> Resolved = [];
        public void OnActionResolved(ActionResolved e) { Resolved.Add(e); inner?.OnActionResolved(e); }
        public void OnActionReleased(ActionReleased e) => inner?.OnActionReleased(e);
        public void OnDamageApplied(DamageApplied e) => inner?.OnDamageApplied(e);
        public void OnStatusAdded(StatusAdded e) => inner?.OnStatusAdded(e);
        public void OnStatusLost(StatusLost e) => inner?.OnStatusLost(e);
        public void OnTetherEnded(TetherEnded e) => inner?.OnTetherEnded(e);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run = new();
        internal readonly Recorder Recorder;
        internal readonly Dictionary<PartyRole, (CombatJobModelBridge Bridge, CombatActorToken Token, string Resource)> Models = [];
        private readonly bool previousControl = DebugBotControl.Enabled;
        private EmbeddedJobEngine? engine;
        private OwnedWorldCombatTransport? transport;
        internal DragonsongFight Fight => DragonsongFight.Of(Game.World)!;
        internal float MinimumTearDistance = float.MaxValue;
        internal readonly int Cardinal;
        internal readonly bool Clockwise;
        internal Vector3 Wait => Bearing(Cardinal * 90 + 180, 5);
        internal Vector3 Party => Bearing(Cardinal * 90 + 180, 12.4f) + Bearing(Cardinal * 90 + (Clockwise ? 90 : -90), 8.7f);
        internal Vector3 Execution => Bearing(Cardinal * 90 + 180, 5.5f) + Bearing(Cardinal * 90 + (Clockwise ? 90 : -90), 11f);
        internal Fixture(int cardinal = 1, bool clockwise = true, bool numerical = true, bool actions = true, bool support = true,
            PartyRole playerRole = PartyRole.CasterDps, bool? full = null, PartyRole? firstHolder = null)
        {
            Cardinal = cardinal; Clockwise = clockwise;
            Fake.BattleCharas.Player.ClassJob = playerRole switch
            {
                PartyRole.MainTank => 21, PartyRole.OffTank => 19, PartyRole.RegenHealer => 24,
                PartyRole.ShieldHealer => 28, PartyRole.PhysRangedDps => 23,
                PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => 22, _ => 25,
            };
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numerical });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            var settings = (DragonsongP1KnightsStateOverrides)Run.Current.SettingsOverrides!;
            settings.FullDimension = full;
            settings.ShieldBashFirstHolder = firstHolder;
            settings.AdelphelCardinal = cardinal; settings.FirstChargeClockwise = clockwise;
            DebugBotControl.Enabled = true;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider { RoleOverride = playerRole }, 0, 0, 2026));
            Fake.Frame(.01f, Game.Tick);
            if (DragonsongFight.Of(Game.World) is { } fight) { fight.SourceOwnsActions = actions; fight.SourceOwnsP1Support = support; }
            Recorder = new(Game.World.SimEvents.Listener);
            Game.World.SimEvents.Listener = Recorder;
        }
        internal SimCharacter Member(PartyRole role) => Game.World.Party.Get(role)!;
        internal void Inputs(string mode = "confirmed", params PartyRole[] roles)
        {
            AdvanceTo(56.7f);
            engine = new();
            transport = new(Game.World, Guid.NewGuid(), () => 1, () => true, () => true);
            var data = CombatJobNativeData.LoadEmbedded();
            foreach (var role in roles.Length == 0 ? Enum.GetValues<PartyRole>() : roles)
            {
                var member = Member(role);
                var jobId = member.Proxy!.ClassJob;
                var job = CombatJobCatalog.Find(jobId)!.Key;
                NpcCombatPresets.TryGet(jobId, out var preset);
                Assert.That(transport.TryBind(member, out var token), Is.True);
                var rule = CombatRoleResistance.For(job, 90)!;
                var bridge = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, role.ToString(), job,
                    token!, preset!.Profile, preset.Action.Formula, nativeData: data, localPlayer: member is SimPlayer, roleResistanceProfile: CombatRoleResistance.Profile90);
                Models.Add(role, (bridge, token!, rule.Resource));
                if (mode == "marker") member.AddStatus(rule.StatusId, 6, sourceObject: member.GameObjectId);
                else
                {
                    Assert.That(bridge.Press(rule.Resource, role.ToString(), [token!], true, true, nativeSequence: member is SimPlayer ? (ushort)77 : (ushort)0), Is.True);
                    if (mode == "confirmed") Assert.That(bridge.CompleteInput(role.ToString()), Is.True);
                    if (mode == "cancelled") Assert.That(bridge.CancelInput(role.ToString()), Is.True);
                }
            }
        }
        internal void AdvanceTo(float at, float step = .05f)
        {
            var budget = 20000;
            while (Game.World.Events.Elapsed < at && budget-- > 0)
            {
                var dt = Math.Min(step, at - Game.World.Events.Elapsed);
                var before = Game.World.Party.AllMembers().ToDictionary(m => m, m => m.Position);
                Fake.Frame(dt, Game.Tick);
                foreach (var (role, model) in Models)
                {
                    var native = Fake.BattleCharas.ActorAt(Member(role).Proxy!.Slot)!;
                    foreach (var key in native.Statuses.Keys.Where(k => k.StatusId is 1209 or 160).ToArray())
                        native.Statuses[key] = native.Statuses[key] with { RemainingTime = Math.Max(0, native.Statuses[key].RemainingTime - dt) };
                    model.Bridge.Advance(dt);
                    Assert.That(model.Bridge.Faulted, Is.False, model.Bridge.Failure);
                }
                Fake.Frame(0, Game.World.Tick);
                if (Game.World.Events.Elapsed is >= 57.2f and < 70.8f)
                    foreach (var tear in Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.AetherialTear))
                        foreach (var (member, from) in before)
                            MinimumTearDistance = Math.Min(MinimumTearDistance, SegmentDistance(tear.Position, from, member.Position));
            }
            Assert.That(Game.World.Events.Elapsed, Is.GreaterThanOrEqualTo(at));
        }
        internal void ActualFaith()
        {
            AdvanceTo(59.4f);
            Game.GodMode = false;
            AdvanceTo(61.4f);
            Game.GodMode = true;
        }
        public void Dispose()
        {
            foreach (var model in Models.Values) model.Bridge.Dispose();
            engine?.Dispose(); Game.Dispose(); DebugBotControl.Enabled = previousControl;
        }
    }

    [Test]
    public void TearKnockbackArrivalKeepsTheObservedNorthwestLandingClear()
    {
        var aim = Vector2.Normalize(new Vector2(-1, -1)) * DragonsongP1KnightsMoguAi.PlayerKnockbackLean;
        Vector2[] tears = [new(-22f, -7.488f), new(-8.007f, -22f)];
        for (var degree = 0; degree < 360; degree++)
        {
            var radians = degree * MathF.PI / 180f;
            var start = aim + new Vector2(MathF.Sin(radians), MathF.Cos(radians)) * DragonsongP1KnightsMoguAi.TearKnockbackTolerance;
            var land = start + Vector2.Normalize(start) * 16f;
            Assert.That(tears.Min(tear => Vector2.Distance(tear, land)), Is.GreaterThan(9f));
        }
    }

    [TestCase(0, false)] [TestCase(1, true)] [TestCase(2, true)] [TestCase(3, false)]
    public void LocalMeleeHasAnActualSafeLandingIfFaithDisplacesItAfterResistance(int cardinal, bool clockwise)
    {
        using var f = new Fixture(cardinal, clockwise, playerRole: PartyRole.MeleeDpsB);
        f.Inputs();
        f.ActualFaith();
        var player = f.Member(PartyRole.MeleeDpsB);
        Assert.That(player.Position.Length(), Is.EqualTo(DragonsongP1KnightsMoguAi.PlayerKnockbackLean).Within(.31f));
        var landing = player.Position + 16f * Vector3.Normalize(player.Position);
        var tears = f.Game.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.AetherialTear).ToArray();
        Assert.That(tears.Length, Is.EqualTo(8));
        Assert.That(tears.Min(t => Vector3.Distance(t.Position, landing)), Is.GreaterThanOrEqualTo(9f));
        f.AdvanceTo(66.1f);
        Assert.That(Vector3.Distance(player.Position, f.Party), Is.LessThan(.31f));
    }

    [TestCase(0, false)][TestCase(0, true)][TestCase(1, false)][TestCase(1, true)]
    [TestCase(2, false)][TestCase(2, true)][TestCase(3, false)][TestCase(3, true)]
    public void AssistedMeleeLeavesAfterFaithAndClearsAllChargesAtFiveFrames(int cardinal, bool clockwise)
    {
        using var f = new Fixture(cardinal, clockwise, playerRole: PartyRole.MeleeDpsA);
        f.Inputs();
        f.ActualFaith();
        f.AdvanceTo(61.8f, .2f);
        Assert.That(f.Game.Player!.MoveDestination, Is.Not.Null);
        f.AdvanceTo(70.6f, .2f);
        var hits = f.Recorder.Resolved.Where(e => e.Action.ActionId is ActionId.ShiningBlade or ActionId.BrightFlare).ToArray();
        Assert.That(hits, Has.Length.EqualTo(15));
        Assert.That(hits.All(e => !e.Hits.Contains(f.Game.Player!)), Is.True);
    }

    private static float SegmentDistance(Vector3 center, Vector3 from, Vector3 to)
    {
        var c = new Vector2(center.X, center.Z); var a = new Vector2(from.X, from.Z); var b = new Vector2(to.X, to.Z);
        var delta = b - a;
        var t = delta.LengthSquared() == 0 ? 0 : Math.Clamp(Vector2.Dot(c - a, delta) / delta.LengthSquared(), 0, 1);
        return Vector2.Distance(c, a + t * delta);
    }

    [TestCase(0, false)][TestCase(0, true)][TestCase(1, false)][TestCase(1, true)]
    [TestCase(2, false)][TestCase(2, true)][TestCase(3, false)][TestCase(3, true)]
    public void OriginalConfirmedResistanceWalksEveryReferenceOrientationOutsideActualTearsChargesAndFlares(int cardinal, bool clockwise)
    {
        using var f = new Fixture(cardinal, clockwise);
        f.Inputs();
        f.AdvanceTo(58.35f);
        Assert.That(f.Game.World.Party.AllMembers().All(m => m.HasConfirmedKnockbackImmunity), Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is 7548 or 7559), Is.EqualTo(8));
        var resistanceEffects = f.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId is 7548 or 7559).ToArray();
        Assert.That(resistanceEffects.Single(e => e.Source == f.Game.Player!.EntityId).Effect.SourceSequence, Is.EqualTo(77));
        Assert.That(resistanceEffects.Where(e => e.Source != f.Game.Player!.EntityId).All(e => e.Effect.SourceSequence == 0), Is.True);
        f.ActualFaith();
        foreach (var member in f.Game.World.Party.AllMembers())
        {
            Assert.That(Vector3.Distance(member.Position, f.Wait), Is.LessThan(.06f));
            Assert.That(member.MoveDestination, Is.Null);
        }
        Assert.That(f.Recorder.Resolved.Single(e => e.Action.ActionId == ActionId.FaithUnmoving).Hits, Has.Count.EqualTo(8));
        f.AdvanceTo(66.1f);
        foreach (var member in f.Game.World.Party.AllMembers()) Assert.That(Vector3.Distance(member.Position, f.Party), Is.LessThan(.06f));
        Assert.That(f.Game.World.Party.AllMembers().All(m => !m.HasConfirmedKnockbackImmunity), Is.True, "The accepted route outlives the original six-second resistance, without extending it.");
        f.AdvanceTo(68.8f);
        Assert.That(Vector3.Distance(f.Member(PartyRole.OffTank).Position, f.Execution), Is.LessThan(.06f));
        Assert.That(f.Member(PartyRole.OffTank).MoveDestination, Is.Null);
        Assert.That(Vector3.Distance(f.Member(PartyRole.OffTank).Position, f.Member(PartyRole.RegenHealer).Position), Is.GreaterThan(6f));
        Assert.That(Vector3.Distance(f.Member(PartyRole.OffTank).Position, f.Member(PartyRole.ShieldHealer).Position), Is.LessThan(15));
        f.AdvanceTo(69.8f);
        Assert.That(Vector3.Distance(f.Member(PartyRole.MeleeDpsA).Position, f.Party), Is.GreaterThan(.25f),
            "The melee leaves the flare dodge after Execution snapshots.");
        f.AdvanceTo(70.6f);
        Assert.That(f.MinimumTearDistance, Is.GreaterThanOrEqualTo(9f));
        var charges = f.Recorder.Resolved.Where(e => e.Action.ActionId == ActionId.ShiningBlade).ToArray();
        var flares = f.Recorder.Resolved.Where(e => e.Action.ActionId == ActionId.BrightFlare).ToArray();
        Assert.That(charges, Has.Length.EqualTo(4)); Assert.That(flares, Has.Length.EqualTo(11));
        Assert.That(charges.Concat(flares).All(e => e.Hits.Count == 0), Is.True, "Resolve through the original Action-sheet geometry, not a copied radius oracle.");
        Assert.That(f.Recorder.Resolved.Single(e => e.Action.ActionId == ActionId.Execution).Hits, Is.EqualTo(new[] { f.Member(PartyRole.OffTank) }));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is 7548 or 7559), Is.EqualTo(8), "Movement must not issue or replay resistance inputs.");
    }

    [TestCase(0,false)][TestCase(1,true)][TestCase(2,false)][TestCase(3,true)]
    public void LateConfirmedResistanceJoinsTheSafeRouteBeforeTheActualPush(int cardinal,bool clockwise)
    {
        using var f=new Fixture(cardinal,clockwise);
        f.AdvanceTo(58.1f);f.Inputs();
        f.AdvanceTo(58.45f);
        Assert.That(f.Member(PartyRole.MeleeDpsA).HasConfirmedKnockbackImmunity,Is.False,"Original application delay must not be bypassed.");
        f.ActualFaith();
        foreach(var member in f.Game.World.Party.AllMembers())Assert.That(Vector3.Distance(member.Position,f.Wait),Is.LessThan(.06f));
        f.AdvanceTo(66.1f);
        foreach(var member in f.Game.World.Party.AllMembers())Assert.That(Vector3.Distance(member.Position,f.Party),Is.LessThan(.06f));
        f.AdvanceTo(70.6f);
        Assert.That(f.Recorder.Resolved.Where(e=>e.Action.ActionId is ActionId.ShiningBlade or ActionId.BrightFlare).All(e=>e.Hits.Count==0),Is.True);
        Assert.That(f.MinimumTearDistance,Is.GreaterThanOrEqualTo(9f));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId is 7548 or 7559),Is.EqualTo(8));
    }

    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    public void UnselectedPathsKeepTheirOriginalPreparationEvenWithARealResistanceGrant(bool numerical, bool actions, bool support)
    {
        using var f = new Fixture(numerical: numerical, actions: actions, support: support);
        f.AdvanceTo(54.5f);
        Assert.That(f.Member(PartyRole.MeleeDpsA).Position.Length(), Is.LessThan(.1f));
        f.Inputs("confirmed", PartyRole.MeleeDpsA);
        f.AdvanceTo(58.35f);
        var before = f.Member(PartyRole.MeleeDpsA).Position;
        Assert.That(f.Member(PartyRole.MeleeDpsA).HasConfirmedKnockbackImmunity, Is.True);
        f.AdvanceTo(66.1f);
        Assert.That(f.Member(PartyRole.MeleeDpsA).Position, Is.EqualTo(before));
    }

    [TestCase("marker")][TestCase("pending")][TestCase("cancelled")]
    public void UnconfirmedInputsRequireTheActualPushBeforeReturningForTheCharge(string mode)
    {
        using var f = new Fixture();
        f.Inputs(mode, PartyRole.MeleeDpsA);
        f.AdvanceTo(58.35f);
        Assert.That(f.Member(PartyRole.MeleeDpsA).HasConfirmedKnockbackImmunity, Is.False);
        f.ActualFaith();
        var landing = f.Member(PartyRole.MeleeDpsA).Position;
        Assert.That(new Vector2(landing.X, landing.Z).Length(), Is.EqualTo(17f).Within(.1f));
        f.AdvanceTo(63.05f);
        Assert.That(Vector3.Distance(f.Member(PartyRole.MeleeDpsA).Position, f.Wait), Is.LessThan(5f));
        f.AdvanceTo(66.1f);
        Assert.That(Vector3.Distance(f.Member(PartyRole.MeleeDpsA).Position, f.Party), Is.LessThan(.1f));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 7548), Is.False);
    }

    [Test]
    public void HavingTheGrantWithoutReachingTheWaitingSpotCannotSelectTheLaterRoute()
    {
        using var f = new Fixture();
        f.Inputs("confirmed", PartyRole.MeleeDpsA);
        f.AdvanceTo(58.35f);
        var member = (SimPartyNpc)f.Member(PartyRole.MeleeDpsA);
        var before = member.Position;
        member.AiEnabled = false;
        f.ActualFaith();
        Assert.That(member.HasConfirmedKnockbackImmunity, Is.True);
        Assert.That(member.Position, Is.EqualTo(before));
        member.AiEnabled = true;
        f.AdvanceTo(66.1f);
        Assert.That(member.Position, Is.EqualTo(before));
        Assert.That(member.MoveDestination, Is.Null);
    }

    [TestCase(PartyRole.MeleeDpsA, (ushort)1209)]
    [TestCase(PartyRole.ShieldHealer, (ushort)160)]
    public void ConfirmedResistanceKeepsItsOriginalStatusAndExpiryAcrossUnevenModelFrames(PartyRole role, ushort statusId)
    {
        using var f = new Fixture();
        f.Inputs("confirmed", role);
        f.AdvanceTo(58.1f);
        var member = f.Member(role);
        var status = member.FindStatus(statusId, member.GameObjectId)!;
        var revision = status.Revision;
        var remaining = status.RemainingTime;
        Assert.That(member.HasConfirmedKnockbackImmunity, Is.True);

        f.Fake.Frame(.45f, f.Game.Tick);
        f.Models[role].Bridge.Advance(.01);
        Assert.That(status.Revision, Is.EqualTo(revision));
        Assert.That(status.RemainingTime, Is.EqualTo(remaining - .45f).Within(.02f));
        Assert.That(member.HasConfirmedKnockbackImmunity, Is.True);
        f.ActualFaith();
        Assert.That(Vector3.Distance(member.Position, f.Wait), Is.LessThan(.06f));
        f.AdvanceTo(58.1f + remaining + .05f);
        Assert.That(member.HasConfirmedKnockbackImmunity, Is.False);
    }

    [Test]
    public void NativeGrantLossBeforeFaithKeepsTheRealPushAndCannotAuthorizeTheLaterRoute()
    {
        using var f = new Fixture();
        f.Inputs("confirmed", PartyRole.MeleeDpsA);
        f.AdvanceTo(59.4f);
        var member = f.Member(PartyRole.MeleeDpsA);
        Assert.That(Vector3.Distance(member.Position, f.Wait), Is.LessThan(.06f));
        f.Models[PartyRole.MeleeDpsA].Bridge.Dispose();
        f.Models.Remove(PartyRole.MeleeDpsA);
        Assert.That(member.HasConfirmedKnockbackImmunity, Is.False);
        f.Game.GodMode = false;
        f.AdvanceTo(61.4f);
        Assert.That(member.Dead || Vector3.Distance(member.Position, f.Wait) > 5f, Is.True, "A lost native grant cannot retain immunity or be replaced with a new one.");
        f.Game.GodMode = true;
        var after = member.Position;
        f.AdvanceTo(63.85f);
        Assert.That(member.MoveDestination, Is.Null);
        Assert.That(member.Position, Is.EqualTo(after));
    }

    [TestCase("selection")][TestCase("phase")][TestCase("context")]
    public void RetiringTheSelectionAfterTheActualFaithCannotIssueALaterMovement(string reason)
    {
        using var f = new Fixture();
        f.Inputs("confirmed", PartyRole.MeleeDpsA);
        f.ActualFaith();
        var before = f.Member(PartyRole.MeleeDpsA).Position;
        if (reason == "selection") f.Fight.SourceOwnsP1Support = false;
        if (reason == "phase") f.Fight.EnterPhase("P2", [], []);
        if (reason == "context") f.Game.World.SetDamageContext("replacement");
        f.AdvanceTo(66.1f);
        Assert.That(f.Member(PartyRole.MeleeDpsA).Position, Is.EqualTo(before));
        Assert.That(f.Member(PartyRole.MeleeDpsA).MoveDestination, Is.Null);
    }

    [Test]
    public void ResurrectionCannotReuseThePreviousLifeSuccessfulResistanceRoute()
    {
        using var f = new Fixture();
        f.Inputs("confirmed", PartyRole.MeleeDpsA);
        f.ActualFaith();
        var member = (SimPartyNpc)f.Member(PartyRole.MeleeDpsA);
        var before = member.Position;
        f.Models[PartyRole.MeleeDpsA].Bridge.Dispose();
        f.Models.Remove(PartyRole.MeleeDpsA);
        f.Game.GodMode = false;
        member.OnKilled(false);
        Assert.That(member.Dead, Is.True);
        member.AcceptOwnedResurrection(member.LifeRevision, member.MaxHealth, 0);
        f.Game.GodMode = true;
        Assert.That(member.Dead, Is.False);
        f.AdvanceTo(66.1f);
        Assert.That(member.Position, Is.EqualTo(before));
        Assert.That(member.MoveDestination, Is.Null);
    }
}
