using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using Dalamud.Game.Gui.NamePlate;
using Newtonsoft.Json.Linq;

namespace AnoMech.Control;

internal sealed class PracticePresentation : IDisposable
{
    private readonly Game game;
    private JObject? original;
    private ulong character;
    private int appliedJob;
    private long retryAfter;
    private const uint Key = 0x4D515052;
    private string alias = "冒险者";
    public string Alias => game.Mode == SessionMode.Local && game.Zone != null ? alias : "";
    public bool Outfit { get; private set; }
    public string Status { get; private set; } = "";

    public PracticePresentation(Game game)
    {
        this.game = game;
        game.InstanceExited += Leave;
        Plugin.NamePlates.OnNamePlateUpdate += Nameplates;
    }

    private void Nameplates(INamePlateUpdateContext _, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (Alias.Length == 0 || Plugin.ObjectTable.LocalPlayer is not { } player) return;
        foreach (var plate in handlers)
            if (plate.GameObjectId == player.GameObjectId) plate.Name = Alias;
    }

    public void Configure(string? value, bool outfit)
    {
        var name = (value ?? "").Trim();
        if (name.Length == 0) name = "冒险者";
        if (Encoding.UTF8.GetByteCount(name) > 31 || name.Any(c => !(char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '·')))
            throw new ArgumentException("练习名限 31 个 UTF-8 字节，可用汉字、字母、数字、空格和间隔符。");
        alias = name; Outfit = outfit; retryAfter = 0;
        Plugin.NamePlates.RequestRedraw();
        Tick();
    }

    private void Leave()
    {
        Outfit = false; alias = "冒险者"; retryAfter = 0;
        Tick(); Plugin.NamePlates.RequestRedraw();
    }

    public void Tick()
    {
        if (!Outfit && original == null) { Status = "使用客户端外观"; return; }
        if (Environment.TickCount64 < retryAfter || Plugin.ObjectTable.LocalPlayer is not { } player) return;
        var job = (int)player.ClassJob.RowId;
        if (original != null && character != Plugin.PlayerState.ContentId) return;
        if (Outfit && Alias.Length > 0 && appliedJob == job && original != null) return;
        retryAfter = Environment.TickCount64 + 3000;
        try
        {
            var pi = Plugin.PluginInterface;
            var apply = pi.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState");
            if (!Outfit || Alias.Length == 0)
            {
                if (original == null) return;
                Check(apply.InvokeFunc(original, player.ObjectIndex, Key, 7));
                Check(pi.GetIpcSubscriber<int, uint, int>("Glamourer.UnlockState").InvokeFunc(player.ObjectIndex, Key));
                original = null; appliedJob = 0; Status = "已恢复原外观"; return;
            }
            var (code, state) = pi.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState").InvokeFunc(player.ObjectIndex, Key);
            Check(code);
            if (state == null) throw new InvalidOperationException("读取角色外观失败。");
            var next = BuildOutfit(state,job);
            Check(apply.InvokeFunc(next, player.ObjectIndex, Key, 15));
            original ??= (JObject)state.DeepClone(); character = Plugin.PlayerState.ContentId; appliedJob = job;
            Status = "已应用拉拉菲尔职业装";
        }
        catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) { Status = "职业装需要在卫月中启用 Penumbra 和 Glamourer"; }
        catch (Exception e) { Status = "外观待处理 · " + e.Message; }
    }

    internal static JObject BuildOutfit(JObject state,int job)
    {
        var next = (JObject)state.DeepClone();
        var custom = next["Customize"] as JObject ?? throw new InvalidOperationException("外观格式不兼容。");
        foreach (var pair in new Dictionary<string,int> { ["Race"] = 3, ["Clan"] = 5, ["Gender"] = 1, ["Face"] = 1, ["Hairstyle"] = 1, ["BodyType"] = 1 })
        {
            if (custom[pair.Key] is not JObject part) throw new InvalidOperationException("缺少角色外观字段 " + pair.Key);
            part["Value"] = pair.Value; part["Apply"] = true;
        }
        var equipment = next["Equipment"] as JObject ?? throw new InvalidOperationException("缺少装备外观数据。");
        foreach (var pair in Gear(job))
        {
            if (equipment[pair.Key] is not JObject slot) throw new InvalidOperationException("缺少装备部位 " + pair.Key);
            slot["ItemId"] = pair.Value; slot["Apply"] = true;
        }
        return next;
    }

    private static Dictionary<string,uint> Gear(int job)
    {
        var preset = AllJobPartyPresets.All.FirstOrDefault(p => p.Member.ClassJob == job)?.Member
            ?? throw new InvalidOperationException("此职业没有练习外观。");
        var gear = new Dictionary<string,uint> { ["Head"] = preset.Head, ["Body"] = preset.Body, ["Hands"] = preset.Hands,
            ["Legs"] = preset.Legs, ["Feet"] = preset.Feet, ["MainHand"] = preset.MainHand };
        if (preset.OffHand != 0) gear["OffHand"] = preset.OffHand;
        // The five artifact slots are consecutive Item rows in the pinned CN sheets.
        // The original eight jobs already wear AF1 in the party presets.
        uint head = job switch
        {
            27 => 33982, 30 => 33992, 31 => 34002, 32 => 33997, 33 => 34007,
            34 => 34012, 35 => 34017, 37 => 34022, 38 => 34027, 39 => 34037,
            40 => 34032, 41 => 42686, 42 => 42691, _ => 0
        };
        if (head != 0)
        {
            gear["Head"] = head; gear["Body"] = head + 1; gear["Hands"] = head + 2;
            gear["Legs"] = head + 3; gear["Feet"] = head + 4;
        }
        return gear;
    }

    private static void Check(int code)
    {
        if (code is not (0 or 1)) throw new InvalidOperationException("Glamourer 返回 " + code);
    }

    public void Dispose()
    {
        game.InstanceExited -= Leave;
        Plugin.NamePlates.OnNamePlateUpdate -= Nameplates;
        Leave();
    }
}
