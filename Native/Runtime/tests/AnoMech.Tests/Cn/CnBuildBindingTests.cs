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
    public void PatchCoversOnlyIndependentlyVerifiedPluginLayouts()
    {
        var current = new string('A', 64);
        var previous = new string('B', 64);
        var patch = CnFrameworkPatch.Decode(JsonSerializer.SerializeToUtf8Bytes(new
            { NativeLayout = current, VerifiedLayouts = new[] { previous } }))!;
        Assert.That(patch.Covers(current), Is.True);
        Assert.That(patch.Covers(previous), Is.True);
        Assert.That(patch.Covers(new string('C', 64)), Is.False);
        var legacy = CnFrameworkPatch.Decode(JsonSerializer.SerializeToUtf8Bytes(new { NativeLayout = previous }))!;
        Assert.That(legacy.Covers(previous), Is.True);
        Assert.That(legacy.Covers(current), Is.False);
    }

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
        var channel = CnBuildBinding.PluginChannel;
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
    public void LocalHostRequiresBothLoadedLibrariesAndAllDependencies(bool blue)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var files = new[] { "Lumina.dll", "Lumina.Excel.dll", "Dalamud.Bindings.ImGui.dll", "InteropGenerator.Runtime.dll",
                "Dalamud.dll", "FFXIVClientStructs.dll" }.ToDictionary(name => name,
                    name => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(name))));
            foreach (var name in files.Keys) File.WriteAllText(Path.Combine(root.FullName, name), name);
            var encoding = blue ? Encoding.Unicode : Encoding.UTF8;
            byte[] Manifest() => encoding.GetPreamble().Concat(encoding.GetBytes(JsonSerializer.Serialize(files))).ToArray();
            Assert.That(CnBuildBinding.MatchesManifest(root.FullName, Manifest(), true), Is.True);
            var library = Path.Combine(root.FullName, "FFXIVClientStructs.dll");
            File.WriteAllText(library, "mixed");
            var error = Assert.Throws<InvalidOperationException>(() => CnBuildBinding.MatchesManifest(root.FullName, Manifest(), true));
            Assert.That(CnBuildBinding.FailureOf(error!), Is.EqualTo(CnBuildBinding.Mismatch.Dependency));
            files.Remove("FFXIVClientStructs.dll");
            Assert.That(CnBuildBinding.MatchesManifest(root.FullName, Manifest(), true), Is.False);
            Assert.That(CnBuildBinding.MatchesManifest(root.FullName, Manifest(), false), Is.True);
        }
        finally { root.Delete(true); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ReviewedHostsUseExactDependencyListsAndDistinguishMissingFiles(bool blue)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var names = new[] { "Lumina.dll", "Lumina.Excel.dll", "Dalamud.Bindings.ImGui.dll", "Dalamud.dll",
                "FFXIVClientStructs.dll", "InteropGenerator.Runtime.dll" };
            var files = names.ToDictionary(name => name, name => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(name))));
            foreach (var name in names) File.WriteAllText(Path.Combine(root.FullName, name), name);
            var list = Path.Combine(root.FullName, "hashes.json");
            File.WriteAllText(list, JsonSerializer.Serialize(files), blue ? Encoding.Unicode : new UTF8Encoding(false));
            var digest = CnFrameworkPatch.Digest(list);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, null), Is.True);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, new string('0', 64), null), Is.False);
            var host = Path.Combine(root.FullName, "Dalamud.dll");
            File.WriteAllText(host, "mixed update");
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ReviewedDependencies(root.FullName, digest, null));
            File.WriteAllText(host, "Dalamud.dll");
            var lumina = Path.Combine(root.FullName, names[0]);
            var previous = CnFrameworkPatch.Digest(lumina);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, previous), Is.True);
            File.WriteAllText(lumina, "republished");
            Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ReviewedDependencies(root.FullName, digest, previous));
            files[names[0]] = Convert.ToHexString(MD5.HashData(File.ReadAllBytes(lumina)));
            File.WriteAllText(list, JsonSerializer.Serialize(files), blue ? Encoding.Unicode : new UTF8Encoding(false));
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, previous), Is.False);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, CnFrameworkPatch.Digest(list), previous), Is.False);
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, CnFrameworkPatch.Digest(list),
                CnFrameworkPatch.Digest(lumina)), Is.True);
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
            Assert.That(CnBuildBinding.ReviewedDependencies(root.FullName, digest, previous), Is.False);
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
        var channel = CnBuildBinding.PluginChannel;
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, target));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, Version.Parse(Build.MinimumDalamudVersion)));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel,
            Version.Parse(Build.DalamudVersion)));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel,
            new Version(target.Major, target.Minor, target.Build + 1, 0)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget(channel == "blue" ? "soil" : "blue", target));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, new Version(16, 0, 0, 0)));
        Assert.DoesNotThrow(() => CnBuildBinding.ValidatePluginTarget(channel, new Version(15, 0, 3, 4)));
        Assert.Throws<InvalidOperationException>(() => CnBuildBinding.ValidatePluginTarget(channel, null));
    }

    [TestCase("https://github.com/ottercorp/Dalamud", "blue")]
    [TestCase("https://github.com/Dalamud-DailyRoutines/Dalamud.git/", "soil")]
    [TestCase("https://example.invalid/ottercorp/Dalamud", null)]
    [TestCase(null, null)]
    public void PublisherMetadataDistinguishesForksIndependentlyOfVersion(string? url, string? channel)
    {
        Assert.That(CnBuildBinding.RepositoryChannel(url), Is.EqualTo(channel));
    }

    [Test]
    public void PluginHostMemberReferencesResolveBeforeStartingPractice()
    {
        Assert.DoesNotThrow(() => CnBuildBinding.CheckReferences(typeof(CnBuildBinding).Assembly));
    }
}
