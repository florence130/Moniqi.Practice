// Build a phase-level FFLogs action audit for the retained DSR kills.
// usage: node phase-action-audit.js <fflogsRoot> <Action.csv> <PartyPlanData.cs> <out.json>
//
// This report is a reference/plan audit. It deliberately does not fabricate a current
// P2-P7 simulator trace. The current columns remain unavailable until a fresh full run
// has been recorded.
const fs = require("fs");
const path = require("path");
const [root, actionCsv, partyPlanCs, outPath] = process.argv.slice(2);
if (!root || !actionCsv || !partyPlanCs || !outPath) {
  console.error("usage: node phase-action-audit.js <fflogsRoot> <Action.csv> <PartyPlanData.cs> <out.json>");
  process.exit(2);
}

const PHASES = ["P2", "P3", "P4", "P4.5", "P5", "P6", "P7"];
const KILLS = fs.readdirSync(root).filter(d => fs.existsSync(path.join(root, d, "fight.json"))).sort();
const normalize = s => String(s ?? "").toLowerCase().replace(/[^a-z0-9]/g, "");
const finite = xs => xs.filter(Number.isFinite);
const median = xs => { const a = finite(xs).slice().sort((x, y) => x - y); return a.length ? a[Math.floor(a.length / 2)] : null; };
const min = xs => { const a = finite(xs); return a.length ? Math.min(...a) : null; };
const max = xs => { const a = finite(xs); return a.length ? Math.max(...a) : null; };
const round = (x, n = 2) => x == null || !Number.isFinite(x) ? null : Number(x.toFixed(n));
const readJson = p => JSON.parse(fs.readFileSync(p, "utf8").replace(/^\uFEFF/, ""));
const mergeWindows = ts => {
  const windows = [];
  for (const t of ts.slice().sort((a, b) => a - b)) {
    if (windows.length && t - windows[windows.length - 1][1] <= 3) windows[windows.length - 1][1] = t;
    else windows.push([t, t]);
  }
  return windows.filter(([a, b]) => b - a > 1);
};

// Action.csv has no quoted commas in the fields used here in the pinned datamining export.
const actionRows = {};
{
  const lines = fs.readFileSync(actionCsv, "utf8").split(/\r?\n/);
  const h = lines[0].split(",");
  const idx = n => h.indexOf(n);
  const iId = idx("#"), iName = idx("Name"), iCd = idx("CooldownGroup"), iCd2 = idx("AdditionalCooldownGroup");
  for (const line of lines.slice(1)) {
    const c = line.split(",");
    if (c.length <= Math.max(iId, iName, iCd, iCd2)) continue;
    actionRows[c[iId]] = { name: c[iName], gcd: c[iCd] === "58" || c[iCd2] === "58" };
  }
}

// Offensive burst actions. Defensive and movement actions are excluded from clustering.
const burstTerms = [
  "inner release", "fight or flight", "requiescat", "presence of mind", "assize",
  "chain stratagem", "energy drain", "battle litany", "lance charge", "geirskogul",
  "dragonfire dive", "stardiver", "raging strikes", "battle voice", "radiant finale",
  "barrage", "sidewinder", "ley lines", "triplecast", "amplifier", "manafont",
  "dokumori", "mug", "technical step", "devilment", "divination", "embolden",
  "no mercy", "delirium", "living shadow", "brotherhood", "riddle of fire",
  "phantom rush",
].map(normalize);
const isBurst = name => { const n = normalize(name); return burstTerms.some(t => n === t || n.includes(t)); };
const anchorTerms = [
  "chain stratagem", "battle litany", "battle voice", "radiant finale", "raging strikes",
  "technical step", "devilment", "divination", "embolden", "brotherhood", "dokumori",
  "mug", "fight or flight", "inner release", "no mercy", "presence of mind",
].map(normalize);
const isAnchor = name => { const n = normalize(name); return anchorTerms.some(t => n === t || n.includes(t)); };

// Current party is WAR/PLD/WHM/SCH/DRG/DRG/BRD/BLM. The retained off-tank reference is GNB.
const SEATS = [
  ["MainTank", "Warrior", "Warrior"], ["OffTank", "Gunbreaker", "Paladin"],
  ["RegenHealer", "WhiteMage", "WhiteMage"], ["ShieldHealer", "Scholar", "Scholar"],
  // The retained kills do not contain two Dragoons in one report. Both current melee seats
  // therefore use the Dragoon#1 reference target; the current trace will separate them later.
  ["MeleeDpsA", "Dragoon#1", "Dragoon#1"], ["Player", "Dragoon#1", "Dragoon#1"],
  ["PhysRangedDps", "Bard", "Bard"], ["CasterDps", "BlackMage", "BlackMage"],
];
const seatByKey = {};
for (const [seat, referenceJob, currentJob] of SEATS) {
  const key = referenceJob.includes("#") ? referenceJob : `${referenceJob}#1`;
  const old = seatByKey[key];
  seatByKey[key] = old
    ? { seat: `${old.seat}/${seat}`, currentJob: `${old.currentJob}/${currentJob}` }
    : { seat, currentJob };
}

function readKill(dir) {
  const fight = readJson(path.join(root, dir, "fight.json")).data.reportData.report.fights[0];
  const md = readJson(path.join(root, dir, "masterdata.json")).data.reportData.report.masterData;
  const actors = Object.fromEntries(md.actors.map(a => [a.id, a]));
  const names = Object.fromEntries((md.abilities ?? []).map(a => [a.gameID, a.name]));
  const events = fs.readFileSync(path.join(root, dir, "events.jsonl"), "utf8").replace(/^\uFEFF/, "").trim().split(/\r?\n/).filter(Boolean).map(JSON.parse);
  const starts = PHASES.map((_, i) => fight.phaseTransitions.find(t => t.id === i + 2)?.startTime ?? null);
  const ends = PHASES.map((_, i) => i + 1 < starts.length && starts[i + 1] != null ? starts[i + 1] : fight.endTime);
  const phaseOf = ts => { for (let i = 0; i < starts.length; i++) if (starts[i] != null && ts >= starts[i] && ts < ends[i]) return i; return -1; };
  const friendly = (fight.friendlyPlayers ?? []).map(id => actors[id]).filter(a => a?.type === "Player" && a.subType && !["LimitBreak", "Unknown"].includes(a.subType));
  const byJob = {};
  for (const a of friendly) (byJob[a.subType] ??= []).push(a);
  const actorToKey = {}, castActors = {};
  for (const [job, list] of Object.entries(byJob)) {
    list.sort((a, b) => String(a.name).localeCompare(String(b.name)) || a.id - b.id);
    list.forEach((a, ordinal) => {
      const key = `${job}#${ordinal + 1}`;
      actorToKey[a.id] = key;
      castActors[key] = { key, job, ordinal: ordinal + 1, name: a.name, phases: PHASES.map(() => []) };
    });
  }
  const hits = PHASES.map(() => []);
  for (const e of events) {
    const p = phaseOf(e.timestamp);
    if (p < 0) continue;
    const source = actors[e.sourceID], target = actors[e.targetID], key = actorToKey[e.sourceID];
    const t = (e.timestamp - starts[p]) / 1000;
    if (e.type === "damage" && !e.tick && key && target?.type !== "Player") hits[p].push(t);
    if (e.type !== "cast" || !key || e.abilityGameID === 7 || e.abilityGameID === 8) continue;
    const name = names[e.abilityGameID] ?? actionRows[String(e.abilityGameID)]?.name ?? String(e.abilityGameID);
    const n = normalize(name);
    if (n === "attack" || n === "shot") continue;
    castActors[key].phases[p].push({ t, id: e.abilityGameID, name, gcd: actionRows[String(e.abilityGameID)]?.gcd === true });
  }
  return { dir, phaseStarts: starts, phaseEnds: ends, phaseLengths: starts.map((s, i) => s == null ? null : (ends[i] - s) / 1000), uptime: hits.map(mergeWindows), casts: castActors };
}

const kills = KILLS.map(readKill);
const actorKeys = [...new Set(kills.flatMap(k => Object.keys(k.casts)))].sort();
const inWindows = (t, ws) => ws.some(([a, b]) => t >= a - 1 && t <= b + 1);
function metrics(casts, ws, phaseLength) {
  const gcd = casts.filter(c => c.gcd).map(c => c.t).sort((a, b) => a - b);
  const gaps = gcd.slice(1).map((t, i) => t - gcd[i]).filter(x => x > 0.5 && x < 3.5);
  const speed = median(gaps) ?? 2.5;
  const uptime = ws.reduce((s, [a, b]) => s + b - a, 0), gcdInUptime = gcd.filter(t => inWindows(t, ws)).length;
  const abilityCounts = {}, gcdCounts = {};
  for (const c of casts) (c.gcd ? gcdCounts : abilityCounts)[c.name] = ((c.gcd ? gcdCounts : abilityCounts)[c.name] ?? 0) + 1;
  return { phaseLength: round(phaseLength), uptime: round(uptime), downtime: round(Math.max(0, phaseLength - uptime)), gcd: gcd.length, gcdInUptime, gcdSpeed: round(speed, 3), capacity: round(uptime / speed), idleCapacityGap: round(Math.max(0, uptime / speed - gcdInUptime)), abilityCounts, gcdCounts, burst: casts.filter(c => !c.gcd && isBurst(c.name)).map(c => ({ t: round(c.t, 1), name: c.name, id: c.id })) };
}
function aggregate(samples, field) {
  const values = samples.map(s => s?.[field]).filter(Number.isFinite);
  return { values: samples.map(s => s?.[field] ?? null), median: round(median(values)), min: round(min(values)), max: round(max(values)) };
}
function aggregateCounts(samples, field) {
  const names = [...new Set(samples.flatMap(s => s ? Object.keys(s[field]) : []))].sort();
  return names.map(name => { const values = samples.map(s => s ? (s[field][name] ?? 0) : null); return { name, values, median: round(median(values.filter(Number.isFinite))), min: min(values), max: max(values) }; }).sort((a, b) => (b.median ?? -1) - (a.median ?? -1) || a.name.localeCompare(b.name));
}
function burstGroups(events) {
  const groups = [];
  for (const e of events.slice().sort((a, b) => a.t - b.t)) {
    let g = groups[groups.length - 1];
    if (!g || e.t - g.end > 20) { g = { start: e.t, end: e.t, events: [] }; groups.push(g); }
    g.end = Math.max(g.end, e.t); g.events.push(e);
  }
  return groups.map(g => ({ start: round(g.start, 1), end: round(g.end, 1), width: round(g.end - g.start, 1), eventCount: g.events.length, jobs: [...new Set(g.events.map(e => e.job))].sort(), events: g.events.map(e => ({ job: e.job, actor: e.actor, t: e.t, name: e.name })) }));
}
function burstAnchorGroups(events) {
  const anchors = events.filter(e => isAnchor(e.name)).sort((a, b) => a.t - b.t);
  if (!anchors.length) return burstGroups(events);
  const groups = [];
  for (const e of anchors) {
    let g = groups[groups.length - 1];
    if (!g || e.t - g.anchorEnd > 8) { g = { anchorStart: e.t, anchorEnd: e.t, anchors: [] }; groups.push(g); }
    g.anchorEnd = Math.max(g.anchorEnd, e.t); g.anchors.push(e);
  }
  return groups.map(g => {
    const all = events.filter(e => e.t >= g.anchorStart - 5 && e.t <= g.anchorEnd + 8);
    return { start: round(g.anchorStart, 1), end: round(g.anchorEnd, 1), width: round(g.anchorEnd - g.anchorStart, 1), eventSpan: round((all.length ? Math.max(...all.map(e => e.t)) - Math.min(...all.map(e => e.t)) : 0), 1), eventCount: all.length, anchors: g.anchors.map(e => ({ job: e.job, actor: e.actor, t: e.t, name: e.name })), jobs: [...new Set(all.map(e => e.job))].sort(), events: all.map(e => ({ job: e.job, actor: e.actor, t: e.t, name: e.name })) };
  });
}

const phaseReport = {};
for (const [pi, phase] of PHASES.entries()) {
  const referenceActors = actorKeys.map(key => {
    const [job, ordinalText] = key.split("#"), samples = kills.map(k => {
      const a = k.casts[key]; return a ? { kill: k.dir, actor: a.name, metrics: metrics(a.phases[pi], k.uptime[pi], k.phaseLengths[pi]) } : null;
    }), present = samples.filter(Boolean), m = present.map(s => s.metrics), ref = seatByKey[key] ?? null;
    return { key, job, ordinal: Number(ordinalText), actor: present[0]?.actor ?? null, seat: ref?.seat ?? null, currentJob: ref?.currentJob ?? null, samples, phaseLength: aggregate(m, "phaseLength"), uptime: aggregate(m, "uptime"), downtime: aggregate(m, "downtime"), gcd: { values: m.map(x => x.gcdInUptime), median: round(median(m.map(x => x.gcdInUptime))), min: min(m.map(x => x.gcdInUptime)), max: max(m.map(x => x.gcdInUptime)) }, capacity: aggregate(m, "capacity"), idleCapacityGap: aggregate(m, "idleCapacityGap"), abilities: aggregateCounts(m, "abilityCounts"), gcdActions: aggregateCounts(m, "gcdCounts"), burst: samples.map(s => s ? s.metrics.burst : null) };
  });
  const burstByKill = kills.map((k, ki) => { const events = referenceActors.flatMap(a => (a.samples[ki]?.metrics.burst ?? []).map(e => ({ ...e, job: a.job, actor: a.samples[ki].actor }))); return { kill: k.dir, groups: burstGroups(events), anchorGroups: burstAnchorGroups(events) }; });
  const groupCount = Math.max(0, ...burstByKill.map(x => x.anchorGroups.length));
  const burstMedianGroups = Array.from({ length: groupCount }, (_, i) => { const gs = burstByKill.map(x => x.anchorGroups[i]).filter(Boolean); return { index: i + 1, start: round(median(gs.map(g => g.start)), 1), end: round(median(gs.map(g => g.end)), 1), width: round(median(gs.map(g => g.width)), 1), eventSpan: round(median(gs.map(g => g.eventSpan)), 1), samples: gs.length }; });
  phaseReport[phase] = { phase, phaseLengthMedian: round(median(kills.map(k => k.phaseLengths[pi]).filter(Number.isFinite))), uptimeWindows: kills.map(k => ({ kill: k.dir, windows: k.uptime[pi].map(([a, b]) => [round(a, 1), round(b, 1)]) })), uptimeMedian: round(median(kills.map(k => k.uptime[pi].reduce((s, [a, b]) => s + b - a, 0)))), downtimeMedian: round(median(kills.map(k => Math.max(0, k.phaseLengths[pi] - k.uptime[pi].reduce((s, [a, b]) => s + b - a, 0))))), actors: referenceActors, burstByKill, burstMedianGroups };
}

// Parse the generated plan so the report can distinguish a planned count from a free-running action.
const planText = fs.readFileSync(partyPlanCs, "utf8"), plan = {};
for (const m of planText.matchAll(/\["([^\"]+)"\] = new\((\d+), \[[^\]]*\], \[(.*?)\n\s*\]\),/gs)) {
  const seat = m[1], jobId = Number(m[2]), body = m[3], slots = [];
  for (const row of body.matchAll(/new\("([^\"]+)",\s*([-\d.]+)f,\s*(\d+)u[^)]*\), \/\/ (.*)/g)) slots.push({ phase: row[1], at: Number(row[2]), action: Number(row[3]), name: row[4].trim() });
  plan[seat] = { jobId, slots };
}

const output = { schema: "dsr-phase-action-audit-v2", generatedUtc: new Date().toISOString(), scope: "Retained FFLogs phase reference and current generated party-plan audit; no fresh current P2-P7 simulator trace was supplied.", sources: { kills: KILLS, actionCsv, partyPlanCs }, phaseMethod: "Phase starts are fight.json phase transitions; output windows are merged party damage windows with a 3s gap tolerance; actor identity is job plus ordinal within each kill, never the report-local actor ID.", seatMapping: SEATS.map(([seat, referenceJob, currentJob]) => ({ seat, referenceJob, currentJob })), phases: phaseReport, currentTrace: { available: false, reason: "The current installed/working candidate has no fresh full P2-P7 action log; historical protected runs remain historical evidence. Current-minus-reference deficits are therefore not measured yet." }, partyPlan: plan };
fs.mkdirSync(path.dirname(outPath), { recursive: true });
fs.writeFileSync(outPath, JSON.stringify(output, null, 2));

const markdownPath = outPath.replace(/\.json$/i, ".md");
let md = `# DSR phase action audit\n\nGenerated ${output.generatedUtc}. This is a retained FFLogs reference audit plus the current generated party plan. A fresh current P2-P7 trace is not available, so the report does not claim current missing-action counts.\n\nSources: ${KILLS.join(", ")}. Actor identity is grouped by job and ordinal inside each kill; report-local actor IDs are never compared across kills. The off-tank reference is Gunbreaker while the current plan is Paladin.\n\n`;
for (const phase of PHASES) {
  const p = phaseReport[phase];
  md += `## ${phase}\n\nPhase length median ${p.phaseLengthMedian}s; party output-window uptime median ${p.uptimeMedian}s; downtime median ${p.downtimeMedian}s.\n\n| Reference job | Seat | GCD median | Capacity median | Idle capacity gap | Top non-GCD actions |\n|---|---|---:|---:|---:|---|\n`;
  for (const a of p.actors.filter(x => x.seat || ["Warrior", "Gunbreaker", "WhiteMage", "Scholar", "Dragoon", "Bard", "BlackMage"].includes(x.job))) {
    const top = a.abilities.filter(x => x.median > 0).slice(0, 5).map(x => `${x.name}×${x.median}`).join(", ");
    md += `| ${a.key} | ${a.seat ?? "—"} | ${a.gcd.median ?? "—"} | ${a.capacity.median ?? "—"} | ${a.idleCapacityGap.median ?? "—"} | ${top || "—"} |\n`;
  }
  md += `\nReference raid-buff anchor groups (median by group index): ${p.burstMedianGroups.map(g => `#${g.index} ${g.start}-${g.end}s (anchor spread ${g.width}s, event span ${g.eventSpan}s, ${g.samples} logs)`).join("; ") || "none"}.\n\n`;
}
fs.writeFileSync(markdownPath, md);
console.log(JSON.stringify({ outPath, markdownPath, kills: KILLS.length, phases: PHASES.length, actorKeys: actorKeys.length }));
