const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');

const context = vm.createContext({ console });
vm.runInContext(fs.readFileSync(path.resolve(__dirname, '../../Native/JobEngine/Generated/job-engine.js'), 'utf8'), context);
function run(id, selected, signs, finish, level = 90) {
    const request = (op, args = {}) => JSON.parse(context.MoniqiJobEngine(JSON.stringify({ id, op, ...args })));
    request('create', { job: 'NIN', level, ...(selected ? {
        numericProfile: `cn-2026.10.06-numeric${level}-v1`,
        ...(selected === 'party' ? { ownedParty: true } : { encounterTargetProfile: 'cn-2026.10.06-dsr-target-effects90-v1' })
    } : {}) });
    let sequence = 0;
    const press = (action) => {
        const result = request('press', { action, sequence: String(++sequence) });
        assert.equal(result.accepted, true, `${id} ${action}: ${JSON.stringify(result.availability)}`);
    };
    const advance = seconds => request('advance', { seconds });
    const resource = (state, key) => state.resources.find(row => row.key === key)?.value ?? 0;
    const remainingTcj = state => state.cooldowns.find(row => row.key === 'cd_TEN_CHI_JIN').nextStack;
    press('TEN_CHI_JIN');
    advance(0.8);
    press('FUMA_SHURIKEN_TEN');
    let state = advance(1.2);
    if (signs >= 2) {
        press('RAITON_CHI');
        state = advance(1.2);
    }
    assert.equal(resource(state, 'TEN_CHI_JIN'), 1);
    assert.equal(resource(state, 'MUDRA_TRACKER'), signs === 1 ? 1 : 12);
    if (finish) press('SUITON_JIN');
    const after = advance(6.1);
    assert.equal(resource(after, 'TEN_CHI_JIN'), 0);
    assert.equal(resource(after, 'MUDRA_TRACKER'), selected || finish ? 0 : signs === 1 ? 1 : 12);
    assert.ok(remainingTcj(after) > 100);
    if (selected) {
        press('TEN');
        const next = advance(0.6);
        assert.equal(resource(next, 'MUDRA'), 1);
        assert.equal(resource(next, 'MUDRA_TRACKER'), 1);
        press('FUMA_SHURIKEN');
        assert.equal(resource(advance(2), 'MUDRA_TRACKER'), 0);
    }
    console.log(`${id} passed`);
}
run('standalone-one-sign', false, 1, false);
run('dsr-one-sign-timeout', true, 1, false);
run('dsr-two-sign-timeout', true, 2, false);
run('dsr-complete-sequence', true, 2, true);
run('standalone-100-two-sign', false, 2, false, 100);
for (const level of [90, 100]) for (const signs of [1, 2])
    run(`party-${level}-${signs}-timeout`, 'party', signs, false, level);
