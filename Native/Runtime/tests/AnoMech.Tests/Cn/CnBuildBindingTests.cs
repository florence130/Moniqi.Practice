using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
        var channel = typeof(CnBuildBinding).Assembly.GetReferencedAssemblies().Single(a => a.Name == "FFXIVClientStructs")
            .Version?.ToString() == Build.Soil!.FfcsVersion ? "soil" : "blue";
        Assert.That(Failure(() => CnBuildBinding.ValidatePluginTarget(channel, null)), Is.EqualTo(CnBuildBinding.Mismatch.Version));
        Assert.That(Failure(() => CnBuildBinding.ValidatePluginTarget(channel == "blue" ? "soil" : "blue", null)),
            Is.EqualTo(CnBuildBinding.Mismatch.Plugin));
        Assert.That(CnBuildBinding.FailureOf(new InvalidOperationException("Other failure")), Is.Null);
    }

    [Test]
    public void RecognizesBothCompleteFrameworks()
    {
        var soil = Build.Soil!;
        Assert.That(soil, Is.Not.Null);
        Assert.That(CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, Build.FfcsSha256, Build.DalamudSha256), Is.EqualTo("blue"));
        foreach (var pair in Build.PreviousBlue!)
        {
            Assert.That(CnBuildBinding.Validate("ffxiv_dx11.exe", Build.ExecutableSha256, pair.FfcsSha256, pair.DalamudSha256), Is.EqualTo("blue"));
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
                Build.ExecutableSha256, soil.FfcsSha256, pair.DalamudSha256));
        }
        Assert.That(CnBuildBinding.Validate("FFXIV_DX11.EXE", Build.ExecutableSha256, soil.FfcsSha256.ToLowerInvariant(), soil.DalamudSha256), Is.EqualTo("soil"));
    }

    [Test]
    public void AcceptsVerifiedSoilPatchesWithoutTrustingTheAssemblyVersionAlone()
    {
        var builds = Build.SoilBuilds.ToArray();
        Assert.That(builds.Select(b => b.Release), Does.Contain("26-12-23-01"));
        Assert.That(builds.Select(b => b.Release), Does.Contain("26-12-23-02").And.Contain("26-12-24-01"));
        Assert.That(builds.Select(b => b.Release), Does.Contain("26-12-18-02").And.Contain("26-12-21-01"));
        foreach (var previous in Build.PreviousSoil ?? [])
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
                Build.ExecutableSha256, previous.FfcsSha256, previous.DalamudSha256));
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
            foreach (var other in builds.Where(other => other.FfcsSha256 != build.FfcsSha256))
                Assert.Throws<InvalidOperationException>(() => CnBuildBinding.Validate("ffxiv_dx11.exe",
                    Build.ExecutableSha256, other.FfcsSha256, build.DalamudSha256, host, structs));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReviewedHostsUseExactDependencyListsAndDistinguishMissingFiles(bool blue)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var names = new[] { "Lumina.dll", "Lumina.Excel.dll", "Dalamud.Bindings.ImGui.dll", "InteropGenerator.Runtime.dll" };
            var files = names.ToDictionary(name => name, name => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(name))));
            foreach (var name in names) File.WriteAllText(Path.Combine(root.FullName, name), name);
            var list = Path.Combine(root.FullName, "hashes.json");
            File.WriteAllText(list, JsonSerializer.Serialize(files), blue ? Encoding.Unicode : new UTF8Encoding(false));
            var digest = CnFrameworkPatch.Digest(list);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, null), Is.True);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, new string('0', 64), null), Is.False);
            using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, null), Is.False);
            var interop = Path.Combine(root.FullName, names[^1]);
            File.Delete(interop);
            var error = Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ReviewedDependencies(root.FullName, digest, null));
            Assert.That(CnBuildBinding.FailureOf(error!), Is.EqualTo(CnBuildBinding.Mismatch.Dependency));
            Assert.That(error!.GetBaseException(), Is.TypeOf<FileNotFoundException>());
            File.WriteAllText(interop, "damaged");
            error = Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ReviewedDependencies(root.FullName, digest, null));
            Assert.That(CnBuildBinding.FailureOf(error!), Is.EqualTo(CnBuildBinding.Mismatch.Dependency));
            File.Delete(list);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, null), Is.False);
            error = Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ReviewedDependencies(root.FullName, digest, new string('0', 64)));
            Assert.That(CnBuildBinding.FailureOf(error!), Is.EqualTo(CnBuildBinding.Mismatch.Dependency));
        }
        finally { root.Delete(true); }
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
        var channel = target.ToString() == Build.Soil!.DalamudVersion ? "soil" : "blue";
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, target));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, Version.Parse(Build.MinimumDalamudVersion)));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel,
            new Version(target.Major, target.Minor, target.Build, target.Revision - 1)));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel,
            new Version(target.Major, target.Minor, target.Build + 1, 0)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget(channel == "blue" ? "soil" : "blue", target));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget(channel, new Version(16, 0, 0, 0)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget("soil", new Version(0, 0, 0, 0)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget("blue", null));
    }

    [TestCase("blue")]
    [TestCase("soil")]
    public void OfficialPatchesMustPreserveTheChannelAndNativeVersionFamily(string channel)
    {
        var soil = channel == "soil" ? Build.Soil : null;
        var baseline = Version.Parse(soil?.DalamudVersion ?? Build.DalamudVersion);
        var structs = Version.Parse(soil?.FfcsVersion ?? Build.FfcsVersion);
        var lumina = Version.Parse(soil?.LuminaVersion ?? Build.LuminaVersion);
        var newer = new Version(baseline.Major, baseline.Minor, baseline.Build + 1, 0);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, baseline, structs, lumina), Is.True);
        var previous = new Version(baseline.Major, baseline.Minor, baseline.Build, baseline.Revision - 1);
        var priorStructs = new Version(structs.Major, structs.Minor, structs.Build, structs.Revision - 2);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, previous, priorStructs, lumina), Is.True);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, newer, priorStructs, lumina), Is.True);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, newer, structs, lumina), Is.True);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, new Version(15, 0, 3, 4), structs, lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, previous, new Version(7, 57, 0, 9568), lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, previous, new Version(7, 58, 1), lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, previous, priorStructs, new Version(0, 0, 0, 0)), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions("unknown", previous, priorStructs, lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, new Version(15, 0, 0, 0), structs, lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, new Version(16, 0, 0, 0), structs, lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, newer, new Version(7, 59, 1, 0), lumina), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, newer, structs, new Version(9, 0, 0, 0)), Is.False);
        Assert.That(CnFrameworkPatch.AcceptsVersions(channel, newer, null, lumina), Is.False);
    }

    [Test]
    public void PluginHostMemberReferencesResolveBeforeStartingPractice()
    {
        Assert.DoesNotThrow(() => CnBuildBinding.CheckReferences(typeof(CnBuildBinding).Assembly));
    }
}
