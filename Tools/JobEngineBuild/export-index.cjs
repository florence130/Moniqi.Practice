const fs=require('fs'),vm=require('vm'),path=require('path');
const root=path.resolve(__dirname,'../..');
const context={console:{log(){},warn(){},error(...args){throw Error(args.join(' '));},assert(ok,...args){if(!ok)throw Error(args.join(' '));}}};
vm.createContext(context);
vm.runInContext(fs.readFileSync(path.join(root,'Native/JobEngine/Generated/job-engine.js'),'utf8'),context);
const call=r=>JSON.parse(context.MoniqiJobEngine(JSON.stringify(r)));
const catalog=call({op:'catalog'});
const cn=JSON.parse(fs.readFileSync(path.join(root,'Sources/Combat/cn-player-actions.raw.json'),'utf8').replace(/^\uFEFF/,''));
const rows=new Map(cn.Rows.map(row=>[row.Id,row]));
const linkedFile=path.join(root,fs.existsSync(path.join(root,'Sources/Combat/cn-all-jobs-linked-actions-v2.json'))?'Sources/Combat/cn-all-jobs-linked-actions-v2.json':'Sources/Combat/cn-all-jobs-linked-actions.json');
const linked=fs.existsSync(linkedFile)?JSON.parse(fs.readFileSync(linkedFile,'utf8')):null;
if(linked && (linked.GameVersion!==cn.GameVersion || linked.SourceCommit!==catalog.sourceCommit))throw Error('Linked CN observation identity changed');
const linkedRows=new Map((linked?.Rows??[]).map(row=>[row.Id,row]));
const ids={PLD:19,WAR:21,DRK:32,GNB:37,WHM:24,SCH:28,AST:33,SGE:40,MNK:20,DRG:22,NIN:30,SAM:34,RPR:39,VPR:41,BRD:23,MCH:31,DNC:38,BLM:25,SMN:27,RDM:35,PCT:42,BLU:36};
const jobs=[];
for(const meta of catalog.jobs){
    const created=call({op:'create',id:meta.job,job:meta.job});
    const actions=call({op:'actions',id:meta.job}).actions.map(action=>{
        const native=rows.get(action.id);
        const full=linkedRows.get(action.id);
        return {key:action.key,name:action.name,id:action.id,kind:action.kind,sourceUnlockLevel:action.unlockLevel,
            cnPlayerActionAvailable:!!native && !!native.Fields.IsPlayerAction && !native.Fields.IsPvP,
            cnActionRowObserved:!!full?.Name && !full.IsPvP,cnCategory:full?.Category??null,cnName:full?.Name??native?.Name??null,
            cnUnlockLevel:full?.Level??native?.Fields.ClassJobLevel??null,cnCostType:full?.PrimaryCostType??native?.Fields.PrimaryCostType??null,
            cnCostValue:full?.PrimaryCostValue??native?.Fields.PrimaryCostValue??null,withinCurrentReferenceLevel:action.unlockLevel<=created.level};
    });
    jobs.push({...meta,jobId:ids[meta.job],level:created.level,actions,resourceDefinitions:created.resources.length});
    call({op:'dispose',id:meta.job});
}
const result={sourceRepository:'https://github.com/xivintheshell/xivintheshell',sourceCommit:catalog.sourceCommit,
    sourcePatch:catalog.sourcePatch,ruleProfile:catalog.ruleProfile.id,excludedJobs:['BLU'],
    cnGameVersion:cn.GameVersion,scope:'All executable source job modules and source action identities, cross-referenced to the installed CN export. This index is not native effect ownership or per-skill CN calibration.',jobs};
fs.writeFileSync(path.join(root,'Sources/Combat/all-jobs-source-index.json'),JSON.stringify(result,null,2)+'\n');
console.log(JSON.stringify({jobs:jobs.length,entries:jobs.reduce((n,j)=>n+j.actions.length,0),cnMatched:jobs.reduce((n,j)=>n+j.actions.filter(a=>a.cnPlayerActionAvailable).length,0)}));
