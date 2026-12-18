using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

// Used by the offline executable and the regression fixture. The caller has no action, movement,
// world-edit or stage-selection API. Only this host advances its private fake client.
internal sealed class FruOfflineParty : IDisposable
{
    internal const float FrameSeconds = .04f;
    private static int active;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly NativesState previousNatives = new();
    private readonly CultureInfo previousCulture = CultureInfo.CurrentCulture;
    private readonly bool previousAuto = DebugBotControl.Enabled;
    private readonly (string Name, object? Value)[] previousServices =
    [
        (nameof(Plugin.Framework), Plugin.Framework), (nameof(Plugin.Game), Plugin.Game),
        (nameof(Plugin.Config), Plugin.Config), (nameof(Plugin.Log), Plugin.Log),
        (nameof(Plugin.ChatGui), Plugin.ChatGui), (nameof(Plugin.ToastGui), Plugin.ToastGui),
        (nameof(Plugin.PluginInterface), Plugin.PluginInterface)
    ];
    private readonly FakeGame fake = FakeGame.Create();
    private readonly List<FruRecordedInput> inputs = [];
    private readonly FruCheckpointBuild build;
    private readonly int seed;
    private Game game = null!;
    private FruEncounterScenario scenario = null!;
    private bool disposed;
    private string? refused;
    private ushort sequence;
    private (Vector3 Position, float Rotation, Vector2? Direction, Vector3? Destination, float Speed, float Tolerance) lastPose;
    private (Vector3, float, Vector2?, Vector3?, float, float) PlayerPose() => (fake.BattleCharas.Player.Position,
        fake.BattleCharas.Player.Rotation, fake.PlayerInput.SteerDirection, fake.PlayerInput.SteerDestination,
        fake.PlayerInput.SteerSpeed, fake.PlayerInput.SteerTolerance);
    private readonly List<int> readbacks = [];
    private JsonElement observedWorld;

    private FruOfflineParty(int seed, FruCheckpointBuild build)
    {
        this.seed = seed;
        this.build = build;
        previousNatives.Capture();
    }

    internal int Frame { get; private set; }
    internal Guid Epoch => game.World.DamageContext.RunEpoch;
    internal EdenPhase Phase => scenario.CombatPhase;
    internal bool Stopped => game.Paused || Phase == EdenPhase.Wipe || scenario.CanComplete;

    internal static FruOfflineParty Start(int seed) => Open(seed, FruCheckpointBuild.Current());

    private static FruOfflineParty Open(int seed, FruCheckpointBuild build)
    {
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            throw new InvalidOperationException("Close the current offline world before opening another.");
        FruOfflineParty? session = null;
        try
        {
            if (Natives.BattleCharas is not (null or FakeBattleCharas))
                throw new InvalidOperationException("Eden checkpoints require an isolated offline host.");
            session = new(seed, build);
            session.Initialize();
            return session;
        }
        catch
        {
            if (session != null) session.Dispose(); else Volatile.Write(ref active, 0);
            throw;
        }
    }

    private void Initialize()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        new DalamudServices().InstallNullServices();
        fake.Activate();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        if (!CombatGear100.TryStats(35, out var stats)) throw new InvalidDataException("Missing the level 100 red mage profile.");
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10_000;
        game = new();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DebugBotControl.Enabled = true;
        var duty = new FruControlDuty(game, developmentEntry: true);
        ControlOutcome? entry = null;
        duty.Enter(result => entry = result);
        fake.Framework.RunPending();
        if (entry?.Succeeded != true) throw new InvalidOperationException(entry?.Message ?? "Offline Eden zone entry failed.");
        entry = null;
        duty.Start(FruCheckpointData.FullEntry, seed, result => entry = result);
        Frame = 1;
        fake.Frame(FrameSeconds, game.Tick);
        if (entry?.Succeeded != true || game.ActiveScenario is not FruEncounterScenario encounter ||
            !encounter.PartyPreparation || encounter.StartingPhase != EdenPhase.Fatebreaker || FruPartyCombat.Of(game) == null)
            throw new InvalidOperationException(entry?.Message ?? "Offline full-party entry failed.");
        scenario = encounter;
        FruPartyCombat.Of(game)!.RequestPlayerInput = AutoInput;
        fake.UserActions.Acted += ManualAction;
        lastPose = PlayerPose();
    }

    private void ManualAction(PlayerAction _) => refused = "Manual action history cannot be saved as an automatic Eden pull.";

    private void CheckHistory()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("Use the offline world on its owning thread.");
        if (!DebugBotControl.Enabled || fake.PlayerInput.MovementInputActive || lastPose != PlayerPose())
            refused ??= "Manual movement or player control prevents saving this automatic Eden pull.";
        if (game.GodMode || game.EventTimeScale != 1 || game.ActiveScenario != scenario || FruPartyCombat.Of(game)?.RequestPlayerInput != AutoInput ||
            Natives.BattleCharas != fake.BattleCharas || Plugin.Game != game)
            refused ??= "The offline run configuration or automatic driver changed.";
        if (refused != null) throw new InvalidOperationException(refused);
    }

    private bool AutoInput(uint action, SimPlayer player, SimCharacter target, float cast)
    {
        var driver = FruPartyCombat.Of(game)!;
        var targetKey = target is ISimPartyMember member ? member.Role.ToString() :
            target is SimEnemy enemy ? $"{Phase}/{enemy.BNpcBaseId}/{enemy.EntityId:X8}" : throw new InvalidDataException("Unknown offline input target.");
        var accepted = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, action, target.GameObjectId.Id, cast, checked(++sequence));
        inputs.Add(new(Frame, "request", action, targetKey, accepted.SourceSequence, cast));
        driver.AcceptPlayer(accepted);
        void Release()
        {
            var result = driver.ReleasePlayer(accepted with { Step = PlayerActionStep.Resolved });
            inputs.Add(new(Frame, result.ToString(), action, targetKey, accepted.SourceSequence, cast));
        }
        if (cast > 0) game.Events.AddUnowned(cast, Release); else Release();
        return true;
    }

    internal void Advance(int frames)
    {
        CheckHistory();
        if (frames < 0 || frames > FruCheckpointData.LastFrame - Frame) throw new ArgumentOutOfRangeException(nameof(frames));
        try
        {
            for (int n = 0; n < frames && !Stopped; n++)
            {
                Frame++;
                fake.Frame(FrameSeconds, game.Tick);
                lastPose = PlayerPose();
                CheckHistory();
            }
        }
        catch { refused ??= "The offline frame did not finish successfully."; throw; }
    }

    private JsonElement CaptureWorld()
    {
        object Actor(SimCharacter actor) => new
        {
            actor.EntityId, actor.Health, actor.MaxHealth, actor.Dead, actor.Proxy!.Mana, actor.Proxy.MaxMana,
            actor.Position.X, actor.Position.Y, actor.Position.Z, actor.Rotation,
            destination = actor.MoveDestination is { } d ? new[] { d.X, d.Y, d.Z } : null,
            cast = actor.Casting.IsCasting ? new { actor.Casting.ActionId, actor.Casting.Progress, actor.Casting.Total,
                target = actor.Casting.TargetId?.Id } : null,
            statuses = actor.ActiveStatuses.OrderBy(s => s.StatusId).ThenBy(s => s.SourceObject.Id).Select(s => new
                { s.StatusId, source = s.SourceObject.Id, s.Stacks, s.RemainingTime }), actor.ConfirmedShieldHp
        };
        // Read the same transport that spends the shields on the next boss hit. Execution GUIDs are
        // local to one world. Preserve which layers share an application by numbering that group.
        if (game.World.PrepareEnemyDamageAbsorption?.Target is not OwnedWorldCombatTransport transport ||
            game.World.PrepareEnemyDamageAbsorption != transport.PrepareEncounterShieldAbsorption)
            throw new InvalidOperationException("The Eden shield ledger is unavailable.");
        var groups = new Dictionary<Guid, int>();
        var layers = transport.CaptureExactShields().Select(x => JsonSerializer.SerializeToElement(x))
            .OrderBy(l => l.GetProperty("TargetEntityId").GetUInt32()).ThenBy(l => l.GetProperty("StatusId").GetUInt32())
            .ThenBy(l => l.GetProperty("SourceEntityId").GetUInt32()).Select(l =>
            {
                var id = l.GetProperty("OriginalBarrierExecution").GetGuid();
                if (!groups.TryGetValue(id, out int group)) groups[id] = group = groups.Count;
                return new { source = l.GetProperty("SourceEntityId"), target = l.GetProperty("TargetEntityId"),
                    status = l.GetProperty("StatusId"), remaining = l.GetProperty("RemainingHp"), expiry = l.GetProperty("Expiry"), group };
            }).ToArray();
        return JsonSerializer.SerializeToElement(new
        {
            Frame, phase = Phase.ToString(), scenario.PartyPreparation, scenario.CanComplete, status = game.Status.ToString(),
            game.Events.Elapsed, game.Events.LastDue, game.World.DamageContext.Generation, playerRequests = FruPartyCombat.Of(game)!.AcceptedPlayerRequests,
            party = game.World.Party.FilledSlots().Select(s => new { seat = s.role.ToString(), job = s.member.Proxy!.ClassJob, actor = Actor(s.member) }),
            enemies = game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).OrderBy(e => e.EntityId)
                .Select(e => new { e.BNpcBaseId, e.Targetable, actor = Actor(e) }),
            damageTargets = scenario.DamageTargets.Select(e => e.EntityId), layers, limit = Natives.LimitBreak.Read()
        });
    }

    private string TraceHash()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var r in fake.Timeline.Rows.Where(r => r["kind"] is "cast" or "ability" or "impact" or "status_gain" or "status_lose" or "spawn" or "despawn"))
        {
            string[] fields = [r["t"], r["kind"], r["actor"], r["id"], r["target"], r.GetValueOrDefault("targets", ""), r["detail"]];
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(fields));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal FruCheckpointData Capture()
    {
        CheckHistory();
        ObserveWorld();
        return new(FruCheckpointData.Version, FruCheckpointData.FullEntry, build, seed, Frame, readbacks.ToArray(), inputs.ToArray(), TraceHash(), observedWorld);
    }

    // The normal shield readback also expires due layers. Reproduce earlier save/read boundaries
    // when a resumed run is saved again, including the original expiry and HUD notifications.
    private void ObserveWorld()
    {
        if (readbacks.Count > 0 && readbacks[^1] == Frame) return;
        observedWorld = CaptureWorld();
        readbacks.Add(Frame);
    }

    internal void Save(string path) => Capture().Write(path);

    internal static FruOfflineParty Load(string path)
    {
        var saved = FruCheckpointData.Read(path);
        var currentBuild = FruCheckpointBuild.Current();
        if (currentBuild != saved.Build) throw new InvalidDataException("Eden checkpoint runtime, host, sheets or .NET version changed.");
        var replay = Open(saved.Seed, currentBuild);
        try
        {
            foreach (var mark in saved.ReadbackFrames)
            {
                replay.Advance(mark - replay.Frame);
                if (replay.Frame != mark) throw new InvalidDataException("The replay ended before the saved frame.");
                replay.ObserveWorld();
            }

            var actual = replay.Capture();
            if (!actual.Inputs.SequenceEqual(saved.Inputs)) throw new InvalidDataException("Automatic player requests or release receipts diverged.");
            if (actual.TraceHash != saved.TraceHash) throw new InvalidDataException("Combat event history diverged.");
            if (!JsonElement.DeepEquals(actual.World, saved.World)) throw new InvalidDataException("Party, encounter or shield state diverged.");
            return replay;
        }
        catch { replay.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("Close the offline world on its owning thread.");
        disposed = true;
        try
        {
            fake.UserActions.Acted -= ManualAction;
            game?.Dispose();
        }
        finally
        {
            try
            {
                previousNatives.Restore();
                foreach (var (name, value) in previousServices) DalamudServices.Install(name, value!);
                DebugBotControl.Enabled = previousAuto;
                CultureInfo.CurrentCulture = previousCulture;
            }
            finally { Volatile.Write(ref active, 0); }
        }
    }
}
