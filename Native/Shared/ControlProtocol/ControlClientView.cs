using System;
using System.Linq;
using Moniqi.Control.Protocol;

namespace Moniqi.Control.Transport
{
    // Local diagnostics only. No protocol field or user-provided text is needed.
    public enum ControlTimeoutStage { None, Connect, Hello, Status, Command, Receipt }

    public sealed class ControlClientView
    {
        public string State, Message;
        public DiagnosticSnapshot Diagnostic;
        public ControlTimeoutStage TimeoutStage;
        public RuntimeSnapshot Snapshot;
        public CommandReceipt[] Receipts;
        public bool CommandPending;
        public int StatusResponses;
        public bool Can(string action) => State == "connected" && Snapshot != null && !Snapshot.busy && !CommandPending &&
            Array.IndexOf(Snapshot.capabilities ?? new string[0], "command." + action) >= 0;
        public bool CanPracticeJob(int job,int level=90) => Can("setPracticeJob") && Snapshot.state == "ready" &&
            (level == 90 || level == 100 && (job == 20 || (Snapshot.dutyId == "fru" || Snapshot.dutyId == "umad") &&
                Snapshot.practiceJob?.originalLevel == 100 && Snapshot.practiceJob.originalJob == job)) &&
            (Snapshot.practiceJob?.supportedJobs ?? new PracticeJobOption[0]).Any(p => p != null && p.jobId == job && p.available && p.level==level);
        public bool CanNpc(string operation) => Can("setNpc") && Array.IndexOf(Snapshot.capabilities ?? new string[0], "npc." + operation) >= 0;
    }
}
