import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/mnk-status-windows.json";
export function initializeMnkWindows(session:any){
    const game=session.game;
    game.nativeMnkStatusWindows=session.ownedMnkEarth&&game.job==="MNK"&&(game.config.level<=profile.MaximumNativeLevel||session.ownedMnk100)?profile:null;
}
