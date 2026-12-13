using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class RunReportWireTests
{
    private static LastRunSnapshot Receive(RunReportMessage report, bool legacy = false)
    {
        var json = JsonSerializer.SerializeToNode<MpMessage>(report)!.AsObject();
        if (legacy)
        {
            json.Remove("Logs");
            json.Remove("LogsTruncated");
        }
        var inbox = new PeerBriefings();
        inbox.Begin("run", PartyRole.MainTank);
        return inbox.TakeReport((RunReportMessage)json.Deserialize<MpMessage>()!, PartyRole.MainTank)!;
    }

    [Test]
    public void KeepsNewestLogsAndPreservesWireWidths()
    {
        var report = RunReportMessage.From(new LastRunSnapshot { runId = "run", seconds = 80,
            logs = Enumerable.Range(0, 65).Select(i => new LastRunLog { time = i, role = -1, actionId = uint.MaxValue,
                action = new string('a', 200), target = "a\nb", kind = "hit", damage = 5000000000L }).ToArray() });
        Assert.That(report.Logs, Has.Length.EqualTo(64));
        var received = Receive(report);
        Assert.That(received.logsTruncated, Is.True);
        Assert.That(received.logs[0].time, Is.EqualTo(1));
        Assert.That(received.logs[^1].time, Is.EqualTo(64));
        Assert.That(received.logs[0].action, Has.Length.EqualTo(96));
        Assert.That(received.logs[0].target, Is.EqualTo("ab"));
        Assert.That(received.logs[0].role, Is.EqualTo(-1));
        Assert.That(received.logs[0].actionId, Is.EqualTo(uint.MaxValue));
        Assert.That(received.logs[0].damage, Is.EqualTo(5000000000L));
    }

    [Test]
    public void PreservesSourceFlagAndAcceptsOldReports()
    {
        var report = RunReportMessage.From(new LastRunSnapshot { runId = "run", logsTruncated = true });
        Assert.That(Receive(report).logsTruncated, Is.True);
        var old = Receive(report, true);
        Assert.That(old.logs, Is.Empty);
        Assert.That(old.logsTruncated, Is.False);
        var bad = Receive(report with { LogsTruncated = false, Logs = [new(0, 8, 0, "", "", "death", 0)] });
        Assert.That(bad.logs, Is.Empty);
        Assert.That(bad.logsTruncated, Is.True);
    }
}
