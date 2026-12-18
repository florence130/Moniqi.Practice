const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
for(const level of [90,100])for(const {job} of call({op:'catalog'}).jobs){
 const id=`numeric-auto-${job}-${level}`,sub=level===90?400:420,div=level===90?1900:2780;
 const create={op:'create',id,job,level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,
   autoApplicationProfile:`cn-2026.10.06-auto-application${level}-v1`,autoNumericProfile:`cn-2026.10.06-auto${level}-v1`,
   autoAttackSeconds:2.88,stats:{skillSpeed:1325,spellSpeed:2100}};
 call(create);
 const s=call({op:'advance',id,seconds:.6,autoEnabled:true,autoAvailable:true,autoTarget:{key:'dummy',number:2}});
 const p=s.events.find(e=>e.kind==='damage'&&e.args[0].skill==='ATTACK').args[0],n=p.numericTargets[0];
 const raw=['BRD','MCH'].includes(job)?80:90,speed=(1000+Math.floor(130*(1325-sub)/div))/1000;
 assert.equal(n.component,'auto');assert.deepEqual(n.autoAttack,{basePotency:raw,weaponDelayMilliseconds:2880});
 assert(Math.abs(n.basePotency-raw*speed)<1e-7);assert.equal(n.target,2);assert.equal(n.attributes.skillSpeed,1325);
 assert.equal(n.timing.snapshotTime,0);assert.equal(n.timing.applicationTime,.53);
 call({op:'dispose',id});
 for(const override of [{numericProfile:undefined},{autoApplicationProfile:undefined},{autoAttackSeconds:undefined},
   {autoAttackSeconds:2.0001},{autoNumericProfile:'unversioned'},{autoNumericProfile:`cn-2026.10.06-auto${level===90?100:90}-v1`}])
   assert.throws(()=>call({...create,...override}));
 cases.push(`${job}${level}: raw potency, intrinsic delay, speed snapshot and independent admission`);
}
{
 const id='eden-mch-prepull',pull=5.54,delay=2.64;
 call({op:'create',id,job:'MCH',level:100,ownedParty:true,numericProfile:'cn-2026.10.06-numeric100-v1',
   autoApplicationProfile:'cn-2026.10.06-auto-application100-v1',autoNumericProfile:'cn-2026.10.06-auto100-v1',
   autoAttackSeconds:delay,edenAutoTiming:'fru-recorded-auto-timing-100-v1'});
 assert(call({op:'press',id,action:'REASSEMBLE',sequence:'prepare'}).accepted);
 call({op:'advance',id,seconds:pull,autoEnabled:false,autoAvailable:false});
 assert(call({op:'press',id,action:'DRILL',sequence:'pull',targets:[1]}).accepted);
 const swings=seconds=>call({op:'advance',id,seconds,autoEnabled:true,autoAvailable:true,autoTarget:{key:'dummy',number:1}})
   .events.filter(e=>e.kind==='damage'&&e.args[0].skill==='ATTACK').map(e=>e.args[0].snapshotTime);
 const first=swings(.8),second=swings(2.5);
 assert.equal(first.length,1);assert(first[0]>=pull);
 assert.equal(second.length,1);assert(Math.abs(second[0]-first[0]-delay)<1e-6);
 call({op:'dispose',id});cases.push('Owned Eden MCH never banks pre-pull swings and retains weapon delay');
}
for(const level of [70,80,90,100]){
 const id='original-'+level;call({op:'create',id,job:'DRG',level,autoAttackSeconds:2.8});
 const s=call({op:'advance',id,seconds:.6,autoEnabled:true,autoAvailable:true});
 assert(s.events.filter(e=>e.kind==='damage').every(e=>!e.args[0].numericTargets&&!e.args[0].autoApplication));
 call({op:'dispose',id});cases.push(`DRG${level}: unowned output unchanged`);
}
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
