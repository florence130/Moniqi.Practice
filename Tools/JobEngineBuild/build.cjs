const fs = require('fs');
const path = require('path');
const cp = require('child_process');
const crypto = require('crypto');
const fixes = require('./source-fixes.cjs');
const root = path.resolve(__dirname, '../..');
const source = path.join(root, 'Sources/Combat/External/xivintheshell');
const pin = 'a880ff8721bc1f159bbadb1b8276b428f72a6fd7';
if (cp.execFileSync('git', ['-C', source, 'rev-parse', 'HEAD'], {encoding:'utf8'}).trim() !== pin) throw Error('Source pin changed');
process.env.ESBUILD_BINARY_PATH = path.join(__dirname, 'vendor/esbuild-win/esbuild.exe');
const esbuild = require('./vendor/esbuild/lib/main.js');
const exportsByPath = new Map();
function walk(dir) { return fs.readdirSync(dir, {withFileTypes:true}).flatMap(d => d.isDirectory() ? walk(path.join(dir,d.name)) : [path.join(dir,d.name)]); }
const inputs = [...walk(path.join(source,'src/Game')), path.join(source,'src/Controller/Record.ts')];
for (const file of inputs) {
    const text = fs.readFileSync(file,'utf8');
    for (const match of text.matchAll(/import\s*\{([^}]+)\}\s*from\s*["']([^"']*Components[^"']*)["']/g)) {
        const target = path.resolve(path.dirname(file), match[2]);
        const names = exportsByPath.get(target) ?? new Set();
        for (const item of match[1].split(',')) { const name=item.trim().split(/\s+as\s+/)[0]; if (/^\w+$/.test(name)) names.add(name); }
        exportsByPath.set(target,names);
    }
}
const destination = path.join(root,'Native/JobEngine/Generated');
fs.mkdirSync(destination,{recursive:true});
const plugin = {name:'headless-boundary', setup(build) {
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]Potency\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]XIVMath\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/](?:GameState|Resources)\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]Skills\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Controller[\\/]Record\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]Jobs[\\/]index\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]Data[\\/](Jobs[\\/](BRD|DRK|MCH)|Shared[\\/]LimitBreak)\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]Game[\\/]Jobs[\\/](WHM|SCH|AST|SGE|PCT|MNK|DNC|RPR|SMN|BLM|SAM|DRK|MCH|RoleActions)\.ts$/}, args => ({contents:fixes.transform(args.path.replaceAll('\\','/'),fs.readFileSync(args.path,'utf8')),loader:'ts'}));
    build.onLoad({filter:/[\\/]src[\\/]utilities\.ts$/}, args => ({contents:fs.readFileSync(args.path,'utf8').replace(/export const ensureRecord =[\s\S]*?\n\s*values;/,
        'export function ensureRecord<TData>() { return <TInput extends Record<string, TData>>(values: TInput): TInput => values; }'),loader:'ts'}));
    build.onResolve({filter:/(^|\/)Controller$/}, () => ({path:path.join(__dirname,'headless/controller.ts')}));
    build.onResolve({filter:/(^|\/)KeybindManager$/}, () => ({path:'keybinds',namespace:'headless'}));
    build.onResolve({filter:/Components\//}, args => ({path:path.relative(root,path.resolve(path.dirname(args.importer),args.path)).replaceAll('\\','/'),namespace:'display-only'}));
    build.onResolve({filter:/^seedrandom$/}, () => ({path:path.join(__dirname,'vendor/seedrandom/index.js')}));
    build.onLoad({filter:/.*/,namespace:'headless'}, () => ({contents:'export const MAX_HOTBAR_SLOTS=12, MAX_NUM_HOTBARS=10; export function getActiveHotbarLayout(){return undefined;}'}));
    build.onLoad({filter:/.*/,namespace:'display-only'}, args => {
        const names=exportsByPath.get(path.resolve(root,args.path)) ?? new Set();
        return {contents:[...names].map(name => {
            if (name==='localize') return 'export function localize(value){return typeof value==="string"?value:(value?.en??"");}';
            if (name.startsWith('localize')) return `export function ${name}(value){return String(value);}`;
            if (name==='MarkerColor') return 'export const MarkerColor=new Proxy({}, {get:(_,key)=>String(key)});';
            return `export class ${name} { constructor(){throw new Error("Display-only API invoked: ${name}");} }`;
        }).join('\n')};
    });
}};
(async()=>{
    const result=await esbuild.build({entryPoints:[path.join(__dirname,'headless/entry.ts')],bundle:true,platform:'neutral',format:'iife',target:'es2022',outfile:path.join(destination,'job-engine.js'),metafile:true,plugins:[plugin],legalComments:'inline',banner:{js:'var window={location:{hostname:"localhost"},alert:function(x){throw new Error(String(x));}}; var localStorage={length:0,getItem:function(){return null;},setItem:function(){},removeItem:function(){}};'}});
    const meta=Object.keys(result.metafile.inputs).map(file=>path.resolve(file)).filter(file=>fs.existsSync(file)).map(file=>({path:path.relative(root,file).replaceAll('\\','/'),sha256:crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')}));
    if(meta.some(input=>input.path.endsWith('/src/Game/Jobs/BLU.ts')))throw Error('BLU executable module is outside the configured scope');
    meta.push({path:'Tools/JobEngineBuild/source-fixes.cjs',sha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(__dirname,'source-fixes.cjs'))).digest('hex')});
    fs.writeFileSync(path.join(destination,'manifest.json'),JSON.stringify({source:pin,sourcePatch:'7.5',excludedExecutableJobs:['BLU'],esbuild:'0.25.12',seedrandom:'3.0.5',localFixes:fixes.applied.sort(),inputs:meta,bundleSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(destination,'job-engine.js'))).digest('hex')},null,2));
    console.log(JSON.stringify({inputs:meta.length,bytes:fs.statSync(path.join(destination,'job-engine.js')).size}));
})();
