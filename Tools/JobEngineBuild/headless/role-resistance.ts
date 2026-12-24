const profiles = new Map([[80, "cn-2026.10.06-owned-role-resistance80-v1"], [90, "cn-2026.10.06-owned-role-resistance90-v1"], [100, "cn-2026.10.06-owned-role-resistance100-v1"]]);
const jobs = ["PLD", "WAR", "DRK", "GNB", "MNK", "DRG", "NIN", "SAM", "RPR", "VPR", "BRD", "MCH", "DNC", "WHM", "SCH", "AST", "SGE", "BLM", "SMN", "RDM", "PCT"];

export function initializeRoleResistance(session: any, profile: unknown) {
    session.game.nativeRoleResistance = null;
    if (profile === undefined || profile === null) return;
    if (profile !== profiles.get(session.game.config.level) || !jobs.includes(session.game.job))
        throw new Error("Role resistance requires its matching level and source contract");
    session.game.nativeRoleResistance = { Duration: 6 };
}
