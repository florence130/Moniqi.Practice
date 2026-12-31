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
const restore = 'if (!owned || cd.currentValue < cd.maxValue) cd.restore(deltaTime);';
assert.equal(bundle.split(restore).length, 2, 'Expected a single owned cooldown fast path');
const reference = process.argv[2] ? fs.readFileSync(process.argv[2], 'utf8') :
    bundle.replace(branch, 'return state(session);').replace(restore, 'cd.restore(deltaTime);');

function engine(source) {
    const context = vm.createContext({console: {
        log() {}, debug() {}, warn() {}, error(...args) { throw Error(args.join(' ')); },
        assert(ok, ...args) { if (!ok) throw Error(args.join(' ')); }
    }});
    // Expose the real maps only inside the isolated test VM. A job can replace a
    // complete slot (e.g. changing Chakra capacity) without advancing its clock.
    const hook = 'function select(id) {';
    assert.equal(source.split(hook).length, 2);
    vm.runInContext(source.replace(hook, 'globalThis.testGame = id => sessions.get(id).game; ' + hook), context);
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
for (const level of [80, 90, 100]) {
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

// Replace each kind separately. Rebuilding only when a different map changes
// would otherwise hide stale amounts, recasts or a retired target's debuff.
create('BRD', 80, 'replace');
warm('replace');
for (const vm of [control, candidate]) {
    const game = vm.testGame('replace');
    const mana = game.resources.get('MANA');
    game.resources.set(new mana.constructor('MANA', mana.maxValue, 4513));
}
assert.equal(advance('replace', 0).resources.find(r => r.key === 'MANA').value, 4513);
for (const vm of [control, candidate]) {
    const game = vm.testGame('replace');
    const gcd = game.cooldowns.get('cd_GCD');
    game.cooldowns.set(new gcd.constructor('cd_GCD', 2.123, 1, 1));
}
assert.equal(advance('replace', 0).cooldowns.find(c => c.key === 'cd_GCD').currentStackCd, 2.123);
// Explicit timers are independent of the amount, including at full charge.
for (const vm of [control, candidate]) vm.testGame('replace').cooldowns.get('cd_GCD').overrideTimeTillNextStack(.875);
assert.equal(advance('replace', 0).cooldowns.find(c => c.key === 'cd_GCD').nextStack, .875);
for (const vm of [control, candidate]) vm.testGame('replace').cooldowns.get('cd_GCD').overrideTimeTillNextStack(0);
assert.equal(advance('replace', 0).cooldowns.find(c => c.key === 'cd_GCD').nextStack, 0);
assert(call({op:'press', id:'replace', action:'STORMBITE', sequence:'old', targets:[16]}).accepted);
const effect = advance('replace', 3).debuffs.find(d => d.target === 16 && d.remaining > 0);
assert(effect);
for (const vm of [control, candidate]) vm.testGame('replace').debuffs.initialize(effect.key);
assert(!advance('replace', 0).debuffs.some(d => d.key === effect.key));
// Dirty amounts and disabled resources must invalidate previously idle rows.
// Synthetic slots make exact charge boundaries independent of the rotation.
for (const vm of [control, candidate]) {
    const game = vm.testGame('replace');
    const mana = game.resources.get('MANA');
    mana.overrideCurrentValue(4513);
    mana.enabled = false;
    const gcd = game.cooldowns.get('cd_GCD');
    const charges = new gcd.constructor('cd_GCD', 1.25, 3, 3);
    charges.useStack(); charges.useStack();
    game.cooldowns.set(charges);
}
const suppressed = advance('replace', 0).resources.find(r => r.key === 'MANA');
assert.equal(suppressed.value, 4513);
assert.equal(suppressed.enabled, false);
for (const [delta, expected, next] of [[.5,1,.75], [.75,2,1.25], [0,2,1.25], [1.25,3,0], [.25,3,0]]) {
    const cd = advance('replace', delta).cooldowns.find(row => row.key === 'cd_GCD');
    assert.equal(cd.stacks, expected);
    assert.equal(cd.nextStack, next);
}
for (const vm of [control, candidate]) {
    const game = vm.testGame('replace');
    game.resources.get('MANA').enabled = true;
    const gcd = game.cooldowns.get('cd_GCD');
    game.cooldowns.set(new gcd.constructor('cd_GCD', 0, 1, 0));
    for (let target = 1; target <= 16; target++) {
        const dot = game.debuffs.get(effect.key, target);
        dot.overrideCurrentValue(1);
        dot.enabled = target % 2 === 0;
    }
}
const allTargets = advance('replace', 0);
assert.equal(allTargets.resources.find(r => r.key === 'MANA').enabled, true);
assert.deepEqual(allTargets.debuffs.filter(d => d.key === effect.key).map(d => d.target),
    Array.from({length:16}, (_, i) => i + 1));
assert.equal(advance('replace', .01).cooldowns.find(row => row.key === 'cd_GCD').stacks, 1);
call({op:'dispose', id:'replace'});

// No row encoding outside the selected owned profiles.
for (const options of [{level:70}, {level:80}, {level:90, numericProfile:'cn-2026.10.06-numeric90-v1'},
    {level:100, ownedParty:true, numericProfile:'cn-2026.10.06-numeric100-v1'}]) {
    call({op:'create', id:'legacy', job:'WAR', ...options});
    advance('legacy', .1);
    assert.equal(candidate.resourcesWritten + candidate.cooldownsWritten, 0);
    call({op:'dispose', id:'legacy'});
}
console.log(JSON.stringify({advances, savedRows, reference:process.argv[2] || 'full snapshot serialization'}));
