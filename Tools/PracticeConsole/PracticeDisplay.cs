#nullable enable
using System;
using System.Globalization;
using System.Linq;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    internal sealed class PracticeDisplay
    {
        private readonly ControlClientView view;
        private readonly RuntimeSnapshot? current;

        internal PracticeDisplay(ControlClientView view)
        {
            this.view = view;
            current = view.Snapshot;
        }

        private bool Connected => view.State == "connected";
        private bool LoggedOut => Connected && current?.state == "offline" && !current.loggedIn;
        internal bool CompatibilityOnly => Connected && current?.state == "compatibility";
        internal bool Starting => Connected && current?.state == "starting";
        internal bool CountingDown => Has(ControlContract.CountingDown);
        internal bool WaitingForPull => Has(ControlContract.WaitingForPull);
        private bool Has(string capability) => current?.capabilities?.Contains(capability) == true;

        internal string ConnectionText(bool readOnly)
        {
            if (current?.state == "unavailable") return "● 状态异常";
            if (Starting) return "● 初始化中";
            if (CompatibilityOnly) return "● 待适配";
            if (LoggedOut) return "● 角色未登录";
            if (Connected) return "● 已连接";
            if (readOnly) return "● 只读";
            return view.State == "connecting" ? "◌ 连接中" : "○ 未连接";
        }

        internal string ConnectionColor(bool readOnly)
        {
            if (Connected && current?.state != "unavailable" && !CompatibilityOnly && !LoggedOut) return "#52D88A";
            return view.State == "connecting" || readOnly ? "#E8BE66" : "#7D8696";
        }

        internal string? RunHint => current?.state switch
        {
            _ when current == null => "首次使用时，请在「环境设置」安装插件，登录后进入旅馆房间。",
            _ when CountingDown => "可在游戏内取消倒计时，返回当次开场。",
            _ when WaitingForPull => "等队伍就位后，在游戏内点击「开始倒计时」。",
            "ready" => "确认职业和站位后，点击「开始练习」。",
            "paused" => "可重开本轮或返回准备。",
            _ => null
        };

        internal string RunText(string? gameConnectionError, bool edenUnchecked)
        {
            if (current == null) return gameConnectionError ?? "未连接游戏 · 请检查环境设置";
            if (LoggedOut) return "请登录角色并进入旅馆";
            if (!string.IsNullOrWhiteSpace(current.blockReason)) return current.blockReason;
            if (CountingDown) return "开战倒计时";
            if (WaitingForPull)
                return current.room is { state: "running", host: false }
                    ? "已就位 · 等待房主倒计时" : "已就位 · 请在游戏内开始倒计时";
            if (edenUnchecked) return "勾选「连续练习」后选择阶段";
            return current.state switch
            {
                "offline" => view.Can("enter") ? "旅馆已就绪" : "等待场地就绪",
                "ready" => "场地已就绪",
                "running" => RunningText(current),
                "paused" => "已暂停",
                _ => "场地切换中…"
            };
        }

        private static string RunningText(RuntimeSnapshot snapshot)
        {
            var phase = snapshot.damageMeter?.phase;
            var name = PracticeEntry.ForStage(snapshot.dutyId, phase)?.Label ?? phase;
            var time = Elapsed(snapshot.elapsed);
            return string.IsNullOrWhiteSpace(name) ? "练习中 · " + time : "练习中 · " + name + " · " + time;
        }

        internal static string Elapsed(float seconds) =>
            TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"mm\:ss", CultureInfo.InvariantCulture);

        internal string RoomStatus => current?.room switch
        {
            null => "等待游戏连接",
            { state: "idle" } => "联机房间",
            { state: "creating" } => "正在创建房间…",
            { state: "joining" } => "正在加入房间…",
            { state: "reconnecting" } => "正在重连…",
            { state: "disconnected" } => "房间已断开",
            var room => JoinedRoomStatus(room)
        };

        private string JoinedRoomStatus(RoomSnapshot room)
        {
            var text = room.host ? "我的房间 · 房主" : "已加入房间";
            if (room.state == "running") text += " · " + (CountingDown ? "倒计时中" : WaitingForPull ? "等待开场" : "练习中");
            if (!string.IsNullOrEmpty(room.selectedDuty)) text += "　" + room.selectedDuty;
            if (!string.IsNullOrEmpty(room.roomPhase)) text += "　" + room.roomPhase;
            return text;
        }

        internal string RoomDetail
        {
            get
            {
                if (current == null) return "请先连接游戏客户端。";
                var room = current.room;
                if (room == null) return "请重载最新版练习插件。";
                if (!string.IsNullOrEmpty(room.detail)) return room.detail;
                return room.state == "idle" && !Has("command.createRoom") ? "进入旅馆房间后可创建或加入房间。" : "";
            }
        }
    }
}
