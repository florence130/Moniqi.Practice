using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatResolutionServiceTests
{
    private sealed class Transport : ICombatResolutionTransport,ICombatDamageAdmissionTransport
    {
        public bool IsFrameworkThread { get; set; } = true;
        public bool Ready { get; set; } = true;
        public readonly Dictionary<CombatActorToken, CombatActorState> Actors = [];
        public readonly List<string> Calls = [];
        public ActionEffectData? Effect;
        public bool ThrowApply;
        public bool ThrowConfirm;
        public bool ThrowEmit;
        public bool ZeroEmit;
        public Action? AfterEmit;
        public CombatDamageAdmissionDecision Admission = CombatDamageAdmissionDecision.Allowed;
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>new(source,target,action,category,Admission);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>quote.Decision==Admission;
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)
        {
            if(quote.Decision.State!=CombatDamageAdmissionState.Allowed||!DamageQuoteCurrent(quote))throw new InvalidOperationException("Permit changed");
            return ApplyDamage(quote.Target,amount,quote.ActionId);
        }
        public bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason)
        { var found = Actors.TryGetValue(token, out actor); reason = found ? "" : "stale owned token"; return found; }
        public uint Emit(CombatActorToken source, ActionEffectData action)
        { Calls.Add("emit"); Effect = action; if (ThrowEmit) throw new InvalidOperationException("uncertain native emit"); AfterEmit?.Invoke(); return ZeroEmit ? 0u : 123u; }
        public uint ApplyDamage(CombatActorToken target, uint amount, uint actionId)
        {
            Calls.Add("damage"); if (ThrowApply) throw new InvalidOperationException("apply failed");
            var actor = Actors[target]; var delta = actor.PracticeProtected ? 0 : Math.Min(actor.Health, amount);
            Actors[target] = actor with { Health = actor.Health - delta, Alive = actor.Health > delta }; return delta;
        }
        public uint ApplyHealing(CombatActorToken target, uint amount)
        {
            Calls.Add("heal"); if (ThrowApply) throw new InvalidOperationException("apply failed");
            var actor = Actors[target]; var delta = Math.Min(actor.MaxHealth - actor.Health, amount);
            Actors[target] = actor with { Health = actor.Health + delta }; return delta;
        }
        public void Confirm(CombatActorToken target, uint sequence, byte index, uint health)
        { Calls.Add("confirm"); Assert.That(sequence, Is.EqualTo(123)); Assert.That(index, Is.Zero); Assert.That(Actors[target].Health, Is.EqualTo(health)); if (ThrowConfirm) throw new InvalidOperationException("confirm uncertain"); }
    }
    private Transport transport = null!;
    private CombatResolutionService service = null!;
    private CombatActorToken source = null!, target = null!;
    private CombatActionCatalog catalog = null!;
    private static readonly CombatNumericProfile DamageProfile = new("test", "synthetic hand-derived test profile", 90, 100, 100, 1000, 1000, 100, 100, 100, 100, 100, false, 1.3m);
    private static readonly CombatNumericProfile HealProfile = DamageProfile with { BaseMain = 390, BaseSub = 400, LevelDiv = 1900, MainStat = 1912, Determination = 390, Tenacity = 400, WeaponJobModifier = 115 };
    private static CombatActionSpec Spec(uint action, CombatEffectKind kind, string potency) => new(action, "synthetic source-backed test entry",
        [new(kind, potency, CombatDataConfidence.ClientDescription, new("test", "ActionTransient", action, "Description", potency))],
        25, 1, 0, true, true, true, 0, false, ["FullActionModelled does not gate supported primitives"]);
    [SetUp]
    public void Setup()
    {
        var world = Guid.NewGuid(); source = new(world, 1, Guid.NewGuid(), 0x1001, 0x1001); target = new(world, 1, Guid.NewGuid(), 0x1002, 0x1002);
        transport = new();
        transport.Actors[source] = new(source, true, true, false, true, true, false, 10000, 20000, Vector3.Zero, 0, 1);
        transport.Actors[target] = new(target, false, false, true, true, true, false, 10000, 20000, Vector3.One, 0, 1);
        catalog = new([Spec(100, CombatEffectKind.Damage, "100"), Spec(190, CombatEffectKind.Heal, "400")]); service = new(catalog, transport);
    }
    private CombatResolutionRequest Damage(Guid? id = null) => new(id ?? Guid.NewGuid(), source, target, 100, DamageProfile,
        new Dictionary<uint, int>(), CombatResolutionFormula.PhysicalDamage, new(true, "test unmodified context"), new(100, .1f, 0, 0, 1, "test delivery"), SourceSequence: 7, ExclusiveResponseOwnership: true);
    private CombatResolutionRequest Heal(Guid? id = null)
    {
        transport.Actors[target] = transport.Actors[target] with { Hostile = false };
        return Damage(id) with { ActionId = 190, Profile = HealProfile, Formula = CombatResolutionFormula.Level90DirectHealing,
            Delivery = new(190, .1f, 0, 0, 0, "observed ordinary-heal test contract"), TargetRules = new(true, null, "explicit friendly-NPC action permission") };
    }
    [TestCase(CombatDamageAdmissionState.Denied,"denied")][TestCase(CombatDamageAdmissionState.Unresolved,"unsupported")]
    public void BlockedOrdinaryInputOwnsOneNativeAcknowledgementWithoutHpMutation(CombatDamageAdmissionState state,string outcome)
    {
        transport.Admission=new(state,"Encounter damage permission","blocked");var request=Damage();
        var plan=service.Prepare(request,out _)!;Assert.That(plan.DamageAdmission!.Decision.State,Is.EqualTo(state));
        var result=service.Apply(plan);Assert.That(result.State,Is.EqualTo(outcome));Assert.That(result.ResponseEmissionStarted,Is.True);
        Assert.That(result.GlobalSequence,Is.EqualTo(123));Assert.That(result.HealthBefore,Is.EqualTo(result.HealthAfter));
        Assert.That(result.AppliedDelta,Is.Zero);Assert.That(transport.Actors[target].Health,Is.EqualTo(10000));
        Assert.That(transport.Calls,Is.EqualTo(new[]{"emit","confirm"}));Assert.That(transport.Effect!.Value.SourceSequence,Is.EqualTo(7));
        var effects=transport.Effect.Value.Targets![0].Effects!;Assert.That(effects.Any(e=>e.Type==3),Is.False);
        Assert.That(effects.Any(e=>e.Type==7),Is.EqualTo(state==CombatDamageAdmissionState.Denied));
        Assert.That(service.Apply(plan),Is.EqualTo(result));Assert.That(transport.Calls,Has.Count.EqualTo(2));
    }
    [Test]public void PermitRemovedAfterPlanningAcknowledgesDenialRatherThanEmittingPlannedDamage()
    {
        var plan=service.Prepare(Damage(),out _)!;transport.Admission=new(CombatDamageAdmissionState.Denied,"Permit removed","changed");
        var result=service.Apply(plan);Assert.That(result.State,Is.EqualTo("denied"));Assert.That(transport.Calls,Is.EqualTo(new[]{"emit","confirm"}));
    }
    [Test]public void UncertainBlockedEmissionIsRetainedWithoutRetry()
    {
        transport.Admission=new(CombatDamageAdmissionState.Denied,"Denied","blocked");transport.ThrowEmit=true;
        var plan=service.Prepare(Damage(),out _)!;var result=service.Apply(plan);
        Assert.That(result.State,Is.EqualTo("partial"));Assert.That(result.ResponseEmissionStarted,Is.True);
        service.Apply(plan);Assert.That(transport.Calls,Is.EqualTo(new[]{"emit"}));
    }
    [Test]
    public void PlannerDoesNotMutateAndReferenceDamageIsHpRatherThanPotency()
    {
        var plan = service.Prepare(Damage(), out var planned);
        Assert.That(plan, Is.Not.Null); Assert.That(transport.Calls, Is.Empty); Assert.That(planned.NominalAmount, Is.EqualTo(1430));
        var result = service.Apply(plan!);
        Assert.That(result.State, Is.EqualTo("applied")); Assert.That(result.AppliedDelta, Is.EqualTo(1430)); Assert.That(result.HealthAfter, Is.EqualTo(8570));
        Assert.That(result.ActionId, Is.EqualTo(100)); Assert.That(result.SourceEntityId, Is.EqualTo(source.EntityId)); Assert.That(result.TargetEntityId, Is.EqualTo(target.EntityId));
        Assert.That(result.NativeValidated, Is.False); Assert.That(result.Calibration, Does.Contain("unvalidated"));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", "damage", "confirm" }));
        Assert.That(transport.Effect!.Value.SourceSequence, Is.EqualTo(7));
        Assert.That(transport.Effect.Value.Targets![0].Effects![1].Type, Is.EqualTo(27));
    }
    [Test]
    public void FriendlyNonPartyNpcHealAndReleaseMarkerFollowObservedOrdinaryShape()
    {
        var result = service.Resolve(Heal());
        Assert.That(result.State, Is.EqualTo("applied")); Assert.That(result.AppliedDelta, Is.EqualTo(5008));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", "heal", "confirm" }));
        var effects = transport.Effect!.Value.Targets![0].Effects!;
        Assert.That(effects[0], Is.EqualTo(new ActionEffectEntry(4, 0, 0, 0, 0, 0, 5008)));
        Assert.That(effects[1], Is.EqualTo(ActionEffectEntry.ActionMarker(190)));
    }
    [Test]
    public void PlannerRequiresReviewedCompanionCoverageAndFreezesCallerCollection()
    {
        var secondary = new CombatSecondaryEffectSpec(CombatSecondaryEffects.CureFreecure,
            new("test", "ActionTransient", 120, "Description", CombatSecondaryEffects.CureFreecureDescription));
        var spec = Spec(120, CombatEffectKind.Heal, "500") with { SecondaryEffects = [secondary] };
        service = new(new([spec]), transport);
        var request = Heal() with { ActionId = 120, Delivery = new(120, .1f, 0, 0, 0, "test delivery") };
        Assert.That(service.Prepare(request, out var missing), Is.Null);
        Assert.That(missing.Reason, Does.Contain("coverage")); Assert.That(transport.Calls, Is.Empty);
        var covered = new List<string> { CombatSecondaryEffects.CureFreecure };
        var plan = service.Prepare(request with { CoveredSecondaryEffects = covered }, out _);
        Assert.That(plan, Is.Not.Null); covered.Clear();
        Assert.That(plan!.Request.CoveredSecondaryEffects, Is.EquivalentTo(new[] { CombatSecondaryEffects.CureFreecure }));
        Assert.That(service.Apply(plan).State, Is.EqualTo("applied"));
    }

    [Test]
    public void PlannerCannotWhitelistAnUnknownOrAlteredAdditionalDescription()
    {
        foreach (var component in new[] {
            new CombatSecondaryEffectSpec(CombatSecondaryEffects.UnknownDescription, new("test", "ActionTransient", 120, "Description", "unknown")),
            new CombatSecondaryEffectSpec(CombatSecondaryEffects.CureFreecure, new("test", "ActionTransient", 120, "Description", "forged")) })
        {
            service = new(new([Spec(120, CombatEffectKind.Heal, "500") with { SecondaryEffects = [component] }]), transport);
            var request = Heal() with { ActionId = 120, CoveredSecondaryEffects = new[] { component.Key } };
            Assert.That(service.Prepare(request, out _), Is.Null); Assert.That(transport.Calls, Is.Empty);
        }
    }
    [Test]
    public void NpcSourceUsesSameServiceWithoutInventedPlayerSequence()
    {
        transport.Actors[source] = transport.Actors[source] with { LocalPlayer = false };
        var result = service.Resolve(Damage() with { SourceSequence = 0 });
        Assert.That(result.State, Is.EqualTo("applied")); Assert.That(transport.Effect!.Value.SourceSequence, Is.Zero);
    }
    [Test]
    public void RepeatedExecutionAndPlayerSequenceCannotEmitOrApplyTwice()
    {
        var request = Damage(); var first = service.Resolve(request);
        Assert.That(service.Resolve(request), Is.EqualTo(first));
        Assert.That(service.Resolve(request with { ExecutionId = Guid.NewGuid() }), Is.EqualTo(first));
        Assert.That(transport.Calls, Has.Count.EqualTo(3));
    }
    [Test]
    public void StaleOwnershipOrChangedHpBetweenPlanAndApplyMakesNoNativeCall()
    {
        var plan = service.Prepare(Damage(), out _)!;
        transport.Actors[target] = transport.Actors[target] with { Health = 9999 };
        Assert.That(service.Apply(plan).State, Is.EqualTo("stale")); Assert.That(transport.Calls, Is.Empty);
        transport.Actors.Remove(target); Assert.That(service.Apply(plan).State, Is.EqualTo("stale")); Assert.That(transport.Calls, Is.Empty);
    }
    [TestCase("apply")]
    [TestCase("confirm")]
    [TestCase("emit")]
    public void PartialFailureRetainsResponseOwnershipAndCannotReplay(string stage)
    {
        transport.ThrowApply = stage == "apply"; transport.ThrowConfirm = stage == "confirm"; transport.ThrowEmit = stage == "emit";
        var request = Damage(); var result = service.Resolve(request);
        Assert.That(result.State, Is.EqualTo("partial")); Assert.That(result.ResponseEmissionStarted, Is.True);
        var count = transport.Calls.Count;
        Assert.That(service.Resolve(request), Is.EqualTo(result)); Assert.That(transport.Calls, Has.Count.EqualTo(count));
    }
    [Test]
    public void KnownNoEmitDoesNotApplyHpOrClaimSuccessfulOwnership()
    {
        transport.ZeroEmit = true; var result = service.Resolve(Damage());
        Assert.That(result.State, Is.EqualTo("failed")); Assert.That(result.ResponseEmissionStarted, Is.False);
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit" })); Assert.That(transport.Actors[target].Health, Is.EqualTo(10000));
    }
    [Test]
    public void DamageProtectionAndOverhealUseBoundedActualDelta()
    {
        transport.Actors[target] = transport.Actors[target] with { PracticeProtected = true };
        var damage = service.Resolve(Damage()); Assert.That(damage.AppliedDelta, Is.Zero);
        Assert.That(transport.Effect!.Value.Targets![0].Effects![0].Value, Is.Zero);
        var heal = Heal() with { SourceSequence = 8 }; transport.Actors[target] = transport.Actors[target] with { Health = 19900 };
        var result = service.Resolve(heal); Assert.That(result.AppliedDelta, Is.EqualTo(100)); Assert.That(result.HealthAfter, Is.EqualTo(20000));
    }
    [Test]
    public void MissingModifiersProfileFriendlyPermissionAndDynamicRangeAreUnsupported()
    {
        Assert.That(service.Resolve(Damage() with { Profile = null }).State, Is.EqualTo("unsupported"));
        Assert.That(service.Resolve(Damage() with { Modifiers = null }).State, Is.EqualTo("unsupported"));
        Assert.That(service.Resolve(Damage() with { Modifiers = new(true, "critical unresolved", Critical: true) }).State, Is.EqualTo("unsupported"));
        Assert.That(service.Resolve(Heal() with { TargetRules = null }).State, Is.EqualTo("unsupported"));
        var spec = Spec(100, CombatEffectKind.Damage, "100") with { Range = -1 }; service = new(new([spec]), transport);
        transport.Actors[target] = transport.Actors[target] with { Hostile = true };
        Assert.That(service.Resolve(Damage()).State, Is.EqualTo("unsupported")); Assert.That(transport.Calls, Is.Empty);
    }
    [Test]
    public void MissingExpressionGlobalAndPeriodicSpecCannotBecomeDirectHp()
    {
        service = new(new([Spec(100, CombatEffectKind.Damage, "<if([gnum72>=85],100,90)>")]), transport);
        Assert.That(service.Resolve(Damage()).State, Is.EqualTo("unsupported"));
        service = new(new([Spec(100, CombatEffectKind.DamageOverTime, "100")]), transport);
        Assert.That(service.Resolve(Damage()).State, Is.EqualTo("unsupported")); Assert.That(transport.Calls, Is.Empty);
    }
    [Test]
    public void PlayerResolverPrepareIsPureAndCommitIsOneShotWithCapturedSequence()
    {
        var request = Damage(); var callbacks = 0;
        var resolver = new CombatPlayerResponseResolver(service, _ => request, _ => callbacks++);
        var prepared = resolver.Prepare(new(PlayerActionStep.Resolved, ActionType.Action, 100, target.GameObjectId, SourceSequence: 7));
        Assert.That(prepared, Is.Not.Null); Assert.That(transport.Calls, Is.Empty);
        Assert.That(prepared!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(prepared.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned)); Assert.That(callbacks, Is.EqualTo(1));
        Assert.That(transport.Effect!.Value.SourceSequence, Is.EqualTo(7));
    }
    [Test]
    public void ExtraDamageZonePreservesSeparateTraitFloorAndEvidence()
    {
        service = new(new([Spec(100, CombatEffectKind.Damage, "120")]), transport);
        var profile = DamageProfile with { MainStat = 100, WeaponDamage = 1 };
        var request = Damage() with { Profile = profile, Modifiers = new(true, "test", ExtraDamageMultiplier: 1.22m, ExtraDamageMultiplierSource: "explicit independent test modifier") };
        var plan = service.Prepare(request, out var result);
        Assert.That(plan, Is.Not.Null); Assert.That(plan!.Amount, Is.EqualTo(19));
        Assert.That(result.CalculationSteps!["baselineAfterTrait"], Is.EqualTo(16));
        Assert.That(result.CalculationSteps["extraDamageMultiplier"], Is.EqualTo(1.22m));
        Assert.That(result.FormulaRevision, Does.Contain("post-trait-extra-candidate")); Assert.That(result.NativeValidated, Is.False);
        var merged = DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 120, profile with { TraitMultiplier = 1.3m * 1.22m }));
        Assert.That(merged.Amount, Is.EqualTo(20));
    }
    [Test]
    public void UnprovenExtraMultiplierOrLowPotencyOrderCannotBeSilentlyApplied()
    {
        Assert.That(service.Resolve(Damage() with { Modifiers = new(true, "test", ExtraDamageMultiplier: 1.22m) }).State, Is.EqualTo("unsupported"));
        service = new(new([Spec(100, CombatEffectKind.Damage, "90")]), transport);
        Assert.That(service.Resolve(Damage() with { Modifiers = new(true, "test", ExtraDamageMultiplier: 1.22m, ExtraDamageMultiplierSource: "test") }).State, Is.EqualTo("unsupported"));
        Assert.That(transport.Calls, Is.Empty);
    }
    [Test]
    public void NpcPerExecutionDefinitionIsFrozenAndDoesNotMutateGlobalCatalog()
    {
        transport.Actors[source] = transport.Actors[source] with { LocalPlayer = false };
        var definition = Spec(100, CombatEffectKind.Damage, "200");
        var input = Damage() with { SourceSequence = 0, NpcActionDefinition = definition };
        var plan = service.Prepare(input, out _)!;
        definition.Effects[0] = definition.Effects[0] with { PotencyExpression = "99999" };
        Assert.That(plan.Request.NpcActionDefinition!.Effects[0].PotencyExpression, Is.EqualTo("200"));
        Assert.That(plan.Amount, Is.EqualTo(2860));
        Assert.That(catalog.TryGet(100, out var original), Is.True); Assert.That(original!.Effects[0].PotencyExpression, Is.EqualTo("100"));
        Assert.That(service.Apply(plan).State, Is.EqualTo("applied"));
    }
    [Test]
    public void LocalPlayerCannotOverrideSourceBackedCatalog()
    {
        var input = Damage() with { NpcActionDefinition = Spec(100, CombatEffectKind.Damage, "200") };
        var result = service.Resolve(input);
        Assert.That(result.State, Is.EqualTo("unsupported")); Assert.That(result.Reason, Does.Contain("local player")); Assert.That(transport.Calls, Is.Empty);
    }
    [Test]
    public void NpcOverrideMustMatchActionSourceRowAndProfileVersion()
    {
        transport.Actors[source] = transport.Actors[source] with { LocalPlayer = false };
        Assert.That(service.Resolve(Damage() with { NpcActionDefinition = Spec(190, CombatEffectKind.Damage, "100") }).State, Is.EqualTo("unsupported"));
        var definition = Spec(100, CombatEffectKind.Damage, "100");
        definition.Effects[0] = definition.Effects[0] with { Source = new("test", "ActionTransient", 190, "Description", "100") };
        Assert.That(service.Resolve(Damage() with { NpcActionDefinition = definition }).State, Is.EqualTo("unsupported"));
        definition = Spec(100, CombatEffectKind.Damage, "100");
        definition.Effects[0] = definition.Effects[0] with { Source = new("wrong-version", "ActionTransient", 100, "Description", "100") };
        Assert.That(service.Resolve(Damage() with { NpcActionDefinition = definition }).State, Is.EqualTo("unsupported")); Assert.That(transport.Calls, Is.Empty);
    }

    [TestCase(true, "untargetable")] [TestCase(false, "untargetable")]
    [TestCase(true, "source-range")] [TestCase(false, "source-range")]
    [TestCase(true, "target-range")] [TestCase(false, "target-range")]
    [TestCase(true, "relation")] [TestCase(false, "relation")]
    [TestCase(true, "position")] [TestCase(false, "position")]
    [TestCase(true, "hitbox")] [TestCase(false, "hitbox")]
    public void TargetRulesAreRevalidatedBeforeAnyResponseIsEmitted(bool localPlayer, string change)
    {
        transport.Actors[source] = transport.Actors[source] with { LocalPlayer = localPlayer };
        var plan = service.Prepare(Damage() with { SourceSequence = localPlayer ? (ushort)7 : (ushort)0 }, out _);
        Assert.That(plan, Is.Not.Null);
        switch (change)
        {
            case "untargetable": transport.Actors[target] = transport.Actors[target] with { Targetable = false }; break;
            case "source-range": transport.Actors[source] = transport.Actors[source] with { Position = new(100, 0, 0) }; break;
            case "target-range": transport.Actors[target] = transport.Actors[target] with { Position = new(100, 0, 0) }; break;
            case "relation": transport.Actors[target] = transport.Actors[target] with { Hostile = false }; break;
            case "position": transport.Actors[target] = transport.Actors[target] with { Position = new(float.NaN, 0, 0) }; break;
            case "hitbox": transport.Actors[source] = transport.Actors[source] with { HitboxRadius = -1 }; break;
        }
        var result = service.Apply(plan!);
        Assert.That(result.State, Is.EqualTo("stale"));
        Assert.That(result.Reason, Does.Contain("before response emission"));
        Assert.That(result.ResponseEmissionStarted, Is.False);
        Assert.That(transport.Calls, Is.Empty);
        Assert.That(transport.Actors[target].Health, Is.EqualTo(10000));
    }

    [Test]
    public void FriendlyNpcHealRechecksTargetRelationBeforeResponseEmission()
    {
        var plan = service.Prepare(Heal(), out _);
        Assert.That(plan, Is.Not.Null);
        transport.Actors[target] = transport.Actors[target] with { Hostile = true };
        Assert.That(service.Apply(plan!).State, Is.EqualTo("stale"));
        Assert.That(transport.Calls, Is.Empty);
    }

    [Test]
    public void MovementAfterResponseEmissionDoesNotCancelTheCommittedSnapshot()
    {
        var plan = service.Prepare(Damage(), out _);
        Assert.That(plan, Is.Not.Null);
        transport.AfterEmit = () => transport.Actors[target] = transport.Actors[target] with { Position = new(100, 0, 0) };
        var result = service.Apply(plan!);
        Assert.That(result.State, Is.EqualTo("applied"));
        Assert.That(result.NominalAmount, Is.EqualTo(1430));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", "damage", "confirm" }));
    }

    [TestCase(24u, 25859u, false)] [TestCase(24u, 135u, true)]
    [TestCase(33u, 16555u, false)] [TestCase(33u, 3610u, true)] [TestCase(40u, 24284u, true)]
    public void OtherHealerJobsUseTheSameOneShotNumericalAndNativeResponseService(uint job, uint action, bool healing)
    {
        using var embedded = typeof(CombatActionCatalog).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")!;
        using var reader = new StreamReader(embedded);
        service = new(CombatActionCatalog.FromJson(reader.ReadToEnd()), transport);
        transport.Actors[target] = transport.Actors[target] with { Hostile = !healing };
        var input = Damage() with { ActionId = action,
            Profile = HealProfile with { GameVersion = "2026.10.06.0000.0000" },
            GlobalNumbers = new Dictionary<uint, int> { [68] = (int)job, [72] = 90 },
            Formula = healing ? CombatResolutionFormula.Level90DirectHealing : CombatResolutionFormula.CasterDamage,
            TargetRules = new(true, null, "Fixture friendly ally permission"),
            Delivery = new((ushort)action, 0, 0, 0, healing ? (byte)0 : (byte)5, "Reference direct response fixture") };
        var first = service.Resolve(input);
        Assert.That(first.State, Is.EqualTo("applied"), first.Reason);
        Assert.That(first.NominalAmount, Is.GreaterThan(0));
        Assert.That(first.NativeValidated, Is.False);
        Assert.That(service.Resolve(input), Is.EqualTo(first));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", healing ? "heal" : "damage", "confirm" }));
        Assert.That(transport.Effect!.Value.ActionId, Is.EqualTo(action));
    }

    private CombatResolutionRequest Incoming()
    {
        transport.Actors[source] = transport.Actors[source] with { LocalPlayer = false, PartyMember = false, Hostile = true };
        transport.Actors[target] = transport.Actors[target] with { LocalPlayer = true, PartyMember = true, Hostile = false };
        return Damage() with { Profile = null, Modifiers = null, SourceSequence = 0, Formula = CombatResolutionFormula.IncomingDamage,
            IncomingDamage = IncomingDamageCalculatorTests.Fixture(target.EntityId, target.GameObjectId),
            TargetRules = new(false, 25, "Explicit synthetic selected geometry hit"),
            Delivery = new(100, 0, 0, 0, 1, "Reference physical delivery fixture") };
    }

    [Test]
    public void IncomingUsesExistingOneShotResponseHpAndConfirmationWithFrozenContext()
    {
        var input = Incoming(); var stages = input.IncomingDamage!.OrderedStages!.ToArray();
        input = input with { IncomingDamage = input.IncomingDamage with { OrderedStages = stages } };
        var plan = service.Prepare(input, out var prepared);
        Assert.That(plan, Is.Not.Null, prepared.Reason); Assert.That(transport.Calls, Is.Empty);
        stages[3] = stages[3] with { Numerator = 0 };
        var result = service.Apply(plan!);
        Assert.That(result.State, Is.EqualTo("applied"), result.Reason);
        Assert.That(result.NominalAmount, Is.EqualTo(1377)); Assert.That(result.HealthAfter, Is.EqualTo(8623));
        Assert.That(service.Apply(plan!), Is.EqualTo(result));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", "damage", "confirm" }));
        Assert.That(result.CalculationSteps!["Tenacity:1"], Is.EqualTo(7650));
        Assert.That(result.NativeValidated, Is.False);
    }

    [Test]
    public void IncomingMissingInputsIdentityShieldAndTypeCannotWriteAnything()
    {
        var input = Incoming();
        foreach (var invalid in new[] { input with { IncomingDamage = null },
                     input with { IncomingDamage = input.IncomingDamage! with { CompleteContext = false } },
                     input with { IncomingDamage = input.IncomingDamage! with { ShieldAmount = 1000 } },
                     input with { IncomingDamage = input.IncomingDamage! with { Target = input.IncomingDamage.Target! with { EntityId = 999 } } },
                     input with { Delivery = input.Delivery with { AttackType = 5 } }, input with { Profile = DamageProfile },
                     input with { TargetRules = null }, input with { Modifiers = new(true, "Do not ignore this extra context", Critical: true) } })
            Assert.That(service.Resolve(invalid).State, Is.EqualTo("unsupported"));
        Assert.That(transport.Calls, Is.Empty);
    }

    [Test]
    public void IncomingStaleHpAndPartialEmissionRetainExistingNoReplayBehavior()
    {
        var input = Incoming(); var plan = service.Prepare(input, out _)!;
        transport.Actors[target] = transport.Actors[target] with { Health = 9999 };
        Assert.That(service.Apply(plan).State, Is.EqualTo("stale")); Assert.That(transport.Calls, Is.Empty);
        plan = service.Prepare(input, out _)!; transport.ThrowConfirm = true;
        var partial = service.Apply(plan);
        Assert.That(partial.State, Is.EqualTo("partial"));
        Assert.That(service.Apply(plan), Is.EqualTo(partial));
        Assert.That(transport.Calls, Is.EqualTo(new[] { "emit", "damage", "confirm" }));
    }

    [Test]
    public void IncomingPracticeProtectionUsesTheSameZeroDamageContract()
    {
        var input = Incoming(); transport.Actors[target] = transport.Actors[target] with { PracticeProtected = true };
        var result = service.Resolve(input);
        Assert.That(result.State, Is.EqualTo("applied")); Assert.That(result.AppliedDelta, Is.Zero);
        Assert.That(result.NominalAmount, Is.EqualTo(1377)); Assert.That(result.HealthAfter, Is.EqualTo(10000));
    }
}

