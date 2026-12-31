#nullable disable
using System;

namespace Moniqi.Control.Protocol
{
    public static class ControlContract
    {
        public const int Version = 2;
        public const string PipeName = "Moniqi.Client.v2";
        public static string ProcessPipe(int processId) => PipeName + "." + processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public const string RaidbossFeature = "desktopRaidbossEvents.v1";
        public const string CueFeature = "desktopPracticeCues.v1";
        public const string BriefingFeature = "desktopBriefing.v1";
        // Additive state hints. Older clients continue to see a ready zone with a selected phase.
        public const string WaitingForPull = "practice.waitingForPull";
        public const string CountingDown = "practice.countingDown";
        public const string LastRunFeature = "desktopLastRun.v1";
        public const string TeachingFeature = "desktopTeaching.v1";
        public const string FormationFeature = "desktopPartySetup.v1";
        public const string AiBonusesFeature = "desktopAiBonuses.v1";
        public const string AiSettingsFeature = "desktopAiSettings.v2";
        public const string PartyAssistsFeature = "desktopPartyAssists.v1";
        public const string GlobalReductionFeature = "desktopGlobalReduction.v1";
        public const string CasterMobileCastFeature = "desktopCasterMobileCast.v1";
        public const string PracticeOptionsFeature = "desktopPracticeOptions.v1";
        public const string RoomAliasFeature = "desktopRoomAlias.v1";
        public const string RoomSelectionFeature = "desktopRoomSelection.v1";
        public const string RoomPortMappingFeature = "desktopRoomPortMapping.v1";
        public const string RoomIPv6Feature = "desktopRoomIPv6.v1";
        public const string RoomRelayFeature = "desktopRoomRelay.v1";
        public const string RoomLanFeature = "desktopRoomLan.v1";
        public const string RoomKeyFeature = "desktopRoomLan.v2";
        public const string DesktopRoomsFeature = "desktopRooms.v1";
        public const string DiagnosticsFeature = "desktopDiagnostics.v1";
        public const string LimitBreakControlFeature = "desktopLimitBreak.v1";
        public const string DragonsongTargetsFeature = "desktopDragonsongTargets.v1";
        public const string FruTargetsFeature = "desktopFruTargets.v1";
        public const int MaxFrameBytes = 262144;

        // An optional status token acknowledges an immutable report, including across pipe reconnects.
        public static string KnownRunToken(LastRunSnapshot run) =>
            run?.logs != null && run.logs.Length > 0 && Guid.TryParseExact(run.runId, "N", out _)
                ? "+knownRun." + run.runId : "";
    }

    [Serializable] public sealed class ControlRequest
    {
        public int protocol = ControlContract.Version;
        public string requestId = "";
        public string session = "";
        public string operation = "";
        public string queryCommandId = "";
        public ControlCommand command;
    }

    [Serializable] public sealed class ControlCommand
    {
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public int[] partyJobs;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public int? dancePartnerSeat;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public AiBonusSettings aiBonuses;
        public string runtimeId = "";
        public long expectedGeneration;
        public string action = "";
        public string dutyId = "";
        public string phaseId = "";
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public string strategy;
        public int seed;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
#endif
        public bool rerollOnRetry;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public DragonsongTarget[] dragonsongTargets;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public DragonsongTarget[] fruTargets;
        public int playerJob;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public RoomOptions roomOptions;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public string playerAlias;
        public int playerLevel = 90;
        public uint playerActionId;
        public string playerActionTarget = "";
        public int role = -1;
        public bool enabled;
        public float speed = 1;
        public NpcSettings npc;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public PracticeOptionsSnapshot practiceOptions;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public LimitBreakControlOptions limitBreakControl;
    }

    [Serializable] public sealed class DragonsongTarget
    {
        public string mechanic = "";
        public int seat = -1;
        public string choice = "";
        public DragonsongTarget Copy() => (DragonsongTarget)MemberwiseClone();
    }

    [Serializable] public sealed class LimitBreakControlOptions
    {
        public float? bars;
        public int? units;
        public bool? locked;
        public bool? reserveForPlayer;
        public LimitBreakControlOptions Copy() => (LimitBreakControlOptions)MemberwiseClone();
    }

    [Serializable] public sealed class NpcSettings
    {
        public int role = -1;
        public string presetId = "";
        public string id = "";
        public string operation = "";
        public bool enabled;
        public int classJob;
        public int modelId;
        public float x, y, z, rotation;
        public uint hp;
        public string targetId = "";
        public uint actionId;
    }

    [Serializable] public sealed class ControlResponse
    {
        public int protocol = ControlContract.Version;
        public string requestId = "";
        public string session = "";
        public bool ok;
        public string code = "";
        public string message = "";
        public RuntimeSnapshot snapshot;
        public CommandReceipt receipt;
    }

    [Serializable] public sealed class CommandReceipt
    {
        public string commandId = "";
        public string action = "";
        public string status = "";
        public string message = "";
        public long generation;
    }

    [Serializable] public sealed class DiagnosticSnapshot
    {
        public string code = "";
        public long utcTicks;
        public int hresult;
        public DiagnosticSnapshot Copy() => (DiagnosticSnapshot)MemberwiseClone();
    }

    [Serializable] public sealed class RuntimeSnapshot
    {
        public string runtimeId = "";
        public long generation;
        public string pluginVersion = "";
        public string pluginBuildId = "";
        public string practiceFramework = "";
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public DiagnosticSnapshot diagnostic;
        public bool loggedIn;
        public bool busy;
        public string state = "";
        public string blockReason = "";
        public string dutyId = "";
        public string phaseId = "";
        public float elapsed;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public RoomSnapshot room;
        public bool dutyComplete;
        public PracticeJobSnapshot practiceJob = new PracticeJobSnapshot();
        public int playerRoleOverride = -1;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public PracticePartySeat[] partySetup;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public int? dancePartnerSeat;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public AiBonusSettings aiBonuses;
        public bool invincible;
        public string playerAlias = "";
        public bool jobOutfit;
        public string outfitStatus = "";
        public DamageMeterSnapshot damageMeter;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public PracticeActPage actHits;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
#endif
        public bool briefingEnabled;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public LastRunSnapshot lastRun;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public TeachingFrame teaching;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
#endif
        public bool teachingEnabled;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public PracticeCueSheet cues;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public RaidbossEvents raidboss;

        public bool playerAiEnabled;
        public string playerAiStatus = "";
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public bool? casterMobileCast;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public bool? automaticMarks;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public PracticeOptionsSnapshot practiceOptions;
        public float speed = 1;
        public string[] capabilities = new string[0];
        public DutyInfo[] duties = new DutyInfo[0];
        public ActorSnapshot[] actors = new ActorSnapshot[0];
        public string[] issues = new string[0];
        public CalibrationSnapshot calibration = new CalibrationSnapshot();
        public CombatSnapshot combat = new CombatSnapshot();
        public LimitBreakSnapshot limitBreak;
        public NpcPresetInfo[] npcPresets = new NpcPresetInfo[0];
    }

    [Serializable] public sealed class AiBonusSettings
    {
        public const int DefaultDamage = 15;
        public const int DefaultHealing = 15;
        public const int DefaultTankReduction = 10;
        public const int Maximum = 100;
        // An incomplete command must not silently reset the other slider.
        public int damagePercent = -1;
        public int healingPercent = -1;
        // Missing on older desktops. A partial save must preserve the current value.
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public int? tankReductionPercent;
        public int healingPriority;
        public bool autoStop;
        public bool muteVoices;
        public int model;
        public string npc;
        public const int MaxPriority = 4;
        public const int MaxModel = 2;
        public const int NpcLookup = 3;
        public static bool IsNpc(int id) => id >= 1000000 && id < 2000000;
        public static bool InRange(int value) => value >= 0 && value <= Maximum;
        public bool IsValid() => InRange(damagePercent) && InRange(healingPercent) &&
            (!tankReductionPercent.HasValue || InRange(tankReductionPercent.Value)) &&
            healingPriority >= 0 && healingPriority <= MaxPriority &&
            (model >= 0 && model <= MaxModel || IsNpc(model) ||
                model == NpcLookup && !string.IsNullOrWhiteSpace(npc) && npc.Length <= 64);
        public AiBonusSettings Copy() => (AiBonusSettings)MemberwiseClone();
    }

    [Serializable] public sealed class PracticeOptionsSnapshot
    {
        public bool suppressBgm;
        public bool returnAfterVictory;
        public bool mechanicMarks;
        public bool tankMitigation = true;
        public float slidecastWindow = 0.5f;
        public bool spectatorCamera;
        public float spectatorDistance;
        public float spectatorPitch = -0.6f;
        public bool safeMode = true;
        public bool openOnInn = true;
        public bool eventLogging;
        public bool edenFullPractice;
        public int lastSeed;
        public PracticeOptionsSnapshot Copy() => (PracticeOptionsSnapshot)MemberwiseClone();
    }

    [Serializable] public sealed class RoomOptions
    {
        // A transport selection, never a user-supplied relay URL.
        public const string BuiltInRelay = "relay";
        public const string LanPrefix = "lan/";
        public const string LanKeyPrefix = "MQL2-";
        public const string LanInvitePrefix = "MQL1-";
        public const int LanInviteLength = 116;
        public string address, invite, scenario;
        public int port;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public RoomPortMapping portMapping;
        public RoomOptions Copy()
        {
            var copy = (RoomOptions)MemberwiseClone();
            copy.portMapping = portMapping?.Copy();
            return copy;
        }
    }

    [Serializable] public sealed class RoomPortMapping
    {
        public const string Upnp = "upnp", Manual = "manual";
        public string mode, publicAddress;
        public int publicPort;
        public RoomPortMapping Copy() => (RoomPortMapping)MemberwiseClone();
    }

    [Serializable] public sealed class RoomMemberSnapshot
    {
        public string alias = "";
        public int job, seat = -1;
        public bool host, self, ai, disconnected;
        public RoomMemberSnapshot Copy() => (RoomMemberSnapshot)MemberwiseClone();
    }

    [Serializable] public sealed class RoomSnapshot
    {
        public string state, detail, address, invite;
        public string savedAlias;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public string mappingDetail;
        public string startFailure;
        public int port;
        public bool host;
        public int selectedJob;
        public int mySeat = -1;
        public string[] scenarios = new string[0], scenarioTitles = new string[0];
        public string selectedDuty, selectedScenario, roomPhase;
        public int[] availableSeats = new int[0];
        public string[] members = new string[0];
        public bool lobbyLocked;
        public RoomMemberSnapshot[] roster = new RoomMemberSnapshot[0];
        public RoomSnapshot Copy()
        {
            var copy = (RoomSnapshot)MemberwiseClone();
            copy.members = (string[])members.Clone();
            copy.roster = Array.ConvertAll(roster ?? new RoomMemberSnapshot[0], member => member?.Copy());
            copy.scenarios = (string[])scenarios.Clone();
            copy.scenarioTitles = (string[])scenarioTitles.Clone();
            copy.availableSeats = (int[])availableSeats.Clone();
            return copy;
        }
    }

    [Serializable] public sealed class PracticeJobSnapshot
    {
        public int selectedJob, effectiveJob, effectiveLevel, originalJob, originalLevel;
        public string state = "", reason = "";
        public bool restorationPending;
        public PracticeJobOption[] supportedJobs = new PracticeJobOption[0];
    }
    [Serializable] public sealed class PracticeJobOption
    {
        public int jobId, level;
        public string name = "", reason = "";
        public bool available;
    }
    [Serializable] public sealed class LimitBreakSnapshot
    {
        public int currentUnits, barUnits, barCount, filledBars;
        public bool generationEnabled;
        public string scope = "", sourceKind = "disabled", sourceReference = "";
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public bool? locked;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public bool? reserveForPlayer;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public bool? canAdjust;
        public bool IsValid() => barUnits > 0 && barUnits <= 65535 && barCount >= 1 && barCount <= 3
            && currentUnits >= 0 && currentUnits <= (long)barUnits * barCount
            && filledBars == currentUnits / barUnits && scope != null && sourceReference != null
            && (sourceKind == "reference" || sourceKind == "observation" || sourceKind == "disabled")
            && (!generationEnabled || sourceKind == "reference");
        public LimitBreakSnapshot Copy() => (LimitBreakSnapshot)MemberwiseClone();
    }

    [Serializable] public sealed class PracticePartySeat
    {
        public int job;
        public bool player;
        public int[] choices;
    }

    [Serializable] public sealed class NpcPresetInfo
    {
        public string id = "";
        public string name = "";
        public int classJob;
        public string roleFamily = "";
        public string appearance = "";
        public int[] selectedRoles = new int[0];
    }

    [Serializable] public sealed class CombatSnapshot
    {
        public string state = "unavailable";
        public string profileScope = "";
        public string reason = "";
        public int mainStat;
        public int weaponDamage;
        public int level, criticalHit, directHit, determination, tenacity, skillSpeed, spellSpeed;
        public string numericProfile = "", healingProfile = "", periodicProfile = "", autoProfile = "", petProfile = "", attributeCapture = "";
        public int settledDirectHits, settledDirectHeals, settledPeriodicDamage, settledPeriodicHealing, settledAutoHits, settledPetHits;
        public CombatEventSnapshot[] events = new CombatEventSnapshot[0];
        public string jobBridgeScope = "";
        public JobModelSnapshot[] jobModels = new JobModelSnapshot[0];
    }

    [Serializable] public sealed class JobModelSnapshot
    {
        public uint entityId;
        public int classJob;
        public string name = "";
        public string job = "";
        public bool localPlayer;
        public bool faulted;
        public string failure = "";
        public float time;
        public int appliedEvents;
        public int cancelledTargets;
        public int deferredAutoAttacks;
        public string resources = "";
        public string cooldowns = "";
    }

    [Serializable] public sealed class CombatEventSnapshot
    {
        public string executionId = "";
        public uint actionId;
        public string action = "";
        public string source = "";
        public string target = "";
        public string state = "";
        public uint nominalAmount;
        public uint appliedDelta;
        public uint shieldAbsorbed;
        public uint shieldRemaining;
        public uint healthBefore;
        public uint healthAfter;
        public string calibration = "";
        public string reason = "";
        public string formulaRevision = "";
        public uint sourceEntityId, targetEntityId;
        public bool hasNumericEvidence, critical, direct;
        public double sourceTime, snapshotTime, applicationTime;
        public CombatCalculationStep[] calculation = new CombatCalculationStep[0];
    }

    [Serializable] public sealed class CombatCalculationStep
    {
        public string name = "";
        public double value;
    }

    [Serializable] public sealed class CalibrationSnapshot
    {
        public string state = "unavailable";
        public string armId = "";
        public int samples;
        public int skipped;
        public string reason = "";
        public string evidenceDirectory = "";
    }

    [Serializable] public sealed class DamageMeterSnapshot
    {
        public string phase = "";
        public float seconds;
        public bool finished;
        public DamageMeterRow[] rows = new DamageMeterRow[0];
        public DamageMeterSnapshot Copy() => new DamageMeterSnapshot { phase = phase, seconds = seconds, finished = finished,
            rows = Array.ConvertAll(rows ?? new DamageMeterRow[0], r => r?.Copy()) };
    }

    [Serializable] public sealed class DamageMeterRow
    {
        public int role, job;
        public bool player;
        public long damage;
        public DamageMeterRow Copy() => (DamageMeterRow)MemberwiseClone();
    }

    [Serializable] public sealed class RaidbossEvents
    {
        public string run;
        public uint zone;
        public int last;
        // Optional protocol extension. Zero denotes a legacy, combat-only feed.
        public int scene;
        public string[] lines = new string[0];
        public RaidbossEvents Copy() => new RaidbossEvents { run = run, zone = zone, last = last, scene = scene, lines = (string[])lines.Clone() };
    }

    [Serializable] public sealed class PracticeCueSheet
    {
        public string runId;
        public float seconds;
        public PracticeCue[] items = new PracticeCue[0];
        public PracticeCueSheet Copy() => new PracticeCueSheet { runId = runId, seconds = seconds,
            items = Array.ConvertAll(items, item => item.Copy()) };
    }

    [Serializable] public sealed class PracticeCue
    {
        public int id;
        public float from, until;
        public string title, instruction;
        public bool cast, personal;
        public PracticeCue Copy() => (PracticeCue)MemberwiseClone();
    }

    [Serializable] public sealed class LastRunSnapshot
    {
        public string runId = "", duty = "", phase = "", outcome = "", summary = "";
        public string startPhase = "";
        public float seconds;
        public LastRunRow[] rows = Array.Empty<LastRunRow>();
        public LastRunLog[] logs = Array.Empty<LastRunLog>();
        public bool logsTruncated;
        public LastRunSnapshot Copy()
        {
            var copy = (LastRunSnapshot)MemberwiseClone();
            copy.rows = Array.ConvertAll(rows ?? Array.Empty<LastRunRow>(), row => row?.Copy());
            var entries = logs ?? Array.Empty<LastRunLog>();
            var count = Math.Min(entries.Length, LastRunLog.MaxEntries);
            copy.logsTruncated |= entries.Length > count;
            copy.logs = count == 0 ? Array.Empty<LastRunLog>() : new LastRunLog[count];
            for (int i = 0; i < count; ++i)
                copy.logs[i] = entries[entries.Length - count + i]?.Copy();
            return copy;
        }
    }

    [Serializable] public sealed class LastRunLog
    {
        public const int MaxEntries = 64;
        public float time;
        public int role = -1;
        public uint actionId;
        public string action = "", target = "", kind = "";
        public long damage;
        public LastRunLog Copy() => (LastRunLog)MemberwiseClone();
    }

    [Serializable] public sealed class LastRunRow
    {
        public int role, job;
        public bool player;
        public long damage;
        public string advice = "";
        public LastRunRow Copy() => (LastRunRow)MemberwiseClone();
    }

    [Serializable] public sealed class TeachingFrame
    {
        public string runId, title, possible, instruction;
        public bool hasPoint;
        public float x, z;
        public TeachingFrame Copy() => (TeachingFrame)MemberwiseClone();
    }

    [Serializable] public sealed class DutyInfo
    {
        public string id = "";
        public string name = "";
        public bool available;
        public string validation = "";
        public PhaseInfo[] phases = new PhaseInfo[0];
    }

    [Serializable] public sealed class PhaseInfo
    {
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public string resumePhaseId;
#if NET5_0_OR_GREATER
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
#endif
        public string strategy;
        public string id = "";
        public string name = "";
        public bool available;
        public string validation = "";
    }

    [Serializable] public sealed class ActorSnapshot
    {
        public int role = -1;
        public string id = "";
        public string name = "";
        public string kind = "";
        public int classJob;
        public float x, y, z, rotation;
        public uint hp, maxHp;
        public bool alive;
        public bool aiEnabled;
        public uint castActionId;
        // LAN party diagnostics only. An unavailable client read is distinct from zero.
        public uint shieldHp;
        public int shieldPercent = -1;
        public int targetSignMask = -1;
        public ushort[] statusIds;
    }
}
