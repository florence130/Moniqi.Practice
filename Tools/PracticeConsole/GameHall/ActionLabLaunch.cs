using System;
using System.Linq;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Control.Transport
{
    public sealed partial class ControlClient
    {
        // Submit fills in the generation from the current snapshot. Prevent a
        // change between the user's selection and that read from retargeting it.
        internal string SubmitLab(RuntimeSnapshot shown,string phase)
        {
            lock(gate)
            {
                if(shown==null || snapshot==null || shown.runtimeId!=snapshot.runtimeId ||
                    shown.generation!=snapshot.generation || shown.state!=snapshot.state ||
                    shown.dutyId!=snapshot.dutyId || shown.phaseId!=snapshot.phaseId ||
                    shown.practiceJob?.effectiveJob!=snapshot.practiceJob?.effectiveJob ||
                    Desktop.ActionLabLaunch.Block(View,phase)!=null)return null;
                return Submit(new ControlCommand {
                    action=shown.state=="offline"?"enter":"start",dutyId="actionlab",phaseId=phase,seed=phase=="rogue"?0:1
                });
            }
        }
    }
}

namespace Moniqi.Desktop
{
    // A launch is a single user decision. Never infer permission to start
    // from finding a ready arena after reconnecting or switching clients.
    internal sealed class ActionLabLaunch
    {
        private string runtime,phase,id,action;
        private int job;
        private long generation;
        private DateTime deadline;
        internal bool Pending => id!=null;
        internal string Message {get;private set;}="";
        internal static string Block(ControlClientView view,string mode)
        {
            var s=view?.Snapshot;
            if(view?.State!="connected" || s==null || string.IsNullOrEmpty(s.runtimeId))
                return "请登录练习客户端，在旅馆客房内开始。";
            if(!s.loggedIn)return "请先登录角色并进入旅馆客房。";
            if(s.room!=null && s.room.state!="idle")return "请先退出联机房间。";
            if(s.dutyId=="actionlab" && (s.state=="running" || s.state=="paused"))
                return s.dutyComplete?"本轮已完成，可在游戏内再来一轮。":s.phaseId=="rogue"?
                    "请在游戏内选择祝福和遗物。输入 /tataruhelper 可重新打开面板。":
                    "练习已在游戏内打开。使用原有热键，输入 /tataruhelper 强化或离场。";
            if(!string.IsNullOrEmpty(s.dutyId) && s.dutyId!="actionlab")return "请先结束当前练习并回到旅馆。";
            if(s.state=="entering" || s.state=="stopping" || s.busy || view.CommandPending)return "正在切换场地，请稍候。";
            if(!string.IsNullOrWhiteSpace(s.blockReason))return s.blockReason;
            var duty=s.duties?.FirstOrDefault(d=>d?.id=="actionlab");
            if(duty?.available!=true)return "当前游戏插件没有动作练习场，请使用配套的本机测试版。";
            if((mode!="drill" && mode!="duel" && mode!="crossfire" && mode!="rogue") ||
                duty.phases?.Any(p=>p?.available==true && p.id==mode)!=true)return "所选模式暂不可用。";
            var j=s.practiceJob;
            if(j==null || j.effectiveJob<=0 || j.effectiveLevel!=100 ||
                j.supportedJobs?.Any(p=>p!=null && p.jobId==j.effectiveJob)!=true)
                return "请在旅馆切换到已支持的 100 级战斗职业。";
            if(mode=="rogue" && j.effectiveJob!=22 && j.effectiveJob!=23 && j.effectiveJob!=32)
                return "肉鸽冒险请在旅馆换成 100 级龙骑士、暗黑骑士或吟游诗人。";
            if(j.selectedJob!=0 || j.restorationPending)return "请等待练习职业和临时效果恢复。";
            if((s.capabilities??Array.Empty<string>()).Any(c=>c==ControlContract.WaitingForPull || c==ControlContract.CountingDown))
                return "请先取消当前的开场准备。";
            bool enter=s.state=="offline" && string.IsNullOrEmpty(s.dutyId);
            bool start=s.state=="ready" && s.dutyId=="actionlab" && string.IsNullOrEmpty(s.phaseId);
            return (enter && view.Can("enter") || start && view.Can("start"))?null:"请等待旅馆或动作练习场就绪。";
        }

        internal void Cancel(string message="")
        {
            runtime=phase=id=action=null;
            Message=message;
        }

        internal void Begin(ControlClient client,ControlClientView shown,string mode,DateTime now)
        {
            if(Pending || client==null)return;
            if(Block(shown,mode) is string reason){Cancel(reason);return;}
            var s=shown.Snapshot;
            runtime=s.runtimeId;
            phase=mode;
            job=s.practiceJob.effectiveJob;
            Issue(client,s,now);
        }

        private void Issue(ControlClient client,RuntimeSnapshot s,DateTime now)
        {
            action=s.state=="offline"?"enter":"start";
            generation=s.generation;
            deadline=now.AddSeconds(38);
            id=client.SubmitLab(s,phase);
            if(id==null){Cancel("角色或场地已变化，请重新确认。");return;}
            Message=action=="enter"?"正在进入动作练习场…":"正在准备练习目标…";
        }

        internal void Observe(ControlClient client,ControlClientView view,DateTime now)
        {
            if(!Pending)return;
            var s=view?.Snapshot;
            if(now>=deadline || client==null || view?.State!="connected" || s==null || runtime!=s.runtimeId)
            {Cancel("连接已变化或确认超时。请检查游戏内状态，未自动重试。");return;}
            var receipt=view.Receipts?.FirstOrDefault(r=>r.commandId==id && r.action==action);
            if(receipt==null || receipt.status=="unknown")
            {Cancel("未取得本次操作的确认，请查看游戏内状态。");return;}
            if(receipt.status=="queued" || receipt.status=="sending" || receipt.status=="executing")return;
            if(receipt.status!="completed")
            {Cancel(string.IsNullOrWhiteSpace(receipt.message)?"练习启动失败，请查看游戏内提示。":receipt.message);return;}
            // A completed command and its snapshot arrive in the same reply.
            // A stale snapshot cannot authorize a second command.
            if(receipt.generation<=generation || s.generation!=receipt.generation || s.dutyId!="actionlab" ||
                s.practiceJob?.effectiveJob!=job || !s.loggedIn || (s.room!=null && s.room.state!="idle"))
            {Cancel("场地或职业已变化，已停止后续操作。");return;}
            if(action=="start")
            {
                Cancel(s.state=="running" && s.phaseId==phase?"":"练习状态发生变化，请在游戏内查看。");
                return;
            }
            if(s.state!="ready" || Block(view,phase)!=null)
            {Cancel("已收到入场回执，场地尚未满足开练条件。请重新确认。");return;}
            Issue(client,s,now);
        }
    }
}

