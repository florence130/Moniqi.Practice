import { PLD_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/PLD";
import { WAR_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/WAR";
import { DRK_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/DRK";
import { GNB_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/GNB";
import { WHM_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/WHM";
import { SCH_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/SCH";
import { AST_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/AST";
import { SGE_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/SGE";
import { MNK_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/MNK";
import { DRG_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/DRG";
import { NIN_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/NIN";
import { SAM_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/SAM";
import { RPR_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/RPR";
import { VPR_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/VPR";
import { BRD_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/BRD";
import { MCH_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/MCH";
import { DNC_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/DNC";
import { BLM_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/BLM";
import { SMN_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/SMN";
import { RDM_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/RDM";
import { PCT_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/PCT";
import { BLU_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs/BLU";
import { COMMON_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Shared/Common";
import { ROLE_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Shared/Role";
import { LIMIT_BREAK_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Shared/LimitBreak";
import { ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { configureActionData } from "./action-data";

const jobs:any={PLD:PLD_ACTIONS,WAR:WAR_ACTIONS,DRK:DRK_ACTIONS,GNB:GNB_ACTIONS,WHM:WHM_ACTIONS,SCH:SCH_ACTIONS,AST:AST_ACTIONS,SGE:SGE_ACTIONS,
    MNK:MNK_ACTIONS,DRG:DRG_ACTIONS,NIN:NIN_ACTIONS,SAM:SAM_ACTIONS,RPR:RPR_ACTIONS,VPR:VPR_ACTIONS,BRD:BRD_ACTIONS,MCH:MCH_ACTIONS,DNC:DNC_ACTIONS,
    BLM:BLM_ACTIONS,SMN:SMN_ACTIONS,RDM:RDM_ACTIONS,PCT:PCT_ACTIONS};
const shared:any={...COMMON_ACTIONS,...ROLE_ACTIONS,...LIMIT_BREAK_ACTIONS};
export function initializeActionData(){configureActionData(jobs,shared,ACTIONS,BLU_ACTIONS);}
