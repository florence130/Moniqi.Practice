using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongEyeSoulTests
{
    private sealed class Probe : IScenario
    {
        public string Name => "Eye soul boundary";
        public IPhase Phase => DragonsongZone.Eyes;
        public bool SupportsSolo => true;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? ai) => world.Events.Add(200, () => { });
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal SimWorld World => Game.World;
        internal readonly DragonsongChoreography.Stage Stage = new();
        internal readonly DragonsongEyeSouls Souls;
        internal readonly SimEnemy Left;
        internal readonly SimEnemy Right;
        internal SimCharacter Player => World.Party.Get(PartyRole.OffTank)!;

        internal Fixture(bool numeric = true, bool delayedPartyVitals = false)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numeric });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            var scenario = new Probe();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 2026));
            Step(.1f);
            if (DragonsongFight.Of(World) is { } fight) fight.PhaseActors = new(World, fight);
            Left = DragonsongPhaseActors.Spawn(World, new(BNpcBaseId.LeftEye, Targetable: true, MaxHealth: 3979000))!;
            Right = DragonsongPhaseActors.Spawn(World, new(BNpcBaseId.RightEye, Targetable: true, MaxHealth: 4860608))!;
            Stage.Play(World, [], 0);
            Souls = new(World);
            var health = World.Party.AllMembers().ToDictionary(m=>m,m=>m.Health);
            if (delayedPartyVitals)
                foreach (var member in health.Keys) Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=0;
            Souls.Start(Stage);
            if (delayedPartyVitals)
                foreach (var (member,hp) in health) Fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health=hp;
            foreach (var member in World.Party.ActiveMembers()) member.SetPosition(DragonsongEyeSouls.Stack);
            ReadyModels();
            Step(.1f);
        }

        internal void ReadyModels()
        {
            foreach (var actor in World.Children.OfType<SimCharacter>().Concat(World.Party.AllMembers()))
                if (actor.Proxy is { } proxy && Fake.BattleCharas.ActorAt(proxy.Slot) is { } native)
                { native.HasDrawObject = true; native.IsModelReady = true; }
        }
        internal void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= .01f) Fake.Frame(MathF.Min(left, .01f), Game.Tick);
        }
        internal CombatDamageAdmissionDecision Quote(SimEnemy? eye = null, CombatDamageCategory category = CombatDamageCategory.Direct)
            => DragonsongEyeSouls.Quote(World, Player, eye ?? Left, category);
        internal void Grant() { Souls.Cast(26822, Souls.Alphinaud!); Souls.Cast(26821, Player); }
        public void Dispose() { Souls.Retire(); Stage.Clear(); Game.Dispose(); }
    }

    [TestCase(false)] [TestCase(true)]
    public void TwoActualTargetedSoulReleasesGrantEightPlayersAndAlphinaudOnce(bool delayedPartyVitals)
    {
        using var f = new Fixture(delayedPartyVitals:delayedPartyVitals); f.Step(3.2f);
        Assert.Multiple(() =>
        {
            Assert.That(f.Souls.Receipts, Has.Count.EqualTo(18));
            Assert.That(f.Souls.Receipts.All(r => r.State == "confirmed" && r.Sequence > 0 && !r.NativeValidated), Is.True);
            Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is 26821 or 26822), Is.EqualTo(2));
            Assert.That(f.World.Party.ActiveMembers().Count(m => m.HasStatus(2748) && m.HasStatus(2749)), Is.EqualTo(8));
            Assert.That(f.Souls.Alphinaud!.HasStatus(2748) && f.Souls.Alphinaud.HasStatus(2749), Is.True);
            Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
            Assert.That(f.Quote(f.Right).State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
        });
        foreach (var (_, effect) in f.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId is 26821 or 26822))
        {
            Assert.That(effect.Targets, Has.Count.EqualTo(9));
            Assert.That(effect.Targets!.All(t => t.Effects!.Any(e => e.Type == 0x0E)), Is.True);
            Assert.That(effect.AnimationTarget, Is.Not.Null);
        }
        Assert.That(f.Souls.Cast(26822, f.Souls.Alphinaud!), Is.False);
        Assert.That(f.Souls.Receipts, Has.Count.EqualTo(18));
    }

    [TestCase(4.99f, true)]
    [TestCase(5.01f, false)]
    [TestCase(8f, false)]
    public void SoulAreaUsesTargetsCenterAndPlayerCenterAtFiveYalms(float distance, bool included)
    {
        using var f = new Fixture();
        f.Player.SetPosition(DragonsongEyeSouls.Stack + new Vector3(distance, 0, 0));
        f.Souls.Cast(26822, f.Souls.Alphinaud!);
        Assert.That(f.Player.HasStatus(2749), Is.EqualTo(included));
        Assert.That(f.Quote().State, Is.EqualTo(included ? CombatDamageAdmissionState.Allowed : CombatDamageAdmissionState.Denied));
        Assert.That(f.Souls.Ysayle!.HasStatus(2749), Is.False);
    }

    [Test]
    public void MarkedPlayerCarriesFriendshipAreaAwayFromAlphinaud()
    {
        using var f = new Fixture();
        f.Player.SetPosition(new Vector3(15, 0, 0));
        f.Grant();
        Assert.Multiple(() =>
        {
            Assert.That(f.Player.HasStatus(2748), Is.True);
            Assert.That(f.Player.HasStatus(2749), Is.False);
            Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Denied));
            Assert.That(f.Quote(f.Right).State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
            Assert.That(f.Souls.Alphinaud!.HasStatus(2748), Is.False);
        });
    }

    [TestCase(26821u)]
    [TestCase(26822u)]
    public void ZeroNativeSequenceCannotCreateLogicalOrNativePermission(uint action)
    {
        using var f = new Fixture();
        var source = action == 26821 ? f.Souls.Haurchefant! : f.Souls.Ysayle!;
        f.Fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.ActionEffectReceipt = (_, _) => 0;
        source.Cast(f.Souls.Action(action), f.Player);
        Assert.That(f.Player.HasStatus(action == 26821 ? (ushort)2748 : (ushort)2749), Is.False);
        Assert.That(f.Souls.Receipts.All(r => r.State == "no-release" && r.Sequence == 0), Is.True);
        Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Denied));
    }

    [TestCase("caster-cancel")]
    [TestCase("caster-death")]
    [TestCase("caster-revive")]
    [TestCase("target-death")]
    [TestCase("target-revive")]
    [TestCase("context")]
    [TestCase("phase")]
    [TestCase("retire")]
    public void DelayedSoulReleaseCannotFollowReplacementLifeOrRetiredContext(string change)
    {
        using var f = new Fixture();
        var source = f.Souls.Ysayle!;
        source.Cast(f.Souls.Action(26822) with { Cast = new() { CastSecondsOverride = 0 } }, f.Player);
        Assert.That(f.Player.HasStatus(2749), Is.False);
        if (change == "caster-cancel") source.Casting.Cancel(CastCancelReason.Silent);
        else if (change.StartsWith("caster")) { source.Defeat(); if (change.EndsWith("revive")) source.ClearRunState(); }
        else if (change.StartsWith("target")) { f.Game.GodMode = false; f.Player.Die(7, "replacement"); if (change.EndsWith("revive")) f.Player.ClearRunState(); }
        else if (change == "context") f.World.SetDamageContext("replacement");
        else if (change == "phase") DragonsongNumbers.For("P5", DragonsongFight.Of(f.World));
        else f.Souls.Retire();
        f.Step(.4f);
        Assert.That(f.Player.HasStatus(2749), Is.False);
        Assert.That(f.Souls.Receipts, Is.Empty);
    }

    [TestCase("removed")]
    [TestCase("refreshed")]
    [TestCase("revived")]
    [TestCase("expired")]
    public void LostSoulCannotBeRecoveredByFreshLogicalStatusOrNewLife(string change)
    {
        using var f = new Fixture(); f.Grant();
        Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
        if (change == "removed") { f.Player.RemoveStatus(2749); f.Player.AddStatus(2749, 90); }
        else if (change == "refreshed") f.Player.ActiveStatuses.Single(s => s.StatusId == 2749).Reapply(90, 0);
        else if (change == "expired") f.Step(91);
        else { f.Game.GodMode = false; f.Player.Die(7, "replacement"); f.Player.ClearRunState(); }
        Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Denied));
    }

    [Test]
    public void NativeMissingStatusDoesNotAuthorizeDamageFromLogicalPermitAlone()
    {
        using var f = new Fixture(); f.Grant();
        f.Fake.BattleCharas.ActorAt(f.Player.Proxy!.Slot)!.Statuses.Clear();
        Assert.That(f.Player.HasStatus(2749), Is.True);
        Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Unresolved));
    }

    [TestCase(CombatDamageCategory.Direct)]
    [TestCase(CombatDamageCategory.AutoAttack)]
    [TestCase(CombatDamageCategory.Ground)]
    [TestCase(CombatDamageCategory.PeriodicApplication)]
    [TestCase(CombatDamageCategory.Pet)]
    [TestCase(CombatDamageCategory.PeriodicTick)]
    public void ActualOriginalSoulPermitAuthorizesItsDirectDamageCategories(CombatDamageCategory category)
    {
        using var f = new Fixture(); f.Grant();
        Assert.That(f.Quote(category: category).State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
    }

    [TestCase(CombatDamageCategory.Pet)]
    [TestCase(CombatDamageCategory.PeriodicTick)]
    public void PostLossDamageSemanticsStayExplicit(CombatDamageCategory category)
    {
        using var f = new Fixture(); f.Grant();
        f.Player.RemoveStatus(2749);
        Assert.That(f.Quote(category: category).State, Is.EqualTo(CombatDamageAdmissionState.Unresolved));
    }

    [Test]
    public void SoulLossInvalidatesAlreadyQuotedDamageBeforeHpMutation()
    {
        using var f = new Fixture(); f.Grant();
        var transport = new OwnedWorldCombatTransport(f.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.DamageAdmissionPolicy = (source, target, _, category) => DragonsongEyeSouls.Quote(f.World, source, target, category);
        Assert.That(transport.TryBind(f.Player, out var sourceToken), Is.True);
        Assert.That(transport.TryBind(f.Left, out var targetToken), Is.True);
        var quote = transport.QuoteDamage(sourceToken!, targetToken!, 7, CombatDamageCategory.Direct);
        var before = f.Left.Health;
        f.Player.RemoveStatus(2749);
        Assert.That(transport.DamageQuoteCurrent(quote), Is.False);
        Assert.Throws<InvalidOperationException>(() => transport.ApplyAdmittedDamage(quote, 999, Guid.NewGuid()));
        Assert.That(f.Left.Health, Is.EqualTo(before));
    }

    [Test]
    public void UnselectedPracticeKeepsUnrestrictedPolicyAndRetirementRemovesOnlyOwnedGrants()
    {
        using var f = new Fixture(false); f.Grant();
        f.Player.AddStatus(2775);
        Assert.That(f.Quote().State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
        f.Souls.Retire();
        Assert.That(f.Player.HasStatus(2748) || f.Player.HasStatus(2749), Is.False);
        Assert.That(f.Player.HasStatus(2775), Is.True);
    }

    [Test]
    public void EachAttackerChoosesOnlyTheEyeItsOwnSoulCanDamage()
    {
        using var f = new Fixture();
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.Null);
        f.Souls.Cast(26821, f.Player);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Right));
        f.Souls.Cast(26822, f.Souls.Alphinaud!);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Left));
        f.Player.RemoveStatus(2748);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Left));
        f.Player.RemoveStatus(2749);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.Null);
    }

    [Test]
    public void EyeAllocationAccountsForUpcomingFixedRedMechanicDamage()
    {
        using var f = new Fixture(); f.Grant();
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Left));
        f.Left.ApplyDamage(f.Left.MaxHealth * 30 / 100, 7);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Right));
        f.Step(39);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Left),
            "A missed orb cannot keep reserving damage after its original mechanic window.");
        f.Left.ApplyDamage(f.Left.MaxHealth * 35 / 100, 7);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Right));
        f.Step(23);
        Assert.That(DragonsongPartyCombat.Target(f.World, f.Player), Is.SameAs(f.Left));
    }

    [Test]
    public void ScenarioAiStacksForActualSoulGrantsBeforeSpreadingAndResetCleansUp()
    {
        var previous = DebugBotControl.Enabled; var seats = PerRole.ForceSeats;
        try
        {
            DebugBotControl.Enabled = true; PerRole.ForceSeats = true;
            var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), game);
            var scenario = new DragonsongP4EyesScenario(); var run = new DragonsongRun([scenario]);
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 2026));
            while (game.Events.Elapsed < 4)
            {
                foreach (var actor in game.World.Children.OfType<SimCharacter>().Concat(game.World.Party.AllMembers()))
                    if (actor.Proxy is { } proxy && fake.BattleCharas.ActorAt(proxy.Slot) is { } native)
                    { native.HasDrawObject = true; native.IsModelReady = true; }
                fake.Frame(.01f, game.Tick);
            }
            Assert.That(scenario.Souls!.Receipts.Count(r => r.State == "confirmed"), Is.EqualTo(18));
            Assert.That(game.World.Party.ActiveMembers().Count(m => m.HasStatus(2748) && m.HasStatus(2749)), Is.EqualTo(8));
            Assert.That(game.World.Children.OfType<SimEnemy>().Count(e => e.BNpcBaseId == DragonsongEyeSouls.AlphinaudBase), Is.EqualTo(1));
            game.Reset(); fake.Frame(.05f, game.Tick);
            Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(2748) || m.HasStatus(2749)), Is.False);
        }
        finally { DebugBotControl.Enabled = previous; PerRole.ForceSeats = seats; }
    }
}
