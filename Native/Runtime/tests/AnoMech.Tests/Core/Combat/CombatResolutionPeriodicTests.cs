using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Tests;

public sealed class CombatResolutionPeriodicTests
{
    private sealed class Transport : ICombatPeriodicTransport,ICombatDamageAdmissionTransport
    {
        public bool IsFrameworkThread => true; public bool Ready { get; set; } = true;
        public readonly Dictionary<CombatActorToken, CombatActorState> Actors = new();
        public readonly Dictionary<(CombatActorToken, CombatActorToken, ushort), CombatPeriodicStatusState> Statuses = new();
        public readonly List<ActionEffectData> Actions = new();
        public int TickDisplays, Confirms; public bool ZeroSequence, FailPresent;
        public CombatDamageAdmissionDecision Admission=CombatDamageAdmissionDecision.Allowed;
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>new(source,target,action,category,Admission);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>quote.Decision==Admission;
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid execution)
        {
            if(quote.Decision.State!=CombatDamageAdmissionState.Allowed||!DamageQuoteCurrent(quote))throw new InvalidOperationException("Permit changed");
            return ApplyDamage(quote.Target,amount,quote.ActionId);
        }
        public bool TryRead(CombatActorToken token, out CombatActorState? actor, out string reason) { reason = "missing"; return Actors.TryGetValue(token, out actor); }
        public uint Emit(CombatActorToken source, ActionEffectData action) { Actions.Add(action); return ZeroSequence ? 0u : (uint)Actions.Count; }
        public uint ApplyDamage(CombatActorToken target, uint amount, uint action)
        { var a = Actors[target]; var d = a.PracticeProtected ? 0 : Math.Min(amount, a.Health); Actors[target] = a with { Health = a.Health - d, Alive = a.Health > d }; return d; }
        public uint ApplyHealing(CombatActorToken target, uint amount)
        { var a = Actors[target]; var d = Math.Min(amount, a.MaxHealth - a.Health); Actors[target] = a with { Health = a.Health + d }; return d; }
        public void Confirm(CombatActorToken target, uint sequence, byte index, uint health) { Confirms++; }
        public bool AddPeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status, float duration)
        { Statuses[(source,target,status)] = CombatPeriodicStatusState.Active; return true; }
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source, CombatActorToken target, ushort status)
            => Statuses.GetValueOrDefault((source,target,status));
        public void RemovePeriodicStatus(CombatActorToken source, CombatActorToken target, ushort status) => Statuses.Remove((source,target,status));
        public void PresentPeriodicTick(CombatActorToken target, uint amount, bool healing) { TickDisplays++; if (FailPresent) throw new InvalidOperationException("fixture presenter failure"); }
    }
    private Transport transport = null!;
    private CombatPeriodicResolutionService service = null!;
    private CombatPeriodicRequest request = null!;
    private readonly List<CombatResolutionResult> results = new();
    [SetUp]
    public void Setup()
    {
        transport = new(); results.Clear(); service = new(transport, results.Add);
        var world = Guid.NewGuid(); var source = new CombatActorToken(world,1,Guid.NewGuid(),1,1); var target = new CombatActorToken(world,1,Guid.NewGuid(),2,2);
        transport.Actors[source] = new(source,false,true,false,true,true,false,100000,100000,Vector3.Zero,0,1);
        transport.Actors[target] = new(target,false,false,true,true,true,false,100000,100000,Vector3.One,0,1);
        CombatPeriodicDefinitions.TryGet(16532,24,90,out var definition,out _);
        request = new(Guid.NewGuid(),source,target,definition!,new(CombatPeriodicDefinitions.GameVersion,"fixture",90,390,400,1900,1912,100,115,195,390,400,false,1.3m),
            450,24,new(true,"fixture complete unmodified"),new(16532,.6f,0,0,5,"fixture"),1);
    }
    [TearDown] public void Stop() => service.Dispose();
    private CombatResolutionResult Apply(CombatPeriodicRequest r, double now)
    { var plan = service.Prepare(r,out var result); Assert.That(plan,Is.Not.Null,result.Reason); return service.Apply(plan!,now); }

    [Test]public void UnresolvedPeriodicApplicationAcknowledgesWithoutDamageStatusOrFutureTicks()
    {
        transport.Admission=new(CombatDamageAdmissionState.Unresolved,"Uncalibrated periodic permission","periodic");
        var plan=service.Prepare(request,out _)!;var result=service.Apply(plan,0);service.Tick(20);
        Assert.That(result.State,Is.EqualTo("unsupported"));Assert.That(result.ResponseEmissionStarted,Is.True);
        Assert.That(transport.Actions,Has.Count.EqualTo(1));Assert.That(transport.Actions.Single().Targets!.Single().Effects!.Select(e=>e.Type),Is.EqualTo(new byte[]{27}));
        Assert.That(transport.Actors[request.Target].Health,Is.EqualTo(100000));Assert.That(transport.Statuses,Is.Empty);Assert.That(transport.TickDisplays,Is.Zero);
    }
    [Test]public void UnresolvedPeriodicTickConsumesReservationWithoutDamageOrAbilityReplay()
    {
        Apply(request,0);var health=transport.Actors[request.Target].Health;
        transport.Admission=new(CombatDamageAdmissionState.Unresolved,"Unknown tick semantics","tick");service.Tick(1);service.Tick(1);service.Tick(4);
        Assert.That(transport.Actors[request.Target].Health,Is.EqualTo(health));Assert.That(transport.TickDisplays,Is.Zero);Assert.That(transport.Actions,Has.Count.EqualTo(1));
        Assert.That(results.Count(r=>r.State=="unsupported"),Is.EqualTo(2));Assert.That(results.All(r=>r.State!="partial"),Is.True);
    }
    [Test]
    public void ApplicationIsSinglePacketWithInitialDamageStatusMarkerAndTicksNeverReplayIt()
    {
        var plan = service.Prepare(request,out _)!; Assert.That(transport.Actions,Is.Empty);
        var applied = service.Apply(plan,0); Assert.That(applied.State,Is.EqualTo("applied")); Assert.That(applied.AppliedDelta,Is.GreaterThan(0));
        Assert.That(transport.Actions.Single().Targets!.Single().Effects!.Select(e=>e.Type),Is.EqualTo(new byte[]{3,14,27}));
        Assert.That(service.Apply(plan,0),Is.EqualTo(applied)); Assert.That(service.NeedsRefresh(request.Source,request.Target,1871,1),Is.False);
        var hp = transport.Actors[request.Target].Health;
        service.Tick(1); service.Tick(1); service.Tick(4);
        Assert.That(transport.TickDisplays,Is.EqualTo(2)); Assert.That(transport.Actions.Count,Is.EqualTo(1)); Assert.That(transport.Confirms,Is.EqualTo(1));
        Assert.That(transport.Actors[request.Target].Health,Is.LessThan(hp));
        Assert.That(results.Count(r=>r.State=="tick-applied"),Is.EqualTo(2));
        Assert.That(results.Last().CalculationSteps!["tickAt"],Is.EqualTo(4)); Assert.That(results.Last().NativeValidated,Is.False);
    }
    [Test]
    public void RefreshPreservesPhaseReplacesOnlyMatchingSourceAndExpiryBacklogIsNotLost()
    {
        Apply(request,0); service.Tick(1);
        Apply(request with { ExecutionId=Guid.NewGuid(), PhaseOrigin=2 },2);
        var other = request.Source with { InstanceId=Guid.NewGuid(),EntityId=3,GameObjectId=3 };
        transport.Actors[other] = transport.Actors[request.Source] with { Token=other };
        Apply(request with { ExecutionId=Guid.NewGuid(),Source=other },2);
        service.Tick(4); Assert.That(transport.TickDisplays,Is.EqualTo(3));
        foreach(var key in transport.Statuses.Keys.ToArray()) transport.Statuses[key]=CombatPeriodicStatusState.Expired;
        service.Tick(40);
        Assert.That(transport.TickDisplays,Is.EqualTo(21));
        Assert.That(transport.Statuses,Is.Empty);
        service.Tick(41); Assert.That(transport.TickDisplays,Is.EqualTo(21));
    }
    [Test]
    public void DispelSourceLossAndPartialPresentationCannotReplayTicks()
    {
        Apply(request,0); transport.FailPresent=true; var hp=transport.Actors[request.Target].Health;
        service.Tick(1); Assert.That(results.Last().State,Is.EqualTo("partial")); Assert.That(transport.Actors[request.Target].Health,Is.LessThan(hp));
        service.Tick(4); Assert.That(transport.TickDisplays,Is.EqualTo(1));
        transport.FailPresent=false; Apply(request with { ExecutionId=Guid.NewGuid() },4);
        foreach(var key in transport.Statuses.Keys.ToArray()) transport.Statuses[key]=CombatPeriodicStatusState.Removed;
        service.Tick(7); Assert.That(transport.TickDisplays,Is.EqualTo(1));
        Apply(request with { ExecutionId=Guid.NewGuid() },7); transport.Actors.Remove(request.Source);
        service.Tick(10); Assert.That(transport.TickDisplays,Is.EqualTo(1));
    }
    [Test]
    public void FailedEmissionDoesNotAttachStatusAndDuplicatePlayerSequencePreservesResponseOwnership()
    {
        transport.ZeroSequence=true; var hp=transport.Actors[request.Target].Health;
        var failed=Apply(request,0); Assert.That(failed.State,Is.EqualTo("failed")); Assert.That(failed.ResponseEmissionStarted,Is.False); Assert.That(transport.Statuses,Is.Empty); Assert.That(transport.Actors[request.Target].Health,Is.EqualTo(hp));
        transport.ZeroSequence=false; transport.Actors[request.Source]=transport.Actors[request.Source] with { LocalPlayer=true };
        var player=request with { ExecutionId=Guid.NewGuid(),SourceSequence=9 };
        var result=Apply(player,1);
        Assert.That(service.Prepare(player with { ExecutionId=Guid.NewGuid() },out var duplicate),Is.Null);
        Assert.That(duplicate,Is.EqualTo(result)); Assert.That(duplicate.ResponseEmissionStarted,Is.True);
        transport.Actors.Remove(request.Target); transport.Ready=false;
        Assert.That(service.Prepare(player with { ExecutionId=Guid.NewGuid() },out duplicate),Is.Null);
        Assert.That(duplicate,Is.EqualTo(result)); Assert.That(duplicate.ResponseEmissionStarted,Is.True);
        Assert.That(service.Prepare(player with { PhaseOrigin=2 },out var conflict),Is.Null); Assert.That(conflict.State,Is.EqualTo("conflict"));
    }
    [Test]
    public void RepeatedProbeDoesNotConsumeCapacityAndUnsupportedModifiersOrRelationsAreRejected()
    {
        for(var i=0;i<17000;i++) Assert.That(service.Prepare(request with { ExecutionId=Guid.NewGuid() },out _),Is.Not.Null);
        Assert.That(Apply(request,0).State,Is.EqualTo("applied"));
        Assert.That(service.Prepare(request with { ExecutionId=Guid.NewGuid(),Modifiers=new(true,"unknown buff",ExtraDamageMultiplier:1.1m) },out _),Is.Null);
        transport.Actors[request.Target]=transport.Actors[request.Target] with { Hostile=false };
        Assert.That(service.Prepare(request with { ExecutionId=Guid.NewGuid() },out _),Is.Null);
    }
    [Test]
    public void DeliveryAndHealthBoundsAreRejectedBeforeEmissionOrTickMutation()
    {
        Assert.That(service.Prepare(request with { Delivery=request.Delivery with { SpellId=1 } },out _),Is.Null);
        Assert.That(service.Prepare(request with { Delivery=request.Delivery with { AnimationLock=11 } },out _),Is.Null);
        transport.Actors[request.Target]=transport.Actors[request.Target] with { MaxHealth=0 };
        Assert.That(service.Prepare(request,out _),Is.Null);
        transport.Actors[request.Target]=transport.Actors[request.Target] with { MaxHealth=100000 };
        Apply(request,0);
        transport.Actors[request.Target]=transport.Actors[request.Target] with { Health=100001 };
        service.Tick(1);
        Assert.That(transport.TickDisplays,Is.Zero); Assert.That(transport.Actors[request.Target].Health,Is.EqualTo(100001));
    }

    [Test]
    public void HotClampsHealingAndDisposeRemovesOnlyOwnedSourceStatuses()
    {
        CombatPeriodicDefinitions.TryGet(137,24,90,out var definition,out _);
        var hot=request with { Definition=definition!,Delivery=new(137,.6f,0,0,0,"fixture") };
        transport.Actors[request.Target]=transport.Actors[request.Target] with { Hostile=false,PartyMember=true,Health=99999 };
        Assert.That(Apply(hot,0).AppliedDelta,Is.Zero); service.Tick(1);
        Assert.That(results.Last().AppliedDelta,Is.EqualTo(1)); Assert.That(transport.Actions.Single().Targets!.Single().Effects!.Count,Is.EqualTo(2));
        service.Dispose(); Assert.That(transport.Statuses,Is.Empty); service.Tick(4); Assert.That(transport.TickDisplays,Is.EqualTo(1));
    }
}
