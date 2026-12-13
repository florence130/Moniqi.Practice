const fs=require('fs'), vm=require('vm'), path=require('path');
const sandbox={console:{log(){},warn(){},error(...args){throw Error(args.join(' '));},assert(ok,...args){if(!ok)throw Error(args.join(' '));}}};
vm.createContext(sandbox);
vm.runInContext(fs.readFileSync(path.resolve(__dirname,'../../Native/JobEngine/Generated/job-engine.js'),'utf8'),sandbox);
const call=request=>JSON.parse(sandbox.MoniqiJobEngine(JSON.stringify(request)));
const catalog=call({op:'catalog'});
const results=[];
for(const {job} of catalog.jobs){
    try{
        const created=call({op:'create',id:job,job});
        const actions=call({op:'actions',id:job}).actions;
        const ready=actions.filter(a=>a.availability.status.unavailableReasons.length===0 && a.id>0 && a.key!=='SPRINT' && !a.key.includes('TINCTURE'));
        if(!ready.length)throw Error('No ready action');
        const pressed=call({op:'press',id:job,action:ready[0].key,sequence:'1'});
        if(!pressed.accepted)throw Error('Ready action refused');
        const stepped=call({op:'advance',id:job,seconds:5});
        results.push({job,actions:actions.length,resources:created.resources.length,first:ready[0].key,time:stepped.time,events:stepped.events.length});
    }catch(error){results.push({job,error:error.stack});}
}
console.log(JSON.stringify(results,null,2));
if(results.some(r=>r.error))process.exitCode=1;
