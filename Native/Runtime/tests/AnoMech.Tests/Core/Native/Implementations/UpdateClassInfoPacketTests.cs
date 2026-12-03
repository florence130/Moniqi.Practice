using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AnoMech.Core.Native.Implementations.Pointers;
using NUnit.Framework;

namespace AnoMech.Tests.Core.Native.Implementations;

[TestFixture]
public sealed class UpdateClassInfoPacketTests
{
    [Test]
    public void ExperienceRetainsAllFourBytesBesideRestedExperience()
    {
        var packet = new UpdateClassInfoPacket { ClassJobId = 28, CurrentLevel = 90, ClassJobLevel = 90,
            ClassJobExp = 123456789, BaseRestedExperience = 987654321 };
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref packet, 1));
        Assert.That(bytes.Length, Is.EqualTo(16));
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(8, 4)), Is.EqualTo(123456789u));
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(12, 4)), Is.EqualTo(987654321u));
    }
}
