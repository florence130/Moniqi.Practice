const fs = require('fs');
const path = require('path');
const [beforePath, afterPath, metadataPath, castsPath, csvPath, outPath] = process.argv.slice(2);
if (!outPath) throw Error('usage: current-trace-audit.js BEFORE AFTER HIGH_METADATA HIGH_CASTS ACTION_CSV OUTPUT_JSON');
const read = p => JSON.parse(fs.readFileSync(p, 'utf8').replace(/^\uFEFF/, ''));
const before=read(beforePath), after=read(afterPath), refs=read(metadataPath), casts=read(castsPath);
for (const trace of [before,after]) {
  if (!Array.isArray(trace.ModelFaults) || trace.ModelFaults.length) throw Error('A fault-free diagnostic is required.');
  if (!trace.PhaseClocks || trace.PhaseClocks.length!==1) throw Error('Use a single phase/clock observation window.');
}
if(before.RequestedOpening!==after.RequestedOpening || before.RequestedDuration!==after.RequestedDuration || before.FrameSeconds!==after.FrameSeconds) throw Error('Different benchmark conditions.');
function csvRow(line) {
  const fields=[]; let text='',quoted=false;
  for(let i=0;i<line.length;i++) {const c=line[i];if(c==='"'){if(quoted&&line[i+1]==='"'){text+='"';i++;}else quoted=!quoted;}else if(c===','&&!quoted){fields.push(text);text='';}else text+=c;}
  fields.push(text);return fields;
}
const lines=fs.readFileSync(csvPath,'utf8').split(/\r?\n/), header=csvRow(lines.shift());
const col=n=>header.indexOf(n);const actions=new Map();
for(const line of lines){if(!line)continue;const f=csvRow(line);actions.set(+f[0],{name:f[col('Name')],gcd:f[col('CooldownGroup')]==='58'||f[col('AdditionalCooldownGroup')]==='58',category:+f[col('ActionCategory')]});}
const jobs={WAR:'Warrior',PLD:'Paladin',WHM:'WhiteMage',SCH:'Scholar',DRG:'Dragoon',BRD:'Bard',BLM:'BlackMage'};
const phaseIds={P2:2,P3:3,P4:4,'P4.5':5,P5:6,P6:7,P7:8};
const clock=after.PhaseClocks[0], from=clock.Log-clock.World, to=from+after.RequestedDuration;
if(Math.abs((before.PhaseClocks[0].Log-before.PhaseClocks[0].World)-from)>.05) throw Error('Different phase clocks.');
function measure(rows, ref=false){
 const byAction={};let gcd=0,abilities=0,unknown=[];
 for(const r of rows){const id=ref?r.abilityGameID:r.ActionId;if(id===7||id===8)continue;const a=actions.get(id);if(!a){unknown.push(id);continue;}if(ref?a.gcd:r.Gcd)gcd++;else if(ref?a.category===4:r.Kind==='ability')abilities++;byAction[id]=(byAction[id]||0)+1;}
 return {gcd,abilities,byAction,unknown:[...new Set(unknown)]};
}
const rows=after.Actors.filter(a=>a.Control==='source-model').map(actor=>{
 const prior=before.Actors.find(a=>a.Role===actor.Role&&a.Job===actor.Job&&a.Control==='source-model');if(!prior)throw Error('Different actor composition.');
 const i=refs.picks.findIndex(p=>p.job===jobs[actor.Job]);let reference=null;
 if(i>=0){const pick=refs.picks[i],data=refs.body.data.reportData['r'+i],fight=data.fights[0];const phase=fight.phaseTransitions.find(p=>p.id===phaseIds[after.RequestedOpening]);const rank=Object.values(data.rankings.data[0].roles).flatMap(r=>r.characters).find(c=>c.name===pick.name&&c.class===pick.job&&!c.id_2);
 const eventPage=casts.body.data.reportData['r'+i].events;if(eventPage.nextPageTimestamp!==null)throw Error('Incomplete FFLogs event page.');
 if(phase){const seen=new Set();const events=eventPage.data.filter(e=>{const key=JSON.stringify(e);if(seen.has(key))return false;seen.add(key);return e.type==='cast'&&e.timestamp>=phase.startTime+from*1000&&e.timestamp<phase.startTime+to*1000;});reference={report:pick.report,actor:pick.name,job:pick.job,rankPercent:rank?.rankPercent,metric:'rdps',partition:data.rankings.data[0].partition,bracket:data.rankings.data[0].bracketData,killSeconds:(fight.endTime-fight.startTime)/1000,...measure(events,true)};}}
 const b=measure(before.ModelActions.filter(a=>a.Actor===prior.EntityId&&a.Phase===after.RequestedOpening));const a=measure(after.ModelActions.filter(a=>a.Actor===actor.EntityId&&a.Phase===after.RequestedOpening));
 const cadenceBefore=before.Cadence.find(c=>c.EntityId===prior.EntityId),cadenceAfter=after.Cadence.find(c=>c.EntityId===actor.EntityId);
 const measured=cadenceBefore?.OutputSeconds>0&&cadenceAfter?.OutputSeconds>0;
 const coverage=(trace,id)=>{const groups={};for(const r of trace.ObservedBuffCoverage||[]){if(r.Actor!==parseInt(id,16)||r.Healing)continue;const g=groups[r.Key]??={total:0,underObservedRaidBuff:0};g.total++;if(r.RaidBuffStatusIds.length)g.underObservedRaidBuff++;}return groups;};
 return {role:actor.Role,job:actor.Job,status:measured?'observed-output-window':'no-legal-output-window-unmeasured',before:b,after:a,reference,gcdDelta:measured?a.gcd-b.gcd:null,abilityDelta:measured?a.abilities-b.abilities:null,referenceGcdGap:measured&&reference?a.gcd-reference.gcd:null,cadenceBefore,cadenceAfter,buffCoverageBefore:coverage(before,prior.EntityId),buffCoverageAfter:coverage(after,actor.EntityId)};
});
const settled=(trace,id)=>trace.SettledNpcDamage?.find(r=>r.Actor===id)?.Amount??0;
for(const row of rows){const b=before.Actors.find(a=>a.Role===row.role&&a.Control==='source-model'),a=after.Actors.find(a=>a.Role===row.role&&a.Control==='source-model');row.settledDamageBefore=settled(before,b.EntityId);row.settledDamageAfter=settled(after,a.EntityId);}
const settledTotals={before:(before.SettledNpcDamage||[]).reduce((s,r)=>s+r.Amount,0),after:(after.SettledNpcDamage||[]).reduce((s,r)=>s+r.Amount,0)};
const output={settledNpcDamage:settledTotals,schema:'moniqi-window-rotation-audit-v2',phase:after.RequestedOpening,phaseLogWindow:[from,to],frameSeconds:after.FrameSeconds,simulationSeconds:after.RequestedDuration,sourceIdentity:{before:before.Candidate,after:after.Candidate},observedEnemyHpLoss:{before:before.ObservedEnemyHpLoss,after:after.ObservedEnemyHpLoss},rows,boundary:'Seven NPC seats with fresh phase-entry resources/cooldowns, protected mechanics, installed CN metadata. Counts include support actions. GCD-ready seconds include locks and movement, and are not all avoidable idle. HP loss includes autos/scenario effects and no settlement tail. Individual FFLogs examples are verified high-percentile reports, not percentile thresholds or a shared party plan; different kill times/patch brackets/compositions must not be treated as identical DPS conditions.'};
fs.mkdirSync(path.dirname(outPath),{recursive:true});fs.writeFileSync(outPath,JSON.stringify(output,null,2));
console.log(JSON.stringify({phase:output.phase,hp:output.observedEnemyHpLoss,rows:rows.map(r=>({job:r.job,gcd:[r.before.gcd,r.after.gcd,r.reference?.gcd],abilities:[r.before.abilities,r.after.abilities,r.reference?.abilities]}))},null,2));
