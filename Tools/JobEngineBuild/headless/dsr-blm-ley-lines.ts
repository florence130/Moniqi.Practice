import { captureGrants } from "./native-grants";

export const dsrLeyLinesProfile = "cn-2026.10.06-dsr-blm-ley-lines90-v1";
export function validateDsrLeyLines(value:any,job:string,level:number,numeric:string|null|undefined) {
    if(value===undefined||value===null)return null;
    const matches = level === 90 && value === dsrLeyLinesProfile && numeric === "cn-2026.10.06-numeric90-v1" ||
        level === 100 && value === "cn-2026.10.06-blm-ley-lines100-v1" && numeric === "cn-2026.10.06-numeric100-v1";
    if (job !== "BLM" || !matches) throw Error("Ley Lines geometry requires the matching selected numerical BLM contract");
    return value;
}
function field(session:any,request:any) {
    const f=session.dsrLeyLines;
    if(!session.dsrLeyLinesProfile||!f||f.instance!==request.instance||f.origin!==request.origin)
        throw Error("Ley Lines geometry lost its original input instance");
    return f;
}
function synchronize(session:any) {
    const f=session.dsrLeyLines;
    if(!session.dsrLeyLinesProfile||!f)return;
    const resource=session.game.resources.get("LEY_LINES");
    if(resource.availableAmountIncludingDisabled()<=0)return;
    const enabled=f.applied&&!f.retired&&f.receipt>0&&f.inside;
    if(resource.enabled!==enabled&&!session.game.requestToggleBuff("LEY_LINES"))
        throw Error("Original Ley Lines enabled toggle was rejected");
}
export function prepareDsrLeyLines(session:any,node:any,request:any) {
    if(!session.dsrLeyLinesProfile||node.info.skillName!=="LEY_LINES")return;
    const input=request.dsrLeyLines;
    if(!input||typeof input.instance!=="string"||input.instance.length<1||input.instance.length>64||typeof input.inside!=="boolean")
        throw Error("Selected Ley Lines requires its frozen native ground instance");
    if(session.dsrLeyLines&&!session.dsrLeyLines.retired&&session.game.resources.get("LEY_LINES").availableAmountIncludingDisabled()>0)
        throw Error("A live original Ley Lines instance cannot be replaced");
    const f={instance:input.instance,origin:node.nativeSequence,inside:input.inside,receipt:0,applied:false,retired:false,applicationTime:null};
    node.nativeDsrLeyLines=f;session.dsrLeyLines=f;
}
// The source rounds the timer and enables haste immediately on Retrace. The owned
// field instead retains its original expiry and waits for confirmed circle geometry.
export function useSelectedRetrace(session:any, input:any, use:()=>void) {
    const f = field(session, input);
    const resource = session.game.resources.get("LEY_LINES");
    const timer = resource.pendingChange;
    if (f.retired || !f.applied || !f.receipt || !timer) throw Error("Retrace requires a live owned Ley Lines field");
    const remaining = timer.timeTillEvent;
    use();
    timer.timeTillEvent = remaining;
    synchronize(session);
}
export function applyDsrLeyLines(session:any,game:any,node:any,apply:()=>void) {
    const f=node.nativeDsrLeyLines;
    if(!session.dsrLeyLinesProfile||!f)return false;
    captureGrants(session,game,node,apply);
    const resource=game.resources.get("LEY_LINES");
    if(resource.availableAmountIncludingDisabled()!==1||Math.abs((resource.pendingChange?.timeTillEvent??0)-20)>.00001)
        throw Error("The selected Ley Lines original application no longer has its reviewed twenty-second resource");
    f.applied=true;f.applicationTime=game.getDisplayTime();
    synchronize(session);return true;
}
export function confirmDsrLeyLines(session:any,request:any) {
    const f=field(session,request);
    if(f.retired||!Number.isInteger(request.receipt)||request.receipt<=0||request.receipt>0xffffffff||f.receipt&&f.receipt!==request.receipt)
        throw Error("Ley Lines native confirmation changed or was retired");
    f.receipt=request.receipt;synchronize(session);return {confirmed:true};
}
export function geometryDsrLeyLines(session:any,request:any) {
    const f=field(session,request);
    if(typeof request.inside!=="boolean")throw Error("Ley Lines needs actual circle containment");
    if(!f.retired)f.inside=request.inside;
    synchronize(session);return {retired:f.retired};
}
export function retireDsrLeyLines(session:any,request:any) {
    const f=field(session,request);f.retired=true;f.inside=false;synchronize(session);return {retired:true};
}
export function cancelDsrLeyLines(session:any,node:any) {
    if(!session.dsrLeyLinesProfile||!node.nativeDsrLeyLines)return;
    node.nativeDsrLeyLines.retired=true;node.nativeDsrLeyLines.inside=false;synchronize(session);
}
export function dsrLeyLinesState(session:any) {
    if(!session.dsrLeyLinesProfile)return undefined;
    const f=session.dsrLeyLines;
    if(!f)return null;
    const r=session.game.resources.get("LEY_LINES");
    const grant=session.nativeGrants?.get("LEY_LINES:self")??null;
    return {...f,remaining:f.applied&&r.availableAmountIncludingDisabled()>0?r.pendingChange?.timeTillEvent??0:0,
        enabled:r.available(1),grant:grant?.sequence===f.origin?grant:null};
}
