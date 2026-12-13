const fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const profiles=[];
for(const {job} of call({op:'catalog'}).jobs)for(const level of [90,100]){
 const id=`catalog-${job}-${level}`;
 call({op:'create',id,job,level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,seed:'numerical-catalog',
  ...(process.argv.includes('--cn')?{cnPotencyProfile:`cn-2026.10.06-potencies${level}-v1`}:{})});
 profiles.push({job,level,actions:call({op:'actions',id}).actions});
 call({op:'dispose',id});
}
fs.writeFileSync(process.argv[2],JSON.stringify({scope:'Initial source state, without forced gauges. Availability and upgrade metadata are retained.',profiles},null,2));
console.log(JSON.stringify({profiles:profiles.length,actions:profiles.reduce((n,p)=>n+p.actions.length,0)}));
