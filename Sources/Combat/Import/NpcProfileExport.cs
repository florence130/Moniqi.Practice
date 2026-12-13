using Lumina;
using Lumina.Excel.Sheets;
using System.Text.Json;
using AnoMech.Core.Combat;

internal static class NpcProfileExport
{
 public static void Write(GameData data,string output,string gameVersion,bool allJobs=false)
 {
  int F(object row,string field)=>Convert.ToInt32(row.GetType().GetProperty(field)?.GetValue(row)??throw new Exception(field+":"+string.Join(",",row.GetType().GetProperties().Select(p=>p.Name))));
  var slots=new[]{(13,"mainHand","TwoHandWeaponPercent"),(3,"head","HeadPercent"),(4,"body","ChestPercent"),(5,"hands","HandsPercent"),(7,"legs","LegsPercent"),(8,"feet","FeetPercent"),(9,"ears","EarringPercent"),(10,"neck","NecklacePercent"),(11,"wrists","BraceletPercent"),(12,"rightRing","RingPercent"),(12,"leftRing","RingPercent")};
  var fields=new Dictionary<uint,string>{{1,"Strength"},{2,"Dexterity"},{3,"Vitality"},{4,"Intelligence"},{5,"Mind"},{6,"Piety"},{19,"Tenacity"},{22,"DirectHitRate"},{27,"CriticalHit"},{44,"Determination"},{45,"SkillSpeed"},{46,"SpellSpeed"}};
  var target=data.GetExcelSheet<ItemLevel>()!.GetRow(605);
  var all=data.GetExcelSheet<Item>()!.Where(i=>i.LevelEquip==90&&i.LevelItem.RowId>=605&&i.LevelItem.RowId<=(allJobs?740:630)&&!i.CanBeHq&&i.Rarity<4&&i.ItemSpecialBonus.RowId==0).ToArray();
  var results=new List<object>();
  var jobs=new[]{(21u,"WAR",1u,31u),(19u,"PLD",1u,9u),(24u,"WHM",5u,25859u),(28u,"SCH",5u,25865u),(22u,"DRG",1u,75u),(20u,"MNK",1u,74u),(23u,"BRD",2u,110u),(25u,"BLM",4u,142u),(27u,"SMN",4u,3579u)};
  if(allJobs) jobs=jobs.Concat(new[]{(32u,"DRK",1u,3617u),(37u,"GNB",1u,16137u),(33u,"AST",5u,25871u),(40u,"SGE",5u,24312u),
   (30u,"NIN",2u,2240u),(34u,"SAM",1u,7477u),(39u,"RPR",1u,24373u),(41u,"VPR",2u,34606u),
   (31u,"MCH",2u,7411u),(38u,"DNC",2u,15989u),(35u,"RDM",4u,7503u),(42u,"PCT",4u,34650u)}).ToArray();
  foreach(var config in jobs)
  {
   var job=data.GetExcelSheet<ClassJob>()!.GetRow(config.Item1);var gear=new List<object>();var totals=new Dictionary<uint,int>();
   var equipmentPhysicalDefense=0;var equipmentMagicalDefense=0;
   var jobSlots=config.Item1==19?slots.Select(s=>s.Item2=="mainHand"?(1,"mainHand","OneHandWeaponPercent"):s).Append((2,"offHand","OffHandPercent")).ToArray():slots;
   foreach(var slot in jobSlots)
   {
    var choices=all.Where(i=>i.EquipSlotCategory.RowId==slot.Item1&&i.ClassJobCategory.Value.GetType().GetProperty(config.Item2)?.GetValue(i.ClassJobCategory.Value) is true).OrderBy(i=>i.LevelItem.RowId).ThenBy(i=>i.RowId).ToArray();
    var item=slot.Item2=="leftRing"?choices.Skip(1).First():choices.First();var stats=new Dictionary<uint,int>();
    for(int n=0;n<item.BaseParam.Count;n++) {var id=item.BaseParam[n].RowId;if(!fields.TryGetValue(id,out var field))continue;
     var bp=data.GetExcelSheet<BaseParam>()!.GetRow(id);var cap=EquipmentSyncCalculator.CalculateSlotCap(F(target,field),bp.MeldParam[item.BaseParamModifier],F(bp,slot.Item3));
     var value=item.LevelItem.RowId>605?Math.Min(item.BaseParamValue[n],cap):item.BaseParamValue[n];stats[id]=value;totals[id]=totals.GetValueOrDefault(id)+value;
    }
    var physicalBonus=0;var magicalBonus=0;
    for(int n=0;n<item.BaseParam.Count;n++)
    {
     if(item.BaseParam[n].RowId==21)physicalBonus+=item.BaseParamValue[n];
     if(item.BaseParam[n].RowId==24)magicalBonus+=item.BaseParamValue[n];
    }
    var physicalParam=data.GetExcelSheet<BaseParam>()!.GetRow(21);var magicalParam=data.GetExcelSheet<BaseParam>()!.GetRow(24);
    var physicalCap=EquipmentSyncCalculator.CalculateDefenseSlotCap(target.Defense,physicalParam.MeldParam[item.BaseParamModifier],F(physicalParam,slot.Item3));
    var magicalCap=EquipmentSyncCalculator.CalculateDefenseSlotCap(target.MagicDefense,magicalParam.MeldParam[item.BaseParamModifier],F(magicalParam,slot.Item3));
    var physicalBefore=item.DefensePhys+physicalBonus;var magicalBefore=item.DefenseMag+magicalBonus;
    var physical=item.LevelItem.RowId>605?Math.Min(physicalBefore,physicalCap):physicalBefore;
    var magical=item.LevelItem.RowId>605?Math.Min(magicalBefore,magicalCap):magicalBefore;
    equipmentPhysicalDefense+=physical;equipmentMagicalDefense+=magical;
    gear.Add(new{Slot=slot.Item2,ItemId=item.RowId,Name=item.Name.ExtractText(),ItemLevel=item.LevelItem.RowId,Stats=stats,Materia="Explicitly none",
     Weapon=new{PhysicalDamageBeforeSync=item.DamagePhys,MagicalDamageBeforeSync=item.DamageMag,DelayMilliseconds=item.Delayms,
      PhysicalDamage=Math.Min(item.DamagePhys,target.PhysicalDamage),MagicalDamage=Math.Min(item.DamageMag,target.MagicalDamage)},
     Defense=new{Quality="Explicit NQ; selected items cannot be HQ",CanBeHq=item.CanBeHq,SheetPhysicalDefense=item.DefensePhys,SheetMagicalDefense=item.DefenseMag,
      BasePhysicalBonus=physicalBonus,BaseMagicalBonus=magicalBonus,PhysicalDefenseBeforeSync=physicalBefore,MagicalDefenseBeforeSync=magicalBefore,
      TargetPhysicalCap=physicalCap,TargetMagicalCap=magicalCap,PhysicalDefense=physical,MagicalDefense=magical,
      BaseParamModifier=item.BaseParamModifier,SlotPercentField=slot.Item3,PhysicalMeldPercent=physicalParam.MeldParam[item.BaseParamModifier],
      MagicalMeldPercent=magicalParam.MeldParam[item.BaseParamModifier],PhysicalSlotPercent=F(physicalParam,slot.Item3),MagicalSlotPercent=F(magicalParam,slot.Item3),
      TargetItemLevelDefense=target.Defense,TargetItemLevelMagicDefense=target.MagicDefense}});
   }
   var tribe=data.GetExcelSheet<Tribe>()!.GetRow(1);var primary=fields[config.Item3];
   var modifier=F(job,"Modifier"+primary);var racial=F(tribe,config.Item3 switch{1=>"STR",2=>"DEX",4=>"INT",5=>"MND",_=>throw new Exception("primary")});
   var main=(int)Math.Floor(390m*modifier/100)+racial+totals.GetValueOrDefault(config.Item3);
   object? passive=null;var passiveTrait=config.Item1 switch{19=>317u,21=>318u,32=>319u,37=>320u,_=>0u};
   if(passiveTrait!=0)
   {
    var trait=data.GetExcelSheet<Trait>()!.GetRow(passiveTrait);var description=data.GetExcelSheet<TraitTransient>()!.GetRow(passiveTrait).Description;
    var applies=trait.ClassJobCategory.Value.GetType().GetProperty(config.Item2)?.GetValue(trait.ClassJobCategory.Value) is true;
    var level=F(trait,"Level");var value=F(trait,"Value");
    if(!applies||level!=1||value!=-20)throw new InvalidOperationException("Tank passive did not match the reviewed CN source.");
    passive=new{TraitId=passiveTrait,Name=trait.Name.ExtractText(),Level=level,Value=value,ClassJobCategory=trait.ClassJobCategory.RowId,AppliesToJob=applies,
     DescriptionMacro=description.ToMacroString(),DescriptionBytesHex=Convert.ToHexString(description.Data.Span),DamageTakenNumerator=100+value,DamageTakenDenominator=100};
   }
   var primaryStats=new[]{(1u,"Strength","STR"),(2u,"Dexterity","DEX"),(4u,"Intelligence","INT"),(5u,"Mind","MND")}
    .ToDictionary(p=>p.Item2,p=>new{Value=(int)Math.Floor(390m*F(job,"Modifier"+p.Item2)/100)+F(tribe,p.Item3)+totals.GetValueOrDefault(p.Item1),
     JobModifier=F(job,"Modifier"+p.Item2),RacialBonus=F(tribe,p.Item3),EquipmentBonus=totals.GetValueOrDefault(p.Item1)});
   results.Add(new{Job=config.Item1,JobName=config.Item2,Level=90,TargetItemLevel=605,TribeId=1,RacialPrimary=racial,MainStatJobModifier=modifier,PrimaryStats=primaryStats,
    MainStat=main,Vitality=(int)Math.Floor(390m*job.ModifierVitality/100)+tribe.VIT+totals.GetValueOrDefault(3u),HitPointsJobModifier=job.ModifierHitPoints,Piety=390+totals.GetValueOrDefault(6u),Determination=390+totals.GetValueOrDefault(44u),Tenacity=400+totals.GetValueOrDefault(19u),SkillSpeed=400+totals.GetValueOrDefault(45u),SpellSpeed=400+totals.GetValueOrDefault(46u),CriticalHit=400+totals.GetValueOrDefault(27u),DirectHit=400+totals.GetValueOrDefault(22u),
    WeaponDamage=config.Item3 is 4 or 5?target.MagicalDamage:target.PhysicalDamage,RepresentativeActionId=config.Item4,Gear=gear,
    GameVersion=gameVersion,
    EquipmentPhysicalDefense=equipmentPhysicalDefense,EquipmentMagicalDefense=equipmentMagicalDefense,TenacityApplies=config.Item1 is 19 or 21 or 32 or 37,
    DefenseScope="Complete selected benchmark equipment only; no innate/native NPC defense or full incoming context is inferred",NativeValidated=false,
    IncomingPassive=passive,IncomingPassiveReason=passive==null?"No generic passive factor established for this job; unknown is not identity.":"Installed CN Tank Mastery trait confirmed for this job at level1.",
    Scope="Explicit NPC benchmark equipment, no materia/food/party; action trait and resources must be separately resolved"});
  }
  File.WriteAllText(output,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
 }
}
