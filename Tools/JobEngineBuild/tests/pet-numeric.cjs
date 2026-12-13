const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
for(const job of ['MCH','DRK'])for(const level of [90,100])for(const selected of [false,true]){
 const id=`pet-${job}-${level}-${selected}`;
 call({op:'create',id,job,level,seed:'pets',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
   ...(selected?{petNumericProfile:`cn-2026.10.06-pet${level}-v1`}:{}),stats:{skillSpeed:2100}});
 const events=[];
 const advance=seconds=>events.push(...call({op:'advance',id,seconds}).events);
 const press=action=>{const r=call({op:'press',id,action,sequence:action});assert(r.accepted,action);events.push(...(r.state?.events??[]));};
 if(job==='MCH')for(const action of ['AIR_ANCHOR','CHAIN_SAW','HEATED_SPLIT_SHOT','HEATED_SLUG_SHOT','HEATED_CLEAN_SHOT']){press(action);advance(3);}
 else{press('HARD_SLASH');advance(3);press('EDGE_OF_SHADOW');advance(1);}
 press(job==='MCH'?'AUTOMATON_QUEEN':'LIVING_SHADOW');advance(24);
 const hits=events.filter(e=>e.kind==='damage').map(e=>e.args[0]).filter(p=>job==='MCH'?['ARM_PUNCH','PILE_BUNKER','CROWNED_COLLIDER'].includes(p.skill):p.skill.endsWith('_PET')&&p.base>0);
 assert.equal(hits.length,job==='MCH'?7:5);
 for(const p of hits)for(const n of p.numericTargets){
   assert.equal(n.component,selected?'pet':'periodic');
   if(selected){assert.equal(n.pet.kind,job==='MCH'?'automaton-queen':'living-shadow');assert.equal(n.pet.actionId,p.actionId);assert(n.petModifier);assert.equal(n.additivePotency,0);assert.deepEqual(n.factors,[]);}
   else assert.equal(n.pet,undefined);
   assert.equal(n.basePotency,p.base);assert.equal(n.timing.snapshotTime,n.timing.applicationTime);
   assert(n.timing.snapshotTime>n.timing.sourceTime);
 }
 if(selected&&job==='MCH')assert.deepEqual(hits.map(p=>p.base),[120,120,120,120,120,340,390]);
 if(selected&&job==='DRK')assert.deepEqual(hits.map(p=>p.base),[420,570,420,420,level===90?420:620]);
 call({op:'dispose',id});cases.push(`${job}${level}/${selected}: original sequence, raw potency, per-hit snapshot and explicit pet metadata`);
}
for(const job of ['MCH','DRK'])for(const level of [90,100]){
 const id=`clock-${job}${level}`,sub=level===90?400:420,main=level===90?390:440;
 const stats={criticalHit:1500,directHit:1200,determination:1400,skillSpeed:sub,spellSpeed:sub,piety:main};
 const change=job==='MCH'?22:12;
 call({op:'create',id,job,level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,petNumericProfile:`cn-2026.10.06-pet${level}-v1`,stats,
   attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{revision:0,at:0,stats},{revision:1,at:change,stats:{...stats,criticalHit:1700}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:change,end:change+4,targets:null,ownSource:false}]});
 const hits=[];const add=s=>hits.push(...s.events.filter(e=>e.kind==='damage'&&e.args[0].numericTargets[0]?.pet).map(e=>e.args[0].numericTargets[0]));
 const advance=seconds=>add(call({op:'advance',id,seconds}));
 const press=action=>{const r=call({op:'press',id,action,sequence:action});assert(r.accepted,action);add(r.state);};
 if(job==='MCH')for(const key of ['AIR_ANCHOR','CHAIN_SAW','HEATED_SPLIT_SHOT','HEATED_SLUG_SHOT','HEATED_CLEAN_SHOT']){press(key);advance(3);}
 else{press('HARD_SLASH');advance(3);}
 press(job==='MCH'?'AUTOMATON_QUEEN':'LIVING_SHADOW');advance(7);press('TINCTURE');advance(18);
 assert(hits.length>=5);assert(!hits[0].tinctureRequiresAttributeProfile);
 assert(hits.at(-1).tinctureRequiresAttributeProfile);
 for(const n of hits){
   const t=n.timing.snapshotTime,inside=t>=change&&t<change+4;
   assert.equal(n.tinctureRequiresAttributeProfile,t>=(job==='MCH'?22.64:10.64));
   assert.equal(n.attributeRevision,t>=change?1:0);assert.equal(n.attributes.criticalHit,t>=change?1700:1500);
   assert.equal(n.factors.length,inside?1:0);if(inside)assert.equal(n.factors[0].factor,1.06);
 }
 assert(hits.some(n=>n.factors.length));call({op:'dispose',id});cases.push(`${job}${level}: each attack snapshots food, medicine and the current party window`);
}
for(const request of [{job:'MCH',level:70},{job:'MCH',level:80},{job:'SMN',level:90},{job:'DRK',level:90,numericProfile:undefined},
 {job:'DRK',level:90,petNumericProfile:'cn-2026.10.06-pet100-v1'}]){
 assert.throws(()=>call({op:'create',id:'bad-pet',numericProfile:'cn-2026.10.06-numeric90-v1',petNumericProfile:'cn-2026.10.06-pet90-v1',...request}));
 cases.push('Rejects '+JSON.stringify(request));
}
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
