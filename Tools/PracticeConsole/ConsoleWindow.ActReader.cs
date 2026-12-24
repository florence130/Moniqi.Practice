using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private string actReaderNote;
        private DateTime nextReaderCheck;
        private bool checkingReader, missingActRoot;
        private readonly Func<string, string[]> findActRoots = remembered => ActInstallation.Find(remembered, false);
        private readonly Func<bool> readerInUse = () => ActInstallation.Busy(false);
        private readonly Func<string, string[]> findCafeRoots = remembered => ActInstallation.Find(remembered, true);
        private readonly Func<bool> cafeInUse = () => ActInstallation.Busy(true);
        private bool ReaderEnabled => ActProfile.actReaderState is "enable" or "ready";
        private bool OfferActReader => PracticeActSetup.For(IsCafe) != null && !ReaderEnabled && ActProfile.actReaderState != "remove";

        private void ShowActReaderStatus(RuntimeSnapshot snapshot)
        {
            speech.PracticeLink = ReaderEnabled ? actLink : null;
            bool pendingUpdate = ActProfile.actReaderState == "ready" && PracticeActSetup.For(IsCafe) is { } bundled &&
                ActProfile.actReaderHash != bundled;
            CheckActButton.Content = OfferActReader ? (IsCafe ? "接入咖啡并测试" : "接入呆萌并测试") :
                pendingUpdate || actLink.NeedsPartyReader ? "检查插件更新" : "测试联动";
            bool removing = ActProfile.actReaderState == "remove";
            RemoveActReader.Visibility = ReaderEnabled || removing ? Visibility.Visible : Visibility.Collapsed;
            RemoveActReader.Content = missingActRoot ? "忘记原位置" :
                removing ? "取消移除" : ActProfile.actReaderHash == null ? "取消接入" : "移除练习插件";
            RemoveActReader.IsEnabled = !checkingReader;
            ActNativeStatus.ToolTip = ActProfile.actReaderRoot;
            ActNativeStatus.Text = pendingUpdate ? actReaderNote ?? ReaderUpdateHint(ActName) :
                ReaderEnabled && actLink.Connected ? actLink.Describe(snapshot) :
                actReaderNote ?? (OfferActReader ? "首次接入会自动添加练习插件，可在高级设置中移除。原有悬浮窗和触发器设置保留。" :
                removing ? "等待" + ActName + " 退出后移除练习插件。" :
                ReaderEnabled ? "等待" + ActName + " 连接。" : "");
        }

        private static string ReaderUpdateHint(string name) =>
            $"旧版练习插件可能在倒计时后提示未设置小队。保持帮手开启，退出{name}，等插件就绪后再启动。";

        private void ForgetActReader(object sender, RoutedEventArgs e)
        {
            if (checkingReader) return;
            var previous = ActProfile.actReaderState;
            var root = ActProfile.actReaderRoot;
            var digest = ActProfile.actReaderHash;
            ActProfile.actReaderState = missingActRoot ? null : previous == "remove" ? "ready" : digest == null ? null : "remove";
            if (ActProfile.actReaderState == null) ActProfile.actReaderRoot = ActProfile.actReaderHash = null;
            if (!Save())
            {
                ActProfile.actReaderState = previous;
                ActProfile.actReaderRoot = root;
                ActProfile.actReaderHash = digest;
                actReaderNote = "无法保存更改，保留原接入选择。";
            }
            else
            {
                actReaderNote = null;
                missingActRoot = false;
                actLink.Disconnect();
                CheckActReader(true);
            }
            ObserveAct(client.View.State == "connected" ? current : null);
        }

        private async void CheckActReader(bool force = false)
        {
            if (checkingReader || !IsLoaded || !force && DateTime.UtcNow < nextReaderCheck) return;
            var profile = ActProfile;
            var cafe = IsCafe;
            var provider = ActName;
            var find = cafe ? findCafeRoots : findActRoots;
            var busy = cafe ? cafeInUse : readerInUse;
            var state = profile.actReaderState;
            bool remove = state == "remove";
            if (!remove && (PracticeActSetup.For(cafe) == null || !ReaderEnabled ||
                state == "ready" && actLink.Connected && !actLink.NeedsPartyReader && ActProfile.actReaderHash == PracticeActSetup.For(cafe) && !force)) return;
            checkingReader = true;
            CalloutChoice.IsEnabled = false;
            RemoveActReader.IsEnabled = false;
            var root = profile.actReaderRoot;
            var digest = profile.actReaderHash;
            nextReaderCheck = DateTime.UtcNow.AddSeconds(2);
            try
            {
                if (string.IsNullOrEmpty(root) && !remove && digest == null)
                {
                    var remembered = profile.detectedActRoot;
                    var targets = await Task.Run(() => find(remembered));
                    if (!IsLoaded || profile != ActProfile) return;
                    if (targets.Length != 1)
                    {
                        actReaderNote = targets.Length == 0 ? "请打开" + provider + "，帮手会自动识别。" :
                            "发现多份" + provider + "，暂不更改。只保留要接入的那一份运行即可。";
                        return;
                    }
                    profile.actReaderRoot = root = targets[0];
                    if (!Save())
                    {
                        profile.actReaderRoot = null;
                        actReaderNote = "无法保存 ACT 位置，未修改配置。";
                        return;
                    }
                }
                missingActRoot = !await Task.Run(() => PracticeActSetup.Matches(root, cafe));
                if (!IsLoaded || profile != ActProfile) return;
                if (missingActRoot)
                {
                    actReaderNote = "找不到原 ACT 目录。更换位置后，可在高级设置中忘记原位置并重新接入。";
                    nextReaderCheck = DateTime.UtcNow.AddSeconds(15);
                    return;
                }
                if (state == "ready" && digest == PracticeActSetup.For(cafe) &&
                    await Task.Run(() => PracticeActSetup.Registered(root, digest)))
                {
                    actReaderNote = await Task.Run(busy)
                        ? "已登记，等待" + provider + " 加载练习插件。"
                        : "练习插件已就绪，等待打开" + provider + "。";
                    nextReaderCheck = DateTime.UtcNow.AddSeconds(15);
                    return;
                }
                if (await Task.Run(busy))
                {
                    actReaderNote = remove ? provider + " 正常退出后自动移除练习插件。" :
                        state == "ready" && digest != PracticeActSetup.For(cafe)
                            ? ReaderUpdateHint(provider)
                            : "已识别" + provider + "。保持帮手开启，所选 ACT 正常退出后自动配置，下次启动生效。";
                    return;
                }
                if (!IsLoaded || profile != ActProfile) return;
                var hash = await Task.Run(() => PracticeActSetup.Apply(root, remove, digest, busy));
                profile.actReaderHash = hash;
                profile.actReaderState = remove ? null : "ready";
                if (remove) profile.actReaderRoot = null;
                else profile.detectedActRoot = root;
                actReaderNote = remove ? null : "练习插件已就绪，等待打开" + provider + "。";
                nextReaderCheck = DateTime.UtcNow.AddSeconds(15);
                if (!Save()) actReaderNote = "ACT 配置已更新，帮手未能保存状态。";
            }
            catch (InvalidDataException ex)
            {
                actReaderNote = ex.Message;
                nextReaderCheck = DateTime.UtcNow.AddMinutes(1);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                actReaderNote = "暂时无法更新所选 ACT 的练习插件。帮手会重试，请检查目录是否可写。";
                nextReaderCheck = DateTime.UtcNow.AddSeconds(15);
            }
            finally
            {
                checkingReader = false;
                CalloutChoice.IsEnabled = true;
                if (profile != ActProfile) { actReaderNote = null; missingActRoot = false; nextReaderCheck = default; }
                if (IsLoaded) ShowActReaderStatus(current);
            }
        }
    }
}
