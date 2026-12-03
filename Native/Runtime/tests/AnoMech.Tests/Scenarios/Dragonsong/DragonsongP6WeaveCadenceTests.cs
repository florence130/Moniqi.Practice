using System.Numerics;
using System.Reflection;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DragonsongP6WeaveCadenceTests
{
    public class WeaveActionSheet : DispatchProxy
    {
        public IGameData Inner = null!;
        public Func<ActionRow, ActionRow> Change = row => row;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var value = method!.Invoke(Inner, args);
            return method.Name == "Action" && value is ActionRow { Id: 16536 } row ? Change(row) : value;
        }
    }

    private sealed class ReleaseResolver : IDsrNpcCombatResolver
    {
        public Action? OnBegin;
        public bool AcceptRelease = true;
        public int Released, Cancelled;
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
        { plan = null; return false; }
        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
            => throw new InvalidOperationException();
        public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        { OnBegin?.Invoke(); return true; }
        public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset,
            Guid executionId, DsrNpcCastPlan plan)
        {
            if (!AcceptRelease) return false;
            var receipt = source.Casting.NativeActionEffect(plan.ActionId, 0, (ushort)plan.ActionId, 0, ActionType.Action, 0,
                animationTargetId: target.GameObjectId, targets: [new(target.GameObjectId, [ActionEffectEntry.ActionMarker(plan.ActionId)])]);
            if (receipt == 0) return false;
            Released++;
            return true;
        }
        public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan) => Cancelled++;
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private SimPartyNpc source = null!;
    private SimCharacter target = null!;
    private ReleaseResolver resolver = null!;
    private DragonsongPartyCombat combat = null!;
    private NpcCombatPreset preset = null!;
    private DsrNpcCastPlan plan = null!;

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var probe = new DragonsongPlannedActionsTests.Probe(DragonsongZone.Thordan);
        game.ZoneIn(probe.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(probe, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        foreach (var member in game.World.Party.AllMembers())
        {
            member.SetPosition(Vector3.Zero);
            if (member is SimPartyNpc bot) bot.AiEnabled = false;
        }
        source = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        source.AiEnabled = true;
        target = game.World.Party.Get(PartyRole.OffTank)!;
        game.World.Numbers = DragonsongNumbers.For("P6");
        DragonsongFight.Of(game.World)!.SourceOwnsActions = true;
        DragonsongFight.Of(game.World)!.SourceOwnsP6Healing = true;
        Assert.That(NpcCombatPresets.TryGet(source.ClassJob, out var found), Is.True);
        preset = found!;
        plan = new(0, .65f, 0, 30, 16536, SourceOwnedMana: true, SourceOwnedCadence: true, SourceOwnedAbility: true);
        resolver = new();
        combat = new(resolver);
    }

    [TearDown] public void Stop() => game.Dispose();

    private bool Begin()
        => (bool)typeof(DragonsongPartyCombat).GetMethod("Begin", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(combat, [game.World, source, target, preset, plan, true, null, null])!;

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void P7SourceReleaseRemovesOnlyTheWrapperDelayWhenTheFullRaidPlanIsSelected(bool spell, bool selected)
    {
        game.World.Numbers = DragonsongNumbers.For("P7");
        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        if (selected) typeof(DragonsongFight).GetField("finalRaidWindows", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(fight, new float[] { 2.5f, 122.5f });
        if (spell) plan = plan with { ActionId = 25859, CastSeconds = 1.5f, SourceOwnedAbility = false };
        Assert.That(Begin(), Is.True);
        if (spell)
        {
            Assert.That(source.Proxy!.TotalCastTime, Is.EqualTo(1.5f));
            fake.Frame(1.49f, game.Tick);
            Assert.That(resolver.Released, Is.Zero);
            fake.Frame(.02f, game.Tick);
        }
        Assert.That(resolver.Released, Is.EqualTo(selected ? 1 : 0));
        fake.Frame(.31f, game.Tick);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(resolver.Cancelled, Is.Zero);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.EqualTo(1));
    }

    [TestCase("P1")] [TestCase("P1.5")] [TestCase("P2")] [TestCase("P3")]
    [TestCase("P4")] [TestCase("P4.5")] [TestCase("P5")] [TestCase("P6")] [TestCase("P7")]
    public void ExplicitDsrTimingReleasesOriginalAbilityOnceWithoutWrapperDelay(string phase)
    {
        game.World.Numbers=DragonsongNumbers.For(phase);
        DragonsongFight.Of(game.World)!.SourceOwnsActions=true;
        plan=plan with{SourceOwnedDsrTiming90=true};
        Assert.That(Begin(),Is.True);Assert.That(resolver.Released,Is.EqualTo(1));
        fake.Frame(.5f,game.Tick);Assert.That(resolver.Released,Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Source==source.EntityId&&e.Effect.ActionId==plan.ActionId),Is.EqualTo(1));
    }

    [TestCase("P2")] [TestCase("P3")] [TestCase("P4")]
    [TestCase("P4.5")] [TestCase("P5")] [TestCase("P6")]
    public void ExplicitDsrSamuraiTimingRetainsFullOriginalCastWithoutExtraWrapperDelay(string phase)
    {
        game.World.Numbers=DragonsongNumbers.For(phase);
        DragonsongFight.Of(game.World)!.SourceOwnsActions=true;
        NpcCombatPresets.TryGet(34,out var samurai);preset=samurai!;
        plan=plan with{ActionId=7487,CastSeconds=1.3f,SourceOwnedAbility=false,SourceOwnedDsrTiming90=true};
        Assert.That(Begin(),Is.True);fake.Frame(1.29f,game.Tick);Assert.That(resolver.Released,Is.Zero);
        fake.Frame(.02f,game.Tick);Assert.That(resolver.Released,Is.EqualTo(1));
        fake.Frame(.5f,game.Tick);Assert.That(resolver.Released,Is.EqualTo(1));
    }

    [Test]
    public void SelectedSourceAbilityProducesExactlyOneNativeResponseInTheCallingFrame()
    {
        Assert.That(Natives.Data.Action(plan.ActionId), Is.Not.Null);
        Assert.That(Begin(), Is.True);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.EqualTo(1));
        fake.Frame(.5f, game.Tick);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(resolver.Cancelled, Is.Zero);
    }

    [TestCase("default-marker")] [TestCase("source-mana")] [TestCase("source-cadence")]
    [TestCase("unselected")] [TestCase("unowned")] [TestCase("other-phase")]
    [TestCase("level70")] [TestCase("level80")] [TestCase("level100")]
    [TestCase("instant-gcd")] [TestCase("swiftcast-gcd")]
    [TestCase("native-cast")] [TestCase("native-category")] [TestCase("native-nonplayer")]
    public void IneligiblePlansKeepTheExistingPointThreeSecondRelease(string mode)
    {
        switch (mode)
        {
            case "default-marker": plan = plan with { SourceOwnedAbility = false }; break;
            case "source-mana": plan = plan with { SourceOwnedMana = false }; break;
            case "source-cadence": plan = plan with { SourceOwnedCadence = false }; break;
            case "unselected": DragonsongFight.Of(game.World)!.SourceOwnsP6Healing = false; break;
            case "unowned": DragonsongFight.Of(game.World)!.SourceOwnsActions = false; break;
            case "other-phase": game.World.Numbers = DragonsongNumbers.For("P5"); break;
            case "level70": preset = preset with { Profile = preset.Profile with { Level = 70 } }; break;
            case "level80": preset = preset with { Profile = preset.Profile with { Level = 80 } }; break;
            case "level100": preset = preset with { Profile = preset.Profile with { Level = 100 } }; break;
            // Deliberately dishonest marker: native original metadata must still reject GCD spells.
            case "instant-gcd": plan = plan with { ActionId = 16532 }; break;
            case "swiftcast-gcd": plan = plan with { ActionId = 25859 }; break;
        }
        if (mode.StartsWith("native-", StringComparison.Ordinal))
        {
            var data = DispatchProxy.Create<IGameData, WeaveActionSheet>();
            ((WeaveActionSheet)data).Inner = Natives.Data;
            ((WeaveActionSheet)data).Change = row => mode switch
            {
                "native-cast" => row with { CastSeconds = 1 },
                "native-category" => row with { ActionCategory = 2 },
                _ => row with { IsPlayerAction = false }
            };
            Natives.Data = data;
        }
        Assert.That(Begin(), Is.True);
        Assert.That(resolver.Released, Is.Zero);
        fake.Frame(.29f, game.Tick);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.False);
        fake.Frame(.02f, game.Tick);
        Assert.That(resolver.Released, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.EqualTo(1));
        Assert.That(source.Proxy!.IsCasting, Is.False, "Swiftcast must not restore the original sheet's nonzero cast.");
    }

    [Test]
    public void APositivePlanCastRetainsItsFullCastAndReleaseOffset()
    {
        plan = plan with { CastSeconds = 1 };
        Assert.That(Begin(), Is.True);
        Assert.That(source.Proxy!.IsCasting, Is.True);
        fake.Frame(1.29f, game.Tick);
        Assert.That(resolver.Released, Is.Zero);
        fake.Frame(.02f, game.Tick);
        Assert.That(resolver.Released, Is.EqualTo(1));
    }

    [TestCase("disabled")] [TestCase("range")] [TestCase("release-rejected")] [TestCase("zero-receipt")]
    public void InlineReleaseKeepsCancellationAndNativeConfirmationAuthority(string mode)
    {
        resolver.OnBegin = mode switch
        {
            "disabled" => () => source.AiEnabled = false,
            "range" => () => target.SetPosition(new Vector3(100, 0, 0)),
            "release-rejected" => () => resolver.AcceptRelease = false,
            "zero-receipt" => () => ((FakeBattleChara)source.Proxy!).ActionEffectReceiptOverride = _ => 0u,
            _ => null
        };
        Assert.That(Begin(), Is.True, "Begin reserves an attempt; only the resolver may confirm completion.");
        combat.CancelUnavailable(game.World);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(resolver.Cancelled, Is.EqualTo(1));
        fake.Frame(.5f, game.Tick);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.False);
        Assert.That(resolver.Cancelled, Is.EqualTo(1), "The inline callback must not leave a pending attempt for another cancellation.");
    }

    [Test]
    public void CancelledLegacyPendingAbilityCannotReleaseAfterItsDelayedCallback()
    {
        plan = plan with { SourceOwnedAbility = false };
        Assert.That(Begin(), Is.True);
        source.AiEnabled = false;
        combat.CancelUnavailable(game.World);
        fake.Frame(.5f, game.Tick);
        Assert.That(resolver.Released, Is.Zero);
        Assert.That(resolver.Cancelled, Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == plan.ActionId), Is.False);
    }
}
