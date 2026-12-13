// Checks a game run against the party plan: every planned slot and the planned action's actual uses, on the phase log
// clock reconstructed from the "[PartyPlanClock] phase=P log=t" lines.
// usage: node plan-audit.js <PartyPlanData.cs> <moniqi log> [startLine]
const fs = require("fs");
const [dataCs, logPath, startLine = "0"] = process.argv.slice(2);

// Plan from the generated C# table.
const plan = {}; let seat = null;
for (const l of fs.readFileSync(dataCs, "utf8").split("\n")) {
  let m = l.match(/\["(\w+)"\] = new\((\d+), \[([^\]]*)\]/);
  if (m) { seat = m[1]; plan[seat] = { job: +m[2], actions: m[3].split(",").map(s => parseInt(s)), slots: [] }; continue; }
  m = l.match(/new\("([\w.]+)", ([\d.]+)f, (\d+)u(?:, ([\d.]+)f, ([\d.]+)f)?\), \/\/ (.*)$/);
  if (m && seat) plan[seat].slots.push({ phase: m[1], at: +m[2], action: +m[3], open: m[4] != null ? +m[4] : null, close: m[5] != null ? +m[5] : null, name: m[6].trim() });
}
const names = Object.fromEntries(Object.values(plan).flatMap(p => p.slots.map(s => [s.action, s.name])));

const sec = s => { const [h, m, x] = s.split(":").map(Number); return h * 3600 + m * 60 + x; };
let clock = null; // {phase, wall, log}
const uses = []; // {seat, action, phase, t}
for (const l of fs.readFileSync(logPath, "utf8").split("\n").slice(+startLine)) {
  const wall = sec(l.slice(11, 23));
  let m = l.match(/\[PartyPlanClock\] phase=(\S+) log=([-\d.]+)/);
  if (m) { clock = { phase: m[1], wall, log: +m[2] }; continue; }
  if (!clock) continue;
  let s = null, id = null;
  m = l.match(/\[EnemyAction\] Cast: \S+ \((\d+)\) by (\w+) /);
  if (m) { id = +m[1]; s = m[2]; }
  else if ((m = l.match(/Action pressed: (\d+) \(Action\) -- \S+ \(job=(\d+)\)/))) { id = +m[1]; s = "Player"; }
  if (!s || !plan[s] || !plan[s].actions.includes(id)) continue;
  uses.push({ seat: s, action: id, phase: clock.phase, t: wall - clock.wall + clock.log });
}

const phases = [...new Set(uses.map(u => u.phase))];
let hit = 0, total = 0, stray = 0;
for (const ph of phases) {
  console.log(`\n== ${ph}`);
  for (const [s, p] of Object.entries(plan)) {
    const mine = uses.filter(u => u.seat === s && u.phase === ph);
    const used = new Set();
    const rows = [];
    for (const sl of p.slots.filter(x => x.phase === ph)) {
      total++;
      const u = mine.find((u, i) => !used.has(i) && u.action === sl.action && u.t >= (sl.open ?? sl.at - 1) - 0.05 && u.t <= (sl.close ?? sl.at + 10) + 0.05);
      if (u) { used.add(mine.indexOf(u)); hit++; rows.push(`${sl.at.toFixed(1)} ${sl.name} @${u.t.toFixed(1)}`); }
      else rows.push(`${sl.at.toFixed(1)} ${sl.name} MISSED`);
    }
    mine.forEach((u, i) => { if (!used.has(i)) { stray++; rows.push(`OUTSIDE ${names[u.action] ?? u.action} @${u.t.toFixed(1)}`); } });
    if (rows.length) console.log(`  ${s}: ${rows.join(", ")}`);
  }
}
console.log(`\nslots used ${hit}/${total} in the phases reached; uses outside a slot ${stray}`);
