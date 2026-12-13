using AnoMech.Core.Combat;

internal static class ProfileBuilderTests
{
    public static void Run(Action<bool,string> check)
    {
        var equipment=new EquipmentSyncResult(true,new Dictionary<uint,int>{{5,-17},{44,-6}},
            new Dictionary<string,IReadOnlyDictionary<uint,int>>(),Array.Empty<string>());
        var input=new CombatProfileInput("CN-test",28,90,false,new Dictionary<uint,int>{{5,2769},{44,1754},{19,400}},
            122,120,115,1.3m,"CN Trait69 level40 value30 SCH membership",equipment,true,new[]{"party unresolved"});
        var result=CombatProfileBuilder.Build(input);
        check(result.Current?.MainStat==2769 && result.Projected605?.MainStat==2752 && result.Projected605.WeaponDamage==120,
            "profile projection preserves current racial/base totals and subtracts only supplied equipment delta");
        check(!result.FullCoverage && result.Unsupported.Contains("party unresolved"),"unresolved party context survives numeric projection");
        check(CombatProfileBuilder.Build(input with {JobId=24}).Current==null,"SCH profile never silently becomes another job profile");
        check(CombatProfileBuilder.Build(input with {EquipmentCoverage=false}).Projected605==null,"partial equipment cannot produce projected profile");
        check(CombatProfileBuilder.Build(input with {TraitEvidence=""}).Current==null,"trait provenance required");
        var party=CombatProfileBuilder.Build(input with{CurrentUnresolvedContext=Array.Empty<string>()});
        check(party.CurrentCoverage&&!party.ProjectedCoverage,"current total attributes support current calculation without decomposing party bonus; projection stays distinct");
        check(NpcCombatPresets.TryGet(21,out var war)&&war!.Profile.AttackPowerCoefficient==156&&war.Action.ActionId==31,"WAR preset uses tank AP and actual ordinary action");
        check(NpcCombatPresets.TryGet(22,out var drg)&&drg!.Profile.MainStat!=war!.Profile.MainStat&&drg.Action.Potency==230,"DRG receives independent equipment/job profile");
        check(NpcCombatPresets.TryGet(27,out var smn)&&smn!.Action.ActionId==3579&&smn.Action.BaseCastMilliseconds==1500,"SMN upgraded Ruin III retains cast and explicit resource condition");
        check(NpcCombatPresets.TryGet(25,out var blm)&&blm!.Action.ActionId==142&&blm.Profile.Determination==1202,"BLM has independent equipment and neutral ice action");
        foreach(var job in new uint[]{21,19,24,28,22,20,23,25})
            check(NpcCombatPresets.TryGet(job,out var npc)&&npc!.MaxHealth>0&&!npc.NativeValidated&&npc.Vitality>390,"default NPC job "+job+" has explicit unvalidated equipment HP/profile");
        check(Level90DerivedStats.MaxHealth(2613,105,false)==57168,"SCH90 live VIT2613 independently predicts observed HP57168");
        check(Level90DerivedStats.UnhastedTimeMilliseconds(2500,400)==2500&&Level90DerivedStats.UnhastedTimeMilliseconds(2500,1007)==2390,"level90 speed baseline and floor boundary");
        check(Level90DerivedStats.UnhastedTimeMilliseconds(1500,1007)==1430,"cast speed rounds down to ten milliseconds");
        check(Level90DerivedStats.HealerManaPerTick(390)==200&&Level90DerivedStats.HealerManaPerTick(1096)==255,"piety affects healer MP tick amount without inventing tick scheduling");
        using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText("Sources/Combat/npc605-profiles.json"));
        foreach(var row in json.RootElement.EnumerateArray())
        {
            NpcCombatPresets.TryGet(row.GetProperty("Job").GetUInt32(),out var preset);
            check(preset!=null&&preset.Profile.MainStat==row.GetProperty("MainStat").GetInt32()
                &&preset.Vitality==row.GetProperty("Vitality").GetInt32()&&preset.Piety==row.GetProperty("Piety").GetInt32()
                &&preset.SkillSpeed==row.GetProperty("SkillSpeed").GetInt32()&&preset.SpellSpeed==row.GetProperty("SpellSpeed").GetInt32(),
                "runtime NPC profile matches actual exported equipment row "+row.GetProperty("Job"));
        }
    }
}
