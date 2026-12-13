// GCD utilisation and per-skill counts per seat and phase, our game run against the FFLogs kills, measured the same way
// (in the spirit of xivanalysis "Always Be Casting"): uptime = the phase's boss-hit windows (party hits on non-players,
// gaps up to 3 s merged); GCD speed = the seat's median gap between consecutive GCDs under 3.5 s; missed GCDs =
// uptime / speed - GCDs used in uptime; idle = gaps between GCDs inside uptime longer than speed + 0.5 s.
// usage: node gcd-audit.js <fflogsRoot> <Action.csv> <moniqi log> <startLine> [endHH:MM:SS]
const fs = require("fs");
const [root, actionCsv, logPath, startLine = "0", endAt] = process.argv.slice(2);

const act = {};
{
  const lines = fs.readFileSync(actionCsv, "utf8").split("\n");
  const head = lines[0].split(",");
  const [iId, iName, iCd, iCd2] = ["#", "Name", "CooldownGroup", "AdditionalCooldownGroup"].map(n => head.indexOf(n));
  for (const l of lines.slice(1)) { const c = l.split(","); if (c.length >= head.length) act[c[iId]] = { name: c[iName], gcd: c[iCd] === "58" || c[iCd2] === "58" }; }
}
const PHASES = ["P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];
const SEATS = [ // seat, job id, FFLogs job name
  ["MainTank", 21, "Warrior"], ["OffTank", 19, "Paladin"], ["RegenHealer", 24, "WhiteMage"], ["ShieldHealer", 28, "Scholar"],
  ["MeleeDpsA", 22, "Dragoon"], ["Player", 22, "Dragoon"], ["PhysRangedDps", 23, "Bard"], ["CasterDps", 25, "BlackMage"],
];
const merge = ts => { const w = []; for (const t of ts.sort((a, b) => a - b)) { if (w.length && t - w[w.length - 1][1] <= 3) w[w.length - 1][1] = t; else w.push([t, t]); } return w.filter(([a, b]) => b - a > 1); };

// Metrics for one seat in one phase: casts [{t, id}], uptime windows.
function metrics(casts, up) {
  const inUp = t => up.some(([a, b]) => t >= a - 1 && t <= b);
  const g = casts.filter(c => act[c.id]?.gcd).map(c => c.t).sort((a, b) => a - b);
  const gaps = g.slice(1).map((t, i) => t - g[i]).filter(x => x < 3.5).sort((a, b) => a - b);
  const speed = gaps.length ? gaps[Math.floor(gaps.length / 2)] : 2.5;
  const upLen = up.reduce((s, [a, b]) => s + b - a, 0);
  const used = g.filter(inUp).length;
  let idle = 0;
  for (const [a, b] of up) {
    const inside = [a, ...g.filter(t => t >= a && t <= b), b];
    for (let i = 1; i < inside.length; i++) { const gap = inside[i] - inside[i - 1]; if (gap > speed + .5) idle += gap - speed; }
  }
  const counts = {}; for (const c of casts) counts[c.id] = (counts[c.id] ?? 0) + 1;
  // Back-to-back GCDs (gap under 3.5 s, inside uptime): the floor is the seat's 10th-percentile gap (its real recast),
  // late = the time those gaps add over it, i.e. the decision/input delay between one GCD and the next.
  const chain = g.slice(1).map((t, i) => [g[i], t - g[i]]).filter(([t, d]) => d < 3.5 && inUp(t)).map(([, d]) => d).sort((a, b) => a - b);
  const floor = chain.length ? chain[Math.floor(chain.length * .1)] : speed;
  const late = chain.reduce((s, d) => s + Math.max(0, d - floor), 0);
  const mean = chain.length ? chain.reduce((s, d) => s + d, 0) / chain.length : 0;
  return { gcds: g.length, used, speed, upLen, missed: Math.max(0, upLen / speed - used), idle, counts, floor, late, mean, chained: chain.length };
}

// FFLogs kills.
const kills = fs.readdirSync(root).filter(d => fs.existsSync(`${root}/${d}/fight.json`)).map(dir => {
  const j = f => JSON.parse(fs.readFileSync(`${root}/${dir}/${f}`, "utf8").replace(/^﻿/, ""));
  const md = j("masterdata.json").data.reportData.report.masterData;
  const tr = JSON.parse(JSON.stringify(j("fight.json")).match(/"phaseTransitions":(\[[^\]]*\])/)[1]);
  const st = PHASES.map((_, i) => tr.find(t => t.id === i + 2).startTime);
  const actors = Object.fromEntries(md.actors.map(a => [a.id, a]));
  const phaseOf = ms => { let p = -1; for (let i = 0; i < st.length; i++) if (ms >= st[i]) p = i; return p; };
  const hits = PHASES.map(() => []), casts = {};
  for (const s of fs.readFileSync(`${root}/${dir}/events.jsonl`, "utf8").replace(/^﻿/, "").trim().split("\n")) {
    const e = JSON.parse(s); const p = phaseOf(e.timestamp); if (p < 0) continue;
    const t = (e.timestamp - st[p]) / 1000;
    if (e.type === "damage" && !e.tick && actors[e.sourceID]?.type === "Player" && actors[e.targetID]?.type !== "Player") hits[p].push(t);
    if (e.type === "cast" && actors[e.sourceID]?.type === "Player" && e.abilityGameID !== 7 && e.abilityGameID !== 8)
      ((casts[actors[e.sourceID].subType] ??= PHASES.map(() => []))[p]).push({ t, id: e.abilityGameID });
  }
  return { name: dir.slice(0, 4), up: hits.map(merge), casts };
});

// Our run: phases from the [PartyPlanClock] lines.
const sec = s => { const [h, m, x] = s.split(":").map(Number); return h * 3600 + m * 60 + x; };
const ROLE_SEAT = new Set(SEATS.map(s => s[0]));
const ours = { up: {}, casts: {} }; let clock = null;
const seenExec = new Set(), lastPress = {};
// The player is counted from executions: presses repeat and carry base ids (Full Thrust for Heavens' Thrust). Its
// damage actions from the applied [Combat] events (one per ExecutionId), the ones without damage (Lance Charge, Battle
// Litany, Life Surge, True North, Feint, Arm's Length, Second Wind, Bloodbath, Elusive Jump, Winged Glide, Sprint) from
// presses at least 1.5 s apart.
const PLAYER_BUFFS = new Set([85, 3557, 83, 7546, 7549, 7548, 7541, 7542, 94, 36951, 3]);
for (const l of fs.readFileSync(logPath, "utf8").split("\n").slice(+startLine)) {
  const w = sec(l.slice(11, 23)); if (endAt && w > sec(endAt)) break;
  let m = l.match(/\[PartyPlanClock\] phase=(\S+) log=([-\d.]+)/);
  if (m) { clock = { p: m[1], w, log: +m[2] }; continue; }
  if (!clock) continue;
  const t = w - clock.w + clock.log;
  if (l.includes("[Combat] {") && l.includes('"State":"applied"') && !l.includes("periodic tick")) {
    const tg = l.match(/"TargetEntityId":(\d+)/); if (tg && +tg[1] > 1073741824) (ours.up[clock.p] ??= []).push(t);
    const src = l.match(/"SourceEntityId":(\d+)/), aid = l.match(/"ActionId":(\d+)/), ex = l.match(/"ExecutionId":"([^"]+)"/);
    if (src && +src[1] === 268603187 && aid && +aid[1] > 8 && ex && !seenExec.has(ex[1])) {
      seenExec.add(ex[1]); ((ours.casts.Player ??= {})[clock.p] ??= []).push({ t, id: +aid[1] });
    }
    continue;
  }
  let seat = null, id = null;
  if ((m = l.match(/\[EnemyAction\] Cast: \S+ \((\d+)\) by (\w+) /)) && ROLE_SEAT.has(m[2])) { seat = m[2]; id = +m[1]; }
  else if ((m = l.match(/Action pressed: (\d+) \(Action\) -- \S+ \(job=22\)/)) && PLAYER_BUFFS.has(+m[1]) &&
    !(lastPress[m[1]] > t - 1.5)) { lastPress[m[1]] = t; seat = "Player"; id = +m[1]; }
  if (seat) ((ours.casts[seat] ??= {})[clock.p] ??= []).push({ t, id });
}
for (const p of Object.keys(ours.up)) ours.up[p] = merge(ours.up[p]);

const f1 = x => x.toFixed(1);
for (const ph of PHASES.filter(p => ours.up[p])) {
  const pi = PHASES.indexOf(ph);
  console.log(`\n== ${ph}  our uptime ${f1(ours.up[ph].reduce((s, [a, b]) => s + b - a, 0))}s | logs ` +
    kills.map(k => `${k.name} ${f1(k.up[pi].reduce((s, [a, b]) => s + b - a, 0))}s`).join(" "));
  console.log("seat           | ours GCD used/missed idle speed | logs (same job) GCD used/missed idle");
  for (const [seat, , job] of SEATS) {
    const o = metrics(ours.casts[seat]?.[ph] ?? [], ours.up[ph]);
    const refs = kills.filter(k => k.casts[job]).map(k => ({ k: k.name, m: metrics(k.casts[job][pi], k.up[pi]) }));
    console.log(`${seat.padEnd(14)} | ${String(o.used).padStart(3)}/${f1(o.missed).padStart(5)} ${f1(o.idle).padStart(5)}s ${o.speed.toFixed(2)} | ` +
      refs.map(r => `${r.k} ${r.m.used}/${f1(r.m.missed)} ${f1(r.m.idle)}s`).join("  "));
    if (process.env.LATE) console.log(`               chained gaps: ours n=${o.chained} floor ${o.floor.toFixed(2)} mean ${o.mean.toFixed(2)} late ${f1(o.late)}s | ` +
      refs.map(r => `${r.k} n=${r.m.chained} floor ${r.m.floor.toFixed(2)} mean ${r.m.mean.toFixed(2)} late ${f1(r.m.late)}s`).join("  "));
    // Skills ours vs the logs' mean, largest differences first.
    if (!refs.length) continue;
    const ids = new Set([...Object.keys(o.counts), ...refs.flatMap(r => Object.keys(r.m.counts))]);
    const diffs = [...ids].map(id => { const mean = refs.reduce((s, r) => s + (r.m.counts[id] ?? 0), 0) / refs.length; return [id, o.counts[id] ?? 0, mean]; })
      .filter(([, a, b]) => process.env.FULL ? a + b > 0 : Math.abs(a - b) >= 2).sort((x, y) => Math.abs(y[1] - y[2]) - Math.abs(x[1] - x[2])).slice(0, process.env.FULL ? 99 : 8);
    if (diffs.length) console.log(`               skills ours/logs: ${diffs.map(([id, a, b]) => `${act[id]?.name ?? id} ${a}/${f1(b)}` + (process.env.FULL ? ` [${refs.map(r => r.m.counts[id] ?? 0).join(",")}]` : "")).join(", ")}`);
  }
}
