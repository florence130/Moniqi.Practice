const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const test=(name,fn)=>{try{fn();cases.push(name);}catch(e){throw Error(name+': '+e.message,{cause:e});}};
function create(id,level,selected=true,more={}){return call({op:'create',id,job:'BRD',level,seed:'barrage',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
 ...(selected?{barrageProfile:`cn-2026.10.06-barrage${level}-v1`}:{}),...more});}
const press=(id,action,sequence=action)=>{const r=call({op:'press',id,action,sequence});assert(r.accepted,action);return r;};
const advance=(id,seconds)=>call({op:'advance',id,seconds});
const arrows=s=>s.events.filter(e=>e.kind==='damage'&&e.args[0].skill==='REFULGENT_ARROW').map(e=>e.args[0]);
const resource=(s,key)=>s.resources.find(r=>r.key===key).value;
for(const level of [90,100])for(const selected of [false,true])test(`${level}/${selected}: one cast, independently scheduled arrows`,()=>{
 const id=`barrage-${level}-${selected}`;create(id,level,selected);press(id,'BARRAGE');advance(id,1);press(id,'REFULGENT_ARROW','cast');
 const first=advance(id,1.47),rest=advance(id,.28),hits=[...arrows(first),...arrows(rest)];
 assert.equal(hits.length,selected?3:1);assert.equal(arrows(first).length,1);assert.equal(resource(first,'BARRAGE'),0);
 if(selected){
   assert.deepEqual(hits.map(p=>p.barrage.index),[0,1,2]);
   for(const [i,p] of hits.entries()){
     assert.equal(p.barrage.instance,'barrage:cast');assert.equal(p.originSequence,'cast');assert.equal(p.base,level===90?260:280);
     assert.equal(p.snapshotTime,hits[0].snapshotTime);assert.equal(p.sourceTime,hits[0].sourceTime);
     assert(Math.abs(p.applicationTime-hits[0].applicationTime-[0,.134,.267][i])<1e-8);
     assert.equal(p.numericTargets[0].factors.filter(f=>f.source==='barrage'&&f.factor===3).length,1);
     assert.equal(p.numericTargets[0].independentHitsRequired,true);
   }
   assert.equal(new Set(hits.map(p=>p.perTarget[0].potency)).size,1);
 }else assert.equal(hits[0].barrage,undefined);
 const duplicate=call({op:'press',id,action:'REFULGENT_ARROW',sequence:'cast'});
 assert(duplicate.accepted);assert.equal(arrows(advance(id,2)).length,0);call({op:'dispose',id});
});
for(const level of [90,100])test(`${level}: all arrows retain expired party buff and old attribute snapshot`,()=>{
 const id=`frozen-${level}`,sub=level===90?400:420,stats={criticalHit:2000,directHit:1500,determination:1600,skillSpeed:sub,spellSpeed:sub,piety:level===90?390:440};
 create(id,level,true,{stats,attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[
   {revision:0,at:0,stats},{revision:1,at:2.5,stats:{...stats,criticalHit:2500}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:0,end:2.5,targets:null,ownSource:false}]});
 press(id,'BARRAGE');advance(id,1);press(id,'REFULGENT_ARROW');const hits=arrows(advance(id,3));assert.equal(hits.length,3);
 for(const p of hits){const n=p.numericTargets[0];assert.equal(n.attributes.criticalHit,2000);assert.equal(n.attributeRevision,0);assert(n.factors.some(f=>f.factor===1.06));}
 assert(hits[0].applicationTime<2.5&&hits[1].applicationTime>2.5);call({op:'dispose',id});
});
for(const level of [90,100])test(`${level}: Shadowbite remains one 300 potency attack`,()=>{
 const id=`shadowbite-${level}`;create(id,level);press(id,'BARRAGE');advance(id,1);press(id,'SHADOWBITE');
 const hits=advance(id,3).events.filter(e=>e.kind==='damage'&&e.args[0].skill==='SHADOWBITE').map(e=>e.args[0]);
 assert.equal(hits.length,1);assert.equal(hits[0].barrage,undefined);assert.equal(hits[0].numericTargets[0].effectivePotency,300);
 assert.equal(hits[0].numericTargets[0].independentHitsRequired,false);call({op:'dispose',id});
});
for(const more of [{job:'DRG'},{level:80},{level:70},{numericProfile:undefined},{barrageProfile:'cn-2026.10.06-barrage100-v1'}])
 test('Reject mismatched contract '+JSON.stringify(more),()=>assert.throws(()=>create('bad-barrage',90,true,more)));
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length,cases}));
