const fs = require('fs');
const path = require('path');
const vm = require('vm');
const crypto = require('crypto');

const root = path.resolve(__dirname, '../..');
const bundlePath = path.join(root, 'Native/JobEngine/Generated/job-engine.js');
const bundle = fs.readFileSync(bundlePath, 'utf8');
const context = vm.createContext({ console: { log() {}, warn() {}, error() {}, assert() {} } });
vm.runInContext(bundle, context, { timeout: 10000 });
function dispatch(request) {
    context.auditRequest = JSON.stringify(request);
    return JSON.parse(vm.runInContext('MoniqiJobEngine(auditRequest)', context, { timeout: 10000 }));
}

const catalog = dispatch({ op: 'catalog' });
if (catalog.jobs.length !== 21 || catalog.jobs.some(j => j.job === 'BLU')) throw Error('Unexpected job scope');
const results = [];
for (const { job } of catalog.jobs) {
    for (const level of [70, 80, 90, 100]) {
        const id = `graph-${job}-${level}`;
        try {
            dispatch({ op: 'create', id, job, level });
            const { actions } = dispatch({ op: 'actions', id });
            const keys = new Set(actions.map(a => a.key));
            if (keys.size !== actions.length || !keys.size) throw Error('Empty or duplicate action catalog');
            for (const action of actions) {
                if (!keys.has(action.levelResolvedAction)) throw Error(`${action.key}: missing level resolution ${action.levelResolvedAction}`);
                const resolved = dispatch({ op: 'resolveAction', id, action: action.key }).action;
                if (!keys.has(resolved)) throw Error(`${action.key}: missing conditional resolution ${resolved}`);
            }
            results.push({ job, level, actions: actions.length, status: 'passed' });
        } catch (error) {
            results.push({ job, level, status: 'failed', reason: error.message });
        } finally {
            dispatch({ op: 'dispose', id });
        }
    }
}

const report = {
    meaning: 'Source action catalog and replacement graph reachability only; no effect, numeric, native or whole-job acceptance.',
    sourceCommit: catalog.sourceCommit,
    bundleSha256: crypto.createHash('sha256').update(bundle).digest('hex'),
    passed: results.filter(r => r.status === 'passed').length,
    failed: results.filter(r => r.status === 'failed').length,
    results,
};
if (process.argv[2]) {
    const output = path.resolve(process.argv[2]);
    fs.mkdirSync(path.dirname(output), { recursive: true });
    fs.writeFileSync(output, JSON.stringify(report, null, 2) + '\n');
}
console.log(JSON.stringify(report));
if (report.failed) process.exitCode = 1;
