'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');
const read = name => fs.readFileSync(path.join(__dirname,'../PracticeConsole',name),'utf8');
function page(file,query='',Options) {
  const calls = [], listeners = {}, timers = new Map(), nodes = {}, sent = [], messages = [];
  let serial = 0;
  function element(tag) {
    const node = {tag,style:{},children:[],classList:{add(){},remove(){}},
      append(...items){for(const item of items){item.parentNode=this;this.children.push(item);}},
      prepend(item){this.children.unshift(item);},replaceChildren(...items){this.children=items;},
      remove(){this.parentNode.children=this.parentNode.children.filter(n=>n!==this);},
      addEventListener(type,fn){this[type]=fn;},contentWindow:{postMessage:(...args)=>messages.push(args)}};
    return node;
  }
  const document = {head:element('head'),body:element('body'),createElement:element,
    querySelector:key=>nodes[key]??=element(key), getElementById:key=>nodes[key]??=element(key)};
  const window = {OverlayPluginApi:{ready:true,callHandler(raw){calls.push(JSON.parse(raw));}},
    addOverlayListener(type,fn){(listeners[type]??=[]).push(fn);},
    dispatchOverlayEvent(e){sent.push(e);for(const fn of listeners[e.type]||[])fn(e);},callOverlayHandler(req){calls.push(JSON.parse(JSON.stringify(req)));}};
  const source = read(file);
  vm.runInNewContext(file.endsWith('html') ? source.match(/<script>([\s\S]*?)<\/script>/)[1] : source,
    {document,window,Options,URL,location:{href:'file:///overlay.html'+query},setTimeout(fn,ms){timers.set(++serial,{fn,ms});return serial;},clearTimeout:id=>timers.delete(id)});
  const emit = window.__OverlayCallback || window.dispatchOverlayEvent;
  return {window,document,nodes,sent,messages,emit,calls,expire(ms){for(const [id,t] of [...timers])if(!ms||ms===t.ms){timers.delete(id);t.fn();}},timers,
    send(msg){emit({type:'BroadcastMessage',source:'Moniqi.Practice.v1',msg});}};
}
test('raidboss handles serialized broadcasts and legacy event callbacks without double delivery',()=>{
  const p=page('MoniqiTimeline.js');
  p.window.__OverlayCallback=p.window.dispatchOverlayEvent;
  delete p.window.dispatchOverlayEvent;
  const msg=JSON.stringify({active:true,voice:true,raidboss:pull(),probe:'legacy'});
  p.send(msg);p.send(msg);
  assert.equal(p.sent.filter(e=>e.type==='LogLine').length,1);
  assert.equal(receipt(p).lines,1);
});
test('raidboss reports actual audio and alert configuration including query overrides',()=>{
  for(const [query,options,alerts,muted] of [
    ['', {SpokenAlertsEnabled:false},true,true],
    ['?audio=0',{},true,true],
    ['?forceTTS=1&alerts=1',{AlertsEnabled:false,SpokenAlertsEnabled:false},true,false],
    ['', {AlertsEnabled:false},false,false],
  ]) {
    const p=page('MoniqiTimeline.js',query,options);
    p.send({active:true,voice:true,raidboss:pull(),probe:'settings'});
    assert.equal(receipt(p).alerts,alerts);
    assert.equal(!!receipt(p).muted,muted);
  }
});
function pull(session='A') {
  return {session,zone:968,zoneName:"Dragonsong's Reprise (Ultimate)",last:1,paused:false,
    party:[{id:'10000001',player:true,name:'Practice',job:19,hp:123,maxHp:456}],
    lines:[`20|${new Date().toISOString()}|40000001|Ser Adelphel|62D4|Holiest of Holy|10000001|Practice|5.00|100|100|0|0|`]};
}
test('raidboss counts matching practice casts only and a connection check preserves the active pull',()=>{
  const opt={Triggers:[]}, p=page('MoniqiTimeline.js','',opt);
  assert.deepEqual(opt.Triggers.map(s=>s.zoneId),[968,1238]);
  const feed=pull();
  p.send({active:true,voice:true,raidboss:feed,probe:'before'});
  assert.equal(receipt(p).casts,1);
  assert.equal(receipt(p).parsed,0);
  p.window.addOverlayListener('LogLine',e=>{
    if(e.line[0]!=='20')return;
    for(const set of opt.Triggers) {
      const t=set.triggers[0];
      if(t.condition())t.preRun();
    }
  });
  p.emit({type:'LogLine',line:feed.lines[0].split('|')});
  p.send({probe:'check'});
  assert.equal(receipt(p).parsed,0);
  for(let i=0;i<2;++i) p.send({active:true,voice:true,raidboss:{...feed,last:2},probe:'again'});
  assert.equal(receipt(p).casts,2);
  assert.equal(receipt(p).parsed,1);
  p.send({active:true,voice:true,raidboss:{...pull('B'),zone:1238},probe:'eden'});
  assert.equal(receipt(p).casts,1);
  assert.equal(receipt(p).parsed,1);
  p.send({active:false,probe:'stop'});
  assert.equal(receipt(p).parsed,undefined);
});
test('raidboss waits for player context and works without a writable trigger list',()=>{
  for(const opt of [{},{Triggers:Object.freeze([])},{Triggers:[]}]) {
    const p=page('MoniqiTimeline.js','',opt), feed=pull();
    p.send({active:true,voice:true,raidboss:{...feed,party:[]},probe:'wait'});
    assert.equal(receipt(p).waitingParty,true);
    assert.equal(receipt(p).lines,0);
    p.send({active:true,voice:true,raidboss:feed,probe:'ready'});
    assert.equal(receipt(p).waitingParty,undefined);
    assert.equal(receipt(p).lines,1);
    assert.equal(receipt(p).casts,opt.Triggers?.length?1:undefined);
  }
});
test('single and multi-target abilities match full capture through field 53 with a trailing delimiter',()=>{
  const p=page('MoniqiTimeline.js');
  const feed=pull();
  feed.lines=['21','22'].map(type=>{
    const line=Array(48).fill('');
    line.splice(0,8,type,new Date().toISOString(),'40000001','Ser Adelphel','6667','Attack','10000001','Practice');
    line[44]='00001002';line[45]='0';line[46]=type==='21'?'1':'8';
    return line.join('|');
  });
  feed.last=2;
  p.send({active:true,voice:true,raidboss:feed});
  const logs=p.sent.filter(e=>e.type==='LogLine');
  assert.equal(logs.length,2);
  for (const {line,rawLine} of logs) {
    assert.match(rawLine,/^2[12]\|(?:[^|]*\|){3}6667\|(?:[^|]*\|){49}$/);
    assert.equal(line[50],'6667');
    assert.equal(line[47],'');
    assert.equal(line[48],'');
    assert.equal(line[46],line[0]==='21'?'1':'8');
    assert.equal(rawLine,line.join('|'));
  }
});
test('same-zone reload, player/job before DSR StartsUsing, cursor, pause, restart and restore',async()=>{
  const p=page('MoniqiTimeline.js');
  let zone, name, job, zoneName, combat, calls=0;
  // Model the upstream ReloadTimelines prerequisites and the DSR Holiest of Holy source/id filter.
  p.window.addOverlayListener('ChangeZone',e=>{if(zone!==e.zoneID){zone=e.zoneID;zoneName=e.zoneName;}});
  p.window.addOverlayListener('onPlayerChangedEvent',e=>{name=e.detail.name;job=e.detail.job;});
  p.window.addOverlayListener('onInCombatChangedEvent',e=>combat=e.detail.inGameCombat);
  p.window.addOverlayListener('LogLine',e=>{
    assert.equal(zone,968);assert.ok(zoneName);assert.equal(name,'Real');assert.equal(job,'PLD');assert.equal(combat,true);
    assert.equal(e.line[7],name);assert.match(e.rawLine,/^20\|[^|]+\|40000001\|Ser Adelphel\|62D4\|/);calls++;
  });
  p.emit({type:'ChangeZone',zoneID:968,zoneName:''});
  p.emit({type:'onPlayerChangedEvent',detail:{name:'Real',job:'BLM'}});
  p.emit({type:'PartyChanged',party:[{name:'Original'}]});
  p.emit({type:'onInCombatChangedEvent',detail:{inGameCombat:true}});
  const feed=pull(); const send=()=>p.send({active:true,raidboss:feed});
  send();send();assert.equal(calls,1);
  feed.paused=true;feed.last=2;send();assert.equal(combat,false);
  feed.paused=false;send();assert.equal(calls,1);
  p.emit({type:'ChangeZone',zoneID:777,zoneName:'Actual'});await Promise.resolve();assert.equal(zone,968);
  feed.last=3;send();assert.equal(calls,2);
  p.expire();assert.equal(zone,777);assert.equal(zoneName,'Actual');assert.equal(job,'BLM');assert.equal(combat,true);
  assert.equal(p.sent.filter(e=>e.type==='PartyChanged').at(-1).party[0].name,'Original');
  send();assert.equal(calls,2);p.send({active:true,raidboss:pull('B')});assert.equal(calls,3);
  p.send({active:false});assert.equal(zone,777);
});
test('cold start, missing actor retry, stale line, timeline pause and cleanup',()=>{
  const p=page('MoniqiTimeline.js'), feed=pull();
  p.send({active:true,raidboss:{...feed,party:[]}});
  p.send({active:true,raidboss:feed,timeline:{seconds:12,phase:'P1',paused:true,items:[]}});
  assert.equal(p.sent.filter(e=>e.type==='LogLine').length,1);
  assert.match(p.nodes['timeline-container'].children[0].children[0].textContent,/暂停/);
  p.send({active:true,raidboss:{...feed,last:2,lines:['20|2000-01-01T00:00:00Z|old|']}});
  assert.equal(p.sent.filter(e=>e.type==='LogLine').length,1);p.expire();assert.equal(p.nodes['timeline-container'].children.length,0);
});
const meter = title=>({type:'CombatData',Encounter:{title,duration:'00:10',encdps:'50'},Combatant:{YOU:{Job:'PLD',name:'YOU',encdps:'50'}}});
test('raidboss ignores even legacy inline DPS requests and never replaces the selected meter',()=>{
  const p=page('MoniqiTimeline.js');
  Object.assign(p.window,{innerWidth:571,innerHeight:210});
  const msg={active:true,inlineMeter:true,preview:true,probe:'ready',meter:meter('sample'),timeline:{seconds:10,items:[]}};
  p.send(msg);
  const clock=p.nodes['timeline-container'].children[0];
  assert.equal(p.document.body.children.length,0);
  assert.equal(receipt(p).inlineRows,undefined);
  Object.assign(clock,{offsetWidth:210,offsetHeight:55});
  p.send(JSON.stringify(msg));
  assert.equal(receipt(p).timelineDrawn,true);
  assert.equal(p.document.body.children.length,0);
  clock.getBoundingClientRect=()=>({left:600,right:810,top:0,bottom:55,width:210,height:55});
  p.send(msg);
  assert.equal(receipt(p).timelineDrawn,undefined);
  assert.equal(receipt(p).inlineRows,undefined);
  delete clock.getBoundingClientRect;
  p.window.innerWidth=310;p.send(msg);assert.equal(p.document.body.children.length,0);
  p.window.innerWidth=600;p.document.hidden=true;p.send(msg);
  assert.equal(receipt(p).timelineDrawn,undefined);assert.equal(p.document.body.children.length,0);
  p.document.hidden=false;p.send(msg);p.expire(4000);
  assert.equal(p.document.body.children.length,0);assert.equal(p.nodes['timeline-container'].children.length,0);
  const alerts=page('MoniqiTimeline.js','?timeline=0');
  Object.assign(alerts.window,{innerWidth:640,innerHeight:480});
  alerts.send(msg);assert.equal(alerts.document.body.children.length,0);
});
test('standalone ACT meter accepts serialized broadcasts and reports a hidden page',()=>{
  const p=page('ActMeter.html');
  p.document.hidden=true;
  p.send(JSON.stringify({active:true,meter:meter('sample'),probe:'check'}));
  assert.equal(receipt(p).visible,false);assert.equal(receipt(p).rows,1);
  p.send('invalid');p.send('null');p.send('20');
  p.document.hidden=false;
  p.send({probe:'next'});assert.equal(receipt(p).visible,undefined);
});
for(const style of ['moniqi-compact-v1','moniqi-bars-v1']) test(style+' local display and real data restoration',()=>{
  const p=page('ActMeter.html','?style='+style);
  p.emit(meter('real'));p.send({active:true,meter:meter('practice'),miniPort:0});
  assert.equal(p.document.body.children.length,0);assert.match(p.nodes.article.children[0].textContent,/practice/);
  if(style.includes('bars'))assert.match(p.nodes.article.children[1].style.background,/gradient/);
  p.expire();assert.match(p.nodes.article.children[0].textContent,/real/);
});
test('a bridge never guesses the other ACT socket or paints a waiting table',()=>{
  assert.doesNotMatch(read('ActMeter.html'),/10501/);
  const p=page('ActMeter.html','?style=MopiMopi2');
  p.emit(meter('real'));p.send({active:true,meter:meter('practice'),miniPort:0,probe:'none'});
  assert.equal(p.nodes.article.children.length,0);assert.equal(receipt(p).rendered,false);
  p.expire();assert.equal(p.nodes.article.children.length,0);assert.equal(p.nodes.main.hidden,true);
});
test('HTTPS only, one frame, precise target origin and both data envelopes',()=>{
  for(const url of ['http://example.org','javascript:alert(1)','https://name@example.org','https://127.0.0.1','https://[::1]','https://localhost','https://a.localhost'])
    assert.equal(page('ActMeter.html','?style='+encodeURIComponent(url)).document.body.children.length,0);
  const p=page('ActMeter.html','?style='+encodeURIComponent('https://example.org:9443/dps?a=b'));
  assert.equal(p.document.body.children.length,1);p.document.body.children[0].load();p.emit(meter('live'));
  assert.equal(p.messages.length,0);
  p.send({active:true,meter:meter('practice')});
  assert.deepEqual(p.messages.slice(-2).map(([e,o])=>[e.type,o]),[['onOverlayDataUpdate','https://example.org:9443'],['CombatData','https://example.org:9443']]);
});
test('Kagerou MiniParse URI, no reload per tick, no replacement table on disconnect',()=>{
  const p=page('ActMeter.html','?style=kagerou');const msg={active:true,meter:meter('practice'),miniPort:15001,miniReady:false};
  p.send(msg);const frame=p.document.body.children[0];assert.match(frame.src,/HOST_PORT=ws:\/\/127.0.0.1:15001$/);frame.load();assert.ok(frame.hidden);
  p.send({...msg,miniReady:true});assert.equal(p.document.body.children[0],frame);assert.equal(frame.hidden,false);
  p.send(msg);assert.ok(frame.hidden);assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);
});
test('host peer collision after real name substitution and bounded feed loss',()=>{
  const p=page('MoniqiTimeline.js'), feed=pull();
  p.emit({type:'onPlayerChangedEvent',detail:{name:'Real',job:'BLM'}});
  feed.party.push({id:'10000002',player:false,seat:'ST',name:'real',job:21});
  feed.lines[0]=feed.lines[0].replace('|10000001|Practice|','|10000002|real|');
  p.send({active:true,voice:true,raidboss:feed});
  const party=p.sent.find(e=>e.type==='PartyChanged').party;
  assert.equal(party[0].name,'Real');assert.equal(party[1].name,'real · ST');
  assert.equal(p.sent.find(e=>e.type==='LogLine').line[7],party[1].name);
  const gap=()=>p.send({active:true,voice:true,paused:true});gap();
  const timer=[...p.timers].find(([,t])=>t.ms===1200)[0];gap();assert.ok(p.timers.has(timer));
  p.expire(1200);assert.equal(p.sent.filter(e=>e.type==='onPlayerChangedEvent').at(-1).detail.job,'BLM');
});
function receipt(p) {
  const packet=p.calls.at(-1);
  assert.equal(packet.call,'broadcast');assert.equal(packet.source,'Moniqi.Practice.Receipt.v1');
  return packet.msg;
}
test('default bars, hot presets, no remote URL from broadcast, stale load and expiry isolation',()=>{
  const p=page('ActMeter.html'), msg={active:true,meter:meter('practice')};
  assert.deepEqual(p.calls[0],{call:'subscribe',events:['CombatData','BroadcastMessage']});
  p.emit(meter('real'));p.send({...msg,probe:'first-1'});
  assert.deepEqual(receipt(p),{id:'first-1',kind:'meter',version:2,style:'bars',rows:1,rendered:true});
  assert.match(p.nodes.article.children[1].style.background,/gradient/);
  const oldExpiry=[...p.timers.values()][0].fn;
  p.send({...msg,style:'horizoverlay'});const old=p.document.body.children[0];old.load();
  assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);
  p.send({...msg,style:'compact'});old.load();oldExpiry();
  assert.equal(p.nodes.article.children[1].style.background,undefined);
  assert.match(p.nodes.article.children[0].textContent,/practice/);
  p.send({...msg,style:'https://example.org/attack',probe:'safe_2'});
  assert.equal(receipt(p).style,'compact');assert.equal(p.document.body.children.length,0);
  p.send({...msg,style:'kagerou',miniPort:15001});const mini=p.document.body.children[0];
  p.send({...msg,style:'bars'});mini.load();assert.equal(p.document.body.children.length,0);
  p.emit(meter('latest'));p.send({active:false});assert.match(p.nodes.article.children[0].textContent,/latest/);
});
test('targeted broadcasts leave other presets and custom pages intact',()=>{
  const mopi=page('ActMeter.html','?style=MopiMopi2');
  const other=page('ActMeter.html','?style=Ember');
  const custom=page('ActMeter.html','?style='+encodeURIComponent('https://example.org/private')+'&page=mine');
  const original=custom.document.body.children[0];
  const msg={matchStyle:true,active:true,style:'MopiMopi2',meter:meter('practice'),miniPort:15001,miniReady:true,probe:'targeted'};
  for(const p of [mopi,other,custom])p.send(msg);
  assert.equal(receipt(mopi).style,'MopiMopi2');
  assert.equal(other.document.body.children.length,0);
  assert.equal(custom.document.body.children[0],original);
  assert.equal(custom.calls.length,1);
  custom.send({...msg,style:'custom',page:'other'});
  assert.equal(custom.document.body.children[0],original);
  assert.equal(custom.calls.length,1);
  custom.send({...msg,style:'custom',page:'mine'});
  assert.equal(receipt(custom).style,'custom');
  assert.equal(custom.document.body.children[0],original);
});
test('probe alone preserves custom URL, data and expiry without exposing the URL or names',()=>{
  const p=page('ActMeter.html','?style='+encodeURIComponent('https://example.org/private'));
  p.send({probe:'idle'});assert.deepEqual(receipt(p),{id:'idle',kind:'meter',version:2,style:'custom',rows:0,rendered:false});
  p.send({active:true,meter:meter('secret')});const frame=p.document.body.children[0];frame.load();
  const timers=[...p.timers.keys()], n=p.messages.length;
  p.send({probe:'abc-123'});assert.deepEqual(receipt(p),{id:'abc-123',kind:'meter',version:2,style:'custom',rows:0,rendered:false});
  assert.deepEqual([...p.timers.keys()],timers);assert.equal(p.messages.length,n);assert.equal(p.nodes.main.hidden,true);
  const before=p.calls.length;for(const probe of ['',{},'a'.repeat(129),'bad\nvalue'])p.send({probe});
  assert.equal(p.calls.length,before);
});
test('raidboss counts only actual dispatches, rejects retired runs, preserves verify and probe isolation',()=>{
  const p=page('MoniqiTimeline.js'),feed=pull(),timeline={seconds:5,items:[]};
  const send=(raidboss,extra={})=>p.send({active:true,voice:true,raidboss,timeline,...extra});
  send(feed,{verify:'old'});assert.equal(receipt(p).kind,'timeline');
  const timers=[...p.timers.keys()],events=p.sent.length;
  p.send({probe:'a'});assert.deepEqual(receipt(p),{id:'a',kind:'raidboss',version:2,timeline:true,alerts:true,lines:1});
  assert.deepEqual([...p.timers.keys()],timers);assert.equal(p.sent.length,events+1);
  send(feed);send({...feed,last:2,paused:true});send({...feed,last:3,lines:['20|2000-01-01T00:00:00Z|old']});
  send({...feed,last:4},{probe:'b'});assert.equal(receipt(p).lines,2);
  send(pull('B'),{probe:'c'});assert.equal(receipt(p).lines,1);
  send({...feed,last:5},{probe:'late'});assert.equal(receipt(p).lines,1);
  assert.equal(p.sent.filter(e=>e.type==='LogLine').length,3);
  p.send({active:false,probe:'end'});assert.equal(receipt(p).lines,0);
});
test('probe works in both single-purpose raidboss modes without a timeline panel',()=>{
  for(const [query,timeline,alerts] of [['?timeline=0',false,true],['?alerts=0',true,false]]){
    const p=page('MoniqiTimeline.js',query);p.send({probe:'cold'});
    assert.deepEqual(receipt(p),{id:'cold',kind:'raidboss',version:2,timeline,alerts,lines:0});
    assert.equal(p.timers.size,0);p.send({active:true,raidboss:pull(),probe:'live'});
    assert.equal(receipt(p).lines,alerts?1:0);
  }
});
test('out-of-order feed does not overwrite a newer meter or its style',()=>{
  const p=page('ActMeter.html','?style=moniqi-compact-v1');
  p.send({active:true,meter:meter('new'),raidboss:{...pull(),last:8}});
  p.send({active:true,meter:meter('old'),raidboss:pull(),style:'bars',probe:'late'});
  assert.equal(receipt(p).style,'compact');assert.match(p.nodes.article.children[0].textContent,/new/);
});

// Paths from ACTCAFE's OverlayPlugin presets, installed Cactbot pages and legacy parser.
const cafe = 'https://overlays.ffcafe.cn/', local = 'http://127.0.0.1:15123/';
const ws = 'ws://127.0.0.1:15123', modern = '?OVERLAY_WS='+ws+'/ws', legacy = '?HOST_PORT='+ws;
const destinations = [
  ['kagerou','https://hibiyasleep.github.io/kagerou/overlay/'+legacy],
  ['horizoverlay',cafe+'horizoverlay/'+legacy+'/'],
  ['CMSkin',cafe+'canisminor/'+legacy],
  ['MopiMopi2',cafe+'mopimopi2/'+legacy],
  ['MopiMopi',cafe+'mopimopi/'+legacy],
  ['Ikegami',cafe+'ikegami/'+legacy],
  ['Amethyst',cafe+'amethyst/'+legacy+'/'],
  ['Ember',cafe+'ember/'+modern+'?fake'],
  ['Skyline',cafe+'skyline/'+modern],
  ['ZeffUI',cafe+'zeffui/'+modern],
  ['本地精简悬浮窗',local+'miniparse.html'+modern],
  ['faceroll',local+'faceroll.html'+modern],
  ['Cactbot Xephero DPS',local+'ui/dps/xephero/xephero-cactbot.html'+modern],
  ['Cactbot Rdmty DPS',local+'ui/dps/rdmty/dps.html'+modern],
];
for (const [style,url] of destinations) test(style+' restores exact destination, waits for delivery without a replacement table',()=>{
  const p=page('ActMeter.html','?style='+encodeURIComponent(style));
  const msg={active:true,meter:meter('practice'),miniPort:15123,miniReady:false,probe:'sample'};
  p.send({...msg,miniPort:0});assert.equal(p.document.body.children.length,0);
  assert.equal(receipt(p).style,style);assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);
  p.send(msg);const child=p.document.body.children[0];assert.equal(child.src,url);
  child.load();p.send(msg);assert.equal(p.nodes.main.hidden,true);assert.equal(receipt(p).streaming,undefined);
  assert.equal(p.document.body.children[0],child);assert.equal(p.messages.length,0);
  // A synthetic transport acknowledgement exercises the wrapper, not the external site's capabilities.
  p.send({...msg,miniReady:true});assert.equal(p.nodes.main.hidden,true);assert.equal(child.hidden,false);
  assert.equal(p.nodes.article.children.length,0);assert.equal(receipt(p).rendered,false);assert.equal(receipt(p).streaming,true);
  p.send(msg);assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);assert.equal(receipt(p).streaming,undefined);
  p.expire(4000);assert.equal(p.document.body.children.length,0);
});
test('live selection replaces frames even when the port is reused and ignores late loads',()=>{
  const p=page('ActMeter.html');let previous;
  for(const [style,url] of destinations){
    p.send({style,active:true,meter:meter('practice'),miniPort:15123,miniReady:true});
    previous?.load();assert.equal(p.nodes.main.hidden,true);assert.equal(p.document.body.children.length,1);
    previous=p.document.body.children[0];assert.equal(previous.src,url);previous.load();assert.equal(p.nodes.main.hidden,true);
  }
  p.send({active:true,style:'compact',meter:meter('practice')});previous.load();assert.equal(p.document.body.children.length,0);
  assert.equal(p.nodes.main.hidden,false);
});
test('custom address stays page-local and stale pages cannot receive newly selected practice data',()=>{
  const p=page('ActMeter.html','?style='+encodeURIComponent('https://example.org/dps')+'&page=first');
  const msg={style:'custom',active:true,meter:meter('practice'),probe:'custom_probe'};
  p.document.body.children[0].load();p.send({...msg,page:'first'});assert.equal(p.messages.length,2);
  p.send({...msg,page:'other'});assert.equal(p.messages.length,2);assert.equal(p.document.body.children.length,0);
  assert.equal(receipt(p).style,'inactive');assert.equal(p.nodes.article.children.length,0);assert.equal(JSON.stringify(p.calls).includes('example.org'),false);
});
for (const style of ['Cactbot Xephero DPS','Cactbot Rdmty DPS']) test(style+' does not substitute local rows before damage or while paused',()=>{
  const p=page('ActMeter.html'), data=meter('practice');
  const send=()=>p.send({style,active:true,meter:data,miniPort:15123,miniReady:true});
  data.Encounter.encdps='0';send();const frame=p.document.body.children[0];frame.load();
  assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);assert.equal(frame.hidden,true);
  data.Encounter.encdps='50';data.isActive=true;send();assert.equal(p.nodes.main.hidden,true);
  data.isActive=false;send();assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);assert.equal(frame.hidden,true);
  data.isActive='true';send();assert.equal(p.nodes.main.hidden,true);
  data.isActive='false';send();assert.equal(p.nodes.main.hidden,true);assert.equal(p.nodes.article.children.length,0);assert.equal(frame.hidden,true);
});
test('idle style preview mounts MopiMopi2 and Ikegami immediately and retains preset after preview ends',()=>{
  const p=page('ActMeter.html');
  p.send({style:'MopiMopi2',active:true,meter:meter('练习预览 · 样式测试'),miniPort:15900,miniReady:true,probe:'prev-1'});
  const mopi=p.document.body.children[0];assert.equal(mopi.src,'https://overlays.ffcafe.cn/mopimopi2/?HOST_PORT=ws://127.0.0.1:15900');
  mopi.load();p.send({style:'MopiMopi2',active:true,meter:meter('练习预览 · 样式测试'),miniPort:15900,miniReady:true,probe:'prev-2'});
  assert.equal(p.nodes.main.hidden,true);assert.equal(receipt(p).style,'MopiMopi2');assert.equal(receipt(p).streaming,true);
  p.send({style:'Ikegami',active:true,meter:meter('练习预览 · 样式测试'),miniPort:15901,miniReady:true,probe:'prev-3'});
  const ikegami=p.document.body.children[0];assert.equal(ikegami.src,'https://overlays.ffcafe.cn/ikegami/?HOST_PORT=ws://127.0.0.1:15901');
  ikegami.load();p.send({style:'Ikegami',active:true,meter:meter('练习预览 · 样式测试'),miniPort:15901,miniReady:true,probe:'prev-4'});
  assert.equal(p.nodes.main.hidden,true);assert.equal(receipt(p).style,'Ikegami');
  p.send({style:'compact',active:false,probe:'prev-end'});
  assert.equal(p.document.body.children.length,0);assert.equal(receipt(p).style,'compact');
});
