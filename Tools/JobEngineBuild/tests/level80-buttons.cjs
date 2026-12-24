const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call = request => JSON.parse(global.MoniqiJobEngine(JSON.stringify(request)));
const jobs = call({op:'catalog'}).jobs;
assert.equal(jobs.length, 21);
function start(job, level, owned = true) {
    const id = `${job}-${level}-${owned}`;
    call({op:'create', id, job, level, ownedParty:owned, seed:'buttons',
        ...(owned ? {numericProfile:`cn-2026.10.06-numeric${level}-v1`} : {})});
    return id;
}
const rows = id => new Map(call({op:'actions', id}).actions.map(row => [row.key, row]));
let pairs = 0;
for (const {job} of jobs) {
    const id = start(job, 80);
    const low = rows(id);
    const seen = new Set();
    for (const level of [90, 100]) {
        const higher = start(job, level);
        for (const row of rows(higher).values()) {
            const from = low.get(row.key), to = low.get(row.levelResolvedAction);
            if (!from || !to || from.unlockLevel > 80 || to.unlockLevel <= 80) continue;
            assert.equal(to.levelResolvedAction, from.levelResolvedAction, `${job} ${row.key} -> ${to.key}`);
            assert.equal(call({op:'resolveAction', id, action:to.key}).action, to.resolvedAction, `${job} ${to.key}`);
            assert.equal(call({op:'actions', id, actionKey:to.key}).actions[0].levelResolvedAction, to.levelResolvedAction);
            seen.add(to.key);
        }
        call({op:'dispose', id:higher});
    }
    pairs += seen.size;
    if (job === 'SGE') {
        assert.equal(low.get('DOSIS_III').levelResolvedAction, 'DOSIS_II');
        assert.equal(call({op:'press', id, action:'DOSIS_III', sequence:'locked'}).accepted, false);
        assert.ok(call({op:'press', id, action:'EUKRASIA', sequence:'prepare'}).accepted);
        call({op:'advance', id, seconds:1.1});
        for (const key of ['DOSIS', 'DOSIS_II', 'DOSIS_III'])
            assert.equal(call({op:'resolveAction', id, action:key}).action, 'EUKRASIAN_DOSIS_II');
        assert.ok(call({op:'press', id, action:'EUKRASIAN_DOSIS_II', sequence:'dot'}).accepted);
        call({op:'advance', id, seconds:2});
        assert.equal(call({op:'resolveAction', id, action:'DOSIS_III'}).action, 'DOSIS_II');
    }
    call({op:'dispose', id});
}
const plain = start('SGE', 80, false);
assert.equal(rows(plain).get('DOSIS_III').levelResolvedAction, 'DOSIS_III');
call({op:'dispose', id:plain});
assert.equal(pairs, 57);
console.log(`${jobs.length} jobs, ${pairs} distinct higher-tier buttons, live Eukrasia and standalone isolation passed`);
