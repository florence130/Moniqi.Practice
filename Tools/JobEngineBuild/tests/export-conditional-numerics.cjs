// Legal input sequences only. Default source positional success is labelled, not native geometry acceptance.
const fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const recipes={
 PLD:[['RIOT_BLADE','FAST_BLADE'],['ROYAL_AUTHORITY','FAST_BLADE','RIOT_BLADE'],['PROMINENCE','TOTAL_ECLIPSE'],
  ['HOLY_SPIRIT'],['HOLY_SPIRIT','FAST_BLADE','RIOT_BLADE','ROYAL_AUTHORITY'],['HOLY_SPIRIT','REQUIESCAT'],
  ['HOLY_CIRCLE'],['HOLY_CIRCLE','FAST_BLADE','RIOT_BLADE','ROYAL_AUTHORITY'],['HOLY_CIRCLE','REQUIESCAT'],
  ['CONFITEOR','REQUIESCAT'],['BLADE_OF_FAITH','REQUIESCAT','CONFITEOR'],['BLADE_OF_TRUTH','REQUIESCAT','CONFITEOR','BLADE_OF_FAITH'],
  ['BLADE_OF_VALOR','REQUIESCAT','CONFITEOR','BLADE_OF_FAITH','BLADE_OF_TRUTH'],['CIRCLE_OF_SCORN']],
 WAR:[['MAIM','HEAVY_SWING'],['STORMS_PATH','HEAVY_SWING','MAIM'],['STORMS_EYE','HEAVY_SWING','MAIM'],['MYTHRIL_TEMPEST','OVERPOWER']],
 DRK:[['SYPHON_STRIKE','HARD_SLASH'],['SOULEATER','HARD_SLASH','SYPHON_STRIKE'],['STALWART_SOUL','UNLEASH'],['CARVE_AND_SPIT'],['ABYSSAL_DRAIN']],
 GNB:[['BRUTAL_SHELL','KEEN_EDGE'],['SOLID_BARREL','KEEN_EDGE','BRUTAL_SHELL'],['DEMON_SLAUGHTER','DEMON_SLICE'],['SONIC_BREAK','NO_MERCY'],['BOW_SHOCK']],
 MNK:[['BOOTSHINE'],['BOOTSHINE','DRAGON_KICK','TWIN_SNAKES','DEMOLISH'],['TRUE_STRIKE','DRAGON_KICK'],
  ['TRUE_STRIKE','DRAGON_KICK','TWIN_SNAKES','DEMOLISH','BOOTSHINE'],['SNAP_PUNCH','DRAGON_KICK','TWIN_SNAKES'],
  ['SNAP_PUNCH','DRAGON_KICK','TWIN_SNAKES','DEMOLISH','BOOTSHINE','TRUE_STRIKE'],['DEMOLISH','DRAGON_KICK','TWIN_SNAKES'],['SIX_SIDED_STAR'],['SIX_SIDED_STAR','DRAGON_KICK','THE_FORBIDDEN_CHAKRA']],
 DRG:[['PIERCING_TALON'],['PIERCING_TALON','ELUSIVE_JUMP'],['DISEMBOWEL','TRUE_THRUST'],['CHAOTIC_SPRING'],
  ['CHAOTIC_SPRING','TRUE_THRUST','DISEMBOWEL'],['WHEELING_THRUST','TRUE_THRUST','DISEMBOWEL','CHAOTIC_SPRING'],
  ['VORPAL_THRUST','TRUE_THRUST'],['HEAVENS_THRUST','TRUE_THRUST','VORPAL_THRUST'],
  ['FANG_AND_CLAW','TRUE_THRUST','VORPAL_THRUST','HEAVENS_THRUST'],['SONIC_THRUST','DOOM_SPIKE'],['COERTHAN_TORMENT','DOOM_SPIKE','SONIC_THRUST']],
 NIN:[['GUST_SLASH','SPINNING_EDGE'],['AEOLIAN_EDGE'],['AEOLIAN_EDGE','SPINNING_EDGE','GUST_SLASH'],
  ['ARMOR_CRUSH'],['ARMOR_CRUSH','SPINNING_EDGE','GUST_SLASH'],['HAKKE_MUJINSATSU','DEATH_BLOSSOM'],
  ['AEOLIAN_EDGE','SPINNING_EDGE','GUST_SLASH','ARMOR_CRUSH','SPINNING_EDGE','GUST_SLASH']],
 SAM:[['YUKIKAZE','HAKAZE'],['JINPU','HAKAZE'],['SHIFU','HAKAZE'],['GEKKO','HAKAZE','JINPU'],['KASHA','HAKAZE','SHIFU'],
  ['GEKKO','MEIKYO_SHISUI'],['KASHA','MEIKYO_SHISUI'],['MANGETSU','FUKO'],['OKA','FUKO'],['ENPI'],['ENPI','HAKAZE','JINPU','HISSATSU_YATEN']],
 RPR:[['WAXING_SLICE','SLICE'],['INFERNAL_SLICE','SLICE','WAXING_SLICE'],['NIGHTMARE_SCYTHE','SPINNING_SCYTHE'],
  ['GIBBET','SOUL_SLICE','BLOOD_STALK'],['GALLOWS','SOUL_SLICE','BLOOD_STALK'],['GUILLOTINE','SOUL_SLICE','BLOOD_STALK'],
  ['GIBBET','SOUL_SLICE','BLOOD_STALK','GALLOWS','SOUL_SLICE','BLOOD_STALK'],
  ['GALLOWS','SOUL_SLICE','BLOOD_STALK','GIBBET','SOUL_SLICE','BLOOD_STALK']],
 VPR:[['HUNTERS_STING','STEEL_FANGS'],['SWIFTSKINS_STING','STEEL_FANGS'],['FLANKSTING_STRIKE','STEEL_FANGS','HUNTERS_STING'],
  ['HINDSTING_STRIKE','STEEL_FANGS','SWIFTSKINS_STING'],['FIRST_GENERATION','WRITHING_SNAP','SERPENTS_IRE','REAWAKEN']],
 BRD:[['CAUSTIC_BITE'],['STORMBITE'],['SHADOWBITE','BARRAGE']],
 MCH:[['HEATED_SLUG_SHOT','HEATED_SPLIT_SHOT'],['HEATED_CLEAN_SHOT','HEATED_SPLIT_SHOT','HEATED_SLUG_SHOT'],['BIOBLASTER']],
 DNC:[['FOUNTAIN','CASCADE'],['BLADESHOWER','WINDMILL']],
 BLM:[['THUNDER_III','BLIZZARD_III'],['THUNDER_IV','BLIZZARD_III']],
 SMN:[['SLIPSTREAM','SUMMON_BAHAMUT',20,'SUMMON_GARUDA_II']],
 RDM:[['IMPACT'],['IMPACT','ACCELERATION'],['ZWERCHHAU','RIPOSTE'],['REDOUBLEMENT','RIPOSTE','ZWERCHHAU'],
  ['ENCHANTED_ZWERCHHAU','JOLT_III','MANAFICATION','ENCHANTED_RIPOSTE'],['ENCHANTED_REDOUBLEMENT','JOLT_III','MANAFICATION','ENCHANTED_RIPOSTE','ENCHANTED_ZWERCHHAU']],
 PCT:[['FIRE_IN_RED'],['WATER_IN_BLUE','FIRE_IN_RED','AERO_IN_GREEN']],
 WHM:[['DIA'],['ASSIZE'],['MEDICA_II']],
 SCH:[['BIOLYSIS'],['BROIL_IV']],
 AST:[['ASPECTED_BENEFIC'],['ASPECTED_HELIOS'],['CELESTIAL_OPPOSITION']],
 SGE:[['DOSIS_III'],['PHLEGMA_III'],['DYSKRASIA_II'],['PNEUMA']],
};
const output={scope:'Legal source input traces at90/100 with default successful source positionals. No native geometry or whole-skill acceptance. Direct and periodic events retain raw numerical inputs.',cases:[],failures:[]};
for(const [job,paths] of Object.entries(recipes))for(const level of [90,100])for(const [index,path] of paths.entries()){
 const id=`states-${job}-${level}-${index}`,events=[];
 try{
  call({op:'create',id,job,level,seed:'conditional-reference',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
   healingProfile:`cn-2026.10.06-healing${level}-v1`,cnPotencyProfile:`cn-2026.10.06-potencies${level}-v1`,
   ...(process.argv.includes('--selected')?{cnConditionalProfile:`cn-2026.10.06-conditional${level}-v1`}:{})});
  let seq=0;
  const step=seconds=>{const r=call({op:'advance',id,seconds});events.push(...r.events);return r;};
  function press(key,sequence){const actual=call({op:'resolveAction',id,action:key}).action;
   const r=call({op:'press',id,action:actual,sequence,healTargetCount:1});if(!r.accepted)throw Error(`${key}->${actual} ${JSON.stringify(r.availability??r)}`);
   events.push(...(r.state?.events??[]));return actual;}
  for(const p of path.slice(1)){if(typeof p==='number')step(p);else{press(p,'prep-'+seq++);step(job==='BLM'?5:3);}}
  const before=call({op:'snapshot',id}),action=press(path[0],'sample');step(15);
  const delivered=events.filter(e=>['damage','healing','dot','hot'].includes(e.kind)&&e.args[0].originSequence==='sample');
  if(!delivered.length)throw Error('Sample emitted no numerical events');
  output.cases.push({job,level,name:`${path[0]}-${index}`,requested:path[0],action,preparation:path.slice(1),
   resourcesBefore:before.resources,events:delivered.map(e=>({kind:e.kind,...e.args[0]}))});
 }catch(error){output.failures.push({job,level,path,error:String(error)});}
 finally{try{call({op:'dispose',id});}catch{}}
}
fs.writeFileSync(process.argv[2],JSON.stringify(output,null,2));
console.log(JSON.stringify({cases:output.cases.length,failures:output.failures.length}));
if(output.failures.length)console.log(JSON.stringify(output.failures.map(f=>({job:f.job,level:f.level,path:f.path,error:f.error.slice(0,240)})),null,2));
process.exitCode=output.failures.length?1:0;
