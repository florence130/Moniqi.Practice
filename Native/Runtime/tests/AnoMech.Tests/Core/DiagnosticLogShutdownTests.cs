using AnoMech.Core;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class DiagnosticLogShutdownTests
{
    [Test]
    public void ShutdownReleasesRunBufferAndForcedCaptureEvenWithoutDiskWriter()
    {
        DiagnosticLog.ForcePersist = true;
        DiagnosticLog.LogSnapshot("capture", "last run");
        Assert.That(DiagnosticLog.Snapshot(), Is.Not.Empty);
        DiagnosticLog.Shutdown();
        DiagnosticLog.Shutdown();
        Assert.That(DiagnosticLog.Snapshot(), Is.Empty);
        Assert.That(DiagnosticLog.ForcePersist, Is.False);
    }
}
