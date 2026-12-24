using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruIntermissionRouteTests
{
    private static readonly int[] Octants = [0, 2, 5, 3, 6, 4, 7, 1];
    private static readonly int[] LightOctants = [0, 2, 6, 4, 6, 4, 0, 2];

    private sealed class Probe : IScenario
    {
        public string Name => "Eden intermission";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public bool FreezeOnPartyDeath => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal readonly List<ActionResolved> Resolved = [];
        internal FruIceSequence? Ice;
        public void Run(SimWorld world, int? ai) { }
        public void OnActionResolved(ActionResolved e) { Resolved.Add(e); Ice?.OnActionResolved(e); }
        public void OnActionReleased(ActionReleased e) => Ice?.OnActionReleased(e);
        public void OnDamageApplied(DamageApplied e) => Ice?.OnDamageApplied(e);
        public void Tick(float delta, float elapsed) => Ice?.Tick();
        public void OnRunEnd(SimWorld world) => Ice?.Dispose();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly bool saved = DebugBotControl.Enabled;
        private readonly FakeGame fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly Probe Probe = new();
        internal SimWorld World => Game.World;
        internal FruIceSequence Ice => Probe.Ice!;
        internal IEnumerable<SimEventObject> Pools => World.Children.OfType<SimEventObject>().Where(e => e.IsActive && e.EObjRowId == 0x1EA1CB);

        internal Fixture(bool protect, bool bots)
        {
            fake.Timeline.Clock = () => World.Events.Elapsed;
            Game.GodMode = protect;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.StartScenario(new(Probe, new LocalPartyProvider(), null, 0, 1079));
            Step(.1f);
            World.SetDamageContext("eden-ice");
            World.Numbers = new FruEncounterNumbers(World);
            DebugBotControl.Enabled = bots;
            foreach (var (role, member) in World.Party.FilledSlots())
                member.SetPosition(FruPositioning.Clock(Octants[(int)role], 3f));
            Probe.Ice = new(World, new FruEncounterRules(EdenPhase.Ice), moveParty: bots);
        }

        internal void Step(float seconds)
        {
            for (float left = seconds; left > .0001f; left -= .04f) fake.Frame(MathF.Min(.04f, left), Game.Tick);
        }

        public void Dispose()
        {
            try { Probe.Ice?.Dispose(); Game.Dispose(); }
            finally { DebugBotControl.Enabled = saved; }
        }
    }

    [Test]
    public void SwellingFrostPushesAllEightActualPositionsBeforeFreeze([Values] bool protect)
    {
        using var f = new Fixture(protect, bots: false);
        var player = f.World.Party.Player!;
        player.SetPosition(new Vector3(-2, 0, 0));
        f.Step(4f);
        Assert.That(f.Probe.Resolved.Single(e => e.Action.ActionId == 40225).Hits, Has.Count.EqualTo(8));
        foreach (var (role, member) in f.World.Party.FilledSlots())
        {
            var expected = member == player ? new Vector3(-12, 0, 0) : FruPositioning.Clock(Octants[(int)role], 13);
            Assert.That(Vector3.Distance(member.Position, expected), Is.LessThan(.15f), role.ToString());
        }
    }

    [Test]
    public void CenteredPlayerHasOneAssignedExitEvenWithProtection()
    {
        using var f = new Fixture(protect: true, bots: false);
        var player = f.World.Party.Player!;
        player.SetPosition(Vector3.Zero);
        f.Step(4f);
        var exit = FruPositioning.Clock(Octants[(int)((ISimPartyMember)player).Role], 10);
        Assert.That(Vector3.Distance(player.Position, exit), Is.LessThan(.15f));
    }

    [Test]
    public void EachPairAttacksItsOwnLightAndEachRayLeavesOneAvoidablePool()
    {
        using var f = new Fixture(protect: true, bots: true);
        f.Step(30.5f);
        foreach (var (role, member) in f.World.Party.FilledSlots())
        {
            var crystal = FruIceSequence.AttackTarget(role, member, f.Ice.Receipts.DamageTargets)!;
            var expected = FruPositioning.Clock(LightOctants[(int)role], 15);
            Assert.That(Vector3.Distance(crystal.Position, expected), Is.LessThan(.05f), role.ToString());
            Assert.That(FruIceSequence.OwnLight(role, crystal), Is.True);
            if (Octants[(int)role] % 2 == 0)
                Assert.That(Vector3.Distance(member.Position, expected + FruPositioning.Clock(Octants[(int)role] + 2, 4)), Is.LessThan(.5f), role.ToString());
        }
        f.Step(18.5f);
        var rays = f.Probe.Resolved.Where(e => e.Action.ActionId == 40257).ToArray();
        Assert.That(f.Probe.Resolved.Where(e => e.Action.ActionId is 40256 or 40262).SelectMany(e => e.Hits), Is.Empty);
        Assert.That(rays, Has.Length.EqualTo(12));
        Assert.That(f.Pools.Count(), Is.EqualTo(12));
        Assert.That(f.Ice.RaysPending, Is.False);
        foreach (var ray in rays)
        {
            Assert.That(ray.Hits, Has.Count.EqualTo(1));
            Assert.That(f.Pools.Count(p => Vector3.Distance(p.Position, ray.Origin.Position) < .05f), Is.EqualTo(1));
            Assert.That(f.World.Party.ActiveMembers().Min(m => Vector3.Distance(m.Position, ray.Origin.Position)), Is.GreaterThan(4f));
        }
        Assert.That(f.Ice.Receipts.DamageTargets.Where(f.Ice.BlizzardShielded), Is.Empty);
        f.Step(15.8f);
        foreach (var member in f.World.Party.ActiveMembers())
            Assert.That(member.Position.Length(), Is.LessThan(.5f), "Regroup before the Junction heals");
        f.Ice.Dispose();
        Assert.That(f.Pools, Is.Empty);
    }

    [Test]
    public void KillingTheLightDuringRaysDoesNotCutBackThroughItsPools(
        [Values(PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB)] PartyRole seat,
        [Values(1, 2, 3)] int shots)
    {
        using var f = new Fixture(protect: true, bots: true);
        f.Step(42.3f);
        var member = f.World.Party.Get(seat)!;
        var light = f.Ice.Receipts.DamageTargets.Single(t => t.BNpcBaseId == (uint)EdenActor.Light && FruIceSequence.OwnLight(seat, t));
        var firstBait = light.Position - FruPositioning.Clock(Octants[(int)seat] + 2, 3.8f);
        member.SetPosition(firstBait);
        f.Step(shots switch { 1 => 1.5f, 2 => 3.55f, _ => 4.75f });
        Assert.That(f.Pools.Count(p => Vector3.Distance(p.Position, light.Position) < 5), Is.EqualTo(shots));
        light.ApplyDamage(light.Health, 4243, source: f.World.Party.Player);
        f.Game.GodMode = false;
        for (int i = 0; i < 140; i++)
        {
            f.Step(.04f);
            Assert.That(member.HasStatus(2951), Is.False, $"Bleed at {f.World.Events.Elapsed:F2}s");
        }
        Assert.That(member.IsAlive(), Is.True);
        Assert.That(member.Position.Length(), Is.LessThan(3f));
    }

    [Test]
    public void SupportSelectsReachableLightsWithoutChangingTheBaitAssignment()
    {
        using var f = new Fixture(protect: true, bots: false);
        f.Step(19.5f);
        var targets = f.Ice.Receipts.DamageTargets;
        var lights = targets.Where(t => t.BNpcBaseId == (uint)EdenActor.Light).ToArray();
        var darks = targets.Where(t => t.BNpcBaseId == (uint)EdenActor.Dark).ToArray();
        var north = lights.Single(t => FruIceSequence.OwnLight(PartyRole.MainTank, t));
        var east = lights.Single(t => FruIceSequence.OwnLight(PartyRole.OffTank, t));
        var south = lights.Single(t => FruIceSequence.OwnLight(PartyRole.MeleeDpsB, t));
        var caster = f.World.Party.Get(PartyRole.CasterDps)!;
        var melee = f.World.Party.Get(PartyRole.MeleeDpsA)!;
        east.ApplyDamage(east.Health / 2, 25859);
        north.ApplyDamage(north.Health * 2 / 3, 25859);
        Assert.That(north.Health, Is.LessThan(east.Health));
        Assert.That(darks, Has.Length.EqualTo(4));
        caster.SetPosition(Vector3.Zero);
        Assert.That(FruIceSequence.AttackTarget(PartyRole.CasterDps, caster, targets), Is.SameAs(east));
        SimEnemy[] remaining = [.. darks, north, south];
        Assert.That(FruIceSequence.AttackTarget(PartyRole.CasterDps, caster, remaining), Is.SameAs(south));
        caster.SetPosition(north.Position);
        Assert.That(FruIceSequence.AttackTarget(PartyRole.CasterDps, caster, remaining, 15), Is.SameAs(north));
        Assert.That(FruIceSequence.AttackTarget(PartyRole.CasterDps, caster, darks), Is.Null);
        melee.SetPosition(north.Position);
        Assert.That(FruIceSequence.AttackTarget(PartyRole.MeleeDpsA, melee, [north, east], 25), Is.SameAs(north));
        Assert.That(FruIceSequence.AttackTarget(PartyRole.MeleeDpsA, melee, [south], 3), Is.Null);
    }

    [Test]
    public void PartySwitchesToVeilOnlyAfterTheFinalLightFalls()
    {
        using var f = new Fixture(protect: true, bots: false);
        f.Step(19.5f);
        var caster = f.World.Party.Get(PartyRole.CasterDps)!;
        caster.SetPosition(Vector3.Zero);
        SimEnemy? Target() => FruIceSequence.AttackTarget(PartyRole.CasterDps, caster, f.Ice.Receipts.DamageTargets);
        var lights = f.Ice.Receipts.DamageTargets.Where(t => t.BNpcBaseId == (uint)EdenActor.Light).ToArray();
        Assert.That(lights, Has.Length.EqualTo(4));
        foreach (var light in lights)
        {
            Assert.That(Target()?.BNpcBaseId, Is.EqualTo((uint)EdenActor.Light));
            light.ApplyDamage(light.Health, 4243, source: f.World.Party.Player);
            f.Step(.08f);
        }
        Assert.That(Target()?.BNpcBaseId, Is.EqualTo((uint)EdenActor.Veil));
    }

    [Test]
    public void InwardBlizzardShieldsTheVeil()
    {
        using var f = new Fixture(protect: true, bots: false);
        f.Step(30f);
        foreach (var member in f.World.Party.ActiveMembers()) member.SetPosition(Vector3.Zero);
        var veil = f.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == (uint)EdenActor.Veil);
        f.Step(4.6f);
        Assert.That(f.Ice.BlizzardShielded(veil), Is.True);
        Assert.That(f.Probe.Resolved.Count(e => e.Action.ActionId == 40262 && e.NpcHits.Contains(veil)), Is.EqualTo(4));
    }

    [Test]
    public void ShieldOnlyReducesPartyDamageToMarkedCrystalsWithinTheIcePhase()
    {
        using var f = new Fixture(protect: true, bots: false);
        f.Step(19.5f);
        var numbers = (FruEncounterNumbers)f.World.Numbers!;
        var lights = f.Ice.Receipts.DamageTargets.Where(e => e.BNpcBaseId == (uint)EdenActor.Light).ToArray();
        var gaia = f.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 17830);
        var player = f.World.Party.Player!;
        Assert.That(numbers.MarkBlizzardShield(lights[0]), Is.True);
        Assert.That(numbers.MarkBlizzardShield(lights[0]), Is.False);
        Assert.That(f.World.Numbers!.PartyDamageDivisor(player, lights[0], 7), Is.EqualTo(10u));
        Assert.That(f.World.Numbers.PartyDamageDivisor(player, lights[1], 7), Is.EqualTo(1u));
        Assert.That(f.World.Numbers.PartyDamageDivisor(gaia, lights[0], 40121), Is.EqualTo(1u));
        f.Ice.Dispose();
        Assert.That(numbers.BlizzardShielded(lights[0]), Is.False);
    }
}
