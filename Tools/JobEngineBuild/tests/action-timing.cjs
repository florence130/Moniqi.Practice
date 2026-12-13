const assert = require('node:assert/strict');
const fs = require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');

const dispatch = request => JSON.parse(global.MoniqiJobEngine(JSON.stringify(request)));
const profile = 'cn-action-timing100-v1';
const samples = [];
function session(job, skillSpeed, spellSpeed, run, extra = {}) {
    const id = `${job}-${skillSpeed}-${spellSpeed}`;
    dispatch({ op: 'create', id, job, level: 100, ownedParty: true, actionTimingProfile: profile,
        numericProfile: 'cn-2026.10.06-numeric100-v1', stats: { skillSpeed, spellSpeed }, ...extra });
    const call = (op, args = {}) => dispatch({ id, op, ...args });
    let serial = 0;
    function timing(action) {
        const { actions } = call('actions', { actionKey: action, captureRecast: true });
        const row = actions.find(a => a.key === action);
        assert.ok(row, `${job}/${action}`);
        if (row.levelResolvedAction !== action) return timing(row.levelResolvedAction);
        const a = row.availability;
        return [a.instantCast ? 0 : a.castTime, a.capturedRecastTime];
    }
    function press(action, args = {}) {
        const sequence = `input-${++serial}`;
        assert.equal(call('press', { action, sequence, ...args }).accepted, true, `${job}/${action}`);
        return sequence;
    }
    try { run(timing, press, seconds => call('advance', { seconds }), call); }
    finally { call('dispose'); }
}
const physical = 'PLD WAR DRK GNB MNK DRG NIN SAM RPR VPR BRD MCH DNC'.split(' ');
const magical = 'WHM SCH AST SGE BLM SMN RDM PCT'.split(' ');
const jobs = dispatch({ op: 'catalog' }).jobs;
assert.deepEqual(jobs.map(j => j.job).sort(), [...physical, ...magical].sort());
for (const { job, probeAction } of jobs) {
    for (const [skillSpeed, spellSpeed] of [[420,420], [2000,420], [420,2000]]) {
        session(job, skillSpeed, spellSpeed, timing => {
            const spell = magical.includes(job);
            const fast = (spell ? spellSpeed : skillSpeed) === 2000;
            const gcd = job === 'MNK' ? [2, 1.85] : job === 'NIN' ? [2.12, 1.96] : [2.5, 2.31];
            const cast = ['BLM', 'RDM'].includes(job) ? [2, 1.854] : spell ? [1.5, 1.39] : [0, 0];
            const actual = timing(probeAction);
            assert.deepEqual(actual, [cast[+fast], gcd[+fast]], `${job}/${skillSpeed}/${spellSpeed}`);
            samples.push({ job, action: probeAction, skillSpeed, spellSpeed, cast: actual[0], recast: actual[1] });
            if (job === 'PLD') assert.deepEqual(timing('HOLY_SPIRIT'), spellSpeed === 2000 ? [1.39, 2.31] : [1.5, 2.5]);
            if (job === 'SAM') assert.deepEqual(timing('MIDARE_SETSUGEKKA'), [1.3, gcd[+fast]]);
            if (job === 'MCH') assert.deepEqual(timing('BLAZING_SHOT'), [0, 1.5]);
            if (job === 'SGE') assert.deepEqual(timing('EUKRASIA'), [0, 1]);
        });
    }
}
session('WHM', 420, 420, (timing, press, advance) => {
    press('PRESENCE_OF_MIND'); advance(1);
    assert.deepEqual(timing('GLARE_III'), [1.2, 2]);
    advance(16); assert.deepEqual(timing('GLARE_III'), [1.5, 2.5]);
});
session('SAM', 420, 420, (timing, press, advance) => {
    press('GYOFU'); advance(3); press('SHIFU'); advance(1);
    assert.deepEqual(timing('GYOFU'), [0, 2.17]);
    advance(30); advance(12); assert.deepEqual(timing('GYOFU'), [0, 2.5]);
});
session('RDM', 420, 420, (timing, press, advance) => {
    assert.deepEqual(timing('VERTHUNDER_III'), [5, 2.5]);
    press('JOLT_III'); advance(3);
    assert.deepEqual(timing('VERTHUNDER_III'), [0, 2.5]);
    press('VERTHUNDER_III'); advance(3);
    assert.deepEqual(timing('VERTHUNDER_III'), [5, 2.5]);
});
session('BLM', 420, 420, (timing, press, advance, call) => {
    const instance = 'field';
    const origin = press('LEY_LINES', { dsrLeyLines: { instance, inside: true } });
    advance(1); call('confirmDsrLeyLines', { instance, origin, receipt: 1 });
    assert.deepEqual(timing('BLIZZARD'), [1.7, 2.12]);
    call('geometryDsrLeyLines', { instance, origin, inside: false });
    assert.deepEqual(timing('BLIZZARD'), [2, 2.5]);
    call('geometryDsrLeyLines', { instance, origin, inside: true });
    assert.deepEqual(timing('BLIZZARD'), [1.7, 2.12]);
    advance(21); assert.deepEqual(timing('BLIZZARD'), [2, 2.5]);
}, { dsrLeyLinesProfile: 'cn-2026.10.06-blm-ley-lines100-v1' });
for (const level of [70, 80, 90, 100]) {
    assert.throws(() => dispatch({ op: 'create', id: 'unowned', job: 'BLM', level,
        actionTimingProfile: profile, numericProfile: `cn-2026.10.06-numeric${level}-v1` }));
}
if (process.argv[2]) fs.writeFileSync(process.argv[2], JSON.stringify(samples, null, 2));
console.log(`${samples.length} speed samples across ${jobs.length} jobs; mixed actions, fixed timers, earned haste, geometry and Dualcast passed.`);
