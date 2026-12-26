'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

// Use a regenerated candidate and optionally a frozen pre-change bundle. Without
// the latter, an intervening catalog read forces a cold control on every query.
const bundle = fs.readFileSync(path.resolve(__dirname, '../../../Native/JobEngine/Generated/job-engine.js'), 'utf8');
function engine(source) {
    const context = vm.createContext({console: {
        log() {}, debug() {}, warn() {}, error(...args) { throw Error(args.join(' ')); },
        assert(ok, ...args) { if (!ok) throw Error(args.join(' ')); }
    }});
    vm.runInContext(source, context);
    return context;
}
const control = engine(process.argv[2] ? fs.readFileSync(process.argv[2], 'utf8') : bundle);
// Count calls in the candidate VM only. Identical output alone would also pass
// if the fallback still evaluated every row twice.
const candidate = engine(bundle
    .replaceAll('session.game.getSkillAvailabilityStatus(key)', '(globalThis.checked.push(key), session.game.getSkillAvailabilityStatus(key))')
    // The alias pass uses the row key directly. Remaining rows resolve its synced tier.
    .replace(/getConditionalReplacement\((?:index\?\.tiers\.get\(key\) \?\? )?key, session\.game\)/g,
        '(globalThis.resolved.push(key), $&)'));
function call(request) {
    const json = JSON.stringify(request);
    if (request.op === 'actions') control.MoniqiJobEngine('{"op":"catalog"}');
    const expected = control.MoniqiJobEngine(json);
    candidate.checked = [];
    candidate.resolved = [];
    const actual = candidate.MoniqiJobEngine(json);
    assert.equal(actual, expected, json);
    return JSON.parse(actual);
}
const dsr = 'cn-2026.10.06-dsr-policy-action-rows90-v1';
const fru = 'fru-enrage-priority-action-rows100-v1';
const ranged = 'fru-ranged-policy-action-rows100-v1';
function create(id, job, level = 90, ownedParty = true) {
    call({op:'create', id, job, level, ownedParty, seed:'seat-priority',
        numericProfile:`cn-2026.10.06-numeric${level}-v1`,
        ...(level === 100 ? {autoApplicationProfile:'cn-2026.10.06-auto-application100-v1',
            autoNumericProfile:'cn-2026.10.06-auto100-v1', autoAttackSeconds:2.88,
            actionTimingProfile:'cn-action-timing100-v1', edenAutoTiming:'fru-recorded-auto-timing-100-v1'} : {})});
}
function priority(id, priorityKeys, reused = [], queryProfile = dsr, captureRecast = false) {
    const {actions} = call({op:'actions', id, queryProfile, priorityKeys, captureRecast});
    const keys = actions.map(a => a.key);
    for (const key of reused) assert(keys.includes(key), `missing ${key}`);
    const fresh = keys.filter(key => !reused.includes(key));
    assert.deepEqual(candidate.checked, fresh, `availability checks for ${priorityKeys}`);
    if (id !== 'unowned' && id !== 'legacy') assert.deepEqual(candidate.resolved.sort(), fresh.slice().sort(), `replacements for ${priorityKeys}`);
    return actions;
}

// No gauge. The host must restore the full order, including usable alternatives.
create('a', 'WAR');
create('b', 'WAR');
const denied = ['FELL_CLEAVE'];
const order = ['FELL_CLEAVE', 'HEAVY_SWING', 'MAIM'];
assert(priority('a', denied)[0].availability.status.unavailableReasons.length > 0);
const full = priority('a', order, denied);
assert.equal(full.length, 3);
assert.equal(full.find(row => row.key === 'HEAVY_SWING').availability.status.unavailableReasons.length, 0);
priority('a', ['MAIM', 'UNKNOWN_PRIORITY_KEY'], ['MAIM']);
priority('a', order, ['MAIM']); // Only the immediately preceding rows survive.
priority('b', order);
priority('a', order);
for (const request of [{op:'advance', seconds:0}, {op:'actions', actionId:31},
    {op:'actions', actionKey:'MAIM'}, {op:'snapshot'}]) {
    call({...request, id:'a'});
    priority('a', order);
}
const invalid = JSON.stringify({op:'actions', id:'a', queryProfile:dsr, priorityKeys:['MAIM','MAIM']});
for (const ctx of [candidate, control]) assert.throws(() => ctx.MoniqiJobEngine(invalid), /Invalid selected priority/);
priority('a', order);
assert(call({op:'press', id:'a', action:'HEAVY_SWING', targets:[1], sequence:'open'}).accepted);
assert(priority('a', order).find(row => row.key === 'HEAVY_SWING').availability.status.unavailableReasons.length > 0);
call({op:'advance', id:'a', seconds:3});
priority('a', order);
call({op:'dispose', id:'a'});
create('a', 'WAR');
priority('a', order);

// Aliases participate in membership in original catalog order. A prior row may
// not leak into another button's projection, even within the same dance.
create('dance', 'DNC');
assert(call({op:'press', id:'dance', action:'STANDARD_STEP', sequence:'dance'}).accepted);
call({op:'advance', id:'dance', seconds:1.6});
const dance = priority('dance', ['CASCADE']);
assert.deepEqual(dance.map(row => row.key).sort(), ['CASCADE','EMBOITE']);
priority('dance', ['FOUNTAIN','CASCADE'], ['CASCADE','EMBOITE']);
assert.deepEqual(priority('dance', ['EMBOITE'], ['EMBOITE']).map(row => row.key), ['EMBOITE']);

create('eden', 'MCH', 100);
const shot = ['HEATED_SPLIT_SHOT'];
priority('eden', shot, [], fru);
const captured = priority('eden', shot, [], fru, true);
assert(captured.some(row => row.availability.capturedRecastTime > 0));
priority('eden', shot, [], ranged, true);
priority('eden', [...shot, 'DRILL'], captured.map(row => row.key), ranged, true);
create('unowned', 'WAR', 90, false);
priority('unowned', denied);
priority('unowned', order);
call({op:'create', id:'legacy', job:'WAR', level:90, ownedParty:true, seed:'seat-priority'});
priority('legacy', denied);
priority('legacy', order);
console.log('seat-priority-reuse: cold control matches and exact row counts verified');
