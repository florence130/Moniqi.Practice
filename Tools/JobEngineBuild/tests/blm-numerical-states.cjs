const fs=require('node:fs'),assert=require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const cases=[];
const scenarios=[
 ['neutral-fire',[], 'FIRE',1],
 ['af1-fire',['FIRE'],'FIRE',1.4],
 ['af2-fire',['FIRE','FIRE'],'FIRE',1.6],
 ['af3-fire',['FIRE','FIRE','FIRE'],'FIRE',1.8],
 ['ui1-fire',['BLIZZARD'],'FIRE',.9],
 ['ui2-fire',['BLIZZARD','BLIZZARD'],'FIRE',.8],
 ['ui3-fire',['BLIZZARD','BLIZZARD','BLIZZARD'],'FIRE',.7],
 ['af3-ice',['FIRE_III'],'BLIZZARD_III',.7],
 ['af3-fire4',['FIRE_III'],'FIRE_IV',1.8],
 ['ui3-ice4',['BLIZZARD_III'],'BLIZZARD_IV',1],
 ['af3-despair',['FIRE_III'],'DESPAIR',1.8],
 ['ice-paradox',['FIRE_III','BLIZZARD_III'],'PARADOX',1],
 ['fire-paradox',['BLIZZARD_III','BLIZZARD_IV','FIRE_III'],'PARADOX',1],
 ['xenoglossy',['BLIZZARD_III',30,5],'XENOGLOSSY',1],
 ['flare-star',['BLIZZARD_III','BLIZZARD_IV','FIRE_III',...Array(6).fill('FIRE_IV')],'FLARE_STAR',1.8,100],
];
for(const level of [90,100])for(const [name,prep,action,multiplier,minLevel=90] of scenarios){
 if(level<minLevel)continue;
 const id=`blm-${level}-${name}`;
 call({op:'create',id,job:'BLM',level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,seed:'blm-state-reference',stats:{criticalHit:2082,directHit:1506,determination:1883}});
 function advance(seconds){return call({op:'advance',id,seconds});}
 function press(key,seq){const r=call({op:'press',id,action:key,sequence:seq});assert.equal(r.accepted,true,`${id}/${key}: ${JSON.stringify(r)}`);return r;}
 for(const [i,item] of prep.entries()){if(typeof item==='number')advance(item);else{press(item,`prepare-${i}`);advance(5);}}
 const before=call({op:'snapshot',id});
 const pressed=press(action,'sample');const after=advance(6);
 const events=[...(pressed.state?.events??[]),...after.events].filter(e=>e.kind==='damage'&&e.args[0].skill===action&&e.args[0].originSequence==='sample');
 assert.equal(events.length,1,id);
 const potency=events[0].args[0],input=potency.numericTargets[0];
 const expected=multiplier*(prep.length?(level===90?1.22:1.27):1);
 assert(Math.abs(input.factors.reduce((n,f)=>n*f.factor,1)-expected)<1e-9,id);
 assert.equal(input.additivePotency,0,id);
 cases.push({job:'BLM',level,name,action,actionId:potency.actionId,preparation:prep,resourcesBefore:before.resources,expectedMultiplier:expected,input});
 call({op:'dispose',id});
}
fs.writeFileSync(process.argv[2],JSON.stringify({scope:'Legal source-model states and numeric inputs. No native/retail acceptance.',passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
