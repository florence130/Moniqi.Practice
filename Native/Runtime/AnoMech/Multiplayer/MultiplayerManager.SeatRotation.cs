#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

// One private job clock on the seat owner's machine. Only simulation inputs cross the
// connection. No native actor, hit, HP, potency, cast time or target is accepted back.
internal sealed class SeatRotation : IDisposable
{
    private EmbeddedJobEngine? engine;
    private string? id;
    private int serial;
    internal int Expected(Guid stream) => stream == Stream ? serial + 1 : 1;
    private long lastGap;
    private Guid recoveringStream;
    private int recoverThrough;
    internal bool RequestGap(SeatInputsMessage batch, long now)
    {
        if (batch.Serial <= Expected(batch.Stream) || (lastGap != 0 && now - lastGap < 500)) return false;
        lastGap = now;
        recoveringStream = batch.Stream;
        recoverThrough = batch.Serial;
        return true;
    }
    private ulong lastState;
    private long lastAnswer;
    internal Guid Stream { get; private set; }
    private static readonly HashSet<string> Operations = new(StringComparer.Ordinal)
    {
        "create", "advance", "press", "sourceDeath", "sourceRevived", "cancelInput", "partySize", "partyEffects", "partyAction", "releaseTarget",
        "encounterTargetEffects", CombatEngineOperations.RestoreEncounterCharges, "settleDsrColor", "settlePainterCast", "partnerLost",
        "geometryDsrLeyLines", "confirmDsrLeyLines", "retireDsrLeyLines", "painterLandscape", "confirmedDamage",
        "confirmedAutoApplication", "confirmedBunshin", "confirmedShieldBreak", "confirmDeathDamage", "deathRecovery",
        "confirmDeathHealing", "confirmDeathProtection", "confirmedResurrection", "initializeResurrectionMana",
        "retireUnreleasedInputs", "mnkEarthDamage", "retireMnkBrotherhood", "retireAutoApplications",
        "auraGeometry", "fieldGeometry", "groundRecipients", "confirmGroundEffect", "confirmLayer", "breakLayer",
        "confirmDsrBenison", "conditionalDamage", "confirmConditionalHeal", "confirmedHitRecovery", "confirmedLinkedHealing",
        "confirmedPayloadRecovery", "confirmedWeaponRecovery", "receivedHealing", "registerConfirmedShield", "sourceHealingMagic",
        "retireAura", "retireConditionalHeal", "retireConditionalInput", "retireConfirmedShield", "retireDeathProtection",
        "retireDsrBenison", "retireField", "retireFriendlyLink", "retireGroundEffect", "retireHealingPayload", "retireLayer",
        "retirePetChannel", "retireVital", "vitalPlan"
    };
    internal static bool Replicated(string? op) => op != null && Operations.Contains(op);

    // Ignore continuous timer drift but invalidate as soon as a charge, proc, combo,
    // lock or resource changes. Row order is fixed by the versioned job catalog.
    internal static ulong Fingerprint(JsonElement state)
    {
        ulong hash = state.GetProperty("sourceCanAct").GetBoolean() ? 17UL : 19UL;
        void Mix(long v) => hash = unchecked((hash ^ (ulong)v) * 1099511628211UL);
        foreach (var row in state.GetProperty("resources").EnumerateArray())
        {
            Mix(BitConverter.DoubleToInt64Bits(row.GetProperty("value").GetDouble()));
            Mix(row.GetProperty("enabled").GetBoolean() ? 1 : 0);
        }
        foreach (var row in state.GetProperty("cooldowns").EnumerateArray()) Mix(row.GetProperty("stacks").GetInt32());
        return hash;
    }

    internal JsonElement Snapshot { get; private set; }
    internal SeatChoicesMessage? Apply(SeatInputsMessage batch, Guid owner, long now, bool assisted = true)
    {
        if (batch.Owner != owner || batch.Pull == Guid.Empty || batch.Stream == Guid.Empty ||
            batch.Inputs is not { Length: > 0 and <= 64 }) return null;
        if (batch.Stream != Stream)
        {
            if (batch.Serial != 1 || !batch.Inputs[0].GetProperty("op").ValueEquals("create")) return null;
            Dispose();
            Stream = batch.Stream;
            serial = 0;
            lastGap = 0;
            lastState = 0;
            id = batch.Inputs[0].GetProperty("id").GetString();
            if (id is not { Length: > 0 and <= 96 }) return null;
            // Seat replay owns an isolated interpreter just as the local combat model does.
            engine = Plugin.PracticeEngines?.Take() ?? new();
        }
        if (engine == null || batch.Serial != serial + 1) return null;
        serial = batch.Serial;
        JsonElement state = default;
        foreach (var input in batch.Inputs)
        {
            if (!input.GetProperty("id").ValueEquals(id) || !Replicated(input.GetProperty("op").GetString()))
                throw new InvalidOperationException("Unexpected seat operation.");
            var result = engine.Dispatch(input);
            if (result.TryGetProperty("state", out var nested)) state = nested;
            else if (result.TryGetProperty("sourceCanAct", out _)) state = result;
        }
        if (state.ValueKind != JsonValueKind.Object) return null;
        Snapshot = state;
        if (!assisted || !state.GetProperty("sourceCanAct").GetBoolean()) return null;
        // Do not spend the answer throttle on intermediate replay states.
        var caughtUp = recoveringStream == Stream;
        if (caughtUp)
        {
            if (serial < recoverThrough) return null;
            recoveringStream = Guid.Empty;
        }
        var hash = Fingerprint(state);
        if (!caughtUp && hash == lastState && now - lastAnswer < 350) return null;
        lastAnswer = now;
        lastState = hash;
        var keys = engine.Dispatch(new { op = "seatCandidates", id }).GetProperty("keys");
        return new(owner, batch.Pull, Stream, serial, hash, keys.EnumerateArray().Select(k => k.GetString()!).ToArray());
    }

    // Only called when the native recast mirror first binds a different job/session.
    internal IReadOnlyList<CombatJobModelAction> RecastButtons()
    {
        var rows = engine!.Dispatch(new { op = "actions", id }).GetProperty("actions");
        return rows.EnumerateArray().Where(row => row.GetProperty("id").ValueKind == JsonValueKind.Number)
            .Select(row => new CombatJobModelAction(row.GetProperty("key").GetString()!, row.GetProperty("id").GetUInt32(),
                false, 0, 0, 0, default, row.GetProperty("kind").GetString()!, CooldownKey: row.GetProperty("cdName").GetString(),
                SecondaryCooldownKey: row.GetProperty("secondaryCdName").GetString(), UnlockLevel: row.GetProperty("unlockLevel").GetInt32(),
                LevelResolvedKey: row.GetProperty("levelResolvedAction").GetString())).ToArray();
    }
    public void Dispose() { engine?.Dispose(); engine = null; Snapshot = default; Stream = Guid.Empty; }
}

public sealed partial class MultiplayerManager
{
    internal sealed class SeatFeed(Guid owner, Guid pull, string id)
    {
        internal readonly Guid Owner = owner, Pull = pull, Stream = Guid.NewGuid();
        internal readonly string Id = id;
        internal readonly List<JsonElement> Inputs = [];
        internal int Serial;
        internal long Sent, Received, LastResend;
        internal bool Stopped { get; private set; }
        private SeatChoicesMessage? choices;
        private int minimumSerial = 1;
        internal void DiscardChoices()
        {
            choices = null;
            minimumSerial = Serial + 1;
        }
        private const int MaxLag = 5;
        private const long MaxAgeMs = 550;
        private readonly long[] sentAt = new long[MaxLag + 1];
        private JsonElement fingerprintState;
        private ulong fingerprint;

        internal JsonElement Dispatch(EmbeddedJobEngine engine, object request)
        {
            if (Stopped) return engine.Dispatch(request);
            // EmbeddedJobEngine accepts an element directly. Only retain owned JSON for replay.
            var input = request is JsonElement element ? element : JsonSerializer.SerializeToElement(request);
            var result = engine.Dispatch(input);
            if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("op", out var op) || op.ValueEquals("actions") ||
                !input.TryGetProperty("id", out var key) || !key.ValueEquals(Id) ||
                !SeatRotation.Replicated(op.GetString())) return result;
            if (Inputs.Count >= 64)
            {
                Stopped = true;
                Inputs.Clear();
                choices = null;
            }
            else Inputs.Add(request is JsonElement ? input.Clone() : input);
            return result;
        }

        internal bool Accept(SeatChoicesMessage msg, long now, long lastHello = long.MinValue)
        {
            if (Stopped || msg.PeerId != Owner || msg.Pull != Pull || msg.Stream != Stream ||
                msg.Serial < minimumSerial || msg.Serial > Serial || msg.Serial < Serial - MaxLag ||
                sentAt[msg.Serial % sentAt.Length] < lastHello || now - sentAt[msg.Serial % sentAt.Length] is < 0 or > MaxAgeMs ||
                msg.Keys is not { Length: <= 128 } || msg.Keys.Any(k => k is not { Length: > 0 and <= 128 })) return false;
            minimumSerial = msg.Serial + 1;
            Received = now;
            choices = msg.Keys.Length == 0 ? null : msg;
            return choices != null;
        }

        internal string[]? Candidates(JsonElement state, long now, bool connected, long lastHello = long.MinValue)
        {
            if (!connected || Stopped)
            {
                choices = null;
                minimumSerial = Serial + 1;
                return null;
            }
            if (choices == null || Received < lastHello || choices.Serial < Serial - MaxLag || now < Received ||
                now - sentAt[choices.Serial % sentAt.Length] > MaxAgeMs) return null;
            // Snapshots are immutable. Repeated policy queries in one frame share the scan.
            if (!fingerprintState.Equals(state))
            {
                fingerprint = SeatRotation.Fingerprint(state);
                fingerprintState = state;
            }
            return choices.Fingerprint == fingerprint ? choices.Keys : null;
        }

        // A bounded private replay window keeps a dropped connection from blocking
        // the shared event stream. If it expires the host keeps selecting locally.
        private readonly Queue<SeatInputsMessage> history = new();
        internal SeatInputsMessage TakeBatch()
        {
            var batch = new SeatInputsMessage(Owner, Pull, Stream, ++Serial, Inputs.ToArray());
            sentAt[Serial % sentAt.Length] = Sent;
            Inputs.Clear();
            if (history.Count >= 96) history.Dequeue();
            history.Enqueue(batch);
            return batch;
        }
        internal IEnumerable<SeatInputsMessage> Replay(int from, long now)
        {
            if (Stopped || from < 1 || from > Serial) yield break;
            // Invalidate immediately, even when the replay is throttled or history has expired.
            choices = null;
            minimumSerial = Math.Max(minimumSerial, Serial);
            if (from <= Serial - history.Count ||
                (LastResend != 0 && now - LastResend < 500)) yield break;
            LastResend = now;
            foreach (var batch in history) if (batch.Serial >= from) yield return batch;
        }
    }
    private readonly Dictionary<PartyRole, SeatFeed> feeds = [];
    private readonly SeatRotation localRotation = new();

    internal Func<object, JsonElement> SeatDispatch(EmbeddedJobEngine engine, SimCharacter actor, string id)
    {
        if (!IsHost || !Session.Started || !SupportsSeatAi(currentRoomRun) || Session.PullId == Guid.Empty ||
            actor is not (SimPartyNpc or SimNetworkPuppet) || actor is not ISimPartyMember member ||
            !Session.ClaimedBy.TryGetValue(member.Role, out var owner) || owner == MyPeerId || OwnerCombat(owner) ||
            (actor is SimPartyNpc) != (UsesLiveSeat(owner) || DelegatedSeat(owner))) return engine.Dispatch;
        var feed = feeds[member.Role] = new(owner, Session.PullId, id);
        return request => feed.Dispatch(engine, request);
    }

    private void FlushSeatInputs()
    {
        foreach (var feed in feeds.Values)
        {
            if (feed.Stopped || feed.Pull != Session.PullId || feed.Inputs.Count == 0 || NowMs - feed.Sent < 100) continue;
            feed.Sent = NowMs;
            _ = Send(feed.TakeBatch());
        }
    }

    private void ReceiveSeatInputs(SeatInputsMessage batch)
    {
        if (localSeatReserved || PeerOwnsLocalCombat || !running || !Session.Started || !SupportsSeatAi(currentRoomRun) || batch.Pull != Session.PullId ||
            batch.Owner != MyPeerId || MyClaimedRole == null) return;
        if (localRotation.RequestGap(batch, NowMs))
        {
            _ = Send(new SeatChoicesMessage(MyPeerId, batch.Pull, batch.Stream, localRotation.Expected(batch.Stream), 0, []));
            return;
        }
        try
        {
            var expected = localRotation.Expected(batch.Stream);
            if (localRotation.Apply(batch, MyPeerId, NowMs, DelegatedSeat(MyPeerId)) is { } answer) _ = Send(answer);
            if (!PeerOwnsLocalCombat && batch.Serial == expected && localRotation.Expected(batch.Stream) == expected + 1 &&
                localRotation.Snapshot.ValueKind == JsonValueKind.Object && peerRunStarted &&
                Natives.UserActions is Core.UserActions.UserActions local)
                local.PresentPeerJob(localRotation.Snapshot, localRotation.RecastButtons);
        }
        catch (Exception error) { localRotation.Dispose(); DiagnosticLog.Warn($"[RoomCombat] local rotation stopped: {error.Message}"); }
    }

    internal int ReceivedSeatChoices { get; private set; }

    private void ReceiveChoices(SeatChoicesMessage msg)
    {
        if (!running || msg.Pull != Session.PullId || Session.RoleOf(msg.PeerId) is not { } role ||
            !feeds.TryGetValue(role, out var feed) || feed.Owner != msg.PeerId || feed.Stream != msg.Stream) return;
        if (msg.Keys is { Length: 0 } && msg.Fingerprint == 0)
        {
            foreach (var batch in feed.Replay(msg.Serial, NowMs)) _ = Send(batch);
            return;
        }
        if (DelegatedSeat(msg.PeerId) && feed.Accept(msg, NowMs, peerLastHelloMs.GetValueOrDefault(feed.Owner))) ReceivedSeatChoices++;
    }

    internal void BindSeatChoices(SimCharacter actor, CombatJobModelBridge model)
    {
        if (!IsHost || actor is not SimPartyNpc bot || !feeds.TryGetValue(bot.Role, out var feed) ||
            !model.Snapshot.GetProperty("id").ValueEquals(feed.Id)) return;
        model.SeatCandidates = state => feed.Candidates(state, NowMs,
            running && IsHost && IsConnected && feed.Pull == Session.PullId &&
            feeds.GetValueOrDefault(bot.Role) == feed && Session.ClaimedBy.GetValueOrDefault(bot.Role) == feed.Owner &&
            DelegatedSeat(feed.Owner) && !deferredLeaveMs.ContainsKey(feed.Owner) && !IsPeerStale(feed.Owner),
            peerLastHelloMs.GetValueOrDefault(feed.Owner));
    }
}
