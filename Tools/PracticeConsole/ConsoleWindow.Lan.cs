using System.Linq;
using System.Windows;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private bool SupportsRoomLan => current?.capabilities?.Contains(ControlContract.RoomKeyFeature) == true;
        private const string UpdateRoomsHint = "请更新练习插件并重启游戏，再使用小队密钥联机。";

        private void ClearRoomInputError(object sender, RoutedEventArgs e)
        {
            if (RoomInputError != null) RoomInputError.Visibility = Visibility.Collapsed;
        }

        private bool RejectRoomInput(string message)
        {
            RoomInputError.Text = message;
            RoomInputError.Visibility = Visibility.Visible;
            return false;
        }

        private bool TryReadLanOptions(out RoomOptions options)
        {
            options = null;
            if (!SupportsRoomLan) return RejectRoomInput(UpdateRoomsHint);
            if (!RoomLan.TryHost(RoomVirtualIp.Text, out var address))
            {
                RoomVirtualIp.Focus();
                RoomVirtualIp.SelectAll();
                return RejectRoomInput(RoomGuide.InvalidAddress);
            }
            options = new RoomOptions { address = RoomOptions.LanPrefix + address, port = 0 };
            return true;
        }
    }
}
