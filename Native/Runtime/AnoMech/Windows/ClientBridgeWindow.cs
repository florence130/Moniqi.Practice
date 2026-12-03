using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace AnoMech.Windows;

public sealed class ClientBridgeWindow(Func<string?> practiceUnavailable) : Window("Moniqi 客户端连接###MoniqiClientBridge"), IDisposable
{
    public void Dispose() { }

    public override void Draw()
    {
        ImGui.TextUnformatted("Moniqi 副本练习室");
        if (practiceUnavailable() is { } reason)
        {
            ImGui.TextWrapped(reason);
            return;
        }
        ImGui.TextWrapped("请在 Windows 控制台中选择副本和阶段。");
        ImGui.Separator();
        ImGui.TextUnformatted("客户端状态：" + Plugin.Game.Status);
        ImGui.TextUnformatted("当前场地：" + (Plugin.Game.Zone?.Name ?? "未进入本地练习"));
        if (Plugin.Game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun { ShowingVictory: true } victory &&
            ImGui.Button("跳过托尔丹倒下动作", new Vector2(240, 0))) victory.FinishVictory();
        if (Plugin.Game.Zone != null && ImGui.Button("退出本地练习并返回", new Vector2(240, 0)))
            Plugin.Game.Leave();
    }
}
