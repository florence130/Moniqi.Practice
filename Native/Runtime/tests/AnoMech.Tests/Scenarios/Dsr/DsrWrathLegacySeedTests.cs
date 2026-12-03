using System.Security.Cryptography;
using System.Text;
using AnoMech.Scenarios.Dsr.Rules;
namespace AnoMech.Tests;
public sealed class DsrWrathLegacySeedTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(73)] [TestCase(2026)] [TestCase(343446667)]
    public void LegacyWholePhaseSourceSeedSignatureIsUnchanged(int seed)
    {
        var e=new DsrEncounter(seed){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P5Thordan);e.SetPaused(false);
        var known=new HashSet<Hazard>();var all=new List<Hazard>();
        while(e.Time<138.6f){e.Advance(.05f);foreach(var h in e.Hazards.Where(known.Add))all.Add(h);}
        var data=string.Join(";",all.Select(h=>FormattableString.Invariant($"{h.ActionId}|{h.Shape}|{h.Start:R}|{h.Resolve:R}|{h.TargetSlot}|{h.Origin.X:R}|{h.Origin.Y:R}|{h.Facing:R}|{h.Radius:R}|{h.InnerRadius:R}|{h.Length:R}|{h.HalfWidth:R}")))+"#"+string.Join(",",e.Party.Select(p=>$"{p.Slot}:{p.Doom}:{p.Pair}:{p.ChainBearing}"));
        var signature=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
        TestContext.Progress.WriteLine($"LEGACY={seed}:{signature}");
        var expected=seed switch{1=>"5B656A219DE2CCF0574A9D20DAC115F44344F6F9FC310F2FA94EBC1D1ACB5309",7=>"26F7A161885FFE04E699ED12BE92D48E26111FD5A28A7E8668C24A8A76BD3369",19=>"9283BF58DB0B76BD28533BD9142BE9D2FEFF5C15123F57102A94DE4F39E16957",73=>"A1503D2E91EB26DA9F29DB9F25FD010E27D990B211C956DCC45652FFC6C86D15",2026=>"F65FC7B3F54CBA34FEB4C170E4CF26F595390A476FAE4B1944C29979B894E800",343446667=>"7E31E46B3FDE80C4AA757DD67D7374F1AE214E2CC54ADBD9B2683402814661BC",_=>throw new ArgumentOutOfRangeException(nameof(seed))};
        Assert.That(signature,Is.EqualTo(expected),"Exact frozen51 full P5 Legacy hazard/target/clock/chain signature");
    }
}
