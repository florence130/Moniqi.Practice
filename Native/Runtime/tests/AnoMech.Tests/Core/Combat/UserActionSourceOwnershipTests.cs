using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using AnoMech.Core.UserActions.Jobs;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests.Core.Combat;

public sealed class UserActionSourceOwnershipTests
{
    [Test] public void AClaimedSourceJobSuppressesTheEarlierKitRouteEvenIfItsResponseLaterFails()
    {
        Assert.That(UserActions.UseKitOwner(true, false, true, true), Is.False);
        Assert.That(UserActions.UseKitOwner(true, false, true, false), Is.True, "Unowned jobs keep their existing kit path");
        Assert.That(UserActions.UseKitOwner(true, true, true, false), Is.False);
        Assert.That(UserActions.UseKitOwner(false, false, true, false), Is.False);
        Assert.That(UserActions.UseKitOwner(true, false, false, false), Is.False);
    }
    private sealed class Handler(Action run) : IUserActionHandler
    { public void OnAction(ActionType type, uint id, ulong target) => run(); }
    private sealed class Prepared(Func<PlayerActionResponseDisposition> commit) : IPreparedPlayerActionResponse
    { public PlayerActionResponseDisposition Commit() => commit(); }

    [TestCase(PlayerActionResponseDisposition.Owned)]
    [TestCase(PlayerActionResponseDisposition.Uncertain)]
    [TestCase(PlayerActionResponseDisposition.Fallback)]
    public void ExclusiveSourceCommitsOnceWithoutAnyLegacyStateMutation(PlayerActionResponseDisposition disposition)
    {
        var commits=0;var uncertain=0;
        var action=new PlayerAction(PlayerActionStep.Resolved,ActionType.Action,31,100,SourceSequence:12);
        UserActions.DispatchResponseHandlers(action,
            [new Handler(()=>Assert.Fail("A legacy job handler wrote before source commit")),new ComboHandler(),new Handler(()=>Assert.Fail("A legacy handler wrote after source commit"))],
            _=>true,new Prepared(()=>{commits++;return disposition;}),
            (_,_)=>Assert.Fail("Source-owned inputs must not fall back"),_=>uncertain++,true);
        Assert.That(commits,Is.EqualTo(1));
        Assert.That(uncertain,Is.EqualTo(disposition==PlayerActionResponseDisposition.Fallback?1:0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingOrThrowingSourceResponseNeverReplaysLegacy(bool throws)
    {
        var uncertain=0;
        IPreparedPlayerActionResponse? prepared=throws?new Prepared(()=>throw new InvalidOperationException("after-emission")):null;
        UserActions.DispatchResponseHandlers(new(PlayerActionStep.Resolved,ActionType.Action,31,100),
            [new Handler(()=>Assert.Fail("Legacy mutation after uncertain source input")),new ComboHandler()],_=>true,prepared,
            (_,_)=>Assert.Fail("Legacy response after uncertain source input"),_=>uncertain++,true);
        Assert.That(uncertain,Is.EqualTo(1));
    }

    [Test]
    public void PersistentOwnershipSuppressesAllLegacyResourceWritersButKeepsIndependentActions()
    {
        IUserActionHandler[] writers=[new JobActionHandler(),new CastTimeHandler(),new ComboHandler(),new TimedGaugeHandler(),new AutoAttackHandler(),
            new SamuraiStateHandler(),new BlackMageStateHandler(),new SummonerStateHandler(),new AstrologianStateHandler(),new MonkStateHandler(),
            new PictomancerStateHandler(),new DancerStateHandler(),new ViperStateHandler(),new NinjaStateHandler()];
        Assert.That(writers.All(UserActions.WritesJobState),Is.True);
        IUserActionHandler[] independent=[new SprintHandler(),new LimitBreakHandler(),new CastInterruptHandler(),new ResetHandler()];
        Assert.That(independent.Any(UserActions.WritesJobState),Is.False);
    }
}
