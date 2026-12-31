using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private sealed class ErrorItem
        {
            internal string Code, Label, Report;
            internal long Ticks;
            public override string ToString() => Label;
        }

        private readonly List<ErrorItem> recentErrors = new List<ErrorItem>();
        private long seenPluginFault, seenPipeFault;
        private string seenRoomFault, seenRuntimeProblem, seenLoadProblem;

        internal static PracticeFault ClassifyFailure(Exception error, PracticeFault fallback)
        {
            for (var e = error; e != null; e = e.InnerException)
            {
                if (e is UnauthorizedAccessException) return PracticeFault.Write;
                if (e is FileNotFoundException || e is DirectoryNotFoundException) return PracticeFault.Missing;
                if (e is InvalidDataException) return PracticeFault.Integrity;
                if (e is ComponentDownload.RouteFailure route)
                    return route.Problem == ComponentDownload.RouteProblem.Integrity ? PracticeFault.Integrity
                        : route.Problem == ComponentDownload.RouteProblem.Timeout ? PracticeFault.DownloadTimeout : PracticeFault.Download;
                if (e is TimeoutException || e is OperationCanceledException ||
                    e is WebException web && web.Status == WebExceptionStatus.Timeout) return PracticeFault.DownloadTimeout;
                if (e is HttpRequestException || e is WebException) return PracticeFault.Download;
            }
            return fallback;
        }

        private string ShowFailure(PracticeFault fallback, Exception error, PracticeChannel? channel = null)
        {
            var fault = ClassifyFailure(error, fallback);
            RememberError(fault, fault.Stamp(error), channel);
            // Keep the original actionable detail on this computer. It never enters ErrorItem.
            return fault.WithDetail(error.Message);
        }

        private void RememberError(PracticeFault fault, DiagnosticSnapshot stamp = null, PracticeChannel? channel = null,
            ControlTimeoutStage timeoutStage = ControlTimeoutStage.None)
        {
            stamp = stamp ?? fault.Stamp();
            if (stamp.utcTicks <= 0 || stamp.utcTicks > DateTime.MaxValue.Ticks) return;
            var at = new DateTime(stamp.utcTicks, DateTimeKind.Utc);
            var runtime = channel.HasValue ? null : current;
            var environment = channel == PracticeChannel.Soil ? "soil" : channel == PracticeChannel.Blue ? "blue" : runtime?.practiceFramework;
            var report = fault.Report(stamp, typeof(ConsoleWindow).Assembly.GetName().Version.ToString(),
                runtime?.pluginVersion, environment, runtime?.pluginBuildId);
            var stage = timeoutStage switch
            {
                ControlTimeoutStage.Connect => "连接插件管道",
                ControlTimeoutStage.Hello => "与插件握手",
                ControlTimeoutStage.Status => "刷新插件状态",
                ControlTimeoutStage.Command => "等待命令确认",
                ControlTimeoutStage.Receipt => "查询命令回执",
                _ => null
            };
            if (stage != null) report += Environment.NewLine + "超时阶段  " + stage;
            if (recentErrors.Any(item => item.Code == fault.Code && item.Ticks == stamp.utcTicks)) return;
            if (recentErrors.Count != 0 && recentErrors[0].Code == fault.Code &&
                Math.Abs(stamp.utcTicks - recentErrors[0].Ticks) < TimeSpan.TicksPerSecond * 30)
                recentErrors.RemoveAt(0);
            recentErrors.Insert(0, new ErrorItem { Code = fault.Code, Ticks = stamp.utcTicks,
                Label = at.ToLocalTime().ToString("HH:mm:ss") + "   " + fault.Summary, Report = report });
            if (recentErrors.Count > 8) recentErrors.RemoveAt(8);
            ErrorButton.Content = "错误报告  ·  " + fault.Code;
            ErrorButton.ToolTip = fault.Message;
            ErrorButton.Visibility = Visibility.Visible;
        }

        private void ObserveErrors(ControlClientView view)
        {
            if (view.Diagnostic is DiagnosticSnapshot pipe && pipe.utcTicks != seenPipeFault &&
                PracticeFault.Find(pipe.code) is PracticeFault pipeFault)
            {
                seenPipeFault = pipe.utcTicks;
                RememberError(pipeFault, pipe, timeoutStage: view.TimeoutStage);
            }
            var item = current?.diagnostic;
            if (item != null && item.utcTicks != seenPluginFault && PracticeFault.Find(item.code) is PracticeFault fault)
            {
                seenPluginFault = item.utcTicks;
                RememberError(fault, item);
            }
            var problem = current?.state == "compatibility" ? PracticeFault.Compatibility
                : current?.state == "unavailable" ? PracticeFault.Observation : null;
            if (problem != null && seenRuntimeProblem != problem.Code && item == null) RememberError(problem);
            seenRuntimeProblem = problem?.Code;
            var room = current?.room;
            var roomFault = PracticeFault.Prefix(room?.detail) ?? PracticeFault.Prefix(room?.mappingDetail)
                ?? (string.IsNullOrWhiteSpace(room?.startFailure) ? null : PracticeFault.RoomStart);
            if (roomFault != null && seenRoomFault != roomFault.Code && item?.code != roomFault.Code) RememberError(roomFault);
            seenRoomFault = roomFault?.Code;
            if (current == null && practiceLoadFailure != null && seenLoadProblem != practiceLoadFailure)
                RememberError(PracticeFault.Load, null, ConnectedChannel);
            seenLoadProblem = current == null ? practiceLoadFailure : null;
        }

        private void OpenErrors(object sender, RoutedEventArgs e)
        {
            // Freeze the selection while the user is reading or copying, even on reconnect.
            ErrorList.ItemsSource = recentErrors.ToArray();
            ErrorList.SelectedIndex = 0;
            ErrorOverlay.Visibility = Visibility.Visible;
            CloseErrorsButton.Focus();
        }

        private void ErrorSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            ErrorReport.Text = (ErrorList.SelectedItem as ErrorItem)?.Report ?? "";
            CopyErrorStatus.Text = "";
        }

        private void CopyError(object sender, RoutedEventArgs e)
        {
            if (ErrorReport.Text.Length == 0) return;
            try { Clipboard.SetText(ErrorReport.Text); CopyErrorStatus.Text = "报告已复制"; }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                ErrorReport.Focus();
                ErrorReport.SelectAll();
                CopyErrorStatus.Text = "请按 Ctrl+C 复制";
            }
        }

        private void CloseErrors(object sender, RoutedEventArgs e)
        {
            ErrorOverlay.Visibility = Visibility.Collapsed;
            ErrorButton.Focus();
        }

        private void ErrorsKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || ErrorList.IsDropDownOpen) return;
            e.Handled = true;
            CloseErrors(sender, e);
        }
    }
}
