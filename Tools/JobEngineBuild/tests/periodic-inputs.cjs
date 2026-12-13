const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const cases=[],vectors=[];
for(const level of [90,100])for(const [job,action,kind,speedStat,raw] of [
 ['WHM','DIA','dot','sps',65],['SCH','BIOLYSIS','dot','sps',75],
 ['WHM','REGEN','hot','sps',250],['AST','ASPECTED_BENEFIC','hot','sps',250],
 ['BRD','CAUSTIC_BITE','dot','sks',20],['SAM','HIGANBANA','dot','sks',50]]){
 const id=job+action+level,base=level===90?400:420,div=level===90?1900:2780;
 const stats={criticalHit:2100,directHit:1600,determination:1900,skillSpeed:1325,spellSpeed:925,piety:level===90?390:440};
 const after={...stats,skillSpeed:2325,spellSpeed:1925};
 call({op:'create',id,job,level,seed:'periodic-input',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
  healingProfile:`cn-2026.10.06-healing${level}-v1`,stats,
  attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{at:0,revision:0,stats},{at:4,revision:1,stats:after}]}});
 if(job==='SAM'){
  for(const a of [level===100?'GYOFU':'HAKAZE','YUKIKAZE']){assert(call({op:'press',id,action:a,sequence:a}).accepted,id+'/'+a);call({op:'advance',id,seconds:3});}
 }
 assert(call({op:'press',id,action,sequence:'tick'}).accepted,id);
 const state=call({op:'advance',id,seconds:14}),ticks=state.events.filter(e=>e.kind===kind&&e.args[0].skill===action);
 assert(ticks.length>=3,id+' ticks');
 for(const {args:[p]} of ticks){
  for(const n of p.numericTargets){
   assert.equal(n.component,'periodic');assert.equal(n.periodic.speedStat,speedStat);
   // CN potency adaptation is separate; the raw contract must retain the original branch.
   assert(n.periodic.basePotency>0);if(job==='WHM'&&action==='REGEN')assert.equal(n.periodic.basePotency,raw);
   const speed=n.attributes[speedStat==='sks'?'skillSpeed':'spellSpeed'];
   assert(Math.abs(n.basePotency-n.periodic.basePotency*(1000+Math.floor(130*(speed-base)/div))/1000)<1e-8);
   assert(n.timing.snapshotTime<n.timing.applicationTime);assert.equal(n.attributeRevision,job==='SAM'?1:0);
   assert.deepEqual(p.perTarget.map(t=>t.target),p.numericTargets.map(t=>t.target));
   vectors.push({job,action,level,kind,input:n});
  }
 }
 cases.push(`${job}${level} ${action}: raw potency, speed, old snapshot and tick time`);call({op:'dispose',id});
}
const result={passed:cases.length,cases,vectors};if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify(result,null,2));console.log(JSON.stringify({passed:cases.length,vectors:vectors.length}));
