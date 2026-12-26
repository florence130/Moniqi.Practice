const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call = request => JSON.parse(global.MoniqiJobEngine(JSON.stringify({id:'clock', ...request})));
const start = (level, owned = true) => call({op:'create', job:'SGE', level, seed:'clock', ownedParty:owned,
    ...(owned ? {numericProfile:`cn-2026.10.06-numeric${level}-v1`, healingProfile:`cn-2026.10.06-healing${level}-v1`} : {})});
const advance = (seconds, holdJobTimers = false) => call({op:'advance', seconds, holdJobTimers});
const resource = (state, key) => state.resources.find(slot => slot.key === key);
const close = (actual, expected) => assert.ok(Math.abs(actual - expected) < 1e-5, `${actual} vs ${expected}`);
for (const level of [80, 90, 100]) {
    start(level);
    for (let i = 0; i < 3; i++) {
        assert.ok(call({op:'press', action:'DRUOCHOLE', sequence:`s${i}`, healTargetCount:1}).accepted);
        const gauge = resource(advance(1.25), 'ADDERSGALL');
        assert.equal(gauge.value, 2-i);
        assert.equal(gauge.timerDuration, 20);
        close(gauge.remaining, 20 - (i+1)*1.25);
    }
    for (let i = 1; i <= 3; i++) {
        assert.equal(resource(advance(i === 1 ? 16.24 : 19.98), 'ADDERSGALL').value, i-1);
        assert.equal(resource(advance(.02), 'ADDERSGALL').value, i);
    }
    advance(8);
    assert.ok(call({op:'press', action:'KERACHOLE', sequence:'after-cap', healTargetCount:1}).accepted);
    close(resource(advance(1), 'ADDERSGALL').remaining, 19);
    call({op:'dispose'});
}
for (const [level, owned] of [[80,true],[80,false],[90,true],[100,true]]) {
    start(level, owned);
    assert.ok(call({op:'press', action:'LUCID_DREAMING', sequence:'lucid'}).accepted);
    const before = advance(1), during = advance(8.9, true), after = advance(1);
    for (const read of [s => resource(s,'ADDERSGALL').remaining, s => resource(s,'LUCID_DREAMING').remaining,
        s => s.cooldowns.find(c => c.key === 'cd_LUCID_DREAMING').nextStack]) {
        close(read(before) - read(during), level === 80 && owned ? 0 : 8.9);
        close(read(during) - read(after), 1);
    }
    assert.equal(during.events.filter(e => e.kind === 'reportLucidTick').length, 3);
    call({op:'dispose'});
}
console.log('Addersgall recovery and four timer profiles passed');
