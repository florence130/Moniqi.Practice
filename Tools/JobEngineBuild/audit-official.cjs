const fs=require('fs'),path=require('path'),crypto=require('crypto');
const root=path.resolve(__dirname,'../..');
const directory=path.join(root,'Sources/Combat/OfficialJobGuides');
const slugs={PLD:'paladin',WAR:'warrior',DRK:'darkknight',GNB:'gunbreaker',WHM:'whitemage',SCH:'scholar',AST:'astrologian',SGE:'sage',MNK:'monk',DRG:'dragoon',NIN:'ninja',SAM:'samurai',RPR:'reaper',VPR:'viper',BRD:'bard',MCH:'machinist',DNC:'dancer',BLM:'blackmage',SMN:'summoner',RDM:'redmage',PCT:'pictomancer',BLU:'bluemage'};
const plain=s=>s.replace(/<br\s*\/?\s*>/gi,' ').replace(/<[^>]*>/g,' ').replace(/&nbsp;/g,' ').replace(/&amp;/g,'&').replace(/&#39;|&apos;/g,"'").replace(/&quot;/g,'"').replace(/\s+/g,' ').trim();
const normalize=s=>s.toUpperCase().replace(/[^A-Z0-9]/g,'');
async function main(){
 fs.mkdirSync(directory,{recursive:true});
 const index=JSON.parse(fs.readFileSync(path.join(root,'Sources/Combat/all-jobs-source-index.json'),'utf8'));
 const jobs=[];
 // Keep downloaded pages out of the product and do not silently refresh a historical audit.
 for(const [job,slug] of Object.entries(slugs)){
  const source=index.jobs.find(j=>j.job===job);
  if(!source)continue;
  const url=`https://na.finalfantasyxiv.com/jobguide/${slug}/`,file=path.join(directory,`${job}.html`);
  if(!fs.existsSync(file)){const response=await fetch(url);if(!response.ok)throw Error(`${response.status} ${url}`);fs.writeFileSync(file,await response.text());}
  const html=fs.readFileSync(file,'utf8');
  const rows=[...html.matchAll(/<tr\b[^>]*>[\s\S]*?<\/tr>/gi)].filter(m=>/id="pve_(?:action|pet_action|role_action)[^"]*"/.test(m[0]));
  const actions=rows.map(m=>{
   const cells=[...m[0].matchAll(/<t[dh]\b[^>]*>([\s\S]*?)<\/t[dh]>/gi)].map(x=>plain(x[1]));
   const name=plain(m[0].match(/<strong>([\s\S]*?)<\/strong>/)?.[1]??cells[0]??'');
   return {name,level:Number(cells[1]?.match(/Lv\.\s*(\d+)/)?.[1]??0),type:cells[2],mp:Number(cells[5]?.match(/^(\d+)\s*MP/)?.[1]??0),anchor:m[0].match(/id="([^"]+)"/)?.[1],description:cells.at(-1)};
  });
  if(actions.length<10 && job!=='BLU')throw Error(`${job}: could not parse PvE rows (${rows.length})`);
  const sourceKeys=new Set(source.actions.flatMap(a=>[normalize(a.key),normalize(a.name??a.key)]));
  const match=a=>source.actions.find(s=>normalize(s.key)===normalize(a.name)||normalize(s.name??s.key)===normalize(a.name));
  jobs.push({job,url,sha256:crypto.createHash('sha256').update(html).digest('hex'),downloadedUtc:fs.statSync(file).mtime.toISOString(),officialJobActions:actions.length,
    guideParsed:actions.length>=10,
    levelMismatches:actions.filter(a=>match(a)&&a.level&&match(a).sourceUnlockLevel!==a.level).map(a=>({name:a.name,official:a.level,source:match(a).sourceUnlockLevel})),
    existingActionEntries:source.actions.length,
    post90:actions.filter(a=>a.level>90).map(({name,level})=>({name,level,sourceKeyPresent:sourceKeys.has(normalize(name)),
      automaticPetPath:job==='SMN'&&name==='Luxwave'?'SMNState.startPetAutos / LUXWAVE':job==='SMN'&&name==='Exodus'?'SMNState.queueEnkindle / ENKINDLE_SOLAR_BAHAMUT':null})),
    unmatchedNames:actions.filter(a=>!sourceKeys.has(normalize(a.name))).map(({name,level,anchor})=>({name,level,anchor})),actions});
 }
 const result={auditedUtc:new Date().toISOString(),sourceCommit:index.sourceCommit,sourcePatch:'7.5',cnGameVersion:index.cnGameVersion,
  scope:'Official PvE action names and tooltips versus executable source keys. Name matches establish identity only, not effect fidelity. Current global guides and the installed CN build are separate references.',jobs};
 fs.writeFileSync(path.join(root,'Sources/Combat/official-job-guide-audit.json'),JSON.stringify(result,null,2)+'\n');
 console.log(JSON.stringify(jobs.map(({job,officialJobActions,post90,unmatchedNames})=>({job,officialJobActions,post90,unmatchedNames})),null,2));
}
main().catch(e=>{console.error(e);process.exitCode=1;});
