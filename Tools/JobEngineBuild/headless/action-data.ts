let jobs:any,shared:any,legacy:any,blu:any;
export function configureActionData(jobData:any,sharedData:any,legacyData:any,bluData:any){jobs=jobData;shared=sharedData;legacy=legacyData;blu=bluData;}
export function actionData(job:string,key:string):any{
    if(!jobs||!Object.prototype.hasOwnProperty.call(jobs,job))throw Error("Only configured standard job action data is admitted");
    return jobs[job][key]??shared[key];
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
