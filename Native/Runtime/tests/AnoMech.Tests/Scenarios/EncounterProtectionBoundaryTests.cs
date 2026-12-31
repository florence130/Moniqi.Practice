using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Umad;
using AnoMech.Scenarios.Umad.P1Full;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class EncounterProtectionBoundaryTests
{
    private sealed class Probe(IPhase phase) : IScenario
    {
        public string Name => "Encounter protection";
        public IPhase Phase => phase;
        public bool CanComplete => false;
        public bool FreezeOnPartyDeath => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) { }
    }

    private sealed class Pull : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal SimPlayer Tank => Game.World.Party.Player!;
        internal Pull(IPhase phase, bool protect = false)
        {
            Fake.BattleCharas.Player.ClassJob = 32;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { EnableTankMitigation = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.GodMode = protect;
            Game.ZoneIn(phase.Zone, SessionMode.Local);
            Game.StartScenario(new(new Probe(phase), new LocalPartyProvider { RoleOverride = PartyRole.MainTank }, null, 0, 1));
            Step(.2f);
            foreach (var member in Game.World.Party.AllMembers()) member.SetPosition(new Vector3(-15, 0, 0));
            Tank.SetPosition(new Vector3(2, 0, 0));
            Fake.UserActions.Enabled = true;
        }
        internal SimEnemy Spawn(uint id)
        {
            var boss = Game.World.SpawnEnemy(new(id, Targetable: true))!;
            boss.SetPosition(Vector3.Zero);
            Step(.1f);
            return boss;
        }
        internal void Step(float duration)
        {
            for (var i = 0; i < duration * 60; i++) Fake.Frame(1f / 60f, Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ShieldBashChecksTheLeapFromAnotherKnight(bool leap)
    {
        using var f = new Pull(DragonsongZone.Thordan);
        var knight = f.Spawn(DragonsongConstants.BNpcBaseId.SerAdelphel);
        var jumper = f.Spawn(DragonsongConstants.BNpcBaseId.SerIgnasse);
        if (leap)
        {
            Assert.That(jumper.TryResolveAndReleaseNow(DragonsongActions.SkywardLeap, f.Tank), Is.True);
            f.Step(DragonsongP2StrengthOfTheWardState.BashAt - DragonsongP2StrengthOfTheWardState.LeapAt);
            Assert.That(f.Tank.HasStatus(DragonsongConstants.StatusId.MagicVulnerabilityUp), Is.True);
            Assert.That(f.Tank.HasStatus(DragonsongConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
        }
        Assert.That(f.Tank.IsAlive(), Is.True);
        Assert.That(knight.TryResolveAndReleaseNow(DragonsongActions.HolyShieldBash, f.Tank), Is.True);
        f.Step(2);
        Assert.That(f.Tank.Dead, Is.EqualTo(leap));
    }

    [TestCase(0)]
    [TestCase(810)]
    [TestCase(811)]
    [TestCase(3255)]
    public void SomberDanceChecksTheDarkKnightsLivingDeadStages(int status)
    {
        using var f = new Pull(FruZone.P4);
        var boss = f.Spawn((uint)EdenActor.Oracle);
        // Let the far hit apply its own status in mechanics-only mode so its HP cost
        // cannot kill the target before we exercise the near hit.
        Assert.That(boss.TryResolveAndReleaseNow(FruActions.SomberDanceFar, f.Tank), Is.True);
        f.Step(2);
        Assert.That(f.Tank.IsAlive(), Is.True);
        Assert.That(f.Tank.HasStatus(FruConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
        f.Game.World.Numbers = new FruEncounterNumbers(f.Game.World);
        if (status != 0) f.Tank.AddStatus((ushort)status, 10, sourceObject: f.Tank.GameObjectId);
        Assert.That(boss.TryResolveAndReleaseNow(FruActions.SomberDanceNear, f.Tank), Is.True);
        f.Step(2);
        Assert.That(f.Tank.IsAlive(), Is.EqualTo(status != 0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WaveBulletCarriesTheLocalPlayerAwayFromTheStatueInEitherPracticeMode(bool protect)
    {
        using var f = new Pull(UmadZone.P1, protect);
        f.Tank.SetPosition(Vector3.Zero);
        f.Step(.1f);
        UmadP1FullScenario.ScheduleWaveBulletKnockback(f.Game.World, f.Tank);
        f.Step(.4f);
        Assert.That(f.Tank.Position.Length(), Is.LessThan(.1f));
        f.Step(1.6f);
        Assert.That(f.Tank.Position.Z, Is.EqualTo(10f).Within(.1f));
        Assert.That(f.Tank.Position.X, Is.EqualTo(0f).Within(.1f));
    }

    [Test]
    public void ConfusedSwingWaitsForOtherLocksWithoutHoldingTheChase()
    {
        using var f = new Pull(UmadZone.P1);
        var party = f.Game.World.Party;
        var attacker = party.Get(PartyRole.OffTank)!;
        attacker.SetPosition(f.Tank.Position + new Vector3(0, 0, .7f));
        attacker.AddStatus(UmadConstants.StatusId.Confused, 6);
        var handler = new EnemyActionHandler(attacker, attacker.Casting, f.Game.World);
        Assert.That(handler.TryConfusedSwing(f.Tank), Is.False);
        attacker.ActorControl.SetConfused(true);
        Assert.That(attacker.ActionsLocked, Is.True);
        Assert.That(handler.TryResolveAndReleaseNow(CommonActions.ConfusedAttack, f.Tank, 0), Is.False);

        var sleep = attacker.AddStatus(UmadConstants.StatusId.Sleep, 6)!;
        f.Step(.1f);
        Assert.That(attacker.ConfusedChaseHeld, Is.False);
        sleep.Despawn();
        attacker.RemoteResurrectionProtectionUntil = f.Game.Events.CombatElapsed + 1;
        f.Step(.1f);
        Assert.That(attacker.ConfusedChaseHeld, Is.False);
        attacker.RemoteResurrectionProtectionUntil = 0;
        f.Step(.1f);
        Assert.That(attacker.ConfusedChaseHeld, Is.True);
        Assert.That(attacker.ActionsLocked, Is.True);
        Assert.That(f.Tank.Dead, Is.False);
        f.Step(.7f);
        Assert.That(f.Tank.Dead, Is.True);
    }

    [Test]
    public void LocalPlayerStillMovesForKefkasMechanics([Values(1, 2, 3)] int phase, [Values] bool protect)
    {
        using var f = new Pull(phase == 1 ? UmadZone.P1 : phase == 2 ? UmadZone.P2 : UmadZone.P3, protect);
        var boss = f.Spawn(phase == 3 ? UmadConstants.BNpcBaseId.Exdeath : UmadConstants.BNpcBaseId.Kefka);
        var holder = f.Game.World.Party.Get(PartyRole.OffTank)!;
        holder.SetPosition(Vector3.Zero);
        if (phase == 1)
        {
            // Shared Trap excludes the holder and only knocks back surviving soakers.
            f.Game.World.Party.Get(PartyRole.RegenHealer)!.SetPosition(new Vector3(-2, 0, 0));
            f.Game.World.Party.Get(PartyRole.ShieldHealer)!.SetPosition(new Vector3(0, 0, 2));
        }
        var start = f.Tank.Position;
        Assert.That(f.Tank.PracticeProtected, Is.EqualTo(protect));
        var released = phase switch
        {
            1 => boss.TryResolveAndReleaseNow(UmadActions.SharedTrap, holder),
            2 => boss.TryResolveAndReleaseNow(UmadActions.HeartlessArchangelStorm),
            _ => boss.TryResolveAndReleaseNow(UmadActions.VacuumWave)
        };
        Assert.That(released, Is.True);
        f.Step(2);
        Assert.That(Vector3.Distance(start, f.Tank.Position), Is.GreaterThan(1));
        if (phase == 1) Assert.That(holder.Position, Is.EqualTo(Vector3.Zero));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ProtectedPracticeStillHonorsConfirmedResistanceOnFaithUnmoving(bool immune)
    {
        using var f = new Pull(DragonsongZone.Knights, true);
        var boss = f.Spawn(DragonsongConstants.BNpcBaseId.SerGrinnaux);
        var start = f.Tank.Position;
        f.Tank.RegisterKnockbackImmunity(this, () => immune);
        try
        {
            Assert.That(boss.TryResolveAndReleaseNow(DragonsongActions.FaithUnmoving), Is.True);
            f.Step(2);
            Assert.That(Vector3.Distance(start, f.Tank.Position) > 1, Is.EqualTo(!immune));
        }
        finally { f.Tank.UnregisterKnockbackImmunity(this); }
    }
}
