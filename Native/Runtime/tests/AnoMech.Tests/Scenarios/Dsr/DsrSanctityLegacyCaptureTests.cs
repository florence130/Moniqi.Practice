using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSanctityLegacyCaptureTests
{
    [TestCase(1)] [TestCase(19)] [TestCase(2026)] [TestCase(343446667)] [TestCase(8675309)]
    public void CaptureFrozenLegacyWholePhaseHazardStream(int seed)
    {
        var encounter=new DsrEncounter(seed){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};
        encounter.SelectPhase(Phase.P2Thordan);encounter.SetPaused(false);
        var observed=new HashSet<Hazard>();var lines=new List<string>();
        while(encounter.Time<197.1f)
        {
            encounter.Advance(.05f);
            foreach(var h in encounter.Hazards.Where(observed.Add))lines.Add(string.Join("|",h.ActionId,(int)h.Shape,h.ActorKey,h.TargetSlot,h.RequiredCount,h.MaxCount,
                F(h.Start),F(h.Resolve),F(h.Origin.X),F(h.Origin.Y),F(h.Facing),F(h.Radius),F(h.InnerRadius),F(h.HalfWidth),F(h.Length)));
        }
        var expected=new Dictionary<int,string>
        {
            [1]="3CCAF7A804CA726CAA5E8B923BA09DDEEF59F01657C26F91DEB72BE02EE256BB",
            [19]="A8FB65A654526C6B66804BF768BB3AFCBEA2F171BE169F6A9FD135A480BEB5A3",
            [2026]="7D05C34B908594CE20B306E7B8FAE43783A1CB0BD09FF3C2B0374AE9C5BE7E03",
            [343446667]="56D35E05CA04531372E4DB83EAF5FACB809E3F7CB587065DFC4C9AA1ECF352F5",
            [8675309]="EE0D5F3AD40644FC23C27049CF530025901BF006B14D966EC8BF13C6506B8BBB"
        };
        Assert.That(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",lines)))),Is.EqualTo(expected[seed]));
        Assert.That(observed.Any(h=>h.ActionId==25570),Is.True);Assert.That(observed.Any(h=>h.ActionId==25538),Is.True);
    }
    private static string F(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
}
