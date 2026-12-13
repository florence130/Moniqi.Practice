using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using AnoMech.Core.Native.Implementations.Interop;
using NUnit.Framework;

namespace AnoMech.Tests;

public class CnFrozenKeepaliveTests
{
    private long now;
    private CnFrozenKeepalive policy = null!;
    private Guid session;
    private const long Epoch = 7;
    private static readonly nint Sender = (nint)0x123400;

    [TestCase(true, true, 1, true)]
    [TestCase(true, false, 1, false)]
    [TestCase(false, true, 1, true)]
    [TestCase(false, false, 1, false)]
    [TestCase(true, true, 0, false)]
    public void ProfileChecksTheRunningImage(bool packageMatches, bool runningMatches, int opcode, bool accepted)
    {
        var image = new string('1', 64);
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            GameVersion = "2026.11.25.0000.0000", ExecutableSha256 = packageMatches ? image : new string('2', 64),
            FfcsSha256 = image, FfcsVersion = "1.0", DalamudSha256 = image,
            KeepaliveReference = new { GameVersion = "2026.11.03.0000.0000", ExecutableSha256 = image, Opcode = opcode, PacketContract = "cn-zoneup-48-v1" },
        });
        using var stream = new System.IO.MemoryStream(json);
        var reader = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(AnoMech.Cn.CnClientRelease));
        var release = (AnoMech.Cn.CnClientRelease)reader.ReadObject(stream)!;
        var runningImage = runningMatches ? image : new string('3', 64);
        var reason = release.LegacyZoneUnavailableReason(runningImage);
        Assert.That(reason, accepted ? Is.Null : Is.Not.Null);
    }

    [TestCase(null)]
    [TestCase("cn-zoneup-48-v2")]
    public void AnUnrecognizedPacketContractCannotEnableTheZone(string? packetContract)
    {
        var image = new string('1', 64);
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            GameVersion = "2026.11.25.0000.0000", ExecutableSha256 = image,
            FfcsSha256 = image, FfcsVersion = "1.0", DalamudSha256 = image,
            KeepaliveReference = new { GameVersion = "2026.11.25.0000.0000", ExecutableSha256 = image, Opcode = 134, PacketContract = packetContract },
        });
        using var stream = new System.IO.MemoryStream(json);
        var reader = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(AnoMech.Cn.CnClientRelease));
        var release = (AnoMech.Cn.CnClientRelease)reader.ReadObject(stream)!;
        Assert.That(release.LegacyZoneUnavailableReason(image), Is.Not.Null.And.Not.Empty);
    }
    [SetUp]
    public void CreatePolicy()
    {
        now = 1_000;
        policy = new CnFrozenKeepalive(() => now, 1_000);
        session = Guid.NewGuid();
        Assert.That(policy.SetObservationEpoch(Epoch), Is.True);
    }

    private static byte[] Descriptor(byte bodyFill = 0x33, uint clock = 123)
    {
        var bytes = new byte[CnFrozenKeepalive.Constants.DescriptorBytes];
        bytes.AsSpan(CnFrozenKeepalive.Constants.BodyOffset).Fill(bodyFill);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, CnFrozenKeepalive.Constants.Opcode);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), CnFrozenKeepalive.Constants.SerializedBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), clock);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 0);
        return bytes;
    }

    private void Begin(byte[]? baseline = null)
    {
        Assert.That(policy.ObserveOnline(Sender, Epoch, baseline ?? Descriptor(), true), Is.True);
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.True);
    }

    [Test]
    public void NoBaselineOrUnacceptedSendCanArmSession()
    {
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.False);
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(), false), Is.False);
        Assert.That(policy.HasBaseline, Is.False);
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.False);
    }

    [Test]
    public void EpochChangeInvalidatesAcceptedBaseline()
    {
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(), true), Is.True);
        Assert.That(policy.SetObservationEpoch(Epoch + 1), Is.True);
        Assert.That(policy.HasBaseline, Is.False);
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(), true), Is.False);
        Assert.That(policy.TryBeginSession(session, Epoch + 1, TimeSpan.FromSeconds(5), out _), Is.False);
    }

    [TestCase(6_001)]
    [TestCase(999)]
    public void StaleOrRegressedClockCannotArm(long current)
    {
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(), true), Is.True);
        now = current;
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.False);
        Assert.That(policy.SessionActive, Is.False);
    }

    [Test]
    public void ExactFreshnessBoundaryIsAccepted()
    {
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(), true), Is.True);
        now = 6_000;
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.True);
        Assert.That(policy.EndSession(session), Is.True);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(8)]
    [TestCase(40)]
    public void UnknownDescriptorShapeCannotBecomeBaseline(int changedOffset)
    {
        var descriptor = Descriptor();
        descriptor[changedOffset] ^= 1;
        Assert.That(policy.ObserveOnline(Sender, Epoch, descriptor, true), Is.False);
        Assert.That(policy.HasBaseline, Is.False);
    }

    [Test]
    public void WrongSizeOrSenderCannotBecomeBaseline()
    {
        Assert.That(policy.ObserveOnline(0, Epoch, Descriptor(), true), Is.False);
        Assert.That(policy.ObserveOnline(Sender, Epoch, new byte[63], true), Is.False);
        Assert.That(policy.ObserveOnline(Sender, Epoch, new byte[65], true), Is.False);
    }

    [Test]
    public void SnapshotAndPreparedPacketsAreIndependentOfAllLiveBodyChangesExceptClock()
    {
        var baseline = Descriptor(0x33, 123);
        var original = baseline.ToArray();
        Begin(baseline);
        baseline.AsSpan().Fill(0xFF);
        var live = Descriptor(0xAA, 456);
        var liveBefore = live.ToArray();
        Assert.That(policy.TryPrepare(session, Sender, live, out var packet), Is.True);
        using (packet!)
        {
            var bytes = packet!.Bytes.ToArray();
            Assert.That(bytes.AsSpan(32, 4).ToArray(), Is.EqualTo(live.AsSpan(32, 4).ToArray()));
            Assert.That(bytes.AsSpan(36, 28).ToArray(), Is.EqualTo(original.AsSpan(36, 28).ToArray()));
            Assert.That(live, Is.EqualTo(liveBefore));
            Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(bytes), Is.EqualTo(CnFrozenKeepalive.Constants.Opcode));
            Assert.That(BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)), Is.EqualTo(48));
        }
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void ActiveSessionCannotRecaptureSimulationCoordinatesOrChangeEpoch()
    {
        Begin();
        Assert.That(policy.ObserveOnline(Sender, Epoch, Descriptor(0xAA), true), Is.False);
        Assert.That(policy.SetObservationEpoch(Epoch + 1), Is.False);
        Assert.That(policy.TryBeginSession(Guid.NewGuid(), Epoch, TimeSpan.FromSeconds(5), out _), Is.False);
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void SenderChangeRevokesCurrentSession()
    {
        Begin();
        Assert.That(policy.TryPrepare(session, Sender + 1, Descriptor(), out _), Is.False);
        Assert.That(policy.IsRevoked, Is.True);
        Assert.That(policy.TryPrepare(session, Sender, Descriptor(), out _), Is.False);
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void ForeignSessionCannotPrepareRevokeOrClearOwnersState()
    {
        Begin();
        var foreign = Guid.NewGuid();
        Assert.That(policy.TryPrepare(foreign, Sender, Descriptor(), out _), Is.False);
        Assert.That(policy.Revoke(foreign), Is.False);
        Assert.That(policy.EndSession(foreign), Is.False);
        Assert.That(policy.IsRevoked, Is.False);
        Assert.That(policy.SessionActive, Is.True);
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void PinnedPacketLivesThroughSendAndPreventsSessionRelease()
    {
        Begin();
        Assert.That(policy.TryPrepare(session, Sender, Descriptor(), out var packet), Is.True);
        using (packet!)
        {
            var address = packet!.Address;
            GC.Collect();
            var copy = new byte[64];
            Marshal.Copy(address, copy, 0, copy.Length);
            Assert.That(copy, Is.EqualTo(packet.Bytes.ToArray()));
            Assert.That(policy.EndSession(session), Is.False);
            Assert.That(policy.PreparedPackets, Is.EqualTo(1));
        }
        packet!.Dispose();
        Assert.That(policy.PreparedPackets, Is.Zero);
        Assert.Throws<ObjectDisposedException>(() => _ = packet.Address);
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void ReentrantSendPacketsAreDistinctAndCannotBeRewrittenByLaterPreparation()
    {
        Begin();
        Assert.That(policy.TryPrepare(session, Sender, Descriptor(clock: 111), out var first), Is.True);
        Assert.That(policy.TryPrepare(session, Sender, Descriptor(clock: 222), out var second), Is.True);
        using (first!) using (second!)
        {
            Assert.That(first!.Address, Is.Not.EqualTo(second!.Address));
            Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(first.Bytes.Slice(32)), Is.EqualTo(111));
            Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(second.Bytes.Slice(32)), Is.EqualTo(222));
        }
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void PreparedPacketCountIsBoundedAndRevocationStillAllowsRelease()
    {
        Begin();
        var packets = new List<CnFrozenKeepalive.PreparedPacket>();
        try
        {
            for (var i = 0; i < CnFrozenKeepalive.Constants.MaxPreparedPackets; i++)
            {
                Assert.That(policy.TryPrepare(session, Sender, Descriptor(), out var packet), Is.True);
                packets.Add(packet!);
            }
            Assert.That(policy.TryPrepare(session, Sender, Descriptor(), out _), Is.False);
            Assert.That(policy.Revoke(session), Is.True);
            Assert.That(policy.TryPrepare(session, Sender, Descriptor(), out _), Is.False);
            Assert.That(policy.EndSession(session), Is.False);
        }
        finally { foreach (var packet in packets) packet.Dispose(); }
        Assert.That(policy.EndSession(session), Is.True);
    }

    [Test]
    public void AnotherSessionRequiresFreshOnlineObservation()
    {
        Begin();
        Assert.That(policy.EndSession(session), Is.True);
        session = Guid.NewGuid();
        Assert.That(policy.TryBeginSession(session, Epoch, TimeSpan.FromSeconds(5), out _), Is.False);
        Assert.That(policy.HasBaseline, Is.False);
        Begin();
        Assert.That(policy.EndSession(session), Is.True);
    }
}
