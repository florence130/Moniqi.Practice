using AnoMech.Core.Combat;
using System.Text.Json;

internal static class EquipmentSyncTests
{
    public static void Run(Action<bool, string> check)
    {
        check(EquipmentSyncCalculator.CalculateSlotCap(736,90,85)==56 &&
            EquipmentSyncCalculator.CalculateSlotCap(685,100,67)==46 &&
            EquipmentSyncCalculator.CalculateSlotCap(1603,90,85)==123,
            "independent cap arithmetic matches upstream in-game-labelled 270/530 regression vectors");
        using var json = JsonDocument.Parse(File.ReadAllText("Sources/Combat/cn-gear-sync-sources.json"));
        var root = json.RootElement;
        var level = root.GetProperty("ItemLevel")[0];
        var item = root.GetProperty("Item")[0];
        int Cap(uint id, string field)
        {
            var param = root.GetProperty("BaseParam").EnumerateArray().Single(p => p.GetProperty("RowId").GetUInt32() == id);
            return EquipmentSyncCalculator.CalculateSlotCap(level.GetProperty(field).GetInt32(),
                param.GetProperty("MeldParam")[item.GetProperty("BaseParamModifier").GetInt32()].GetInt32(),
                param.GetProperty("TwoHandWeaponPercent").GetInt32());
        }
        var caps = new Dictionary<uint,int> { [5]=Cap(5,"Mind"), [3]=Cap(3,"Vitality"), [44]=Cap(44,"Determination"), [27]=Cap(27,"CriticalHit") };
        check(caps[5] == 304 && caps[3] == 288 && caps[44] == 269, "actual CN605 rows produce SCH two-hand caps MND304 VIT288 sub269");
        var source = new EquipmentSyncItem("mainHand",37867,615,
            new Dictionary<uint,int>{[5]=321,[3]=308,[44]=275,[27]=193},new Dictionary<uint,int>{[27]=72},caps,true,"CN Item37867 + explicitly synthetic materia72");
        var result = EquipmentSyncCalculator.Calculate(605,new[]{source},new[]{"mainHand"});
        check(result.Supported && result.StatDelta[5] == -17 && result.StatDelta[3] == -20 && result.StatDelta[44] == -6 && result.StatDelta[27] == -72,
            "615-to605 per-item clamp removes materia while preserving below-cap native stat");
        check(!result.FullCharacterProfile, "equipment delta never claims food/party/job/level complete character sync");
        var unchanged = EquipmentSyncCalculator.Calculate(615,new[]{source},new[]{"mainHand"});
        check(unchanged.Supported && unchanged.StatDelta.Values.All(n=>n==0), "at-target item retains effective materia and attributes");
        var missing = EquipmentSyncCalculator.Calculate(605,new[]{source},new[]{"mainHand","head"});
        check(!missing.Supported && missing.StatDelta.Count==0, "missing equipment inventory does not expose partial applicable delta");
        check(!EquipmentSyncCalculator.Calculate(605,new[]{source with{ResolvedQualityAndRelicStats=false}},new[]{"mainHand"}).Supported,
            "unresolved HQ or relic attributes rejected");
        check(!EquipmentSyncCalculator.Calculate(605,new[]{source with{TargetCaps=new Dictionary<uint,int>()}},new[]{"mainHand"}).Supported,
            "missing cap rejected rather than assumed zero");
    }
}
