const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const ids={WYRMWAVE:7428,SCARLET_FLAME:16519,LUXWAVE:36993,AKH_MORN:7449,REVELATION:16518,EXODUS:36999,INFERNO:25852,EARTHEN_FURY:25853,AERIAL_BLAST:25854};
for(const level of [90,100])for(const selected of [false,true]){
 const id=`smn-pet-${level}-${selected}`,events=[];
 call({op:'create',id,job:'SMN',level,seed:'smn-pet-numbers',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
   ...(selected?{petNumericProfile:`cn-2026.10.06-smn-pet${level}-v1`}:{}),stats:{spellSpeed:level===90?400:420}});
 const advance=seconds=>events.push(...call({op:'advance',id,seconds}).events);
 let sequence=0;
 const press=(action,targets=[1])=>{const r=call({op:'press',id,action,sequence:`smn-${++sequence}`,targets});assert(r.accepted,`${id}/${action}: ${JSON.stringify(r).slice(0,600)}`);events.push(...r.state.events);};
 const cycles=level===90?['BAHAMUT','PHOENIX']:['SOLAR_BAHAMUT','BAHAMUT','SOLAR_BAHAMUT','PHOENIX'];
 for(const demi of cycles){
  press('SUMMON_'+demi);advance(3);press('ENKINDLE_'+demi,[3,1,2]);advance(13);
  press('SUMMON_IFRIT_II',[3,1,2]);advance(12);
  press('SUMMON_TITAN_II',[3,1,2]);advance(12);
  press('SUMMON_GARUDA_II',[3,1,2]);advance(20);
 }
 const hits=events.filter(e=>e.kind==='damage'&&ids[e.args[0].skill]).map(e=>e.args[0]);
 const seen=new Set(hits.map(p=>p.skill));
 for(const key of Object.keys(ids))if(level===100||!['LUXWAVE','EXODUS'].includes(key))assert(seen.has(key),key);
 for(const p of hits){
  assert.equal(p.actionId,ids[p.skill]);
  const auto=[7428,16519,36993].includes(p.actionId);
  for(const [index,n] of p.numericTargets.entries()){
   assert.equal(n.pet?.kind,selected?'summoner':undefined);assert.equal(n.petModifier,true);
   assert.equal(n.basePotency,p.base);assert.equal(n.timing.snapshotTime,p.snapshotTime);assert.equal(n.timing.applicationTime,p.applicationTime);
   if(selected){assert.equal(n.component,'pet');assert(!n.factors.some(f=>f.source==='PET'));assert(n.canCritical&&n.canDirect);}
   if(!auto)assert(Math.abs(n.falloff-(index===0?1:selected ? .5 : .4))<1e-8);
  }
 }
 assert.equal(hits.filter(p=>p.overTime==='DEMI_AUTO').length,cycles.length*4);
 call({op:'dispose',id});cases.push(`${level}/${selected}: complete demi/primal sequence with original clocks and CN target falloff`);
}
{
 const id='smn-pet-frozen-snapshot',stats={criticalHit:1500,directHit:1000,determination:1400,skillSpeed:400,spellSpeed:400,piety:390};
 call({op:'create',id,job:'SMN',level:90,numericProfile:'cn-2026.10.06-numeric90-v1',petNumericProfile:'cn-2026.10.06-smn-pet90-v1',
   smnAutoApplicationProfile:'cn-2026.10.06-smn-auto-application90-v1',stats,
   attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{revision:0,at:0,stats},{revision:1,at:4,stats:{...stats,criticalHit:1800}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:3,end:4,targets:null,ownSource:false}]});
 assert(call({op:'press',id,action:'SUMMON_BAHAMUT',sequence:'snapshot'}).accepted);
 call({op:'advance',id,seconds:3.5});call({op:'partyEffects',id,windows:[]});
 const hits=call({op:'advance',id,seconds:4.5}).events.filter(e=>e.kind==='damage'&&e.args[0].actionId===7428).map(e=>e.args[0]);
 assert.equal(hits.length,2);
 for(const [index,p] of hits.entries()){
  const n=p.numericTargets[0];assert.equal(n.component,'pet');assert.equal(n.pet.kind,'summoner');
  assert.equal(n.attributeRevision,index);assert.equal(n.attributes.criticalHit,index===0?1500:1800);
  assert.equal(n.factors.some(f=>f.factor===1.06),index===0);
  assert(Math.abs(n.timing.applicationTime-n.timing.snapshotTime-1.025)<1e-8);
 }
 call({op:'dispose',id});cases.push('Numerical pet snapshot survives later party and attribute changes until delayed application');
}
for(const extra of [{level:80},{level:100},{job:'MCH'},{numericProfile:undefined},{petNumericProfile:'cn-2026.10.06-pet90-v1'}]){
 assert.throws(()=>call({op:'create',id:'bad-smn-pet',job:'SMN',level:90,numericProfile:'cn-2026.10.06-numeric90-v1',petNumericProfile:'cn-2026.10.06-smn-pet90-v1',...extra}));
 cases.push('Rejects mismatched '+JSON.stringify(extra));
}
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
