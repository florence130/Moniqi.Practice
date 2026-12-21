using System.Globalization;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private string MappingMode => (RoomNetwork.SelectedItem as ComboBoxItem)?.Tag as string;
        private bool SupportsMapping => current?.capabilities?.Contains(ControlContract.RoomPortMappingFeature) == true;
        private bool SupportsRoomIPv6 => current?.capabilities?.Contains(ControlContract.RoomIPv6Feature) == true;
        private bool SupportsRoomRelay => current?.capabilities?.Contains(ControlContract.RoomRelayFeature) == true;
        private const string UpdateRoomsHint = "请更新插件并重启游戏以使用 6 位邀请码，或在高级选项中直连建房。";

        private void RenderRoomNetwork(RoomSnapshot room, bool idle)
        {
            RoomMappingStatus.Text = room?.mappingDetail ?? "";
            RoomMappingStatus.Visibility = RoomMappingStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!idle) return;
            RoomNetwork.IsEnabled = SupportsMapping || SupportsRoomIPv6;
            RoomUpnpMode.IsEnabled = RoomManualMode.IsEnabled = SupportsMapping;
            RoomIPv6Mode.IsEnabled = SupportsRoomIPv6;
            if (MappingMode == "ipv6" ? !SupportsRoomIPv6 : MappingMode != null && !SupportsMapping)
                RoomNetwork.SelectedIndex = 0;
            UpdateRoomNetworkHint();
        }

        private void RoomNetworkChanged(object sender, RoutedEventArgs e)
        {
            if (CreateDirectRoom == null) return;
            if (sender == RoomNetwork && MappingMode == "ipv6" && SupportsRoomIPv6) DetectRoomIPv6();
            UpdateRoomNetworkHint();
        }

        private void RefreshRoomIPv6Clicked(object sender, RoutedEventArgs e) => DetectRoomIPv6();

        private void DetectRoomIPv6()
        {
            var previous = RoomIPv6Address.SelectedItem as string;
            var addresses = RoomIPv6.LocalAddresses().Select(a => a.ToString()).ToArray();
            RoomIPv6Address.ItemsSource = addresses;
            RoomIPv6Address.SelectedItem = addresses.Contains(previous) ? previous : addresses.FirstOrDefault();
            UpdateRoomNetworkHint();
        }

        private void UpdateRoomNetworkHint()
        {
            var mode = MappingMode;
            var automatic = mode == RoomPortMapping.Upnp;
            var ipv6 = mode == "ipv6";
            RoomIPv4Fields.Visibility = ipv6 ? Visibility.Collapsed : Visibility.Visible;
            RoomIPv6Fields.Visibility = RefreshRoomIPv6.Visibility = ipv6 ? Visibility.Visible : Visibility.Collapsed;
            PublicRoomFields.Visibility = mode == null || ipv6 ? Visibility.Collapsed : Visibility.Visible;
            RoomWanAutomatic.Visibility = automatic ? Visibility.Visible : Visibility.Collapsed;
            RoomWanAddress.Visibility = automatic ? Visibility.Collapsed : Visibility.Visible;
            CreateDirectRoom.Content = automatic ? "映射并创建直连房间" : "创建直连房间";
            if (mode == null)
            {
                RoomNetworkHint.Text = "填写队友能访问的本机 IPv4。异地可用公网映射、IPv6 直连或虚拟局域网。" +
                    ((!SupportsMapping || !SupportsRoomIPv6) && SupportsRoomAlias ? " 若部分选项不可用，请更新并重载练习插件。" : "");
                return;
            }
            if (ipv6)
            {
                RoomNetworkHint.Text = !IPAddress.TryParse(RoomIPv6Address.SelectedItem as string, out var ip)
                    ? "未检测到可用的本机 IPv6 地址。请确认宽带及网卡已启用 IPv6，再重新检测，或改用 IPv4 联机。"
                    : (RoomIPv6.UniqueLocal(ip) ? "这是本地 IPv6 地址，仅限互通的局域网或虚拟网络。"
                        : "双方需有可用的公网 IPv6。无需端口映射。") +
                      $"\n请在路由器和电脑允许 TCP {RoomPort.Text.Trim()} 入站。直连未加密，邀请码只私发给可信队友。";
                return;
            }
            var outer = string.IsNullOrWhiteSpace(RoomWanPort.Text) ? RoomPort.Text.Trim() : RoomWanPort.Text.Trim();
            var rule = $"TCP {outer} → {RoomAddress.Text.Trim()}:{RoomPort.Text.Trim()}";
            RoomNetworkHint.Text = (automatic
                ? $"需在路由器开启 UPnP。建房时申请临时映射，解散时尝试移除。\n{rule}"
                : $"请先在路由器设置端口转发，解散后自行关闭。\n{rule}") +
                "\n公网端口留空时与本机相同。直连未加密，邀请码只私发给可信队友。";
        }

        private static bool ValidPort(string text, out int port) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;

        private bool TryReadHostOptions(out RoomOptions options)
        {
            options = null;
            if (!ValidPort(RoomPort.Text, out var port)) { Notice.Text = "本机 TCP 端口范围为 1–65535。"; return false; }
            options = new RoomOptions { address = RoomAddress.Text.Trim(), port = port };
            var mode = MappingMode;
            if (mode == "ipv6")
            {
                if (!SupportsRoomIPv6) { Notice.Text = "请先更新并重载支持 IPv6 直连的练习插件。"; return false; }
                if (!RoomIPv6.TryParse(RoomIPv6Address.SelectedItem as string, out var ip))
                {
                    Notice.Text = "请重新检测并选择本机 IPv6 地址，或改用 IPv4 联机。";
                    return false;
                }
                options.address = ip.ToString();
                return true;
            }
            if (options.address.Contains(":")) { Notice.Text = "使用 IPv6 地址时，请选择「IPv6 直连」。"; return false; }
            if (mode == null) return true;
            if (!SupportsMapping) { Notice.Text = "请先更新并重载支持公网映射的练习插件。"; return false; }
            var outer = port;
            if (!string.IsNullOrWhiteSpace(RoomWanPort.Text) && !ValidPort(RoomWanPort.Text, out outer))
            {
                Notice.Text = "公网端口范围为 1–65535，留空时与本机端口相同。";
                return false;
            }
            if (mode == RoomPortMapping.Manual && string.IsNullOrWhiteSpace(RoomWanAddress.Text))
            {
                Notice.Text = "请填写路由器的公网 IPv4 地址。";
                return false;
            }
            options.portMapping = new RoomPortMapping { mode = mode, publicPort = outer,
                publicAddress = mode == RoomPortMapping.Manual ? RoomWanAddress.Text.Trim() : null };
            return true;
        }
    }
}
