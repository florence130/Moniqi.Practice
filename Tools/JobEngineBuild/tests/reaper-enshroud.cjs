const assert = require('node:assert/strict');
const test = require('node:test');
require('../../../Native/JobEngine/Generated/job-engine.js');

const spenders = ['LEMURES_SLICE', 'LEMURES_SCYTHE'];
const reaping = ['VOID_REAPING', 'CROSS_REAPING', 'GRIM_REAPING'];
const temporary = ['ENSHROUDED', 'LEMURE_SHROUD', 'VOID_SHROUD', 'OBLATIO',
    'ENHANCED_CROSS_REAPING', 'ENHANCED_VOID_REAPING'];
const resource = (state, key) => state.resources.find(r => r.key === key);
const values = (state, ...keys) => keys.map(key => resource(state, key).value);

function scenario(level, name, ownedParty, run) {
    test(`RPR ${level} ${name}`, () => {
        const id = `rpr-${level}-${name}`;
        const call = (op, args = {}) => JSON.parse(global.MoniqiJobEngine(JSON.stringify({op, id, ...args})));
        let sequence = 0;
        const advance = seconds => call('advance', {seconds});
        const press = (action, accepted = true) => {
            const result = call('press', {action, sequence: String(++sequence)});
            assert.equal(result.accepted, accepted, action);
            return result.state;
        };
        const use = (action, seconds = 3) => { press(action); return advance(seconds); };
        const checkSkill = (key, ready) => {
            const {availability} = call('actions', {actionKey: key}).actions[0];
            assert.equal(availability.status.unavailableReasons.length === 0, ready, key);
            assert.equal(call('seatCandidates').keys.includes(key), ready, key);
            if (spenders.includes(key)) assert.equal(availability.highlight, ready, key);
        };
        call('create', {job: 'RPR', level, ownedParty, seed: 'enshroud',
            numericProfile: ownedParty ? `cn-2026.10.06-numeric${level}-v1` : undefined});
        try {
            // Bank some Shroud before the free Enshroud so an over-broad reset is visible.
            use('SOUL_SLICE');
            use('BLOOD_STALK');
            use('GIBBET');
            const circle = use('ARCANE_CIRCLE');
            const slice = use('SLICE', 4);
            if (ownedParty) {
                const {sequence, revision} = resource(circle, 'CIRCLE_OF_SACRIFICE').grant;
                assert.ok(call('partyAction', {sequence, revision, receipt: 'slice', caster: id,
                    confirmTime: circle.time, applicationTime: slice.time - 3,
                    self: true, kind: 'weaponskill', directDamage: true}).observed);
            }
            use('PLENTIFUL_HARVEST');
            const entered = press('ENSHROUD');
            assert.deepEqual(values(entered, 'ENSHROUDED', 'LEMURE_SHROUD', 'VOID_SHROUD'), [1, 5, 0]);
            advance(3);
            use('VOID_REAPING');
            for (const key of spenders) checkSkill(key, false);
            const active = use('CROSS_REAPING');
            assert.deepEqual(values(active, 'LEMURE_SHROUD', 'VOID_SHROUD', 'SOUL', 'SHROUD'), [3, 2, 10, 10]);
            for (const key of spenders) checkSkill(key, true);
            assert.equal(call('resolveAction', {action: 'BLOOD_STALK'}).action, 'LEMURES_SLICE');
            assert.equal(call('resolveAction', {action: 'GRIM_SWATHE'}).action, 'LEMURES_SCYTHE');
            run({active, advance, press, use, checkSkill, call});
        } finally {
            call('dispose');
        }
    });
}

for (const level of [90, 100]) {
    for (const spender of spenders) scenario(level, spender, false, ({press, advance, checkSkill}) => {
        assert.deepEqual(values(press(spender), 'ENSHROUDED', 'LEMURE_SHROUD', 'VOID_SHROUD'), [1, 3, 0]);
        advance(3);
        for (const key of spenders) checkSkill(key, false);
    });

    for (const exit of ['early', 'four stacks', 'last reaping', 'timeout']) {
        const communio = exit === 'early' || exit === 'four stacks';
        scenario(level, exit, exit === 'timeout' || exit === 'four stacks', ({active, advance, press, use, checkSkill, call}) => {
            if (exit === 'four stacks' || exit === 'last reaping') {
                use('VOID_REAPING');
                use('CROSS_REAPING');
            }
            let ended;
            if (exit === 'timeout') {
                const remaining = resource(active, 'ENSHROUDED').remaining;
                advance(remaining - 0.1);
                for (const key of spenders) checkSkill(key, true);
                ended = advance(0.1);
            } else if (communio) {
                ended = use('COMMUNIO');
            } else {
                ended = press('GRIM_REAPING');
                advance(3);
            }
            assert.deepEqual(values(ended, 'SOUL', 'SHROUD'), [10, 10]);
            if (level === 100 && communio) checkSkill('PERFECTIO', true);
            assert.notEqual(call('resolveAction', {action: 'BLOOD_STALK'}).action, 'LEMURES_SLICE');
            assert.equal(call('resolveAction', {action: 'GRIM_SWATHE'}).action, 'GRIM_SWATHE');
            for (const key of [...spenders, ...reaping, 'SACRIFICIUM']) {
                checkSkill(key, false);
                press(key, false);
            }
            for (const state of [ended, call('snapshot')]) for (const key of temporary) {
                const {value, remaining, timerDuration} = resource(state, key);
                assert.deepEqual([value, remaining, timerDuration], [0, null, null], key);
            }
        });
    }
}
