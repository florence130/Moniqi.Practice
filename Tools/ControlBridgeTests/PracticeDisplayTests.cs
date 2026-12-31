using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;
using Moniqi.Desktop;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class PracticeDisplayTests
{
    private static ControlClientView Session(string state, params string[] capabilities) => new()
    {
        State = "connected",
        Snapshot = new RuntimeSnapshot { state = state, loggedIn = true, capabilities = capabilities }
    };

    [TestCase("disconnected", false, "○ 未连接", "#7D8696")]
    [TestCase("connecting", false, "◌ 连接中", "#E8BE66")]
    [TestCase("connecting", true, "● 只读", "#E8BE66")]
    [TestCase("error", true, "● 只读", "#E8BE66")]
    public void WaitingForPlugin(string state, bool readOnly, string label, string color)
    {
        var display = new PracticeDisplay(new ControlClientView { State = state });
        Assert.That(display.ConnectionText(readOnly), Is.EqualTo(label));
        Assert.That(display.ConnectionColor(readOnly), Is.EqualTo(color));
        Assert.That(display.RunText("等待游戏", false), Is.EqualTo("等待游戏"));
        Assert.That(display.RoomStatus, Is.EqualTo("等待游戏连接"));
        Assert.That(display.RoomDetail, Is.EqualTo("请先连接游戏客户端。"));
    }

    [TestCase("unavailable", "● 状态异常", "#7D8696")]
    [TestCase("compatibility", "● 待适配", "#7D8696")]
    [TestCase("starting", "● 初始化中", "#52D88A")]
    [TestCase("offline", "● 角色未登录", "#7D8696")]
    [TestCase("ready", "● 已连接", "#52D88A")]
    public void ConnectedStates(string state, string label, string color)
    {
        var view = Session(state);
        view.Snapshot.loggedIn = false;
        view.Snapshot.room = null!;
        var display = new PracticeDisplay(view);
        Assert.That(display.ConnectionText(false), Is.EqualTo(label));
        Assert.That(display.ConnectionColor(false), Is.EqualTo(color));
        Assert.That(display.RoomDetail, Is.EqualTo("请重载最新版练习插件。"));
    }

    [TestCase(false, "已就位 · 等待房主倒计时", "已加入房间")]
    [TestCase(true, "已就位 · 请在游戏内开始倒计时", "我的房间 · 房主")]
    public void RunAndRoomUseTheSameCountdownPriority(bool host, string waiting, string name)
    {
        var view = Session("running", ControlContract.WaitingForPull);
        view.Snapshot.room = new RoomSnapshot { state = "running", host = host, selectedDuty = "伊甸", roomPhase = "P2" };
        var display = new PracticeDisplay(view);
        Assert.That(display.RunText(null, true), Is.EqualTo(waiting));
        Assert.That(display.RoomStatus, Is.EqualTo(name + " · 等待开场　伊甸　P2"));
        view.Snapshot.capabilities = [ControlContract.CountingDown, ControlContract.WaitingForPull];
        Assert.That(display.RunText(null, true), Is.EqualTo("开战倒计时"));
        Assert.That(display.RunHint, Does.Contain("取消倒计时"));
        Assert.That(display.RoomStatus, Is.EqualTo(name + " · 倒计时中　伊甸　P2"));
        view.Snapshot.blockReason = "场地不可用";
        Assert.That(display.RunText(null, false), Is.EqualTo("场地不可用"));
    }

    [Test]
    public void InnReadinessFollowsCommandAdmission()
    {
        var view = Session("offline", "command.enter");
        var display = new PracticeDisplay(view);
        Assert.That(display.RunText(null, false), Is.EqualTo("旅馆已就绪"));
        view.CommandPending = true;
        Assert.That(display.RunText(null, false), Is.EqualTo("等待场地就绪"));
        view.Snapshot.loggedIn = false;
        Assert.That(display.RunText(null, true), Is.EqualTo("请登录角色并进入旅馆"));
    }

    [TestCase("idle", "联机房间")]
    [TestCase("creating", "正在创建房间…")]
    [TestCase("joining", "正在加入房间…")]
    [TestCase("reconnecting", "正在重连…")]
    [TestCase("disconnected", "房间已断开")]
    public void RoomTransitionsPreserveDetails(string state, string expected)
    {
        var view = Session("ready");
        view.Snapshot.room = new RoomSnapshot { state = state, detail = "来自插件的说明" };
        var display = new PracticeDisplay(view);
        Assert.That(display.RoomStatus, Is.EqualTo(expected));
        Assert.That(display.RoomDetail, Is.EqualTo("来自插件的说明"));
    }

    [TestCase("P2", "练习中 · P2 骑神托尔丹 · 01:05")]
    [TestCase("Other", "练习中 · Other · 01:05")]
    [TestCase("", "练习中 · 01:05")]
    public void StageFallsBackToRuntimeName(string phase, string expected)
    {
        var view = Session("running");
        view.Snapshot.dutyId = "dragonsong";
        view.Snapshot.elapsed = 65;
        view.Snapshot.damageMeter = new DamageMeterSnapshot { phase = phase };
        Assert.That(new PracticeDisplay(view).RunText(null, false), Is.EqualTo(expected));
        Assert.That(PracticeDisplay.Elapsed(-1), Is.EqualTo("00:00"));
    }
}
