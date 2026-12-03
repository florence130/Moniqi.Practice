using System.Text.Json.Nodes;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatDerivedRecoveryContextTests
{
    private static JsonObject Document()
    {
        using var stream=typeof(CombatDerivedRecoveryContexts).Assembly.GetManifestResourceStream("Moniqi.Combat.DerivedRecoveryContext.json")!;
        return JsonNode.Parse(stream)!.AsObject();
    }
    [Test]public void ReviewedStatusesAreOnlyAdmittedByTheirSpecificDerivedChannel()
    {
        var rules=CombatDerivedRecoveryContexts.Embedded;
        foreach(var row in Document()["Statuses"]!.AsArray())
        {
            var id=row!["StatusId"]!.GetValue<ushort>();Assert.That(rules.Allows(CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,id),Is.True);
            Assert.That(rules.Allows(CombatDerivedRecoveryChannel.Strict,id),Is.False);Assert.That(rules.Allows((CombatDerivedRecoveryChannel)999,id),Is.False);
        }
        foreach(ushort unknown in new ushort[]{0,84,2621,2622,65000})Assert.That(rules.Allows(CombatDerivedRecoveryChannel.ConfirmedPhysicalHit,unknown),Is.False);
    }
    [TestCase("received-healing")] [TestCase("outgoing-healing")] [TestCase("speed")] [TestCase("unknown")]
    public void UnreviewedModifierCannotBeAddedAsNeutral(string effect)
    {var d=Document();d["Statuses"]![0]!["Effects"]![0]=effect;Assert.Throws<ArgumentException>(()=>new CombatDerivedRecoveryContexts(d.ToJsonString()));}
    [TestCase("Profile")] [TestCase("PreviousProfile")] [TestCase("GameVersion")] [TestCase("SourceCommit")]
    [TestCase("Channel")] [TestCase("Basis")] [TestCase("Scaling")]
    public void VersionAndConfirmedBasisCannotBeReinterpreted(string field)
    {var d=Document();d[field]="unreviewed";Assert.Throws<ArgumentException>(()=>new CombatDerivedRecoveryContexts(d.ToJsonString()));}
    [Test]public void EmptyOrDuplicateStatusProfileIsRejected()
    {
        var d=Document();var rows=d["Statuses"]!.AsArray();rows.Add(rows[0]!.DeepClone());Assert.Throws<ArgumentException>(()=>new CombatDerivedRecoveryContexts(d.ToJsonString()));
        d["Statuses"]=new JsonArray();Assert.Throws<ArgumentException>(()=>new CombatDerivedRecoveryContexts(d.ToJsonString()));
    }
}
