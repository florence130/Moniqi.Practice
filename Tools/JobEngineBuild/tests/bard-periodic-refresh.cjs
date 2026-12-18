const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const bites = ['STORMBITE', 'CAUSTIC_BITE'];
let passed = 0;
for (const level of [90, 100]) for (const refreshed of bites) {
    const id = `jaws-${level}-${refreshed}`;
    const call = (op, args = {}) => JSON.parse(global.MoniqiJobEngine(JSON.stringify({op, id, ...args})));
    call('create', {job: 'BRD', level, seed: 'iron-jaws'});
    const ticks = [];
    function advance(seconds) {
        const state = call('advance', {seconds});
        for (const event of state.events) if (event.kind === 'dot') ticks.push(event.args[0]);
    }
    function press(action, sequence) {
        assert.equal(call('press', {action, sequence, targets: [1]}).accepted, true, `${id} ${action}`);
        advance(3);
    }
    press(bites[0], 'first');
    press(bites[1], 'second');
    press('IRON_JAWS', 'both');
    press(refreshed, 'single');
    for (let i = 0; i < 16; ++i) advance(3);
    const sibling = bites.find(key => key !== refreshed);
    for (const [key, sequence] of [[sibling, 'both'], [refreshed, 'single']]) {
        const stream = ticks.filter(p => p.overTime === key && p.originSequence === sequence);
        assert.equal(stream.length, 15, `${id} ${key} complete 45s duration`);
        assert.equal(new Set(stream.map(p => p.description)).size, 15, `${id} ${key} distinct ticks`);
    }
    const old = ticks.filter(p => p.overTime === refreshed && p.originSequence === 'both');
    assert.equal(old.length, 1, `${id} superseded bite must stop`);
    press('BURST_SHOT', 'follow-up');
    call('dispose');
    ++passed;
}
console.log(JSON.stringify({passed}));
