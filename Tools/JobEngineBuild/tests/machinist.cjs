const test = require('node:test');
const assert = require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');

function machine(t, level, owned = true) {
    const id = t.name;
    const call = (op, args = {}) => JSON.parse(global.MoniqiJobEngine(JSON.stringify({op, id, ...args})));
    call('create', {job:'MCH', level, ownedParty:owned,
        ...(owned ? {numericProfile:`cn-2026.10.06-numeric${level}-v1`, petNumericProfile:`cn-2026.10.06-pet${level}-v1`} : {})});
    t.after(() => call('dispose'));
    const hits = [];
    let sequence = 0;
    function capture(state) {
        hits.push(...state.events.filter(e => e.kind === 'damage').map(e => e.args[0]));
        return state;
    }
    function press(action, target = 1) {
        const receipt = call('press', {action, sequence:String(++sequence), targets:[target]});
        assert.equal(receipt.accepted, true, action);
        return capture(receipt.state);
    }
    return {call, press, hits, advance:seconds => capture(call('advance', {seconds}))};
}
const resource = (s, key) => s.resources.find(r => r.key === key).value;
const combo = ['HEATED_SPLIT_SHOT','HEATED_SLUG_SHOT','HEATED_CLEAN_SHOT'];
for (const level of [70, 80, 90, 100]) {
    test(`Standalone MCH ${level} keeps the original pet sequence`, t => {
        const {press, hits, advance} = machine(t, level, false);
        const rook = level === 70;
        press('DISMANTLE');
        assert.equal(advance(1).debuffs.some(d => d.key === 'DISMANTLE'), false);
        for (const action of [rook ? 'HOT_SHOT' : 'AIR_ANCHOR', ...combo, ...combo, ...combo]) {
            press(action);
            advance(3);
        }
        assert.equal(press(rook ? 'ROOK_AUTOTURRET' : 'AUTOMATON_QUEEN').queenCanOverdrive, undefined);
        advance(24);
        assert.deepEqual(hits.filter(p => p.overTime === 'QUEEN').map(p => p.skill),
            [...Array(5).fill(rook ? 'VOLLEY_FIRE' : 'ARM_PUNCH'), rook ? 'ROOK_OVERLOAD' : 'PILE_BUNKER',
                ...(level >= 90 ? ['CROWNED_COLLIDER'] : [])]);
    });
}
test('A second Queen reopens Overdrive only for the new deployment', t => {
    const {press, hits, advance} = machine(t, 90);
    for (let cycle = 0; cycle < 2; cycle++) {
        for (const action of ['AIR_ANCHOR', 'CHAIN_SAW', ...combo]) {
            press(action);
            advance(3);
        }
        assert.equal(press('AUTOMATON_QUEEN').queenCanOverdrive, true);
        advance(7);
        assert.equal(press('QUEEN_OVERDRIVE').queenCanOverdrive, undefined);
        assert.equal(advance(25).queenCanOverdrive, undefined);
        advance(25);
    }
    const finishers = hits.filter(p => p.skill === 'PILE_BUNKER');
    assert.equal(finishers.length, 2);
    assert.notEqual(finishers[0].originSequence, finishers[1].originSequence);
});
for (const level of [80, 90, 100]) {
    test(`Owned MCH ${level} Dismantle cannot follow a retired enemy slot`, t => {
        const {call, press, advance} = machine(t, level);
        press('DISMANTLE', 3);
        advance(.5);
        call('releaseTarget', {target:3});
        assert.equal(advance(1).debuffs.some(d => d.key === 'DISMANTLE'), false);
    });
    test(`Owned MCH ${level} Dismantle target and timing`, t => {
        const {call, press, advance, hits} = machine(t, level);
        const marks = s => s.debuffs.filter(d => d.key === 'DISMANTLE');
        const start = press('DISMANTLE', 3);
        assert.equal(start.cooldowns.find(c => c.key === 'cd_DISMANTLE').nextStack, 120);
        assert.deepEqual(marks(advance(.60)), []);
        const applied = marks(advance(.03));
        assert.equal(applied.length, 1);
        const [d] = applied;
        assert.deepEqual([d.target,d.statusId,d.value,d.grant.sequence,d.grant.actionId], [3,860,1,'1',2887]);
        assert(Math.abs(d.remaining - 9.99) < .001);
        advance(.2);
        press('DRILL', 1);
        assert.equal(marks(advance(9.78))[0].target, 3);
        assert.deepEqual(marks(advance(.02)), []);
        assert.equal(hits.filter(h => h.actionId === 2887).length, 0);
        assert.equal(call('press', {action:'DISMANTLE', sequence:'again', targets:[2]}).accepted, false);
    });
    for (const [at, completed] of [[null,4],[1,0],[6,1],[9,2],[11,3],[12,4]]) {
        test(`Owned MCH ${level} Queen ${at == null ? 'full charge' : 'Overdrive at ' + at}`, t => {
            const {call, press, hits, advance} = machine(t,level);
            const battery = at == null ? 100 : 50;
            for (const action of ['AIR_ANCHOR', ...(level === 80 ? [...combo,...combo] : ['CHAIN_SAW']), ...combo]) {
                press(action);
                advance(3);
            }
            if (battery === 100) for (let i = 0; i < 5; i++) for (const action of combo) {
                press(action);
                advance(3);
            }
            assert.equal(resource(call('snapshot'),'BATTERY_GAUGE'), battery);
            assert.equal(call('snapshot').queenCanOverdrive, undefined);
            const summon = press('AUTOMATON_QUEEN');
            const origin = summon.resources.find(r => r.key === 'QUEEN').grant.sequence;
            assert.equal(summon.queenCanOverdrive, true);
            assert.equal(resource(summon,'BATTERY_GAUGE'), 0);
            if (at != null) {
                assert.equal(advance(at).queenCanOverdrive, true);
                assert.equal(press('QUEEN_OVERDRIVE').queenCanOverdrive, undefined);
                advance(.01);
                assert.equal(hits.at(-1).actionId, 16503);
                advance(2);
            } else {
                assert.equal(advance(5.4).queenCanOverdrive, true);
                assert.equal(hits.some(p => p.overTime === 'QUEEN'), false);
                assert.equal(advance(.2).queenCanOverdrive, true);
                assert.equal(hits.at(-1).actionId, 17206);
                assert.equal(advance(7.6).queenCanOverdrive, true);
                assert.equal(advance(.2).queenCanOverdrive, undefined);
                advance(2);
            }
            const attacks = hits.filter(p => p.overTime === 'QUEEN');
            assert.deepEqual(attacks.map(p => p.actionId), [17206,16504,16504,16504].slice(0,completed).concat(16503,25787));
            assert.deepEqual(attacks.map(p => p.base), [240,120,120,120].slice(0,completed).concat(340,390).map(p => p*battery/50));
            assert(attacks.every(p => p.originSequence === origin && p.numericTargets[0].pet.actionId === p.actionId));
            assert.equal(call('press', {action:'QUEEN_OVERDRIVE', sequence:'too-late'}).accepted, false);
            assert.equal(advance(4.8).queenDeparting, true);
            assert.equal(resource(advance(1.1),'QUEEN'), 0);
            advance(20);
            assert.equal(hits.filter(p => p.overTime === 'QUEEN').length, attacks.length);
        });
    }
    for (const mode of ['empty', 'early', 'natural']) {
        test(`Owned MCH ${level} Wildfire ${mode}`, t => {
            const {call, press, hits, advance} = machine(t,level);
            const wildfire = () => call('actions',{actionId:2878}).actions[0].availability;
            press('HEATED_SPLIT_SHOT');
            advance(1.5);
            press('BARREL_STABILIZER');
            assert.equal(wildfire().wildfireAfterHypercharge, undefined);
            advance(.8);
            press('HYPERCHARGE');
            advance(.1);
            assert.equal(wildfire().wildfireAfterHypercharge, true);
            assert(wildfire().timeTillAvailable > .5);
            advance(.61);
            assert.equal(wildfire().wildfireAfterHypercharge, undefined);
            const applied = press('WILDFIRE', 2);
            const mark = applied.debuffs.find(d => d.statusId === 861);
            assert.equal(mark.target, 2);
            assert.equal(mark.remaining, 10);
            assert.equal(resource(applied,'WILDFIRE_SELF'), 1);
            advance(1);
            if (mode !== 'empty') {
                press('BLAZING_SHOT', 2);
                advance(1);
            }
            const end = mode === 'natural' ? advance(8.1) : press('DETONATOR');
            assert.equal(resource(end,'WILDFIRE_SELF'), 0);
            assert.equal(resource(end,'WILDFIRE'), 0);
            assert.equal(end.debuffs.some(d => d.statusId === 861), false);
            advance(12);
            const wildfireEvents = hits.filter(p => p.actionId === 2878);
            assert.equal(wildfireEvents.filter(p => p.base === 0).length, 1);
            const impacts = wildfireEvents.filter(p => p.base > 0);
            assert.equal(impacts.length, mode === 'empty' ? 0 : 1);
            if (impacts.length) assert.deepEqual(impacts[0].targets, [2]);
        });
    }
}
