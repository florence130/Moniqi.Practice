using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Pointers;

namespace AnoMech.Tests.Core.Native;

public sealed class PracticeGaugeRestorationTests
{
    [Test]
    public void ScholarRestorationChecksItsFiveFieldsWithoutOtherJobsUnionResidue()
    {
        var saved=new byte[ActorGaugePacket.ValuesLength];
        var live=new byte[ActorGaugePacket.ValuesLength];
        Array.Fill(live,(byte)29,5,live.Length-5);
        Assert.That(PracticeJobOverride.GaugePacketMatches(28,saved,live),Is.True);
        for(var i=0;i<5;i++)
        {
            live[i]=1;
            Assert.That(PracticeJobOverride.GaugePacketMatches(28,saved,live),Is.False,$"Scholar field byte {i}");
            live[i]=0;
        }
    }

    [Test]
    public void AllStandardGaugeLayoutsRetainEveryDeclaredPayloadField()
    {
        foreach(var job in CombatJobCatalog.Jobs)
        {
            var mask=PracticeJobOverride.GaugePacketMask(job.JobId);
            Assert.That(mask.Any(b=>b!=0),Is.True,job.Key);
            var saved=new byte[ActorGaugePacket.ValuesLength];var live=new byte[saved.Length];
            for(var i=0;i<mask.Length;i++)
            {
                live[i]=1;
                Assert.That(PracticeJobOverride.GaugePacketMatches(job.JobId,saved,live),Is.EqualTo(mask[i]==0),$"{job.Key} byte {i}");
                live[i]=0;
            }
            Assert.That(PracticeJobOverride.GaugePacketMatches(job.JobId,saved,live.AsSpan(1)),Is.False);
        }
    }
}
