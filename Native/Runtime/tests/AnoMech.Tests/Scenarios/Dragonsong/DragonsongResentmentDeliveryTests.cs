using AnoMech.Core.EnemyActions;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongResentmentDeliveryTests
{
    private bool previousDebug;
    private bool previousSeats;
    [SetUp]
    public void SaveControls() { previousDebug = DebugBotControl.Enabled; previousSeats = PerRole.ForceSeats; }
    [TearDown]
    public void RestoreControls() { DebugBotControl.Enabled = previousDebug; PerRole.ForceSeats = previousSeats; }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly List<EnemyDamageConfirmation> Confirmed = [];
        internal readonly List<CombatConfirmedIncomingDamage> Routed = [];
        internal readonly List<bool> Imports = [];
        internal readonly OwnedWorldCombatTransport Transport;
        internal Action<EnemyDamageConfirmation>? BeforeImport;
        internal readonly float CastAt;
        internal SimWorld World => Game.World;
        internal SimEnemy Estinien => World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333F);

        internal Fixture(bool sixth, bool numeric = true)
        {
            DebugBotControl.Enabled = true;
            PerRole.ForceSeats = true;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numeric });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            IScenario scenario = sixth ? new DragonsongP6TouchdownScenario() : new DragonsongP4EyesScenario();
            CastAt = sixth ? DragonsongP6State.EyesMoveAt - 107f : DragonsongP4EyesState.ResentmentAt;
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 2026));
            Transport = new(World, Guid.NewGuid(), () => 1, () => true, () => true);
            Transport.IncomingDamageConfirmed += Routed.Add;
            World.EnemyDamageConfirmed += receipts =>
            {
                foreach (var receipt in receipts.Where(r => r.ActionId == ActionId.Resentment))
                {
                    Confirmed.Add(receipt);
                    BeforeImport?.Invoke(receipt);
                    Imports.Add(Transport.ConfirmEncounterDamage(receipt));
                }
            };
        }

        internal void Until(float at)
        {
            while (Game.Events.Elapsed + .0001f < at) Fake.Frame(MathF.Min(.02f, at - Game.Events.Elapsed), Game.Tick);
        }

        internal void UnprotectAtRelease()
        {
            Until(CastAt - .1f);
            foreach (var member in World.Party.ActiveMembers()) member.ApplyHealing(uint.MaxValue);
            Game.GodMode = false;
        }

        public void Dispose() => Game.Dispose();
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void OriginalEstinienEmitsOnePartyPacketAndNumericImpactBelongsToThatRelease(bool sixth, bool numeric)
    {
        using var f = new Fixture(sixth, numeric);
        f.UnprotectAtRelease();
        var original = f.Estinien;
        var positions = f.World.Party.ActiveMembers().Select(member => member.GameObjectId).ToArray();
        f.Until(f.CastAt + .2f);
        var packets = f.Fake.BattleCharas.ActionEffects.Where(effect => effect.Effect.ActionId == ActionId.Resentment).ToArray();
        Assert.That(packets, Has.Length.EqualTo(1), "A stage visual and helper damage must not duplicate one original release.");
        Assert.Multiple(() =>
        {
            Assert.That(packets[0].Source, Is.EqualTo(original.EntityId));
            Assert.That(packets[0].Effect.Targets!.Select(target => target.Id), Is.EquivalentTo(positions));
            Assert.That(packets[0].Effect.Targets!.All(target => target.Effects!.Any(entry => entry.Type == 3)), Is.True);
            Assert.That(f.Confirmed, Is.Empty);
            Assert.That(original.SpawnConfig.IsHostile, Is.False);
            Assert.That(original.SpawnConfig.BattalionOverride, Is.EqualTo(sixth ? (byte?)4 : null));
            Assert.That(original.Targetable, Is.False);
            Assert.That(original.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Never));
        });
        f.Until(f.CastAt + 1.2f);
        Assert.That(f.Confirmed, Is.Empty);
        f.Until(f.CastAt + 1.6f);
        if (numeric)
        {
            Assert.That(f.Confirmed, Has.Count.EqualTo(8));
            Assert.That(f.Confirmed.All(receipt => ReferenceEquals(receipt.Source.Actor, original)
                && receipt.Source.EntityId == original.EntityId && receipt.GlobalSequence > 0
                && receipt.WorldTime >= f.CastAt + 1.29f && receipt.WorldTime <= f.CastAt + 1.34f), Is.True);
            Assert.That(f.Imports, Is.All.True);
            Assert.That(f.Routed, Has.Count.EqualTo(8));
            Assert.That(f.Routed.All(receipt => receipt.Source.EntityId == original.EntityId
                && receipt.DamageBasis == OwnedWorldCombatTransport.EncounterHealthDamageBasis), Is.True);
        }
        else Assert.That(f.Confirmed, Is.Empty);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == ActionId.Resentment), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingOriginalCasterCannotBeReplacedByAnInvisibleHelper(bool sixth)
    {
        using var f = new Fixture(sixth);
        f.Until(f.CastAt - .1f);
        f.Estinien.Despawn();
        f.Until(f.CastAt + 2f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(effect => effect.Effect.ActionId == ActionId.Resentment), Is.False);
        Assert.That(f.Confirmed, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResetAfterReleaseCancelsTheOldImpact(bool sixth)
    {
        using var f = new Fixture(sixth);
        f.UnprotectAtRelease();
        f.Until(f.CastAt + .2f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(effect => effect.Effect.ActionId == ActionId.Resentment), Is.EqualTo(1));
        f.Game.Reset();
        for (var i = 0; i < 100; i++) f.Fake.Frame(.02f, f.Game.Tick);
        Assert.That(f.Confirmed, Is.Empty);
    }

    [TestCase(false, "execution")]
    [TestCase(false, "sequence")]
    [TestCase(false, "action")]
    [TestCase(false, "source")]
    [TestCase(false, "target-index")]
    [TestCase(true, "execution")]
    [TestCase(true, "sequence")]
    [TestCase(true, "action")]
    [TestCase(true, "source")]
    [TestCase(true, "target-index")]
    public void ARealFriendlyReleasePermitCannotBeReusedForChangedFeedback(bool sixth, string changed)
    {
        using var f = new Fixture(sixth);
        f.UnprotectAtRelease();
        var checkedAtImpact = false;
        f.BeforeImport = original =>
        {
            if (checkedAtImpact) return;
            checkedAtImpact = true;
            Assert.That(original.SourcePermit, Is.Not.Null);
            Assert.That(original.SourcePermit!.Permits(f.World, original), Is.True);
            var altered = changed switch
            {
                "execution" => original with { ExecutionId = Guid.NewGuid() },
                "sequence" => original with { GlobalSequence = original.GlobalSequence + 1 },
                "action" => original with { ActionId = ActionId.SteepInRage },
                "target-index" => original with { TargetIndex = (byte)((original.TargetIndex + 1) % 8) },
                _ => original with { SourceLifeRevision = original.SourceLifeRevision + 1 },
            };
            if (changed == "source")
            {
                var substitute = f.World.SpawnEnemy(new(0x333F, IsHostile: false))!;
                altered = original with { Source = new(substitute, substitute.EntityId, substitute.GameObjectId.Id),
                    SourceProxy = substitute.Proxy!, SourceLifeRevision = substitute.LifeRevision };
            }
            Assert.That(altered.SourcePermit!.Permits(f.World, altered), Is.False);
            Assert.That(f.Transport.ConfirmEncounterDamage(altered), Is.False);
            Assert.That(f.Transport.ConfirmEncounterDamage(original), Is.True);
        };
        f.Until(f.CastAt + 1.6f);
        Assert.That(checkedAtImpact, Is.True);
        Assert.That(f.Routed, Has.Count.EqualTo(8));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void APlainFriendlyCastCannotAuthorizeEncounterFeedbackOrPublicIncomingSubmission(bool sixth)
    {
        using var f = new Fixture(sixth);
        f.UnprotectAtRelease();
        var target = f.World.Party.Get(PartyRole.RegenHealer)!;
        Assert.That(f.Estinien.TryResolveAndReleaseNow(new EnemyAction(ActionId.Resentment)
        {
            Area = new() { AdjustTargets = (_, _) => [target] },
            Effects = [EnemyActionEffects.Damage()],
            Timing = new() { DamageDelay = 0 },
            CaptureActorState = true,
        }, f.Estinien), Is.True);
        var receipt = f.Confirmed.Single();
        Assert.That(receipt.SourcePermit, Is.Null);
        Assert.That(f.Imports, Is.EqualTo(new[] { false }));
        Assert.That(f.Routed, Is.Empty);
        Assert.That(f.Transport.TryBind(f.Estinien, out var source), Is.True);
        Assert.That(f.Transport.TryBind(target, out var recipient), Is.True);
        Assert.Throws<InvalidOperationException>(() => f.Transport.ConfirmIncomingDamage(receipt.ExecutionId,
            source!, recipient!, receipt.ActionId, receipt.GlobalSequence, receipt.TargetIndex, receipt.HealthBefore,
            receipt.HealthAfter, receipt.NominalHealthDamage, 0, false));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OriginalFriendlyDamageConsumesOneActualWhiteMageBellStack(bool sixth)
    {
        using var f = new Fixture(sixth);
        f.UnprotectAtRelease();
        var healer = (SimPartyNpc)f.World.Party.Get(PartyRole.RegenHealer)!;
        f.Fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob = 24;
        Assert.That(f.Transport.TryBind(healer, out var source), Is.True);
        using var engine = new EmbeddedJobEngine();
        var data = CombatJobNativeData.LoadEmbedded();
        Assert.That(NpcCombatPresets.TryGet(24, out var preset), Is.True);
        using var model = new CombatJobModelBridge(engine.Dispatch, f.Transport, data.Action, _ => { },
            "original-estinien-whm", "WHM", source!, preset!.Profile, preset.Action.Formula,
            new { procMode = "Never" }, data);
        model.SetFriendlyParty([source!]);
        Assert.That(model.Press("LITURGY_OF_THE_BELL", "place", [source!], true, true,
            groundPosition: healer.Proxy.Position), Is.True, model.Failure);
        Assert.That(model.CompleteInput("place"), Is.True, model.Failure);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        f.Until(f.CastAt + 1.6f);
        var hit = f.Routed.Single(receipt => receipt.Target == source);
        Assert.That(hit.HealthDamage, Is.Positive);
        Assert.That(model.ObserveIncomingDamage(hit, hit.WorldTime - f.CastAt), Is.True, model.IncomingDamageFeedbackReason);
        Assert.That(model.ObserveIncomingDamage(hit, hit.WorldTime - f.CastAt), Is.False);
        model.Advance(2);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(4));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
}
