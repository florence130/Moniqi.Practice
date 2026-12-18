let jobs:any,shared:any,legacy:any,blu:any;
export function configureActionData(jobData:any,sharedData:any,legacyData:any,bluData:any){jobs=jobData;shared=sharedData;legacy=legacyData;blu=bluData;}
export function actionData(job:string,key:string):any{
    if(!jobs||!Object.prototype.hasOwnProperty.call(jobs,job))throw Error("Only configured standard job action data is admitted");
    return jobs[job][key]??shared[key];
}
// CN button corrections for exact-ID lookups only. The two pre-64 bites have
// no separate shell skill. Keep the upgraded action's own ID for settlement.
export function manualButton(job:string,id:number) {
    if(job==="BRD") {
        if(id===100)return {key:"CAUSTIC_BITE",id:7406};
        if(id===113)return {key:"STORMBITE",id:7407};
        if(id===106)return {key:"QUICK_NOCK",id};
    }
    if(job==="DRK") {
        if(id===16466)return {key:"FLOOD_OF_DARKNESS",id};
        if(id===16467)return {key:"EDGE_OF_DARKNESS",id};
    }
}

export function actionDataAudit(){
    const variants=new Map<string,any[]>();
    for(const [job,data] of Object.entries({...jobs,BLU:blu}))
        for(const [key,row] of Object.entries(data as any))if(Number.isInteger((row as any).id)){
            const list=variants.get(key)??[];list.push({job,id:(row as any).id});variants.set(key,list);
        }
    return {jobs:Object.keys(jobs),collisions:[...variants].filter(([_,rows])=>new Set(rows.map(r=>r.id)).size>1)
        .map(([key,rows])=>({key,variants:rows,legacyId:legacy[key]?.id??null})),
        resolved:Object.entries(jobs).map(([job,data])=>({job,actions:Object.entries(data as any).map(([key])=>({key,id:actionData(job,key)?.id??null}))}))};
}
