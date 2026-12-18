'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

// Run against the regenerated bundle. Optionally pass the frozen pre-change JS
// as argv[2] for a cross-version comparison. Never rewrite either bundle.
const bundle = fs.readFileSync(path.resolve(__dirname, '../../../Native/JobEngine/Generated/job-engine.js'), 'utf8');
const branch = /return state\(session, true\);/g;
assert.equal(bundle.match(branch)?.length, 1, 'Expected the owned advance path in the generated bundle');
const reference = process.argv[2] ? fs.readFileSync(process.argv[2], 'utf8') :
    bundle.replace(branch, 'return state(session);');

function engine(source) {
    const context = vm.createContext({console: {
        log() {}, debug() {}, warn() {}, error(...args) { throw Error(args.join(' ')); },
        assert(ok, ...args) { if (!ok) throw Error(args.join(' ')); }
    }});
    vm.runInContext(source, context);
    return context;
}
const control = engine(reference), candidate = engine(bundle);
// Count actual row encodes independently of equality. A disabled cache must fail
// even if its output happens to be identical. Only instrument the test VM.
vm.runInContext(`{
    const stringify = JSON.stringify;
    JSON.stringify = function (row, ...args) {
        if (row && typeof row.key === 'string') {
            if ('timerDuration' in row) ++globalThis.resourcesWritten;
            if ('nextStack' in row) ++globalThis.cooldownsWritten;
        }
        return stringify(row, ...args);
    };
}`, candidate);
let advances = 0, savedRows = 0;
function call(request) {
    const json = JSON.stringify(request);
    const expected = control.MoniqiJobEngine(json);
    candidate.resourcesWritten = candidate.cooldownsWritten = 0;
    const actual = candidate.MoniqiJobEngine(json);
    assert.equal(actual, expected, json);
    if (request.op === 'advance') ++advances;
    return JSON.parse(actual);
}
function create(job, level, id) {
    call({op:'create', id, job, level, ownedParty:true, seed:'advance-equivalence',
        numericProfile:`cn-2026.10.06-numeric${level}-v1`,
        autoApplicationProfile:`cn-2026.10.06-auto-application${level}-v1`,
        autoNumericProfile:`cn-2026.10.06-auto${level}-v1`, autoAttackSeconds:2.88,
        edenAutoTiming:level === 100 ? 'fru-recorded-auto-timing-100-v1' : undefined});
}
function advance(id, seconds, enabled = false) {
    return call({op:'advance', id, seconds, autoEnabled:enabled, autoAvailable:enabled,
        autoTarget:enabled ? {key:'dummy', number:1} : null});
}
function warm(id) {
    const cold = advance(id, 0);
    assert.equal(candidate.resourcesWritten, cold.resources.length);
    assert.equal(candidate.cooldownsWritten, cold.cooldowns.length);
    const warm = advance(id, .1);
    assert(candidate.resourcesWritten < warm.resources.length, `${id} resource reuse`);
    assert(candidate.cooldownsWritten < warm.cooldowns.length, `${id} cooldown reuse`);
    savedRows += warm.resources.length + warm.cooldowns.length - candidate.resourcesWritten - candidate.cooldownsWritten;
}
const jobs = call({op:'catalog'}).jobs;
assert.equal(jobs.length, 21);
for (const level of [90, 100]) {
    for (const {job} of jobs) {
        const id = `席位"\\${level}-${job}`;
        create(job, level, id);
        warm(id);
        advance(id, 0, true);
        const swing = advance(id, .6, true);
        assert(swing.events.some(e => e.kind === 'damage' && e.args[0].skill === 'ATTACK'), id);
        advance(id, .000000841617584, false);
        call({op:'snapshot', id});
        call({op:'dispose', id});
    }
}

// Interleave independent clocks, a charged cooldown, a grant and a target-16 DoT.
// Press and target retirement both change state at the same model timestamp.
create('MCH', 100, 'a');
create('BRD', 90, 'b');
warm('a'); warm('b');
assert(call({op:'press', id:'a', action:'REASSEMBLE', sequence:'buff'}).accepted);
assert(call({op:'press', id:'b', action:'STORMBITE', sequence:'dot', targets:[16]}).accepted);
const buff = advance('a', 0);
assert(buff.cooldowns.some(c => c.key === 'cd_REASSEMBLE' && c.nextStack > 0));
const applied = advance('b', 3);
assert(applied.debuffs.some(d => d.target === 16 && d.remaining > 0));
const ticking = advance('a', 1.125);
assert(ticking.resources.some(r => r.grant?.sequence === 'buff' && r.remaining > 0));
assert(advance('b', 3).events.some(e => e.kind === 'dot'));
call({op:'releaseTarget', id:'b', target:16});
assert(!advance('b', 0).debuffs.some(d => d.target === 16));
assert(call({op:'press', id:'a', action:'DRILL', sequence:'consume', targets:[1]}).accepted);
for (const seconds of [0, .1, .53, 3, 25, 30]) advance('a', seconds);
for (const id of ['a','b']) call({op:'dispose', id});
create('WAR', 100, 'a');
warm('a');
call({op:'dispose', id:'a'});

// No row encoding outside the selected owned profiles.
for (const options of [{level:70}, {level:80}, {level:90, numericProfile:'cn-2026.10.06-numeric90-v1'},
    {level:100, ownedParty:true, numericProfile:'cn-2026.10.06-numeric100-v1'}]) {
    call({op:'create', id:'legacy', job:'WAR', ...options});
    advance('legacy', .1);
    assert.equal(candidate.resourcesWritten + candidate.cooldownsWritten, 0);
    call({op:'dispose', id:'legacy'});
}
console.log(JSON.stringify({advances, savedRows, reference:process.argv[2] || 'full snapshot serialization'}));
