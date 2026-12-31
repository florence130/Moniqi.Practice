using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPartnerBindingTests
{
    private readonly Guid world = Guid.NewGuid();
    private CombatActorToken Actor(uint entity, long generation = 1) => new(world, generation, Guid.NewGuid(), entity, entity);

    [Test]
    public void NoDefaultOrPredictedPartnerEscapesBeforeAConfirmedSelection()
    {
        var owner = Actor(1);
        var selected = Actor(2);
        var binding = new CombatPartnerBinding(owner, _ => true);
        binding.CaptureInput("before");
        Assert.That(binding.RecipientFor("before"), Is.Null);
        binding.ConfirmSelection("closed", selected);
        binding.CaptureInput("after");
        Assert.That(binding.RecipientFor("after"), Is.EqualTo(selected));
        Assert.That(binding.RecipientFor("before"), Is.Null);
    }
    [Test]
    public void EndingAndSwitchingInvalidateDelayedEffectsWithoutMovingThemToTheNewPartner()
    {
        var owner = Actor(1);
        var first = Actor(2);
        var second = Actor(3);
        var binding = new CombatPartnerBinding(owner, _ => true);
        binding.ConfirmSelection("closed", first);
        binding.CaptureInput("finish");
        binding.ConfirmSelection("ending", null);
        Assert.That(binding.RecipientFor("finish"), Is.Null);
        binding.ConfirmSelection("switch", second);
        Assert.That(binding.RecipientFor("finish"), Is.Null);
        binding.CaptureInput("new-finish");
        Assert.That(binding.RecipientFor("new-finish"), Is.EqualTo(second));
    }
    [Test]
    public void DiscardingAnUnsubmittedActionKeepsThePartnerAndOtherPendingActions()
    {
        var first = Actor(2);
        var second = Actor(3);
        var binding = new CombatPartnerBinding(Actor(1), _ => true);
        binding.ConfirmSelection("closed", first);
        binding.CaptureInput("sent");
        binding.CaptureInput("invalid");
        binding.DiscardInput("invalid");
        Assert.That(binding.RecipientFor("invalid"), Is.Null);
        Assert.That(binding.RecipientFor("sent"), Is.EqualTo(first));
        Assert.That(binding.Partner, Is.EqualTo(first));
        binding.ConfirmSelection("switch", second);
        binding.CaptureInput("invalid");
        Assert.That(binding.RecipientFor("invalid"), Is.EqualTo(second));
        Assert.That(binding.RecipientFor("sent"), Is.Null);
    }

    [Test]
    public void AReusedEntityIdCannotBecomeTheFormerPartner()
    {
        var owner = Actor(1);
        var original = Actor(2);
        var replacement = Actor(2);
        var roster = new HashSet<CombatActorToken> { original };
        var binding = new CombatPartnerBinding(owner, roster.Contains);
        binding.ConfirmSelection("closed", original);
        binding.CaptureInput("devilment");
        roster.Clear();
        roster.Add(replacement);
        Assert.That(binding.ValidatePresence(), Is.True);
        Assert.That(binding.RecipientFor("devilment"), Is.Null);
        binding.CaptureInput("later");
        Assert.That(binding.RecipientFor("later"), Is.Null);
    }
    [Test]
    public void ARepeatedConfirmationCannotRestoreAnEndedBindingOrChangeItsTarget()
    {
        var owner = Actor(1);
        var selected = Actor(2);
        var binding = new CombatPartnerBinding(owner, _ => true);
        binding.ConfirmSelection("closed", selected);
        binding.ConfirmSelection("ending", null);
        binding.ConfirmSelection("closed", selected);
        Assert.That(binding.Partner, Is.Null);
        Assert.Throws<InvalidOperationException>(() => binding.ConfirmSelection("closed", Actor(3)));
    }
    [Test]
    public void SelectionRejectsSelfForeignGenerationAndNonpartyActorsAtomically()
    {
        var owner = Actor(1);
        var selected = Actor(2);
        var binding = new CombatPartnerBinding(owner, token => token == selected);
        binding.ConfirmSelection("closed", selected);
        var revision = binding.Revision;
        foreach (var rejected in new[] { owner, Actor(3, 2), Actor(4) })
            Assert.Throws<InvalidOperationException>(() => binding.ConfirmSelection("bad", rejected));
        Assert.That(binding.Partner, Is.EqualTo(selected));
        Assert.That(binding.Revision, Is.EqualTo(revision));
    }
}
