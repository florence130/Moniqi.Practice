import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/melee-arms-length.json";
export function initializeMeleeUtilities(session:any,owned:boolean){
    session.game.nativeMeleeUtilities=owned&&profile.Jobs.includes(session.game.job)&&
        session.game.config.level>=profile.MinimumLevel&&session.game.config.level<=profile.MaximumLevel?profile:null;
}
