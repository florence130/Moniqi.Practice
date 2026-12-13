import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import corrections from "./level-corrections.json";

export function applyLevelCorrections() {
    for (const correction of corrections) {
        const skill:any=getAllSkills(correction.job as any).get(correction.key as any);
        if(!skill || skill.unlockLevel!==correction.sourceLevel)throw new Error(`Pinned level correction changed: ${correction.job}/${correction.key}`);
        skill.unlockLevel=correction.level;
    }
}
