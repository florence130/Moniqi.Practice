// Our party's fixed cooldown plan ("轴") for P2-P7, from the FFLogs kills. Times are phase log time: seconds from
// the FFLogs phase transition, the clock DragonsongFight.LogTime runs on (each block's DragonsongFight.Clock offset).
// Writes the plan document and the C# table the bots and the player AI follow.
// usage: node party-plan.js <fflogsRoot> <Action.csv> <out.md> <out.cs>
const fs = require("fs");
const [root, actionCsv, outMd, outCs] = process.argv.slice(2);

const act = {};
{
  const lines = fs.readFileSync(actionCsv, "utf8").split("\n");
  const head = lines[0].split(",");
  const [iId, iName, iRecast] = ["#", "Name", "Recast100ms"].map(n => head.indexOf(n));
  for (const l of lines.slice(1)) { const c = l.split(","); if (c.length >= head.length) act[c[iId]] = { name: c[iName], recast: +c[iRecast] / 10 }; }
}

const PHASES = ["P2", "P3", "P4", "P4.5", "P5", "P6", "P7"]; // FFLogs phase ids 2..8
const read = dir => {
  const j = f => JSON.parse(fs.readFileSync(`${root}/${dir}/${f}`, "utf8").replace(/^﻿/, ""));
  const md = j("masterdata.json").data.reportData.report.masterData;
  const tr = JSON.parse(JSON.stringify(j("fight.json")).match(/"phaseTransitions":(\[[^\]]*\])/)[1]);
  const starts = PHASES.map((_, i) => tr.find(t => t.id === i + 2).startTime);
  const events = fs.readFileSync(`${root}/${dir}/events.jsonl`, "utf8").replace(/^﻿/, "").trim().split("\n").map(s => JSON.parse(s));
  return { actors: md.actors, starts, events };
};
const logs = {};
const log = d => logs[d] ??= read(d);
const T = "tVrc2nqFLmpHZfTK-10", W = "TH9p6FDMGnZ3Q87h-10", J = "JTYXp1dVZB3xGaKA-17";

// Each seat: its job, the reference log player, and which reference actions become which of ours.
// Only cooldowns of 60 s or more with one charge are planned; 30 s oGCDs, charges (Infuriate, Onslaught, Life
// Surge, Triplecast, Ley Lines), fillers and GCDs stay with the rotation, which presses them on cooldown.
const SEATS = [
  { seat: "MainTank", job: 21, jobName: "WAR", dir: T, ref: "DarkKnight", map: { 7390: [7389] }, why: "Delirium -> Inner Release" },
  // Upheaval (30 s) from the kills' real Warrior (JTYX); Inner Release stays with the Dark Knight's Delirium above, which sits in
  // the tVrc raid-buff windows our Bard, Dragoons and Scholar follow (the Warrior's own windows had a Dancer, Monk and Astrologian).
  { seat: "MainTank", job: 21, jobName: "WAR", dir: J, ref: "Warrior", map: { 7387: [7387] }, why: "Upheaval" },
  { seat: "OffTank", job: 19, jobName: "PLD", dir: T, ref: "DarkKnight", map: { 7390: [20, 7383] }, why: "Delirium -> Fight or Flight + Requiescat; no kill has a Paladin and the Gunbreaker held No Mercy through the P2 opener" },
  { seat: "RegenHealer", job: 24, jobName: "WHM", dir: W, ref: "WhiteMage", map: { 136: [136], 3571: [3571] } },
  { seat: "ShieldHealer", job: 28, jobName: "SCH", dir: T, ref: "Scholar", map: { 7436: [7436] } },
  { seat: "MeleeDpsA", job: 22, jobName: "DRG", dir: T, ref: "Dragoon", map: { 85: [85], 96: [96], 3555: [3555], 16478: [16478], 16480: [16480] }, oddLitany: true,
    why: "Battle Litany on the odd minutes (Lance Charge windows away from the party's Litany): two Litanies do not stack" },
  { seat: "Player", job: 22, jobName: "DRG", dir: T, ref: "Dragoon", map: { 85: [85], 96: [96], 3557: [3557], 3555: [3555], 16478: [16478], 16480: [16480] } },
  { seat: "PhysRangedDps", job: 23, jobName: "BRD", dir: T, ref: "Bard",
    map: { 3559: [3559], 114: [114], 116: [116], 101: [101], 118: [118], 25785: [25785], 107: [107], 3562: [3562] } },
  // Manafont stays with the rotation: ours presses it only in Astral Fire under 800 MP, which a fixed slot misses.
  { seat: "CasterDps", job: 25, jobName: "BLM", dir: T, ref: "BlackMage", map: { 25796: [25796] } },
];

// Casts of `job` in `dir`: [absolute ms, action id].
const casts = (dir, job) => {
  const { actors, events } = log(dir);
  const id = actors.find(a => a.type === "Player" && a.subType === job).id;
  return events.filter(e => e.type === "cast" && e.sourceID === id).map(e => [e.timestamp, e.abilityGameID]);
};
// The reference kill's boss uptime: party hits (not ticks) on non-players, merged across gaps up to 3 s. Our blocks
// run the same timeline (P2 game run 2026-11-14 18:19: ours 63.7-100.4 and 151.8- vs tVrc 64.1-100.3 and 152.3-).
const uptimeCache = {};
const uptime = dir => uptimeCache[dir] ??= (() => {
  const { actors, events } = log(dir); const byId = Object.fromEntries(actors.map(a => [a.id, a]));
  const w = [];
  for (const e of events) {
    if (e.type !== "damage" || e.tick || byId[e.sourceID]?.type !== "Player" || byId[e.targetID]?.type === "Player") continue;
    if (w.length && e.timestamp - w[w.length - 1][1] <= 3000) w[w.length - 1][1] = e.timestamp; else w.push([e.timestamp, e.timestamp]);
  }
  return w.filter(([a, b]) => b - a > 1000);
})();
const phaseOf = (dir, ms) => { const s = log(dir).starts; let p = -1; for (let i = 0; i < s.length; i++) if (ms >= s[i]) p = i; return p; };
const r1 = x => Math.round(x * 10) / 10;

const notes = [];
const plan = {}; // seat -> [{phase, at, action, abs}]
for (const s of SEATS) {
  const list = [];
  for (const [ms, id] of casts(s.dir, s.ref)) {
    const to = s.map[id]; if (!to) continue;
    const p = phaseOf(s.dir, ms); if (p < 0) continue;
    for (const a of to) list.push({ phase: PHASES[p], at: r1((ms - log(s.dir).starts[p]) / 1000), action: a, abs: ms, from: id });
  }
  if (s.oddLitany) {
    // Odd-minute Litany: the reference Dragoon's Lance Charges at least 30 s from its own Litany, 120 s apart.
    const all = casts(s.dir, s.ref);
    const litany = all.filter(c => c[1] === 3557).map(c => c[0]);
    let last = -Infinity;
    for (const [ms] of all.filter(c => c[1] === 85)) {
      if (phaseOf(s.dir, ms) < 0 || litany.some(l => Math.abs(l - ms) < 30000) || ms - last < 122000) continue;
      const p = phaseOf(s.dir, ms); last = ms;
      list.push({ phase: PHASES[p], at: r1((ms - log(s.dir).starts[p]) / 1000), action: 3557, abs: ms, from: 85 });
    }
  }
  // Our P2 starts later than the kills': the first block (Strength of the Ward) begins at log 8.6, the reference
  // party hit at 0.9, so the opener slots squeezed together and a raid buff's slot closed unused (game run 18:50). The
  // opener (its first 20 s) moves with our start.
  // But Thordan's first departure stays at the reference time (log 32.2), so shifting the opener by 8 s cut the burst off
  // when he left: the player's Litany at 14.2, its second Life Surge at 29.3, the bot's Lance at 16.9 (game run 22:30;
  // the kills' DRG has ~31 s from its first hit, ours 23 s). The first uptime window is therefore compressed into the
  // time we have, from our engage (OUR_START + 0.3) to the same end: slot = engage + (slot - first hit) * scale.
  const OUR_START = { P2: 8.6 }, OUR_ENGAGE_AFTER = 0.3;
  for (const e of list) {
    const ours = OUR_START[e.phase]; if (ours == null) continue;
    const p = PHASES.indexOf(e.phase), st = log(s.dir).starts;
    const tst = log(T).starts, win = uptime(T).find(([, b]) => b >= tst[p]);
    const first = (win[0] - tst[p]) / 1000, end = (win[1] - tst[p]) / 1000, engage = ours + OUR_ENGAGE_AFTER;
    // A use before the reference's first hit (the kills' pre-pull High Jump at 0.4) cannot happen before our engage: it moves there, so the
    // 30 s chain that follows starts from when it can really be used, not from 0.4 (its next slot, 30.9, fell in Thordan's absence).
    if (e.at < first) { Object.assign(e, { at: r1(engage), abs: e.abs + (engage - e.at) * 1000 }); continue; }
    if (e.at > end) continue;
    const scale = (end - engage) / (end - first), at = engage + (e.at - first) * scale;
    Object.assign(e, { at: r1(at), abs: e.abs + (at - e.at) * 1000 });
  }
  // A use the reference made with the boss away (a song between Thordan's jumps) has no target in our blocks: it moves
  // to the next uptime in its phase, or is dropped.
  // "Boss away" is judged on the tVrc timeline our blocks follow (a seat's own reference log, e.g. the Warrior's JTYX, has other
  // party-hit windows), then a slot keeps its offset to its own reference.
  for (const e of list) {
    const p = PHASES.indexOf(e.phase), tst = log(T).starts, tabs = tst[p] + e.at * 1000;
    if (uptime(T).some(([a, b]) => tabs >= a - 1500 && tabs <= b)) continue;
    const end = p + 1 < tst.length ? tst[p + 1] : Infinity;
    const next = uptime(T).find(([a]) => a > tabs && a < end);
    const at = next ? r1((next[0] + 500 - tst[p]) / 1000) : null;
    notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} ${next ? `moved to ${at}` : "dropped"} (boss away)`);
    if (next) Object.assign(e, { at, abs: e.abs + (at - e.at) * 1000 }); else e.drop = true;
  }
  list.splice(0, list.length, ...list.filter(e => !e.drop));
  list.sort((a, b) => a.abs - b.abs || a.action - b.action);
  // Our Bard changes song only when the song playing ends (45 s), except the Minuet cutting the Paeon
  // (CombatBard90SongPolicy): a song planned sooner moves to then, inside the uptime of its phase, or is dropped.
  {
    const SONGS = [3559, 114, 116]; let last = null;
    for (const e of list) {
      if (!SONGS.includes(e.action)) continue;
      if (last && !(e.action === 3559 && last.action === 116) && e.abs < last.abs + 45000) {
        const p = PHASES.indexOf(e.phase), st = log(s.dir).starts, end = p + 1 < st.length ? st[p + 1] : Infinity;
        const want = last.abs + 45500;
        const up = uptime(s.dir).find(([a, b]) => b >= want && a < end);
        const abs = up ? Math.max(want, up[0] + 500) : null;
        if (abs == null || abs >= end) { notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} dropped (song still playing)`); e.drop = true; continue; }
        const at = r1((abs - st[p]) / 1000);
        notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} moved to ${at} (song still playing)`);
        Object.assign(e, { at, abs });
      }
      // A Ballad or Paeon the Minuet would cut within 20 s is not worth a slot.
      if (e.action !== 3559 && list.some(w => w.action === 3559 && w.abs > e.abs && w.abs <= e.abs + 20000)) {
        notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} dropped (the Minuet follows within 20 s)`); e.drop = true; continue;
      }
      last = e;
    }
    list.splice(0, list.length, ...list.filter(e => !e.drop));
    list.sort((a, b) => a.abs - b.abs || a.action - b.action);
  }
  // Every planned use must be possible with our client's recasts (Action.csv), which can be longer than the logs'
  // patch (Manafont 120 s here, 100 s in the kills): a use too early is moved to when the action is back, inside its
  // reference phase, or dropped.
  const recastPass = arr => {
    const prev = {}, out = [];
    for (const e of arr) {
      const ready = prev[e.action] == null ? -Infinity : prev[e.action] + act[e.action].recast * 1000 + 500;
      if (e.abs < ready) {
        const p = PHASES.indexOf(e.phase), st = log(s.dir).starts;
        if (p + 1 < st.length && ready >= st[p + 1] - 5000) { notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} dropped (recast ${act[e.action].recast} s)`); continue; }
        const at = r1((ready - st[p]) / 1000);
        if (at - e.at > 1) notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} moved to ${at} (recast ${act[e.action].recast} s)`);
        Object.assign(e, { at, abs: ready });
      }
      prev[e.action] = e.abs; out.push(e);
    }
    return out.sort((x, y) => x.abs - y.abs || x.action - y.action);
  };
  let kept = recastPass(list);
  // A use the recast pushed into the boss-away window (Upheaval: 9.2 + 30 s lands at 39.8, Thordan being away 32-64) moves to
  // the next uptime, which can push that action's next use: repeat until neither pass moves anything.
  for (let guard = 0; guard < 6; guard++) {
    let moved = false;
    for (const e of kept) {
      const p = PHASES.indexOf(e.phase), tst = log(T).starts, tabs = tst[p] + e.at * 1000;
      if (uptime(T).some(([lo, hi]) => tabs >= lo - 1500 && tabs <= hi)) continue;
      const stop = p + 1 < tst.length ? tst[p + 1] : Infinity, next = uptime(T).find(([lo]) => lo > tabs && lo < stop);
      moved = true;
      if (!next) { notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} dropped (boss away after its recast)`); e.drop = true; continue; }
      const at = r1((next[0] + 500 - tst[p]) / 1000);
      notes.push(`${s.seat}: ${act[e.action].name} at ${e.phase} ${e.at} moved to ${at} (boss away after its recast)`);
      Object.assign(e, { at, abs: e.abs + (at - e.at) * 1000 });
    }
    if (!moved) break;
    kept = recastPass(kept.filter(e => !e.drop).sort((x, y) => x.abs - y.abs || x.action - y.action));
  }
  // Burst-bound skills (Dragonfire Dive, Stardiver) may be used anywhere in the raid-buff burst they belong to: their window is
  // from that burst's Lance Charge slot to 19 s after it (a 20 s buff), not [At - 1, At + 10] around one reference press, which
  // held them to the burst's later half and let them slip past its end (game run 2026-11-15 00:49).
  // The 30-40 s skills (Upheaval, High Jump, Assize) may be late by a few seconds without losing a use (the next one is 30 s on), and right
  // after Thordan returns they need those seconds to get back into range: open 1 s early, close 25 s late (Upheaval missed two of its
  // four P2 slots with the default 10 s, game run 2026-11-15 01:48).
  for (const e of kept) if (e.action === 7387 || e.action === 16478 || e.action === 3571) { e.open = r1(e.at - 1); e.close = r1(e.at + 25); }
  for (const e of kept) {
    if (e.action !== 96 && e.action !== 16480) continue;
    const lance = kept.filter(x => x.action === 85 && x.phase === e.phase && x.at <= e.at + 0.05 && e.at - x.at <= 20).sort((x, y) => y.at - x.at)[0];
    if (!lance) continue;
    e.open = r1(lance.at); e.close = r1(lance.at + 19);
  }
  plan[s.seat] = (plan[s.seat] ?? []).concat(kept).sort((a, b) => PHASES.indexOf(a.phase) - PHASES.indexOf(b.phase) || a.at - b.at || a.action - b.action);
}

// One output row per seat (a seat may take several references): union of the planned actions.
const SEATS_OUT = SEATS.filter((x, i) => SEATS.findIndex(y => y.seat === x.seat) === i)
  .map(x => ({ ...x, map: Object.fromEntries(SEATS.filter(y => y.seat === x.seat).flatMap(y => Object.entries(y.map).map(([k, v]) => [y.dir + k, v]))),
    ref: SEATS.filter(y => y.seat === x.seat).map(y => y.ref).join(" + ") }));

// Document.
let md = `# DSR party cooldown plan (轴), P2-P7

Generated by \`Tools/dsr-timeline/party-plan.js\` from the FFLogs kills; do not edit by hand. The same table is
compiled into \`Scenarios/Dragonsong/DragonsongFight.PartyPlanData.cs\`.

**Clock.** Seconds of phase log time: from the FFLogs phase transition, the clock \`DragonsongFight.LogTime\` runs on
(each block anchors it with \`DragonsongFight.Clock\`). The party's first hit lands 0.5-1.0 s after it (P3 2-3 s,
P4 4-5 s, P4.5 about 20 s).

**Runtime rule (2026-11-17).** The table remains a reference reservation, not a cooldown clock.
Selected level90 actions may recover a missed slot only when the actual single-charge cooldown
will recover before the next reserved opening. Unknown next-phase demand remains held.
For P7, the live scenario provides its enrage-start deadline. The runtime first reads the
seven NPC models' raid-buff cooldown readiness. It chooses the earliest common anchor covered
by the greatest number of providers' count-preserving intervals, then repeats that forecast
every120 seconds. An outlier retains its own maximum use count. The 0.1-second cooldown
program places eligible team/personal buffs and direct cooldowns against that shared forecast,
maximizing usable casts before overlap. Admitted P7 team buffs precede personal ability damage;
ready GCDs and original weave locks still bound execution. Amplifier, Barrage and Sidewinder
also use this final-phase planner, so a missed last reference slot cannot strand a ready cooldown.
Source gauges and readiness remain authoritative. A ready original BRD song may start when P7
has no active song; selected90 SCH uses its original Ruin II while moving. Charges, conditional
spenders and the separate duplicate local-player raid-buff plan retain their source rules. The planner is optimal
for its single-cooldown grid model, not a proof of globally optimal party damage.
P1/P1.5 retain their separate plans. Reference hit gaps are forecasts: a currently damageable
target overrides a forecast that says downtime has already begun.

The retained reports are mixed-percentile examples, not a validated median cohort. New
verified high-percentile actor references and comparisons are recorded under
\`Builds/DpsOptimization20261117/fflogs/\`. Match job, metric, phase clock and patch before
using those examples as targets; do not transfer an actor's prior-phase cooldown carry to
a fresh phase entry.

**Seats.**

| Seat | Job | Reference | Planned actions |
|---|---|---|---|
`;
for (const s of SEATS_OUT) {
  const ids = [...new Set(Object.values(s.map).flat().concat(s.oddLitany ? [3557] : []))];
  md += `| ${s.seat} | ${s.jobName} | ${s.dir.slice(0, 4)} ${s.ref}${s.why ? ` (${s.why})` : ""} | ${ids.map(i => act[i].name).join(", ")} |\n`;
}
for (const ph of PHASES) {
  md += `\n## ${ph}\n\n| Seat | Plan (phase log time, action) |\n|---|---|\n`;
  for (const s of SEATS_OUT) md += `| ${s.seat} ${s.jobName} | ${plan[s.seat].filter(e => e.phase === ph).map(e => `${e.at.toFixed(1)} ${act[e.action].name}`).join(", ") || "-"} |\n`;
}
md += `\n## Phase lengths in the references (s, transition to transition)\n\n| Log | ${PHASES.slice(0, -1).join(" | ")} |\n|---|${PHASES.slice(0, -1).map(() => "---").join("|")}|\n`;
for (const d of [T, W]) md += `| ${d.slice(0, 4)} | ${log(d).starts.slice(0, -1).map((t, i) => ((log(d).starts[i + 1] - t) / 1000).toFixed(0)).join(" | ")} |\n`;
if (notes.length) md += `\n## Adjusted (our client's recasts, boss away in the reference)\n\n${notes.map(n => `- ${n}`).join("\n")}\n`;
md += `\nOur phases run as long as our damage makes them: slots after our phase ends are not used.\n`;
fs.writeFileSync(outMd, md);

// C# table.
let cs = `// <auto-generated> by Tools/dsr-timeline/party-plan.js from the FFLogs kills; see Sources/DSR/DSR-PARTY-PLAN.md.
using System.Collections.Generic;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    // Seat -> (job, planned action ids, slots: phase, phase log time, action id).
    internal static readonly IReadOnlyDictionary<string, PartyPlanSeat> PartyPlanSeats = new Dictionary<string, PartyPlanSeat>
    {
`;
for (const s of SEATS_OUT) {
  const ids = [...new Set(Object.values(s.map).flat().concat(s.oddLitany ? [3557] : []))];
  cs += `        ["${s.seat}"] = new(${s.job}, [${ids.map(i => `${i}u`).join(", ")}], [\n`;
  for (const e of plan[s.seat]) cs += `            new("${e.phase}", ${e.at.toFixed(1)}f, ${e.action}u${e.open != null ? `, ${e.open.toFixed(1)}f, ${e.close.toFixed(1)}f` : ""}), // ${act[e.action].name}\n`;
  cs += `        ]),\n`;
}
cs += `    };

    // Phase -> the reference kill's boss downtime (phase log time: gaps of 5 s or more between party hits, the phase's
    // start before its first hit and its end after the last), for rotations that plan around it (BossMod BLM's
    // Transpose / Umbral Soul / Polyglot / Thunder).
    internal static readonly IReadOnlyDictionary<string, (float From, float To)[]> PartyPlanDowntime = new Dictionary<string, (float From, float To)[]>
    {
`;
{
  const st = log(T).starts, up = uptime(T);
  for (let p = 0; p < PHASES.length - 1; p++) {
    const a = st[p], b = st[p + 1];
    const gaps = []; let at = a;
    for (const [x, y] of up.filter(([x, y]) => y > a && x < b)) { if (x - at >= 5000) gaps.push([at, x]); at = Math.max(at, y); }
    if (b - at >= 5000) gaps.push([at, b]);
    cs += `        ["${PHASES[p]}"] = [${gaps.map(([x, y]) => `(${((x - a) / 1000).toFixed(1)}f, ${((y - a) / 1000).toFixed(1)}f)`).join(", ")}],\n`;
  }
}
cs += `    };
}
`;
fs.writeFileSync(outCs, cs);
console.log(SEATS_OUT.map(s => `${s.seat}: ${plan[s.seat].length}`).join(", "));
