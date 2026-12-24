import { GameConfig } from "../../../Sources/Combat/External/xivintheshell/src/Game/GameConfig";
import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { controller } from "./controller";

const keys=["criticalHit","directHit","determination","skillSpeed","spellSpeed","piety"];
export function initializeAttributeTimeline(s:any,request:any) {
    if(request===undefined)return;
    if(!s.numericProfile||request?.contract!=="cn-2026.10.06-attribute-timeline-v1"||!Array.isArray(request.frames)||
        request.frames.length<1||request.frames.length>129)throw Error("Invalid owned attribute timeline");
    const level=s.game.config.level,main=level===80?340:level===90?390:440,sub=level===80?380:level===90?400:420;
    const frames=request.frames.map((f:any,index:number)=>{
        if(f?.revision!==index||!Number.isFinite(f.at)||f.at<0||f.at>86400||index===0&&f.at!==0||
            index>0&&f.at<=request.frames[index-1].at||!f.stats||Object.keys(f.stats).length!==keys.length||
            keys.some(k=>!Number.isInteger(f.stats[k])||f.stats[k]<(k==="determination"||k==="piety"?main:sub)||f.stats[k]>100000))
            throw Error("Invalid attribute frame identity, timing or stats");
        if(index===0&&keys.some(k=>f.stats[k]!==s.game.config[k]))throw Error("Initial attributes disagree with source configuration");
        return {revision:index,at:f.at,config:new GameConfig({...s.game.config.serialized(),...f.stats})};
    });
    s.attributeFrames=frames;
    s.game.config=frames[0].config;controller.gameConfig=s.game.config;controller.record.config=s.game.config;
    for(const f of frames.slice(1))s.game.addEvent(new Event("owned attribute change",f.at,()=>{
        s.game.config=f.config;controller.gameConfig=f.config;controller.record.config=f.config;
    }));
}
export function attributeFrame(s:any,time:number) {
    if(!s.attributeFrames)return null;
    if(!Number.isFinite(time)||time<0)throw Error("Invalid attribute snapshot clock");
    return s.attributeFrames.filter((f:any)=>f.at<=time).at(-1);
}
export function snapshotAttributeConfig(s:any,p:any) {
    const f=attributeFrame(s,p.snapshotTime);
    if(f){p.config=f.config;p.nativeAttributeRevision=f.revision;}
}
