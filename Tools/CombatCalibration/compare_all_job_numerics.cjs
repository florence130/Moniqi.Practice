// Run a retained, separate XivGear math module; never replace the runtime engine.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const [root,inputDir,output]=process.argv.slice(2);
assert(root&&inputDir&&output,'usage: node compare_all_job_numerics.cjs ROOT VECTORS OUTPUT');
process.env.ESBUILD_BINARY_PATH=path.join(root,'Tools/JobEngineBuild/vendor/esbuild-win/esbuild.exe');
const build=require(path.join(root,'Tools/JobEngineBuild/vendor/esbuild/lib/main.js'));
const entry=path.join(root,'Sources/Combat/Research/numerical-20261031/repositories/xivgear/packages/xivmath/src/xivmath.ts');
const bundled=build.buildSync({entryPoints:[entry],bundle:true,platform:'node',format:'cjs',write:false}).outputFiles[0].text;
const moduleObject={exports:{}};
new Function('module','exports','require',bundled)(moduleObject,moduleObject.exports,require);
const math=moduleObject.exports;
const rules=JSON.parse(fs.readFileSync(path.join(root,'Sources/Combat/Rules/cn-2026.10.06/attributes.json'),'utf8'));
const results=[];
for(const file of fs.readdirSync(inputDir).filter(n=>/^job-\d+-\d+\.json$/.test(n)).sort()){
  const data=JSON.parse(fs.readFileSync(path.join(inputDir,file),'utf8'));
  const job=rules.Jobs.find(j=>j.JobId===data.job);
  const role=job.Tank?'Tank':job.PrimaryStat===4?'Caster':job.PrimaryStat===5?'Healer':'Melee';
  const l=data.level===90?{baseMainStat:390,baseSubStat:400,levelDiv:1900,mainStatPowerMod:{Tank:156,other:195}}:
    {baseMainStat:440,baseSubStat:420,levelDiv:2780,mainStatPowerMod:{Tank:190,other:237}};
  for(const [index,v] of data.vectors.entries()){
    const s=v.steps,auto=v.component==='auto',periodic=v.component==='periodic';
    const j={type:'Combat',combatRole:role,mainStat:'main',autoAttackStat:'main',jobStatMultipliers:{main:s.weaponJobModifier}};
    const speed=s.speedStat===0?l.baseSubStat:s.speedStat===1?s.skillSpeed:s.spellSpeed;
    const stats={jobStats:j, mainStatMulti:math.mainStatMulti(l,j,s.mainStat),wdMulti:math.wdMulti(l,j,s.weaponDamage),
      aaStatMulti:math.mainStatMulti(l,j,s.mainStat),aaMulti:auto?math.autoAttackModifier(l,j,s.weaponDelayMilliseconds/1000,s.weaponDamage):1,
      sksDotMulti:math.sksTickMulti(l,auto?s.skillSpeed:speed),spsDotMulti:math.spsTickMulti(l,speed),
      detMulti:math.detDmg(l,s.determinationStat),autoDhBonus:math.autoDhitBonusDmg(l,s.directHit),
      tncMulti:job.Tank?math.tenacityDmg(l,s.tenacityStat):1,traitMulti:()=>s.trait};
    const base=math.baseDamageFull(stats,s.effectivePotency,auto?'Auto-attack':s.speedStat===1?'Weaponskill':'Spell',v.forcedDirect,periodic).expected;
    results.push({file,index,job:data.job,level:data.level,component:v.component,base,
      critMultiplier:math.critDmg(l,s.criticalHit),critConversion:v.forcedCritical?math.autoCritBuffDmg(math.critDmg(l,s.criticalHit),v.critBonus):1,
      dhConversion:v.forcedDirect?math.autoDhitBuffDmg(1.25,v.dhBonus):1,
      matchesNative:base===s.baseAmount});
  }
}
const result={source:entry,sha256:require('node:crypto').createHash('sha256').update(fs.readFileSync(entry)).digest('hex'),
  scope:'Damage arithmetic only; synthetic attribute profiles and outcomes. No skill-state or live HP acceptance.',
  counts:{vectors:results.length,mismatches:results.filter(r=>!r.matchesNative).length},results};
fs.writeFileSync(output,JSON.stringify(result));
console.log(JSON.stringify(result.counts));
if(result.counts.mismatches)process.exitCode=1;
