using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Starlit.Hall
{
    // The two hall menus and the desktop duty picker share this release switch.
    public static class HallFeatures
    {
        public static bool ActionLabEnabled => false;
    }

    // The console is a controller and public scoreboard. Card identities and selections
    // belong to the Dalamud front end and never appear in these messages.
    public sealed class HallCommand
    {
        public string Operation { get; set; } = "status";
        public string Session { get; set; } = "";
        public string Address { get; set; } = "";
        public string Invite { get; set; } = "";
        public string Nickname { get; set; } = "";
        public bool FillSeat { get; set; }
    }
    public sealed class HallSeat
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
        public string State { get; set; } = "";
        public string Kind { get; set; } = "";
        public bool Active { get; set; }
        public int Remaining { get; set; } = -1;
        public int Points { get; set; }
        public int Total { get; set; }
    }
    public sealed class HallState
    {
        public string Session { get; set; } = "";
        public string Version { get; set; } = "";
        public string Mode { get; set; } = "";
        public string Phase { get; set; } = "";
        public string Status { get; set; } = "";
        public string Error { get; set; } = "";
        public string Invite { get; set; } = "";
        public string Network { get; set; } = "";
        public string SavedNickname { get; set; } = "";
        public bool Busy { get; set; }
        public bool CanEnter { get; set; }
        public bool CanSeat { get; set; }
        public bool CanStart { get; set; }
        public bool CanNext { get; set; }
        public bool CanView { get; set; }
        public bool CanLeave { get; set; }
        public bool Settled { get; set; }
        public int Number { get; set; }
        public int Bid { get; set; }
        public int Factor { get; set; }
        public string Bonus { get; set; } = "";
        public HallSeat[] Seats { get; set; } = Array.Empty<HallSeat>();
    }
    public static class HallProtocol
    {
        public const int Limit = 8192;
        public const string InvitePrefix = "MQH1-";
        public const string KeyPrefix = "MQH2-";
        public const int InviteLength = 116;
        public static string Pipe(int pid) => "Moniqi.Tataru.GameHall.v2." + pid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        private static readonly Encoding Utf8 = new UTF8Encoding(false,true);
        public static async Task Write(Stream pipe,string json,CancellationToken token)
        {
            var bytes=Utf8.GetBytes(json);
            if(bytes.Length==0 || bytes.Length>Limit) throw new InvalidDataException();
            var length=BitConverter.GetBytes(bytes.Length);
            await pipe.WriteAsync(length,0,4,token).ConfigureAwait(false);
            await pipe.WriteAsync(bytes,0,bytes.Length,token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
        }
        private static async Task<byte[]> ReadBytes(Stream pipe,int length,CancellationToken token)
        {
            if(length<=0 || length>Limit) throw new InvalidDataException();
            var bytes=new byte[length];
            for(int offset=0;offset<length;)
            {
                var n=await pipe.ReadAsync(bytes,offset,length-offset,token).ConfigureAwait(false);
                if(n==0)throw new EndOfStreamException();
                offset+=n;
            }
            return bytes;
        }
        public static async Task<string> Read(Stream pipe,CancellationToken token)
        {
            int length=BitConverter.ToInt32(await ReadBytes(pipe,4,token).ConfigureAwait(false),0);
            return Utf8.GetString(await ReadBytes(pipe,length,token).ConfigureAwait(false));
        }
    }
}
