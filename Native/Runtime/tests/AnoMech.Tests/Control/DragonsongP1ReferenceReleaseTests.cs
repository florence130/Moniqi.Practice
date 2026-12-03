using System.Text.Json;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [Test]
    public void P1ReferenceGlareCastReleaseAdvancesNextOriginalGcdBeforeItsDelayedDamage()
    {
        StartP1ReferenceHealer("WHM");
        var first=P6Fight.PlannedP1Support(game.World,source,out _).Single(e=>e.Step.ReferenceGcd==0);
        var firstCast=PrepareP6Support();
        Assert.That(firstCast?.Cast.ActionId,Is.EqualTo(25859));
        var gcd=firstCast!.Cast.RecastSeconds;
        var originalApplication=bridge.Actions(25859).Single(a=>a.Key=="GLARE_III").Availability.GetProperty("timeTillDamageApplication").GetDouble();
        var originalStart=P6Fight.LogTime(game.World)!.Value;
        Assert.That(BeginP6Support(firstCast),Is.True);
        AdvanceP6Pet(firstCast.Cast.CastSeconds+.01);
        Assert.That(ReleaseP6Support(firstCast),Is.True);
        Assert.Multiple(()=>
        {
            Assert.That(first.CastReleasedAt,Is.Not.Null);
            Assert.That(first.State,Is.EqualTo(DragonsongFight.P1SupportState.Pending),"An accepted cast end is not the delayed native effect receipt");
            Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Source==source.EntityId&&e.Effect.ActionId==25859),Is.False);
        });
        Assert.That(P6Fight.NextP1ReferenceGcd(game.World,source)!.Step.ReferenceGcd,Is.EqualTo(1),
            "Accepted cast release advances ordering before the actual effect, independently of whether that effect precedes the next GCD");
        float? actualEffect=null;
        while(P6Fight.LogTime(game.World)<originalStart+gcd+.04)
        {
            AdvanceP6Pet(.01);
            P6Fight.PlannedP1Support(game.World,source,out _);
            if(fake.BattleCharas.ActionEffects.Any(e=>e.Source==source.EntityId&&e.Effect.ActionId==25859))actualEffect??=P6Fight.LogTime(game.World);
        }
        Assert.That(P6Fight.LogTime(game.World),Is.LessThan(2.56));
        var next=PrepareP6Support();
        Assert.That(next?.Cast.ActionId,Is.EqualTo(16532),"The second original GCD must retain its original admission time");
        Assert.That(actualEffect-originalStart,Is.EqualTo(originalApplication).Within(.025),"Use original slidecast capture plus application, not nominal cast-end plus delay");
        Assert.That(first.State,Is.EqualTo(DragonsongFight.P1SupportState.CommandConfirmed));
        Assert.That(BeginP6Support(next!),Is.True);
        Assert.That(ReleaseP6Support(next!),Is.True);
        AdvanceP6Pet(.4);
        P6Fight.PlannedP1Support(game.World,source,out _);
        Assert.That(first.State,Is.EqualTo(DragonsongFight.P1SupportState.CommandConfirmed));
        Assert.That(first.ConfirmedAt,Is.GreaterThan(first.CastReleasedAt));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Source==source.EntityId&&e.Effect.ActionId==25859),Is.True);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new{gcd,originalStart,originalApplication,actualEffect,First=first.Step.Key,first.CastReleasedAt,first.ConfirmedAt,
            NextGcd=next!.Cast.ActionId,Plan=P6Fight.P1SupportSnapshot}));
    }

    [Test]
    public void P1ReferenceQueueRequiresItsExactCommittedInputAndKeepsDelayedEffectDiagnostics()
    {
        StartP1ReferenceHealer("WHM");
        var entry=P6Fight.PlannedP1Support(game.World,source,out _).Single(e=>e.Step.ReferenceGcd==0);
        var reservation=P6Fight.ReserveP1Support(game.World,entry,()=>true,boss)!;
        var committed=new HashSet<string>();var effect=false;
        P6Fight.ResolveP1Support(game.World,reservation,true,()=>effect,()=>false,
            released:()=>committed.Contains("this-original-source-sequence"));
        committed.Add("another-original-source-sequence");
        Assert.That(P6Fight.NextP1ReferenceGcd(game.World,source),Is.SameAs(entry));
        Assert.That(entry.CastReleasedAt,Is.Null);
        committed.Add("this-original-source-sequence");
        Assert.That(P6Fight.NextP1ReferenceGcd(game.World,source)!.Step.ReferenceGcd,Is.EqualTo(1));
        Assert.That(entry.State,Is.EqualTo(DragonsongFight.P1SupportState.Pending));
        Assert.That(entry.CastReleasedAt,Is.Not.Null);
        Assert.That(entry.ConfirmedAt,Is.Null);
        effect=true;
        P6Fight.PlannedP1Support(game.World,source,out _);
        Assert.That(entry.State,Is.EqualTo(DragonsongFight.P1SupportState.CommandConfirmed));
        Assert.That(entry.ConfirmedAt,Is.Not.Null);
    }
}
