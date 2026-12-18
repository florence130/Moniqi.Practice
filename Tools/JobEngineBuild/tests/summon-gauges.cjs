const test = require('node:test');
const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');

for (const level of [90, 100]) for (const job of ['MCH', 'DRK']) {
    test(`${job} ${level} accepted summon owns one clock across snapshots, duplicate inputs and reset`, () => {
        const id = `summon-${job}-${level}`;
        const call = (op, args = {}) => JSON.parse(global.MoniqiJobEngine(JSON.stringify({op, id, ...args})));
        const open = () => call('create', {job, level, ownedParty: true, seed: id,
            numericProfile: `cn-2026.10.06-numeric${level}-v1`,
            autoApplicationProfile: `cn-2026.10.06-auto-application${level}-v1`, autoAttackSeconds: 2.88,
            autoNumericProfile: `cn-2026.10.06-auto${level}-v1`,
            edenAutoTiming: level === 100 ? 'fru-recorded-auto-timing-100-v1' : undefined});
        const advance = seconds => call('advance', {seconds, autoEnabled: false, autoAvailable: false, autoTarget: null});
        const press = (action, sequence = action) => call('press', {action, sequence});
        const queen = job === 'MCH';
        const summon = queen ? 'AUTOMATON_QUEEN' : 'LIVING_SHADOW';
        const duration = queen ? 12 : 22;
        assert.equal(open().summonTimeRemaining, undefined);
        try {
            if (queen) {
                assert.equal(press(summon, 'no-battery').accepted, false);
                assert.equal(advance(.2).summonTimeRemaining, undefined);
                for (const action of ['AIR_ANCHOR','CHAIN_SAW','HEATED_SPLIT_SHOT','HEATED_SLUG_SHOT','HEATED_CLEAN_SHOT']) {
                    assert.equal(press(action).accepted, true, action);
                    advance(3);
                }
            }
            assert.equal(press(summon).state.summonTimeRemaining, duration);
            const after = advance(3.25).summonTimeRemaining;
            assert(Math.abs(after - (duration - 3.25)) < 1e-6);
            const replay = press(summon);
            assert.equal(replay.duplicate, true);
            assert.equal(replay.state.summonTimeRemaining, after);
            assert.equal(press(summon, 'cooldown').accepted, false);
            assert.equal(call('snapshot').summonTimeRemaining, after);
            if (queen) assert.equal(press('QUEEN_OVERDRIVE').state.summonTimeRemaining, undefined);
            else assert.equal(advance(after + .01).summonTimeRemaining, undefined);
        } finally { call('dispose'); }
        assert.equal(open().summonTimeRemaining, undefined);
        call('dispose');
    });
}
