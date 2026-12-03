using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;
using AnoMech.Control;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("delay")] [TestCase("profile")] [TestCase("snapshot")]
    public void SmnAutoRejectsCorruptedTimingBeforeNativeEmissionOrDamage(string corrupt)
    {
        fake.BattleCharas.Player.ClassJob=27;transport.TryBind(game.Player!,out var player);
        var attributes=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(27));var stats=attributes.HitAttributes;
        var observed=new ObserveTransport(transport);var changed=false;
        JsonElement Dispatch(object request)
        {
            var result=engine.Dispatch(request);var node=JsonNode.Parse(result.GetRawText())!;
            if(node is JsonObject obj&&obj["events"] is JsonArray events)
                foreach(var emitted in events)
                    if(emitted?["args"] is JsonArray args&&args.Count>0&&args[0] is JsonObject payload&&payload["smnAutoApplication"] is JsonObject tag)
                    {
                        if(corrupt=="delay")tag["delay"]=0;
                        else if(corrupt=="profile")tag["profile"]="unknown";
                        else payload["snapshotTime"]=0;
                        changed=true;
                    }
            return JsonSerializer.SerializeToElement(node);
        }
        var model=new CombatJobModelBridge(Dispatch,observed,id=>new(id,100,5),results.Add,"smn-corrupted-clock","SMN",player!,attributes.Numeric,DirectFormula.CasterDamage,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},
            nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,hitSettlement:new(CombatHitSettlement.Level90,stats,()=>new(.999m,.999m,1),Timeline:new(attributes),
                SmnAutoApplicationProfileId:"cn-2026.10.06-smn-auto-application90-v1"));
        bridges.Add(model);model.SetFriendlyParty([player!]);
        Assert.That(model.Press("SUMMON_BAHAMUT","summon",[target],nativeSequence:50),Is.True);
        model.Advance(1);var before=enemy.Health;results.Clear();observed.Emitted.Clear();
        model.Advance(3.189);
        Assert.That(changed,Is.True);
        Assert.That(model.Faulted,Is.True);
        Assert.That(model.Failure,Is.Not.Empty);
        Assert.That(enemy.Health,Is.EqualTo(before));
        Assert.That(observed.Emitted,Is.Empty);
        Assert.That(results.Any(r=>r.State=="applied"),Is.False);
    }

    [TestCase(false,false)] [TestCase(true,false)] [TestCase(true,true)]
    public void SmnAutoHpWaitsForTheSelectedApplicationClock(bool selected,bool numeric)
    {
        fake.BattleCharas.Player.ClassJob=27;transport.TryBind(game.Player!,out var player);
        var attributes=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(27));var stats=attributes.HitAttributes;
        var observed=new ObserveTransport(transport);
        var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,5),results.Add,"smn-application","SMN",player!,attributes.Numeric,DirectFormula.CasterDamage,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},
            nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,hitSettlement:new(CombatHitSettlement.Level90,stats,()=>new(.999m,.999m,1),Timeline:new(attributes),
                SmnAutoApplicationProfileId:selected?"cn-2026.10.06-smn-auto-application90-v1":null,
                PetProfileId:numeric?CombatSmnPetSettlement.Level90:null,PetRoll:numeric?()=>new(.999m,.999m,1):null));
        bridges.Add(model);model.SetFriendlyParty([player!]);
        Assert.That(model.Press("SUMMON_BAHAMUT","summon",[target],nativeSequence:50),Is.True);
        model.Advance(1);var before=enemy.Health;results.Clear();observed.Emitted.Clear();
        model.Advance(2.164);
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(results.Count(r=>r.ActionId==7428),Is.EqualTo(selected?0:1));
        Assert.That(enemy.Health==before,Is.EqualTo(selected));
        model.Advance(1.025);
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(results.Count(r=>r.ActionId==7428&&r.State=="applied"),Is.EqualTo(1));
        Assert.That(enemy.Health,Is.LessThan(before));
        Assert.That(observed.Emitted.Count(e=>e.ActionId==7428),Is.EqualTo(1));
        var receipt=results.Single(r=>r.ActionId==7428);
        if(!selected){Assert.That(receipt.CalculationSteps,Is.Null);return;}
        Assert.That(receipt.CalculationSteps!["snapshotTime"],Is.EqualTo(3.163m).Within(.000001m));
        Assert.That(receipt.CalculationSteps["applicationTime"],Is.EqualTo(4.188m).Within(.000001m));
        Assert.That(receipt.CalculationSteps["smnAutoApplicationDelay"],Is.EqualTo(1.025m));
        Assert.That(receipt.CalculationSteps.ContainsKey("variance"),Is.EqualTo(numeric));
        if(numeric)
        {
            Assert.That(receipt.FormulaRevision,Is.EqualTo(CombatSmnPetSettlement.Revision));
            Assert.That(receipt.NominalAmount,Is.EqualTo(3428));
            Assert.That(receipt.HealthBefore-receipt.HealthAfter,Is.EqualTo(3428));
            Assert.That(model.SettledPetHits,Is.EqualTo(1));
        }
        using var runtime=new ClientCombatRuntime(game);
        var retained=(Queue<CombatResolutionResult>)typeof(ClientCombatRuntime).GetField("results",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(runtime)!;
        retained.Enqueue(receipt);
        var view=runtime.Capture().events.Single();
        Assert.That(view.hasNumericEvidence,Is.EqualTo(numeric));
        Assert.That(view.snapshotTime,Is.EqualTo(3.163).Within(.000001));
        Assert.That(view.applicationTime,Is.EqualTo(4.188).Within(.000001));
        if(numeric)Assert.That(view.calibration,Does.StartWith(CombatSmnPetSettlement.Level90));
        else Assert.That(view.calibration,Is.EqualTo("source-normalized-reference-unvalidated"));
    }
}
