using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatFriendlyLinkBindingTests
{
    private readonly Guid world=Guid.NewGuid();
    private CombatActorToken Actor(uint entity,long generation=1)=>new(world,generation,Guid.NewGuid(),entity,entity);
    [Test] public void PreparingDoesNotInventARecipientAndOnlyTheConfirmedSelectionBecomesCurrent()
    {
        var owner=Actor(1);var target=Actor(2);var binding=new CombatFriendlyLinkBinding(owner,_=>true,true);
        var selected=binding.Prepare("select",target);Assert.That(binding.Recipient(selected.Instance),Is.Null);
        Assert.That(binding.Confirm("select",selected.Instance),Is.EqualTo(selected));
        Assert.That(binding.Recipient(selected.Instance),Is.EqualTo(target));
    }
    [Test] public void SelfIsExplicitlyPermittedAndAConfirmedSwitchInvalidatesTheFormerInstance()
    {
        var owner=Actor(1);var target=Actor(2);var binding=new CombatFriendlyLinkBinding(owner,_=>true,true);
        var first=binding.Prepare("self",owner);binding.Confirm(first.Sequence,first.Instance);
        var second=binding.Prepare("party",target);Assert.That(binding.Recipient(first.Instance),Is.EqualTo(owner));
        binding.Confirm(second.Sequence,second.Instance);
        Assert.That(binding.Recipient(first.Instance),Is.Null);Assert.That(binding.Recipient(second.Instance),Is.EqualTo(target));
        binding.Confirm(first.Sequence,first.Instance);Assert.That(binding.Recipient(second.Instance),Is.EqualTo(target));
    }
    [Test] public void DeathAndEntityReuseRetireTheOriginalInstanceWithoutRebinding()
    {
        var owner=Actor(1);var target=Actor(2);var replacement=Actor(2);var alive=new HashSet<CombatActorToken>{owner,target};
        var binding=new CombatFriendlyLinkBinding(owner,alive.Contains,true);var input=binding.Prepare("select",target);binding.Confirm(input.Sequence,input.Instance);
        alive.Remove(target);alive.Add(replacement);
        Assert.That(binding.ValidatePresence(),Is.EqualTo(input));Assert.That(binding.Recipient(input.Instance),Is.Null);
        binding.Confirm(input.Sequence,input.Instance);Assert.That(binding.Current,Is.Null);
    }
    [Test] public void ChangedTargetForeignGenerationAndUnownedActorsAreRejectedBeforeMutation()
    {
        var owner=Actor(1);var target=Actor(2);var binding=new CombatFriendlyLinkBinding(owner,t=>t==owner||t==target,true);
        var input=binding.Prepare("select",target);
        Assert.Throws<InvalidOperationException>(()=>binding.Prepare("select",owner));
        Assert.Throws<InvalidOperationException>(()=>binding.Prepare("foreign",Actor(3,2)));
        Assert.Throws<InvalidOperationException>(()=>binding.Prepare("unowned",Actor(4)));
        Assert.That(binding.Current,Is.Null);binding.Confirm(input.Sequence,input.Instance);
        Assert.That(binding.Current,Is.EqualTo(input));
    }
    [Test] public void SourceDeathAndRetirementCannotBeUndoneByAReplayedReceipt()
    {
        var owner=Actor(1);var target=Actor(2);var alive=new HashSet<CombatActorToken>{owner,target};
        var binding=new CombatFriendlyLinkBinding(owner,alive.Contains,true);var input=binding.Prepare("select",target);binding.Confirm(input.Sequence,input.Instance);
        alive.Remove(owner);Assert.That(binding.ValidatePresence(),Is.EqualTo(input));alive.Add(owner);
        binding.Confirm(input.Sequence,input.Instance);Assert.That(binding.Current,Is.Null);
    }
}
