using System;
using System.Linq;
using AnoMech.Cn;
using NUnit.Framework;

namespace AnoMech.Tests.Cn;

[TestFixture]
public sealed class CnBuildBindingTests
{
    private static readonly CnClientRelease Build = CnClientRelease.Current;

    [Test]
    public void InitializationCanDistinguishBindingFailuresWithoutCopyingExceptionText()
    {
        var bad = new string('0', 64);
        static CnBuildBinding.Mismatch? Failure(TestDelegate validate) =>
            CnBuildBinding.FailureOf(Assert.Throws<InvalidOperationException>(validate)!);
        Assert.That(Failure(() => CnBuildBinding.Validate("ffxiv_dx11.exe", bad, Build.FfcsSha256, Build.DalamudSha256)),
            Is.EqualTo(CnBuildBinding.Mismatch.Game));
        Assert.That(Failure(() => CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, Build.FfcsSha256, bad)),
            Is.EqualTo(CnBuildBinding.Mismatch.Framework));
        Assert.That(Failure(() => CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, bad, Build.DalamudSha256)),
            Is.EqualTo(CnBuildBinding.Mismatch.Structs));
        Assert.That(Failure(() => CnBuildBinding.ValidatePluginTarget("blue", null)), Is.EqualTo(CnBuildBinding.Mismatch.Plugin));
        Assert.That(CnBuildBinding.FailureOf(new InvalidOperationException("Other failure")), Is.Null);
    }

    [Test]
    public void RecognizesBothCompleteFrameworks()
    {
        var soil = Build.Soil!;
        Assert.That(soil, Is.Not.Null);
        Assert.That(CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, Build.FfcsSha256, Build.DalamudSha256), Is.EqualTo("blue"));
        Assert.That(CnBuildBinding.Validate("FFXIV_DX11.EXE", Build.ExecutableSha256, soil.FfcsSha256.ToLowerInvariant(), soil.DalamudSha256), Is.EqualTo("soil"));
    }

    [Test]
    public void AcceptsVerifiedSoilPatchesWithoutTrustingTheAssemblyVersionAlone()
    {
        var builds = Build.SoilBuilds.ToArray();
        Assert.That(builds.Select(b => b.Release), Does.Contain("26-12-18-02").And.Contain("26-12-21-01"));
        Assert.That(builds.Select(b => b.Release).Distinct().Count(), Is.EqualTo(builds.Length));
        foreach (var build in builds)
        {
            var host = Version.Parse(build.DalamudVersion);
            var structs = Version.Parse(build.FfcsVersion);
            Assert.That(CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256,
                build.FfcsSha256, build.DalamudSha256, host, structs), Is.EqualTo("soil"));
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
                Build.ExecutableSha256, Build.FfcsSha256, build.DalamudSha256, host, structs));
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
                Build.ExecutableSha256, build.FfcsSha256, new string('0', 64), host, structs));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RejectsMixedOrUnverifiedComponents(bool useSoil)
    {
        var soil = Build.Soil!;
        var dalamud = useSoil ? soil.DalamudSha256 : Build.DalamudSha256;
        var structs = useSoil ? soil.FfcsSha256 : Build.FfcsSha256;
        var foreign = useSoil ? Build.FfcsSha256 : soil.FfcsSha256;
        var unknown = new string('0', 64);
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, foreign, dalamud));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, unknown, dalamud));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, structs, unknown));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe", unknown, structs, dalamud));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("other.exe", Build.ExecutableSha256, structs, dalamud));
    }

    [Test]
    public void SameAssemblyVersionDoesNotAuthorizeAnotherFrameworkFile()
    {
        var target = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Dalamud").Version!;
        var isSoil = target.ToString() == Build.Soil!.DalamudVersion;
        var structs = isSoil ? Build.Soil.FfcsSha256 : Build.FfcsSha256;
        var failure = Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
            Build.ExecutableSha256, structs, new string('0', 64), target, new Version(7, 58, 1, 9792)));
        Assert.That(failure!.Message, Does.Contain($"已加载 Dalamud {target}").And.Contain("文件校验")
            .And.Contain(isSoil ? Build.Soil.Release : "蓝月"));
    }

    [Test]
    public void RejectsAPluginBuiltForTheOtherLoader()
    {
        var target = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "Dalamud").Version!;
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget("blue", target));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget("soil", new Version(0, 0, 0, 0)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget("blue", null));
    }
}
