const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const oath=s=>s.resources.find(r=>r.key==='OATH_GAUGE').value;
for(const level of [90,100])for(const {job} of call({op:'catalog'}).jobs){
 const id=job+level,profile=`cn-2026.10.06-auto-application${level}-v1`;
 call({op:'create',id,job,level,autoApplicationProfile:profile,seed:'auto-application'});
 if(job==='PLD')assert(call({op:'press',id,action:'HOLY_SHELTRON',sequence:'spend'}).accepted);
 const step=(seconds,target)=>call({op:'advance',id,seconds,autoAvailable:true,autoEnabled:true,autoTarget:target});
 let s=step(.25,{key:'original',number:2});
 if(job==='PLD')assert.equal(oath(s),50,'Scheduling must not grant Oath');
 s=step(.3,{key:'replacement',number:3});
 const p=s.events.find(e=>e.kind==='damage'&&e.args[0].skill==='ATTACK')?.args[0];
 assert(p,`${id} auto delivery`);assert.equal(p.autoApplication.target,'original');assert.deepEqual(p.targets,[2]);
 assert.equal(p.snapshotTime,0);assert.equal(p.applicationTime,.53);
 if(job==='PLD')assert.equal(oath(s),50,'Source delivery is not native confirmation');
 const receipt={op:'confirmedAutoApplication',id,profile,...p.autoApplication,applicationTime:p.applicationTime,receipt:'native-1',nominalDamage:1000,appliedDamage:1000};
 assert.throws(()=>call({...receipt,target:'replacement'}));assert.throws(()=>call({...receipt,applicationTime:.54}));
 const confirmed=call(receipt);assert.equal(confirmed.duplicate,false);
 if(job==='PLD')assert.equal(oath(confirmed.state),55);
 assert.equal(call(receipt).duplicate,true);assert.throws(()=>call({...receipt,receipt:'another-response'}));
 if(job==='PLD')assert.equal(oath(call({op:'snapshot',id})),55);
 call({op:'dispose',id});cases.push(`${job}${level}: frozen target, native acknowledgement and duplicate identity`);
}
for(const level of [70,80,90,100]){
 const id='legacy'+level;call({op:'create',id,job:'PLD',level});
 assert(call({op:'press',id,action:level>=82?'HOLY_SHELTRON':'SHELTRON',sequence:'spend'}).accepted);
 let s=call({op:'advance',id,seconds:.25,autoEnabled:true,autoAvailable:true});assert.equal(oath(s),55);
 s=call({op:'advance',id,seconds:.3,autoEnabled:true,autoAvailable:true});
 assert(s.events.filter(e=>e.kind==='damage').every(e=>!e.args[0].autoApplication));call({op:'dispose',id});
 if(level<90)assert.throws(()=>call({op:'create',id,job:'PLD',level,autoApplicationProfile:'cn-2026.10.06-auto-application90-v1'}));
 cases.push(`PLD${level}: original unowned scheduling retained`);
}
{
 const id='buff-target',profile='cn-2026.10.06-auto-application90-v1';
 call({op:'create',id,job:'PLD',level:90,autoApplicationProfile:profile,numericProfile:'cn-2026.10.06-numeric90-v1'});
 call({op:'partyEffects',id,windows:[{statusId:1221,stacks:0,start:0,end:10,targets:[2]}]});
 call({op:'advance',id,seconds:.25,autoEnabled:true,autoAvailable:true,autoTarget:{key:'original',number:2}});
 call({op:'partyEffects',id,windows:[]});
 const s=call({op:'advance',id,seconds:.3,autoEnabled:true,autoAvailable:true,autoTarget:{key:'new',number:3}});
 const n=s.events.find(e=>e.kind==='damage').args[0].numericTargets[0];
 assert.equal(n.target,2);assert.equal(n.criticalRateBonus,.1);call({op:'dispose',id});
 cases.push('Original-target Chain Stratagem remains snapshotted after target/window change');
}
{
 const id='retired',profile='cn-2026.10.06-auto-application90-v1';
 call({op:'create',id,job:'PLD',level:90,autoApplicationProfile:profile});
 call({op:'advance',id,seconds:.25,autoEnabled:true,autoAvailable:true,autoTarget:{key:'original',number:1}});
 assert.equal(call({op:'retireAutoApplications',id}).retiredThrough,1);
 const s=call({op:'advance',id,seconds:.3,autoEnabled:false,autoAvailable:false});
 assert(!s.events.some(e=>e.kind==='damage'));call({op:'dispose',id});cases.push('Source retirement prevents an old scheduled auto delivery');
}
const result={passed:cases.length,cases};if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify(result,null,2));console.log(JSON.stringify({passed:cases.length}));
