using System;
using System.Threading.Tasks;
using Triggernometry.Core;
using Triggernometry.PluginBridges;

internal static partial class PracticeActHost
{
    private static async Task CheckPracticePartyNotice()
    {
        var known = new Trigger { Id = new Guid("09ae4800-5ac2-4adf-95cf-210878847e65"), Name = "检查配置 / 小队" };
        var blocked = new Trigger { Id = known.Id, Name = known.Name, ZoneBlocked = true };
        var custom = new Trigger { Id = Guid.NewGuid(), Name = known.Name };
        var renamed = new Trigger { Id = known.Id, Name = "Other" };
        RealPlugin.Add(known, blocked, custom, renamed);
        var entering = new { version = 1, client = Client, practiceZone = 1122 };
        BridgeFFXIV.ZoneID = 968;
        var mismatch = await Send(entering);
        Check(!(bool)mismatch["partyNoticePaused"] && !known.ZoneBlocked, "a different parser zone keeps its normal party check");
        BridgeFFXIV.ZoneID = 1122;
        await Task.Delay(550);
        var matched = await Send(entering);
        Check((bool)matched["partyNoticePaused"] && known.ZoneBlocked && !custom.ZoneBlocked && !renamed.ZoneBlocked,
            "only the matching built-in practice party warning is paused before combat");
        await Send(new { version = 1, client = Client, release = true });
        Check(!known.ZoneBlocked && blocked.ZoneBlocked && !custom.ZoneBlocked && !renamed.ZoneBlocked,
            "disconnect restores only the runtime flag owned by this reader");
        BridgeFFXIV.ZoneID = 887;
        var tea = new { version = 1, client = Client, practiceZone = 887 };
        var countdown = await Send(tea);
        Check((bool)countdown["partyNoticeSupported"] && (bool)countdown["partyNoticePaused"] && known.ZoneBlocked,
            "TEA pauses the saved-party check during countdown before the first damage page");
        var combat = await Send(new { version = 1, client = Client, practiceZone = 887, live = true });
        Check((bool)combat["partyNoticePaused"] && known.ZoneBlocked && !custom.ZoneBlocked,
            "TEA retains the pause across combat start");
        await Send(new { version = 1, client = Client, live = false });
        Check(!known.ZoneBlocked && blocked.ZoneBlocked, "TEA exit restores the original party rule");
        BridgeFFXIV.ZoneID = 1122;
        await Send(entering);
        BridgeFFXIV.ZoneID = 0;
        await Task.Delay(550);
        await Send(entering);
        Check(!known.ZoneBlocked && blocked.ZoneBlocked, "a parser zone exit restores the rule even with a stale practice frame");
        await Send(new { version = 1, client = Client, live = false });
        BridgeFFXIV.ZoneID = 1122;
        await Send(entering);
        RealPlugin.ChangeZone("Filtered");
        BridgeFFXIV.ZoneID = 0;
        await Send(new { version = 1, client = Client, live = false });
        Check(known.ZoneBlocked && blocked.ZoneBlocked, "a new zone's own block is respected on exit");
        RealPlugin.ChangeZone("Practice");
        known.ZoneBlocked = false;
    }
}
