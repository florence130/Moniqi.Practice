// DSR party timeline ("轴") from the FFLogs kills: every non-GCD action (abilities, raid buffs, tinctures) per seat,
// timed from each phase's first party hit, plus GCD counts. Optional: our game log for the same seats.
// usage: node reference-timeline.js <fflogsRoot> <Action.csv> [<moniqi log> <startLine> <P2 first-hit HH:MM:SS.mmm>]
// Phases are cut by boss names in damage order; P2/P5 and P3/P6 share names and are told apart by order.
const fs = require("fs");
const [root, actionCsv, ourLog, ourStart, ourP2] = process.argv.slice(2);

// Action.csv: GCD = CooldownGroup 58 or AdditionalCooldownGroup 58; category 4 = ability.
const act = {};
{
  const lines = fs.readFileSync(actionCsv, "utf8").split("\n");
  const head = lines[0].split(",");
  const ci = n => head.indexOf(n);
  const [iId, iName, iCd, iCd2, iCat, iCast] = ["#", "Name", "CooldownGroup", "AdditionalCooldownGroup", "ActionCategory", "Cast100ms"].map(ci);
  for (const l of lines.slice(1)) {
    const c = l.split(","); if (c.length < head.length) continue;
    act[c[iId]] = { name: c[iName], gcd: c[iCd] === "58" || c[iCd2] === "58", cat: +c[iCat], cast: +c[iCast] / 10 };
  }
}
const isGcd = id => act[id]?.gcd === true;

const PHASES = [
  ["P2", ["King Thordan"]], ["P3", ["Nidhogg"]], ["P4", ["right eye", "left eye"]],
  ["P4.5", ["Ser Charibert", "Spear of the Fury"]], ["P5", ["King Thordan"]],
  ["P6", ["Nidhogg", "Hraesvelgr"]], ["P7", ["Dragon-king Thordan"]],
];
const SEATS = [
  ["MainTank", "WAR", "JTYXp1dVZB3xGaKA-17", "Warrior"],
  ["OffTank", "PLD", "tVrc2nqFLmpHZfTK-10", "Gunbreaker"],
  ["RegenHealer", "WHM", "TH9p6FDMGnZ3Q87h-10", "WhiteMage"],
  ["ShieldHealer", "SCH", "tVrc2nqFLmpHZfTK-10", "Scholar"],
  ["MeleeDpsA", "DRG", "tVrc2nqFLmpHZfTK-10", "Dragoon"],
  ["Player", "DRG", "JTYXp1dVZB3xGaKA-17", "Dragoon"],
  ["PhysRangedDps", "BRD", "tVrc2nqFLmpHZfTK-10", "Bard"],
  ["CasterDps", "BLM", "tVrc2nqFLmpHZfTK-10", "BlackMage"],
];

function readLog(dir) {
  const md = JSON.parse(fs.readFileSync(`${root}/${dir}/masterdata.json`, "utf8").replace(/^﻿/, "")).data.reportData.report.masterData;
  const names = Object.fromEntries(md.abilities.map(a => [a.gameID, a.name]));
  const actors = Object.fromEntries(md.actors.map(a => [a.id, a]));
  const events = fs.readFileSync(`${root}/${dir}/events.jsonl`, "utf8").replace(/^﻿/, "").trim().split("\n").map(s => JSON.parse(s));
  // Phase starts: first party damage on a boss of the next phase's set, in order.
  const starts = []; let p = 0;
  for (const e of events) {
    if (p >= PHASES.length) break;
    if (e.type !== "damage" || actors[e.sourceID]?.type !== "Player") continue;
    if (PHASES[p][1].includes(actors[e.targetID]?.name)) { starts.push(e.timestamp); p++; }
  }
  return { names, actors, events, starts };
}
const cache = {};
const log = d => cache[d] ??= readLog(d);

function seatCasts(dir, job) {
  const { names, actors, events, starts } = log(dir);
  const id = Object.values(actors).find(a => a.type === "Player" && a.subType === job)?.id;
  const out = PHASES.map(() => ({ gcd: 0, list: [] }));
  for (const e of events) {
    if (e.sourceID !== id || e.type !== "cast") continue;
    let p = -1; for (let i = 0; i < starts.length; i++) if (e.timestamp >= starts[i] - 15000) p = i;
    if (p < 0) continue;
    const t = (e.timestamp - starts[p]) / 1000;
    if (p + 1 < starts.length && e.timestamp >= starts[p + 1] - 15000) continue;
    const name = names[e.abilityGameID] ?? String(e.abilityGameID);
    if (e.abilityGameID === 7 || e.abilityGameID === 8 || name === "Attack" || name === "Shot") continue;
    if (isGcd(e.abilityGameID)) { out[p].gcd++; continue; }
    out[p].list.push([t, name.replace(/ /g, ""), e.abilityGameID]);
  }
  return out;
}

// Our run: bots from "[EnemyAction] Cast: name (id) by Role", the player from "Action pressed". Phase starts =
// first applied [Combat] hit on each new boss entity after the P2 start (entity ids change per boss).
function ourCasts() {
  if (!ourLog) return null;
  const sec = s => { const [h, m, x] = s.split(":").map(Number); return h * 3600 + m * 60 + x; };
  const lines = fs.readFileSync(ourLog, "utf8").split("\n").slice(+ourStart);
  const p2 = sec(ourP2);
  const res = {}; const starts = [p2]; let lastBoss = null; let bossSeen = new Set();
  for (const l of lines) {
    const ts = sec(l.slice(11, 23)); if (ts < p2 - 15) continue;
    const i = l.indexOf("[Combat] {");
    if (i >= 0 && l.includes('"State":"applied"')) {
      const m = l.match(/"TargetEntityId":(\d+)/); const tg = m && +m[1];
      if (tg > 1073741824 && !bossSeen.has(tg) && bossSeen.size > 0 && lastBoss !== tg) {
        // a new boss entity id after the first: next phase (P2 and P3 share Thordan's/Nidhogg's slot, see below)
      }
      if (tg > 1073741824) { bossSeen.add(tg); lastBoss = tg; }
    }
    let m = l.match(/\[EnemyAction\] Cast: (\S+) \((\d+)\) by (\w+) /);
    let seat = m?.[3], id = m?.[2];
    if (!m) { m = l.match(/Action pressed: (\d+) \(Action\) -- (\S+) \(job=22\)/); if (m) { seat = "Player"; id = m[1]; } }
    if (!seat || !SEATS.some(s => s[0] === seat)) continue;
    (res[seat] ??= []).push([ts - p2, id]);
  }
  return res;
}

const fmt = t => (t < 0 ? "" : "") + t.toFixed(1);
let md = "# DSR party timeline reference (FFLogs kills)\n\n" +
  "Times are seconds from each phase's first party hit in that log. GCDs are counted, not listed; every other cast " +
  "(oGCD, raid buff, mitigation, tincture) is listed in order. Seat references: " +
  SEATS.map(s => `${s[0]} ${s[1]} <- ${s[2].slice(0, 4)} ${s[3]}`).join("; ") + ".\n";
const all = Object.fromEntries(SEATS.map(s => [s[0], seatCasts(s[2], s[3])]));
for (const [pi, [phase]] of PHASES.entries()) {
  md += `\n## ${phase}\n\n| Seat | Ref | GCDs | Timeline |\n|---|---|---|---|\n`;
  for (const [seat, short, dir, job] of SEATS) {
    const x = all[seat][pi];
    md += `| ${seat} ${short} | ${dir.slice(0, 4)} ${job} | ${x.gcd} | ${x.list.map(([t, n]) => `${fmt(t)} ${n}`).join(", ")} |\n`;
  }
}
const lens = Object.fromEntries(["JTYXp1dVZB3xGaKA-17", "TH9p6FDMGnZ3Q87h-10", "tVrc2nqFLmpHZfTK-10"].map(d => {
  const s = log(d).starts; return [d.slice(0, 4), s.map((t, i) => i + 1 < s.length ? ((s[i + 1] - t) / 1000).toFixed(0) : "-")];
}));
md += "\n## Phase lengths (first hit to next phase's first hit, s)\n\n| Log | " + PHASES.map(p => p[0]).join(" | ") + " |\n|---|" + PHASES.map(() => "---").join("|") + "|\n";
for (const [d, l] of Object.entries(lens)) md += `| ${d} | ${l.join(" | ")} |\n`;
process.stdout.write(md);
