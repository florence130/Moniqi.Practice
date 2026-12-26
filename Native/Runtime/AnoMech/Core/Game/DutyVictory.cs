using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game;

// Presentation starts only after the terminal actor has left. It never owns combat time or a duty result.
internal sealed class DutyVictory(uint territory, bool preview)
{
    internal const ushort Music = 18;
    internal uint Territory { get; } = territory;
    internal bool Preview { get; } = preview;
    internal bool HostConfirmedClear { get; set; }
    internal string Name => Territory switch
    {
        968 => "幻想龙诗绝境战",
        1122 => "欧米茄绝境验证战",
        1238 => "光暗未来绝境战",
        1363 => "妖星乱舞绝境战",
        _ => string.Empty,
    };

    internal static void Present(SimWorld world, uint territory, bool preview = false, bool announce = true)
    {
        if (world.Victory != null || territory is not (968 or 1122 or 1238 or 1363)) return;
        world.Victory = new(territory, preview);
        world.SimEvents.Meter.Finish();
        if (!Plugin.Config.SuppressBgm) world.PlayBgm(Music);
        if (announce) world.Announce(world.Victory.Name + (preview ? "　阶段练习完成" : "　任务完成"));
    }
}
