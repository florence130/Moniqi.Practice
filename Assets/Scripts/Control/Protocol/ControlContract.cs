#nullable disable
using System;

namespace Moniqi.Control.Protocol
{
    public static class ControlContract
    {
        public const int Version = 2;
        public const string PipeName = "Moniqi.Client.v2";
        public const int MaxFrameBytes = 262144;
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
        public string runtimeId = "";
        public long expectedGeneration;
        public string action = "";
        public string dutyId = "";
        public string phaseId = "";
        public int seed;
        public int playerJob;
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

    [Serializable] public sealed class RuntimeSnapshot
    {
        public string runtimeId = "";
        public long generation;
        public string pluginVersion = "";
        public bool loggedIn;
        public bool busy;
        public string state = "";
        public string blockReason = "";
        public string dutyId = "";
        public string phaseId = "";
        public float elapsed;
        public bool dutyComplete;
        public PracticeJobSnapshot practiceJob = new PracticeJobSnapshot();
        public int playerRoleOverride = -1;
        public bool invincible;
        public string playerAlias = "";
        public bool jobOutfit;
        public string outfitStatus = "";
        public DamageMeterSnapshot damageMeter;
        public bool playerAiEnabled;
        public string playerAiStatus = "";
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
        public bool IsValid() => barUnits > 0 && barUnits <= 65535 && barCount >= 1 && barCount <= 3
            && currentUnits >= 0 && currentUnits <= (long)barUnits * barCount
            && filledBars == currentUnits / barUnits && scope != null && sourceReference != null
            && (sourceKind == "reference" || sourceKind == "observation" || sourceKind == "disabled")
            && (!generationEnabled || sourceKind == "reference");
        public LimitBreakSnapshot Copy() => (LimitBreakSnapshot)MemberwiseClone();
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
    }
}

