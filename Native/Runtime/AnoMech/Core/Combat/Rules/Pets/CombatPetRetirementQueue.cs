#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat;

public sealed class CombatPetRetirementQueue(Func<int, CombatPetIdentity?> read, Action<int> destroy,
    Action<int> release, Func<nint> nativeContext)
{
    // A pending spawn may still arrive for a short time after its owner has gone away.
    private const int AbsentFrameLimit = 20;

    private sealed class Entry(CombatPetRetirementRequest request, nint context)
    {
        public readonly CombatPetRetirementRequest Request = request;
        public readonly nint Context = context;
        public int Frames;
        public bool Failed;
    }

    private readonly Dictionary<int, Entry> entries = [];
    public int Pending => entries.Count;
    public string? Failure { get; private set; }
    public bool HasOwner(uint owner) => entries.Values.Any(e => e.Request.OwnerEntityId == owner);

    public void Schedule(CombatPetRetirementRequest request)
    {
        if (request.Slot is < 0 or >= 100 || request.EntityId is 0 or 0xE0000000 ||
            request.OwnerEntityId is 0 or 0xE0000000 || request.ModelCharaId == 0)
            throw new ArgumentException("A reserved own pet slot and exact identity are required.");
        if (!entries.TryGetValue(request.Slot, out var previous))
            entries.Add(request.Slot, new(request, nativeContext()));
        else if (previous.Request != request)
            throw new InvalidOperationException("A pending pet slot has another retirement owner.");
    }

    public void Tick()
    {
        foreach (var (slot, entry) in entries.ToArray())
        {
            if (entry.Failed) continue;
            try
            {
                if (!ConfirmRetired(slot, entry)) continue;
                release(slot);
                entries.Remove(slot);
            }
            catch (Exception error)
            {
                entry.Failed = true;
                Failure = error.Message;
            }
        }
    }

    private bool ConfirmRetired(int slot, Entry entry)
    {
        if (entry.Context == 0 || nativeContext() != entry.Context)
            throw new InvalidOperationException("Native pet manager identity changed during reserved-slot retirement.");
        var actual = read(slot);
        if (actual == null) return ++entry.Frames >= AbsentFrameLimit;
        var expected = entry.Request;
        if (actual.EntityId != expected.EntityId || actual.OwnerEntityId != expected.OwnerEntityId ||
            actual.ModelCharaId != expected.ModelCharaId || actual.SubKind != 2)
            throw new InvalidOperationException("Reserved pet slot contains another native identity; no foreign actor was modified.");
        destroy(slot);
        if (read(slot) != null) throw new InvalidOperationException("Retired pet native absence did not read back.");
        return true;
    }
}
