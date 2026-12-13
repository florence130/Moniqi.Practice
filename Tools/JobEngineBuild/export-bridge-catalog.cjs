const fs=require('fs'),vm=require('vm'),crypto=require('crypto');
const code=fs.readFileSync('Native/JobEngine/Generated/job-engine.js','utf8');
const context=vm.createContext({console});vm.runInContext(code,context);
const call=request=>JSON.parse(context.MoniqiJobEngine(JSON.stringify(request)));
const catalog=call({op:'catalog'}),resources=call({op:'resourceCatalog'});
const jobs=catalog.jobs.map(({job})=>{
 call({op:'create',id:job,job,level:90});
 const actions=call({op:'actions',id:job}).actions.map(a=>({key:a.key,id:a.id,name:a.name,kind:a.kind,unlockLevel:a.unlockLevel,
     nativeInputActionId:a.nativeInputActionId,nativeEffectActionId:a.nativeEffectActionId,
     levelResolvedAction:a.levelResolvedAction,cdName:a.cdName,secondaryCdName:a.secondaryCdName,overTime:a.overTime}));
 call({op:'dispose',id:job});return {job,actions,resources:resources.jobs.find(j=>j.job===job).resources};
});
const output={sourceCommit:catalog.sourceCommit,ruleProfile:catalog.ruleProfile.id,bundleSha256:crypto.createHash('sha256').update(code).digest('hex'),jobs};
fs.writeFileSync('Sources/Combat/source-job-action-data-audit.json',JSON.stringify(call({op:'actionDataAudit'}),null,2)+'\n');
fs.writeFileSync('Sources/Combat/source-job-bridge-catalog.json',JSON.stringify(output,null,2)+'\n');
console.log(JSON.stringify({jobs:jobs.length,actions:jobs.reduce((sum,j)=>sum+j.actions.length,0)}));
