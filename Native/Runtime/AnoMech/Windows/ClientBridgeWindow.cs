using System;
using System.Numerics;
using AnoMech.Control;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

public sealed class ClientBridgeWindow(Func<ControlRuntime?> runtime) : Window("Moniqi 客户端连接###MoniqiClientBridge"), IDisposable
{
    public void Dispose() { }

    public override void Draw()
    {
        ImGui.TextUnformatted("Moniqi 原生模拟连接器");
        ImGui.TextWrapped("请在 Unity 控制台中选择副本、阶段和 NPC 设置。");
        ImGui.Separator();
        ImGui.TextUnformatted("客户端状态：" + Plugin.Game.Status);
        ImGui.TextUnformatted("当前场地：" + (Plugin.Game.Zone?.Name ?? "未进入本地练习"));
        ImGui.TextUnformatted(runtime() == null ? "控制通道：未就绪" : "控制通道：已就绪");
        if (Plugin.Game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun { ShowingVictory: true } victory &&
            ImGui.Button("跳过托尔丹倒下动作", new Vector2(240, 0))) victory.FinishVictory();
        if (Plugin.Game.Zone != null && ImGui.Button("退出本地练习并返回", new Vector2(240, 0)))
            Plugin.Game.Leave();
    }
}
