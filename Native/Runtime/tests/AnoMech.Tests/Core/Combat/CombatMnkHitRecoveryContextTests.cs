using System.Text.Json.Nodes;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatMnkHitRecoveryContextTests
{
    private static JsonObject Document()
    {
        using var stream=typeof(CombatMnkHitRecoveryContexts).Assembly.GetManifestResourceStream("Moniqi.Combat.MnkHitRecoveryContext.json")!;
        return JsonNode.Parse(stream)!.AsObject();
    }
    [Test]public void ReviewedUtilityStatusesCannotAdmitHealingModifiers()
    {
        var rules=CombatMnkHitRecoveryContexts.Embedded;
        foreach(ushort id in new ushort[]{107,108,109,110,1181,1182,2513,2687})Assert.That(rules.Allows(id),Is.True);
        foreach(ushort id in new ushort[]{0,84,102,1179,1180,1185,2621,2622,65000})Assert.That(rules.Allows(id),Is.False);
    }
    [TestCase("received-healing")][TestCase("outgoing-healing")][TestCase("max-health")][TestCase("unknown")]
    public void UnreviewedEffectCannotBecomeNeutral(string effect)
    {var doc=Document();doc["Statuses"]![0]!["Effect"]=effect;Assert.Throws<ArgumentException>(()=>new CombatMnkHitRecoveryContexts(doc.ToJsonString()));}
    [TestCase("Profile")][TestCase("GameVersion")][TestCase("SourceCommit")][TestCase("Basis")]
    public void SourceAndConfirmedParentBasisArePinned(string field)
    {var doc=Document();doc[field]="unknown";Assert.Throws<ArgumentException>(()=>new CombatMnkHitRecoveryContexts(doc.ToJsonString()));}
    [Test]public void EmptyAndDuplicateStatusesRequireAReviewedProfile()
    {
        var doc=Document();var rows=doc["Statuses"]!.AsArray();rows.Add(rows[0]!.DeepClone());
        Assert.Throws<ArgumentException>(()=>new CombatMnkHitRecoveryContexts(doc.ToJsonString()));
        doc["Statuses"]=new JsonArray();Assert.Throws<ArgumentException>(()=>new CombatMnkHitRecoveryContexts(doc.ToJsonString()));
    }
}
