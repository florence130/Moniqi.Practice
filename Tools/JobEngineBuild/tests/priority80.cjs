'use strict';
const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');

// Compare selected rows with a fresh full catalog. Exercise both sides of every
// replacement, including unavailable and level-synced entries, in catalog order.
const queryProfile = 'cn-2026.10.06-policy-action-rows80-v1';
const call = request => JSON.parse(global.MoniqiJobEngine(JSON.stringify({id:'sync80', ...request})));
const jobs = call({op:'catalog'}).jobs.map(row => row.job);
assert.equal(jobs.length, 21);
const create = (job, level, ownedParty) => call({op:'create', job, level, ownedParty, seed:'priority80',
    ...(ownedParty ? {numericProfile:`cn-2026.10.06-numeric${level}-v1`} : {})});
const query = priorityKeys => call({op:'actions', queryProfile, priorityKeys}).actions;
let fullBytes = 0, selectedBytes = 0, checked = 0;
function compare(job) {
    const full = call({op:'actions'}).actions;
    const native = full.filter(row => (row.id ?? row.nativeInputActionId) > 0);
    assert(native.length > 8, job);
    for (let i = 0; i < native.length; i += 8) {
        const keys = native.slice(i, i + 8).map(row => row.key);
        const candidates = new Set(keys);
        for (const row of native) if (candidates.has(row.key)) candidates.add(row.levelResolvedAction);
        for (const row of native) if (row.hotbarEntry && candidates.has(row.key)) candidates.add(row.resolvedAction);
        const expected = native.filter(row => candidates.has(row.key));
        const actual = query(keys);
        assert.deepEqual(actual.map(row => row.key), expected.map(row => row.key), job);
        for (let j = 0; j < actual.length; j++) assert.deepEqual(actual[j], expected[j], `${job} ${actual[j].key}`);
        checked += actual.length;
        fullBytes += Buffer.byteLength(JSON.stringify(full));
        selectedBytes += Buffer.byteLength(JSON.stringify(actual));
    }
}
for (const job of jobs) {
    create(job, 80, true);
    compare(job);
    call({op:'advance', seconds:1.5});
    compare(job);
    call({op:'dispose'});
}
// Upgraded actions need not be hotbar entries. A synced candidate still inherits
// their priority, then follows the lower tier's conditional replacement.
create('SGE', 80, true);
const sage = () => query(['DOSIS_III', 'PHLEGMA_III']).map(row => row.key);
assert(sage().includes('DOSIS_II'));
assert(sage().includes('PHLEGMA_II'));
assert(call({op:'press', action:'EUKRASIA', sequence:'augment'}).accepted);
call({op:'advance', seconds:1.1});
assert(sage().includes('EUKRASIAN_DOSIS_II'));
call({op:'dispose'});
// A press must invalidate the previous selection immediately. The successor's
// combo and the triggering button's cooldown change on different boundaries.
create('WAR', 80, true);
const rotation = ['HEAVY_SWING', 'MAIM'];
const before = query(rotation);
assert(!before.find(row => row.key === 'MAIM').comboReady);
assert(call({op:'press', action:'HEAVY_SWING', sequence:'combo', targets:[1]}).accepted);
const locked = query(rotation);
assert(locked.find(row => row.key === 'HEAVY_SWING').availability.status.unavailableReasons.length);
compare('WAR after press');
call({op:'advance', seconds:3});
const ready = query(rotation);
assert(ready.find(row => row.key === 'MAIM').comboReady);
assert.equal(ready.find(row => row.key === 'MAIM').availability.status.unavailableReasons.length, 0);
compare('WAR combo');
call({op:'dispose'});
for (const [level, owned] of [[80,false],[90,true],[100,true]]) {
    create('WAR', level, owned);
    assert.throws(() => query(['HEAVY_SWING']), /Invalid selected priority/);
    call({op:'dispose'});
}
assert(selectedBytes < fullBytes);
console.log({jobs: jobs.length, checked, fullBytes, selectedBytes});
