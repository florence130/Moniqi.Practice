// cactbot raidboss user extension. All times are simulation seconds.
(() => {
  if (window.__moniqiPracticeTimeline) return;
  const options = new URL(location.href).searchParams;
  const config = typeof Options === 'object' && Options || {};
  const enabled = (key, setting) => options.has(key) ? !!parseInt(options.get(key), 10) : setting !== false;
  const timelineEnabled = enabled('timeline', config.TimelineEnabled);
  const alertsEnabled = enabled('alerts', config.AlertsEnabled);
  const muted = !enabled('audio', config.AudioAllowed) ||
    (config.SpokenAlertsEnabled === false && !parseInt(options.get('forceTTS'), 10));
  window.__moniqiPracticeTimeline = true;
  let panel, missing, expiry, lastVerification;
  const style = document.createElement('style');
  style.textContent = `#timeline-container.moniqi-live #timeline {display:none!important}
    #moniqi-clock{font:600 15px "Microsoft YaHei",sans-serif;color:white;text-shadow:0 1px 2px #000}
    #moniqi-clock header,#moniqi-clock div{margin:2px 0;padding:3px 7px;background:#152b3dea;border-left:3px solid #53d4d0;
      line-height:19px;white-space:nowrap;text-overflow:ellipsis;overflow:hidden}
    #moniqi-clock .next{border-color:#8290ae}#moniqi-clock span{float:right;font-variant-numeric:tabular-nums}`;
  document.head.append(style);
  function close() {
    if (panel) { panel.parentNode.classList.remove('moniqi-live'); panel.remove(); panel = null; }
  }
  function render(clock) {
    const host = document.getElementById('timeline-container');
    if (!host) return;
    if (!panel) { panel = document.createElement('section'); panel.id = 'moniqi-clock'; host.append(panel); }
    host.classList.add('moniqi-live'); panel.replaceChildren();
    const header = document.createElement('header');
    const now = clock.seconds;
    header.textContent = `${clock.phase || '练习'}　${Math.floor(now/60)}:${String(Math.floor(now%60)).padStart(2,'0')}${clock.paused ? '　暂停' : ''}`;
    panel.append(header);
    const seen = new Set();
    for (const item of clock.items.filter(c => c && c.until >= now).sort((a,b) => a.from-b.from)) {
      const key = `${item.from}/${item.title}`; if (seen.has(key)) continue; seen.add(key);
      if (seen.size > 6) break;
      const row = document.createElement('div'), time = document.createElement('span');
      const next = item.from > now; row.className = next ? 'next' : '';
      row.textContent = item.title; row.title = next ? '' : item.instruction || '';
      time.textContent = next ? `+${(item.from-now).toFixed(1)}s` : `${(item.until-now).toFixed(1)}s`;
      row.prepend(time); panel.append(row);
    }
  }
  // raidboss handles trigger matching, language, suppression, sound and TTS.
  const jobs = 'PLD MNK WAR DRG BRD WHM BLM ACN SMN SCH ROG NIN MCH DRK AST SAM RDM BLU GNB DNC RPR SGE VPR PCT'.split(' ');
  const real = {}, cursors = new Map();
  let ownEvent = false, session, identity, partyKey, paused, latest, correcting = false;
  const dispatch = event => {
    ownEvent = true;
    try { (window.dispatchOverlayEvent || window.__OverlayCallback).call(window, event); } finally { ownEvent = false; }
  };
  const combat = value => dispatch({type:'onInCombatChangedEvent',detail:{inGameCombat:value,inACTCombat:value}});
  // OnChangeZone ignores the same ID even when the old name was missing.
  function zone(event) {
    dispatch({type:'ChangeZone',zoneID:0,zoneName:'Practice transition'});
    dispatch(event);
  }
  function endAlerts() {
    if (!session) return;
    session = identity = partyKey = paused = latest = undefined;
    combat(false);
    dispatch(real.PartyChanged || {type:'PartyChanged',party:[]});
    dispatch(real.onPlayerChangedEvent || {type:'onPlayerChangedEvent',detail:{name:'',job:'',currentHP:0}});
    zone(real.ChangeZone || {type:'ChangeZone',zoneID:0,zoneName:''});
    if (real.onInCombatChangedEvent) dispatch(real.onInCombatChangedEvent);
    if (window.callOverlayHandler) Promise.resolve(window.callOverlayHandler({call:'cactbotRequestState'})).catch(() => {});
  }
  for (const type of ['ChangeZone','onPlayerChangedEvent','PartyChanged','onInCombatChangedEvent']) {
    window.addOverlayListener(type, e => {
      if (ownEvent) return;
      real[type] = JSON.parse(JSON.stringify(e));
      if (!session) return;
      if (type === 'PartyChanged') partyKey = undefined;
      if (type === 'ChangeZone' && (e.zoneID !== latest.zone || !e.zoneName)) identity = undefined;
      if (type === 'onInCombatChangedEvent') paused = undefined;
      if (correcting) return;
      correcting = true;
      Promise.resolve().then(() => { correcting = false; if (latest) context(latest); });
    });
  }
  function context(feed) {
    const me = feed.party.find(m => m.player);
    const job = jobs[me?.job - 19] || real.onPlayerChangedEvent?.detail?.job;
    const name = feed.room ? me?.name : real.onPlayerChangedEvent?.detail?.name || me?.name;
    if (!me || !name || !job || !feed.zone) return;
    const used = new Set([name.toLowerCase()]);
    const party = feed.party.map(m => {
      let display = m.player ? name : m.name || m.seat || (feed.room ? '冒险者' : m.id);
      if (!m.player) {
        while (used.has(display.toLowerCase())) display += ` · ${m.seat || (feed.room ? '队员' : m.id)}`;
        used.add(display.toLowerCase());
      }
      return {id:m.id,name:display,job:m.job,inParty:true};
    });
    const key = JSON.stringify(party);
    if (key !== partyKey) { dispatch({type:'PartyChanged',party}); partyKey = key; }
    const detail = {...(feed.room ? {} : real.onPlayerChangedEvent?.detail),name,job,id:parseInt(me.id,16),currentHP:me.hp,maxHP:me.maxHp};
    dispatch({type:'onPlayerChangedEvent',detail});
    const zoneName = feed.zoneName || (real.ChangeZone?.zoneID === feed.zone && real.ChangeZone.zoneName) || `Practice ${feed.zone}`;
    const next = JSON.stringify([feed.zone,zoneName,name,job]);
    if (identity !== next) { zone({type:'ChangeZone',zoneID:feed.zone,zoneName}); identity = next; }
    if (paused !== feed.paused) { combat(!feed.paused); paused = feed.paused; }
    return new Map(party.map(m => [m.id,m.name]));
  }
  const nameFields = {20:[[2,3],[6,7]],21:[[2,3],[6,7]],22:[[2,3],[6,7]],25:[[2,3],[4,5]],
    26:[[5,6],[7,8]],27:[[2,3]],30:[[5,6],[7,8]],34:[[2,3],[4,5]],35:[[2,3],[4,5]]};
  let currentRun, stopped = false;
  // Confirm that raidboss itself matched a practice cast. Dispatch alone also
  // succeeds when the page has no triggers for this zone. Leave real logs alone.
  const observedZones = [968,1238];
  const canConfirm = alertsEnabled && Array.isArray(config.Triggers) && Object.isExtensible(config.Triggers);
  if (canConfirm) for (const zoneId of observedZones) {
    config.Triggers.push({
      id:`Moniqi Practice ${zoneId}`,zoneId,
      triggers:[{
        id:`Moniqi Practice Cast ${zoneId}`,type:'StartsUsing',netRegex:{capture:false},
        condition:() => ownEvent && !!session && latest?.zone === zoneId,
        preRun:() => { const state = cursors.get(session); if (state) ++state.parsed; },
      }],
    });
  }
  function drawn(node) {
    if (document.hidden || !(node?.offsetWidth > 0 && node.offsetHeight > 0)) return false;
    if (node.checkVisibility && !node.checkVisibility({checkOpacity:true,checkVisibilityCSS:true})) return false;
    if (!node.getBoundingClientRect) return true;
    const r = node.getBoundingClientRect();
    return Math.min(r.right,window.innerWidth)-Math.max(0,r.left) >= Math.min(140,r.width) &&
      Math.min(r.bottom,window.innerHeight)-Math.max(0,r.top) >= Math.min(24,r.height);
  }
  function receipt(id) {
    if (typeof id !== 'string' || !/^[A-Za-z0-9_-]{1,128}$/.test(id)) return;
    const msg = {id,kind:'raidboss',version:2,timeline:timelineEnabled,alerts:alertsEnabled,
      lines:stopped ? 0 : (cursors.get(currentRun)?.lines ?? 0)};
    if (drawn(panel)) msg.timelineDrawn = true;
    const state = cursors.get(session);
    if (state && canConfirm && observedZones.includes(latest?.zone)) {
      msg.casts = state.casts;
      msg.parsed = state.parsed;
    }
    if (state && latest && !state.ready) msg.waitingParty = true;
    if (alertsEnabled && muted) msg.muted = true;
    if (typeof (window.dispatchOverlayEvent || window.__OverlayCallback) !== 'function') msg.noDispatch = true;
    Promise.resolve(window.callOverlayHandler({call:'broadcast',source:'Moniqi.Practice.Receipt.v1',msg})).catch(() => {});
  }
  function processAlerts(feed) {
    if (!alertsEnabled || !feed?.session || !Array.isArray(feed.party) || !Array.isArray(feed.lines)) { endAlerts(); return; }
    if (currentRun !== feed.session) {
      currentRun = feed.session;
      cursors.set(currentRun,{last:0,lines:0,casts:0,parsed:0,ready:false});
      if (cursors.size > 16) cursors.delete(cursors.keys().next().value);
    }
    if (session !== feed.session) {
      if (session) combat(false);
      identity = partyKey = paused = undefined;
      session = feed.session;
    }
    stopped = false; latest = feed;
    const state = cursors.get(session), cursor = state.last;
    const names = context(feed);
    state.ready = !!names;
    if (!names) return;
    if (feed.last <= cursor) return;
    const first = feed.last - feed.lines.length + 1;
    for (let i = Math.max(0,cursor + 1 - first); i < feed.lines.length; ++i) {
      state.last = first + i;
      const line = feed.lines[i].split('|');
      const at = Date.parse(line[1]);
      if (paused || !Number.isFinite(at) || Date.now() - at > 4000) continue;
      for (const [id,name] of nameFields[line[0]] || []) if (names.has(line[id])) line[name] = names.get(line[id]);
      // Current cactbot capture regexes read Ability through rotationHex (53).
      // The room format ends at targetCount (46). Keep unknown fields empty and
      // expand only after room anonymization, preserving the final separator.
      if ((line[0] === '21' || line[0] === '22') && line.length === 48 && line[47] === '') {
        while (line.length < 55) line.push('');
        line[50] = line[4];
      }
      if (line[0] === '20') ++state.casts;
      dispatch({type:'LogLine',line,rawLine:line.join('|')});
      ++state.lines;
    }
    state.last = feed.last;
  }
  window.addOverlayListener('BroadcastMessage', data => {
    if (data.source !== 'Moniqi.Practice.v1') return;
    if (typeof data.msg === 'string') {
      try { data = {...data,msg:JSON.parse(data.msg)}; } catch { return; }
    }
    if (!data.msg) return;
    const msg = data.msg;
    if (typeof (window.dispatchOverlayEvent || window.__OverlayCallback) !== 'function') { receipt(msg.probe); return; }
    // A connection check must not replace the active party or advance a pull.
    if (typeof msg.active !== 'boolean') { receipt(msg.probe); return; }
    const feed = msg.active && msg.raidboss;
    if (feed?.session) {
      const prior = cursors.get(feed.session);
      if (!Number.isSafeInteger(feed.last) || feed.last < 0 ||
          (prior && (currentRun !== feed.session || feed.last < prior.last))) {
        receipt(msg.probe);
        return;
      }
    }
    clearTimeout(expiry);
    if (data.msg.active && data.msg.voice && !data.msg.raidboss && session) {
      if (data.msg.paused && !paused) { latest = {...latest,paused:true}; combat(false); paused = true; }
      if (!missing) {
        const gap = missing = setTimeout(() => {
          if (missing !== gap) return;
          missing = undefined; endAlerts();
        }, 1200);
      }
    } else {
      clearTimeout(missing); missing = undefined;
      processAlerts(data.msg.active ? data.msg.raidboss : null);
    }
    const token = expiry = setTimeout(() => {
      if (token !== expiry) return;
      close(); endAlerts();
    }, 4000);
    if (!msg.active) stopped = true;
    if (timelineEnabled && msg.active && msg.timeline) render(msg.timeline);
    else close();
    receipt(msg.probe);
    if (panel && data.msg.verify && lastVerification !== data.msg.verify) {
      lastVerification = data.msg.verify;
      window.callOverlayHandler({ call: "broadcast", source: "Moniqi.Practice.Receipt.v1",
        msg: { id: lastVerification, kind: "timeline", text: panel.innerText } });
    }
  });
})();
