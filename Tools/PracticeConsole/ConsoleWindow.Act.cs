using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private PracticePanel practicePanel;
        private bool panelDismissed, panelWasPreview;

        private void PresentPanels(ActOverlays.PanelFrame frame)
        {
            bool hasClock = frame.Timeline != null, hasMeter = frame.Meter != null;
            var plugin = !ReaderEnabled || overlays.DesktopOnly ? null : actLink.Drawing(current, overlays.PreviewActive);
            var parts = new List<string>();
            if (plugin?.timeline == true && ActTimeline.IsChecked == true) parts.Add("时间轴 · ACT 练习插件");
            if (plugin?.meterStatus != null && plugin.style == ActProfile.actStyle && ActMeter.IsChecked == true)
            {
                parts.Add(ActName + " · " + plugin.style + " · " + (plugin.meterStatus switch
                {
                    "streaming" => "临时窗口已接收数据", "existing" => "原窗口已接收数据",
                    "delivered" => "已向原窗口发送数据", "loading" => "等待皮肤连接",
                    "disabled" => "ACT 中已关闭练习窗口", "timeout" => "皮肤未连接，请检查页面或网络",
                    "combat" => "正式战斗中已暂停练习显示", "waiting" => "等待第一笔结算",
                    "unavailable" => "未加载 OverlayPlugin", "source" => "本地皮肤或数据服务不可用",
                    _ => "窗口未能打开，请检查 OverlayPlugin"
                }));
            }
            if (!hasClock && !hasMeter)
            {
                panelDismissed = false;
                practicePanel?.Hide();
                var style = ActMeter.IsChecked != true ? "时间轴" : MeterPresets.Contains(ActProfile.actStyle) ? ActProfile.actStyle : "自定义 DPS";
                PanelStatus.Text = parts.Count > 0 ? string.Join("　", parts) : ActMeter.IsChecked == true || ActTimeline.IsChecked == true
                    ? overlays.DesktopOnly ? "开练时由帮手显示悬浮窗。" : ActName + " · " + style + " · 开练后同步。" : "";
                return;
            }
            if (panelWasPreview != frame.Preview) panelDismissed = false;
            panelWasPreview = frame.Preview;
            if (hasClock) parts.Add("时间轴 · " + (frame.ActTimeline ? "ACT" : "帮手"));
            if (hasMeter) parts.Add("DPS · " + (frame.LocalMeter ? "帮手" : frame.ActMeter ? ActName + " 独立窗口" : "等待" + ActName + " 窗口"));
            if ((!hasClock || frame.ActTimeline) && (!hasMeter || !frame.LocalMeter || frame.ActMeter)) practicePanel?.Hide();
            else if (panelDismissed) parts.Add("帮手窗口已隐藏");
            else
            {
                if (practicePanel == null)
                {
                    practicePanel = new PracticePanel(settings);
                    practicePanel.Dismiss += () => { panelDismissed = true; practicePanel.Hide(); };
                    practicePanel.Closed += (_, __) => { panelDismissed = true; practicePanel = null; };
                }
                practicePanel.Present(frame);
            }
            PanelStatus.Text = (frame.Preview ? "预览　" : "") + string.Join("　", parts);
        }

        private CalloutMode SelectedCallout => CalloutsEnabled.IsChecked != true ? CalloutMode.Off :
            IsCafe ? CalloutMode.Cafe : CalloutMode.DieMoe;

        private void ConfigureCallouts()
        {
            var mode = SelectedCallout;
            requestRaidboss = mode != CalloutMode.Off;
            ShowActReaderStatus(current);
            DescribeChair();
            TestSpeechButton.IsEnabled = requestRaidboss;
            TriggerOptions.Visibility = requestRaidboss ? Visibility.Visible : Visibility.Collapsed;
            CalloutHint.Text = "由" + ActName + " 当前的 TTS 引擎播报。切换 ACT 会同时切换 DPS 和语音。";
            speech.Configure(mode, VoiceEndpoint, ActSpeech.DefaultPort);
        }

        private async void CheckAct(object sender, RoutedEventArgs e)
        {
            CheckActButton.IsEnabled = false;
            try
            {
                if (OfferActReader)
                {
                    ActProfile.actReaderState = "enable";
                    actReaderNote = null;
                    if (!Save())
                    {
                        ActProfile.actReaderState = null;
                        actReaderNote = "无法保存接入选择，未修改 ACT。";
                    }
                    else CheckActReader(true);
                }
                else if (ReaderEnabled && (actLink.NeedsPartyReader || ActProfile.actReaderHash != PracticeActSetup.For(IsCafe)))
                {
                    CheckActReader(true);
                    return;
                }
                else if (ReaderEnabled && !actLink.Connected) CheckActReader(true);
                var selectedProfile = ActProfile;
                await FindChairAsync(true);
                if (!IsLoaded || selectedProfile != ActProfile) return;
                panelDismissed = false;
                if (ActOverlays.InPull(current))
                {
                    SpeechReceipt.Text = "练习中已刷新检测，保留本轮播报和实时数据。";
                    return;
                }
                overlays.CheckPanels();
                ObserveAct(client.View.State == "connected" ? current : null);
                var route = SelectedCallout;
                if (route == CalloutMode.Off) return;
                if (!settings.chairRules || Id(Duty) == "top" || PracticeCallouts.IsOmega(current))
                {
                    await speech.Test();
                    return;
                }
                var group = Id(Duty) switch { "fru" => "U7a", "dragonsong" => "U6a", _ => PracticeCallouts.Group(current) };
                var profile = group == null ? chairProfiles.Values.OrderBy(p => p.Group).FirstOrDefault() :
                    chairProfiles.TryGetValue(group, out var chosen) ? chosen : null;
                if (profile == null)
                {
                    var dutyName = group == "U6a" ? "龙诗" : group == "U7a" ? "伊甸" : "宝宝椅";
                    await speech.Test();
                    if (IsLoaded && !ActOverlays.InPull(current) && route == SelectedCallout)
                        SpeechReceipt.Text += $"　未载入{dutyName}规则，本次仅测试基础语音。";
                    return;
                }
                var strategy = settings.actChairOptions;
                var frame = await Task.Run(() => ChairRuleSample.Evaluate(profile, strategy));
                if (!IsLoaded || ActOverlays.InPull(current) || route != SelectedCallout || !settings.chairRules ||
                    !chairProfiles.TryGetValue(profile.Group, out var selected) || selected != profile) return;
                if (frame.Speech.Length == 0) { SpeechReceipt.Text = "测试事件未生成语音，请检查宝宝椅规则和攻略设置。"; return; }
                await speech.TestRule(frame.Speech[0]);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            { SpeechReceipt.Text = "联动测试未完成，请检查已加载的副本和语音设置。"; }
            finally { CheckActButton.IsEnabled = true; }
        }

        private async void TestSpeech(object sender, RoutedEventArgs e)
        {
            TestSpeechButton.IsEnabled = false;
            try { await speech.Test(); }
            finally { TestSpeechButton.IsEnabled = true; }
        }

        private async void ImportChairVoices(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "选择呆萌 ACT 压缩包、ACT 主程序或宝宝椅原版 XML（仅读取）", Multiselect = true,
                Filter = "支持的文件|*.7z;*.xml;Advanced Combat Tracker.exe;点我启动ACT.exe;RainbowMage.OverlayPlugin.config.json|呆萌 ACT 压缩包|*.7z|宝宝椅原版 XML|*.xml|ACT 主程序（只定位目录）|*.exe" };
            if (dialog.ShowDialog(this) != true) return;
            await ImportChairSources(dialog.FileNames);
        }

        private async Task<bool> ImportChairSources(string[] files, bool shortcut = false)
        {
            if (importingChair) return false;
            importingChair = true;
            ChairImport.IsEnabled = AdvancedChairImport.IsEnabled = false;
            SpeechReceipt.Text = "正在只读检查宝宝椅原版和 ACT 语音配置…";
            try
            {
                var imported = await Task.Run(() => ChairFiles.Import(files, ChairDirectory));
                if (!IsLoaded) return false;
                if (!shortcut && !IsCafe && ActProfile.actReaderState == null)
                {
                    var selected = files.Where(ActInstallation.IsActExecutable).Select(Path.GetDirectoryName)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Where(PracticeActSetup.IsDieMoe).ToArray();
                    if (selected.Length == 1) { settings.detectedActRoot = selected[0]; Save(); }
                }
                if (imported.Rules.Count == 0)
                {
                    SpeechReceipt.Text = "没有匹配的 U6a 或 U7a 原版文件，未更改设置。请检查导出版本。";
                    return false;
                }
                bool sameSource = settings.chairProfileHashes != null && imported.Rules.Values.All(p =>
                    settings.chairProfileHashes.TryGetValue(p.Group, out var digest) && digest == p.Digest);
                settings.chairProfileHashes ??= new Dictionary<string, string>();
                foreach (var entry in imported.Rules)
                {
                    chairProfiles[entry.Key] = entry.Value;
                    settings.chairProfileHashes[entry.Key] = entry.Value.Digest;
                }
                ChairRules.IsChecked = settings.chairRules = true;
                if (!IsCafe && imported.DieMoe?.Endpoint is string address && OverlayConnection.TryEndpoint(address, out _))
                    settings.cactbotAddress = settings.detectedActAddress = address;
                CalloutsEnabled.IsChecked = true;
                ConfigureCallouts();
                ApplyChair();
                var result = "已只读载入 " + string.Join("、", imported.Rules.Values.Select(p => p.Group + " " + p.Version)) + "。";
                if (!chairProfiles.ContainsKey("U6a")) result += "龙诗需另选 U6a XML。";
                if (!chairProfiles.ContainsKey("U7a")) result += "伊甸需另选 U7a XML。";
                SpeechReceipt.Text = Save() ? result : result + "设置保存失败。";
                return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException &&
                (ex.HResult == unchecked((int)0x800700E1) || ex.HResult == unchecked((int)0x800700E2)))
            {
                SpeechReceipt.Text = "系统阻止了文件读取。请保留安全防护，改选可读取的原版 XML，无需启动安装程序。";
                return false;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                SpeechReceipt.Text = "读取失败。请选择完整、未加密的呆萌包或对应 XML，每个副本只选一个版本。";
                return false;
            }
            finally { importingChair = false; ChairImport.IsEnabled = AdvancedChairImport.IsEnabled = true; }
        }

        private void ResetChairVoices(object sender, RoutedEventArgs e)
        {
            speech.ChairVoices = settings.actChairVoices = null;
            ChairRules.IsChecked = settings.chairRules = false;
            ApplyChair();
            SpeechReceipt.Text = Save() ? "已恢复默认练习播报。" : "已恢复默认练习播报，但未能保存设置。";
        }


    }
}
