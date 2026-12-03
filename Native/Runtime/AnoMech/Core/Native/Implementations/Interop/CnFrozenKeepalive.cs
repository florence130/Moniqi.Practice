using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AnoMech.Core.Native.Implementations.Interop;

internal sealed class CnFrozenKeepalive
{
    internal static class Constants
    {
        public const uint Opcode = 0x368; // client 2026.11.03 (was 0x89 on 2026.10.06); read from the ZoneUp signature
        public const int DescriptorBytes = 64;
        public const int BodyOffset = 32;
        public const int BodyBytes = 32;
        public const ulong SerializedBytes = 48;
        public const int MaxPreparedPackets = 16;
    }

    private readonly object sync = new();
    private readonly Func<long> now;
    private readonly long frequency;
    private long epoch;
    private long capturedAt;
    private nint observedSender;
    private byte[]? latestBody;
    private byte[]? frozenBody;
    private Guid activeSession;
    private nint activeSender;
    private bool revoked;
    private int preparedPackets;

    public CnFrozenKeepalive() : this(Stopwatch.GetTimestamp, Stopwatch.Frequency) { }

    internal CnFrozenKeepalive(Func<long> now, long frequency)
    {
        this.now = now ?? throw new ArgumentNullException(nameof(now));
        if (frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        this.frequency = frequency;
    }

    public bool HasBaseline { get { lock (sync) return latestBody != null; } }
    public long BaselineCapturedAt { get { lock (sync) return capturedAt; } }
    public bool SessionActive { get { lock (sync) return activeSession != Guid.Empty; } }
    public bool IsRevoked { get { lock (sync) return revoked; } }
    public int PreparedPackets { get { lock (sync) return preparedPackets; } }

    // The framework owns the association with the real player, inn and connection lifetime.
    public bool SetObservationEpoch(long currentEpoch)
    {
        lock (sync)
        {
            if (currentEpoch <= 0 || activeSession != Guid.Empty) return false;
            if (epoch == currentEpoch) return true;
            epoch = currentEpoch;
            ClearBaseline();
            return true;
        }
    }

    public bool ObserveOnline(nint sender, long currentEpoch, ReadOnlySpan<byte> descriptor, bool originalAccepted)
    {
        lock (sync)
        {
            if (!originalAccepted || activeSession != Guid.Empty || epoch <= 0 || currentEpoch != epoch
                || sender == 0 || !MatchesShape(descriptor)) return false;
            var timestamp = now();
            if (timestamp < 0 || (latestBody != null && timestamp < capturedAt))
            {
                ClearBaseline();
                return false;
            }
            latestBody = descriptor.Slice(Constants.BodyOffset, Constants.BodyBytes).ToArray();
            observedSender = sender;
            capturedAt = timestamp;
            return true;
        }
    }

    public bool TryBeginSession(Guid session, long currentEpoch, TimeSpan maxAge, out string reason)
    {
        lock (sync)
        {
            reason = "";
            if (session == Guid.Empty || activeSession != Guid.Empty || preparedPackets != 0)
                return Reject("A new session identity and no active session are required.", out reason);
            if (currentEpoch != epoch || epoch <= 0 || latestBody == null || observedSender == 0)
                return Reject("No accepted online keepalive belongs to this observation epoch.", out reason);
            var timestamp = now();
            if (maxAge <= TimeSpan.Zero || timestamp < capturedAt
                || (decimal)(timestamp - capturedAt) / frequency > (decimal)maxAge.TotalSeconds)
                return Reject("The pre-session keepalive baseline is stale or its clock regressed.", out reason);
            frozenBody = (byte[])latestBody.Clone();
            activeSender = observedSender;
            activeSession = session;
            revoked = false;
            return true;
        }
    }

    public bool TryPrepare(Guid session, nint sender, ReadOnlySpan<byte> liveDescriptor, out PreparedPacket? packet)
    {
        lock (sync)
        {
            packet = null;
            if (session == Guid.Empty || session != activeSession || revoked || frozenBody == null
                || preparedPackets >= Constants.MaxPreparedPackets) return false;
            if (sender == 0 || sender != activeSender)
            {
                revoked = true;
                return false;
            }
            if (!MatchesShape(liveDescriptor)) return false;
            var owned = new byte[Constants.DescriptorBytes];
            BinaryPrimitives.WriteUInt32LittleEndian(owned, Constants.Opcode);
            BinaryPrimitives.WriteUInt64LittleEndian(owned.AsSpan(8), Constants.SerializedBytes);
            frozenBody.CopyTo(owned.AsSpan(Constants.BodyOffset));
            liveDescriptor.Slice(Constants.BodyOffset, sizeof(uint)).CopyTo(owned.AsSpan(Constants.BodyOffset));
            packet = new PreparedPacket(this, owned);
            preparedPackets++;
            return true;
        }
    }

    public bool Revoke(Guid session)
    {
        lock (sync)
        {
            if (session == Guid.Empty || session != activeSession) return false;
            revoked = true;
            return true;
        }
    }

    public bool EndSession(Guid session)
    {
        lock (sync)
        {
            if (session == Guid.Empty || session != activeSession || preparedPackets != 0) return false;
            if (frozenBody != null) Array.Clear(frozenBody);
            frozenBody = null;
            activeSession = Guid.Empty;
            activeSender = 0;
            revoked = false;
            ClearBaseline();
            return true;
        }
    }

    private void ClearBaseline()
    {
        if (latestBody != null) Array.Clear(latestBody);
        latestBody = null;
        observedSender = 0;
        capturedAt = 0;
    }

    private void ReleasePacket()
    {
        lock (sync) preparedPackets--;
    }

    private static bool Reject(string message, out string reason) { reason = message; return false; }

    private static bool MatchesShape(ReadOnlySpan<byte> descriptor) => descriptor.Length == Constants.DescriptorBytes
        && BinaryPrimitives.ReadUInt32LittleEndian(descriptor) == Constants.Opcode
        && BinaryPrimitives.ReadUInt64LittleEndian(descriptor.Slice(8)) == Constants.SerializedBytes
        && BinaryPrimitives.ReadUInt32LittleEndian(descriptor.Slice(Constants.BodyOffset + 8)) == 0;

    internal sealed class PreparedPacket : IDisposable
    {
        private readonly object sync = new();
        private CnFrozenKeepalive? owner;
        private readonly byte[] bytes;
        private GCHandle pin;

        internal PreparedPacket(CnFrozenKeepalive owner, byte[] bytes)
        {
            this.owner = owner;
            this.bytes = bytes;
            pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        }

        public nint Address
        {
            get { lock (sync) { ObjectDisposedException.ThrowIf(owner == null, this); return pin.AddrOfPinnedObject(); } }
        }

        public ReadOnlySpan<byte> Bytes
        {
            get { lock (sync) { ObjectDisposedException.ThrowIf(owner == null, this); return bytes; } }
        }

        // The exact lower sender copies the body synchronously or declines without retaining this buffer.
        public void Dispose()
        {
            CnFrozenKeepalive? previous;
            lock (sync)
            {
                previous = owner;
                if (previous == null) return;
                owner = null;
                pin.Free();
                Array.Clear(bytes);
            }
            previous.ReleasePacket();
        }
    }
}
